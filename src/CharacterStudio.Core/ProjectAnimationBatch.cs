using CharacterRuntime.Acs;
using CharacterRuntime.Core;
namespace CharacterStudio.Core;

/// <summary>One animation of a batch: created under <see cref="Name"/>, or replacing the frames of <see cref="ReplaceAnimation"/>.</summary>
public sealed record AnimationBatchItem(string Name, IReadOnlyList<IndexedFrameImport> Frames, int ReplaceAnimation = -1);

/// <summary>A batch of animations applied as one Undo step, optionally with a new shared palette (existing authored images are
/// remapped through <see cref="ExistingIndexRemap"/>), a new canvas size (existing layers shifted), state mappings and the
/// editable import settings. Processing metadata lives only in the project; the compiler never reads it.</summary>
public sealed record AnimationBatchRequest(IReadOnlyList<AnimationBatchItem> Items, uint[]? Palette = null, byte[]? ExistingIndexRemap = null,
    int? CanvasWidth = null, int? CanvasHeight = null, int ShiftExistingX = 0, int ShiftExistingY = 0,
    IReadOnlyList<ProjectState>? States = null, bool RemoveUnusedAuthoredImages = false, string? ImportSettings = null);

public sealed partial class ProjectDocument
{
    /// <summary>Applies <paramref name="request"/> as a single history entry and returns the animation index of every item.</summary>
    public IReadOnlyList<int> ImportAnimationBatch(ProjectEditHistory history, AnimationBatchRequest request, EditorSelection? selection = null)
    {
        RequireAuthoringHistory(history); ArgumentNullException.ThrowIfNull(request);
        if (request.Items.Count is < 1 or > 256) throw new ArgumentException("Import 1..256 animations at once.", nameof(request));
        var meta = Model.Metadata; byte key = meta.TransparentIndex;
        uint[] palette = request.Palette ?? meta.Palette;
        if (palette.Length is < 1 or > 256 || key >= palette.Length) throw new ArgumentException("The palette needs 1..256 entries including the transparent index.", nameof(request));
        if (request.Palette != null && request.ExistingIndexRemap is not { Length: 256 }) throw new ArgumentException("A new palette needs a 256-entry remap table for existing images.", nameof(request));
        int width = request.CanvasWidth ?? meta.Width, height = request.CanvasHeight ?? meta.Height; AuthoringDimensions(width, height);

        // Names: replaced animations keep their index; new names must be unique (ignoring case) among the result.
        RequireKnownNameCatalog();
        var finalNames = Model.Animations.Select(a => a.Name).ToList();
        foreach (var item in request.Items)
        {
            if (item.ReplaceAnimation >= 0) { RequireKnownAnimation(AuthoringAnimation(item.ReplaceAnimation)); if (request.Items.Count(i => i.ReplaceAnimation == item.ReplaceAnimation) > 1) throw new ArgumentException("An animation can be replaced only once per batch."); continue; }
            RequireAnimationName(item.Name);
            if (finalNames.Any(n => n.Equals(item.Name, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("Duplicate animation name in the batch: " + item.Name);
            finalNames.Add(item.Name);
        }
        foreach (var item in request.Items)
            foreach (var f in item.Frames)
            {
                AuthoringDimensions(f.Width, f.Height);
                if (f.Visible.Length != f.Width * f.Height) throw new ArgumentException("Each frame needs exactly width × height indices.", nameof(request));
                foreach (byte sample in f.Visible) if (sample != key && sample >= palette.Length) throw new ArgumentException("A frame references an unavailable palette index.", nameof(request));
            }
        if (request.Items.Any(i => i.Frames.Count is < 1 or > MaxImportedFrames)) throw new ArgumentException($"Each animation needs 1..{MaxImportedFrames} frames.", nameof(request));

        // ---- Build the complete "after" state without touching the live project. ----
        var replaced = request.Items.Where(i => i.ReplaceAnimation >= 0).ToDictionary(i => i.ReplaceAnimation);
        List<ProjectFrame> Shift(List<ProjectFrame> frames) => request.ShiftExistingX == 0 && request.ShiftExistingY == 0 ? frames : frames.Select(f => new ProjectFrame
        {
            Layers = f.Layers.Select(l => new ProjectLayer { ImageId = l.ImageId, X = checked((short)(l.X + request.ShiftExistingX)), Y = checked((short)(l.Y + request.ShiftExistingY)) }).ToList(),
            SoundId = f.SoundId, SoundSentinel = f.SoundSentinel, DurationTicks = f.DurationTicks, ExitFrame = f.ExitFrame, Branches = f.Branches.ToArray(), MouthRecords = f.MouthRecords.ToArray(),
        }).ToList();

        // New images: one per distinct raster across the whole batch.
        var newImages = new List<(ProjectImage Image, byte[] Raw, byte[] Padded)>();
        var byContent = new Dictionary<string, string>(StringComparer.Ordinal);
        long serial = authoredImageSerial; var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var builtFrames = new List<List<ProjectFrame>>();
        foreach (var item in request.Items)
        {
            var frames = new List<ProjectFrame>();
            foreach (var f in item.Frames)
            {
                int stride = (f.Width + 3) & ~3; var padded = new byte[stride * f.Height];
                for (int y = 0; y < f.Height; y++) f.Visible.AsSpan(y * f.Width, f.Width).CopyTo(padded.AsSpan((f.Height - 1 - y) * stride));
                string content = $"{f.Width}x{f.Height}:{ProjectStore.Hash(padded)}";
                if (!byContent.TryGetValue(content, out string? id))
                {
                    string rawPath, indexPath;
                    while (true)
                    {
                        id = $"authored-image-{serial:D6}"; rawPath = $"images/{id}.bin"; indexPath = $"images/{id}.indices";
                        bool taken = reserved.Contains(id) || issuedImageIds.Contains(id) || Model.Images.Any(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                            || ProjectValidation.Blobs(Model).Any(b => b.Path.Equals(rawPath, StringComparison.OrdinalIgnoreCase) || b.Path.Equals(indexPath, StringComparison.OrdinalIgnoreCase));
                        serial = checked(serial + 1); if (!taken) break;
                    }
                    reserved.Add(id); byte[] raw = AuthoredSeed(f.Width, f.Height, padded, key);
                    newImages.Add((new ProjectImage { Id = id, IsAuthored = true, Width = (ushort)f.Width, Height = (ushort)f.Height,
                        Original = new() { Path = rawPath, Bytes = raw.Length, Sha256 = ProjectStore.Hash(raw) }, Indices = new() { Path = indexPath, Bytes = padded.Length, Sha256 = ProjectStore.Hash(padded) } }, raw, padded));
                    byContent[content] = id;
                }
                frames.Add(new ProjectFrame { DurationTicks = f.DurationTicks, ExitFrame = -2, SoundSentinel = -1, Layers = [new ProjectLayer { ImageId = id, X = f.X, Y = f.Y }] });
            }
            builtFrames.Add(frames);
        }

        var afterAnimations = new List<ProjectAnimation>(); var targets = new int[request.Items.Count];
        for (int a = 0; a < Model.Animations.Count; a++)
        {
            var old = Model.Animations[a];
            var frames = replaced.TryGetValue(a, out var item) ? builtFrames[request.Items.ToList().IndexOf(item)] : Shift(old.Frames);
            afterAnimations.Add(ReferenceEquals(frames, old.Frames) ? old : new ProjectAnimation { Name = old.Name, StoredName = old.StoredName, ReturnType = old.ReturnType, ReturnName = old.ReturnName, Frames = frames, Tail = old.Tail.ToArray() });
            if (item != null) targets[request.Items.ToList().IndexOf(item)] = a;
        }
        for (int i = 0; i < request.Items.Count; i++)
        {
            if (request.Items[i].ReplaceAnimation >= 0) continue;
            targets[i] = afterAnimations.Count;
            afterAnimations.Add(new ProjectAnimation { Name = request.Items[i].Name, StoredName = request.Items[i].Name, ReturnType = 2, Frames = builtFrames[i] });
        }

        // Existing images: drop unused authored ones on request, remap the rest to the new palette.
        var used = afterAnimations.SelectMany(a => a.Frames).SelectMany(f => f.Layers.Select(l => l.ImageId)).ToHashSet(StringComparer.Ordinal);
        foreach (var f in afterAnimations.SelectMany(a => a.Frames))
            try { foreach (var r in MouthOverlayRecords.Read(f.MouthRecords)) if (r.ImageIndex < Model.Images.Count) used.Add(Model.Images[(int)r.ImageIndex].Id); } catch (AcsFormatException) { }
        var keptImages = new List<ProjectImage>(); var blobChanges = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        bool imageIndicesShift = false;
        foreach (var image in Model.Images)
        {
            if (request.RemoveUnusedAuthoredImages && image.IsAuthored && !used.Contains(image.Id))
            { blobChanges[image.Original.Path] = null; blobChanges[image.Indices.Path] = null; imageIndicesShift = true; continue; }
            if (request.Palette == null) { keptImages.Add(image); continue; }
            if (!image.IsAuthored) throw new NotSupportedException("A new palette can only remap authored images. Keep the current palette for decompiled characters.");
            var padded = ReadBlob(image.Indices).ToArray(); int stride = (image.Width + 3) & ~3;
            for (int y = 0; y < image.Height; y++) for (int x = 0; x < image.Width; x++) padded[y * stride + x] = request.ExistingIndexRemap![padded[y * stride + x]];
            byte[] raw = AuthoredSeed(image.Width, image.Height, padded, key);
            keptImages.Add(new ProjectImage { Id = image.Id, IsAuthored = true, Width = image.Width, Height = image.Height, Original = new() { Path = image.Original.Path, Bytes = raw.Length, Sha256 = ProjectStore.Hash(raw) },
                Indices = new() { Path = image.Indices.Path, Bytes = padded.Length, Sha256 = ProjectStore.Hash(padded) } });
            blobChanges[image.Original.Path] = raw; blobChanges[image.Indices.Path] = padded;
        }
        if (imageIndicesShift && afterAnimations.SelectMany(a => a.Frames).Any(f => f.MouthRecords.Length > 0))
            throw new NotSupportedException("Removing unused images would renumber images used by mouth overlays; keep unused images for this character.");
        var afterImages = keptImages.Concat(newImages.Select(n => n.Image)).ToList();
        foreach (var (image, raw, padded) in newImages) { blobChanges[image.Original.Path] = raw; blobChanges[image.Indices.Path] = padded; }

        var afterStates = request.States?.Select(s => new ProjectState { Name = s.Name, Animations = s.Animations.ToList() }).ToList() ?? Model.States;
        var afterMeta = (Palette: palette.ToArray(), Width: (ushort)width, Height: (ushort)height);
        var beforeMeta = (Palette: meta.Palette, Width: meta.Width, Height: meta.Height);
        var beforeAnimations = Model.Animations; var beforeImages = Model.Images; var beforeStates = Model.States; string? beforeSettings = Model.ImportSettings;
        var beforeBlobs = blobChanges.Keys.ToDictionary(k => k, k => blobs.TryGetValue(k, out var b) ? b : null, StringComparer.Ordinal);

        void Set((uint[] Palette, ushort Width, ushort Height) m, List<ProjectAnimation> animations, List<ProjectImage> images, List<ProjectState> states, string? settings, IReadOnlyDictionary<string, byte[]?> blobValues)
        {
            Model.Metadata.Palette = m.Palette; Model.Metadata.Width = m.Width; Model.Metadata.Height = m.Height;
            Model.Animations = animations; Model.Images = images; Model.States = states; Model.ImportSettings = settings;
            foreach (var (path, bytes) in blobValues) { if (bytes == null) blobs.Remove(path); else blobs[path] = bytes; }
        }
        // Validate the complete result on a detached candidate first.
        var candidate = Snapshot();
        candidate.Model.Metadata.Palette = afterMeta.Palette; candidate.Model.Metadata.Width = afterMeta.Width; candidate.Model.Metadata.Height = afterMeta.Height;
        candidate.Model.Animations = afterAnimations; candidate.Model.Images = afterImages; candidate.Model.States = afterStates; candidate.Model.ImportSettings = request.ImportSettings;
        foreach (var (path, bytes) in blobChanges) { if (bytes == null) candidate.blobs.Remove(path); else candidate.blobs[path] = bytes; }
        candidate.Validate();

        var before = SelectionBefore(selection, 0);
        if (!history.ApplyMutation(-1, -1, request.Items.Count == 1 ? "Import animation" : $"Import {request.Items.Count} animations",
            () => { Set(afterMeta, afterAnimations, afterImages, afterStates, request.ImportSettings, blobChanges); Validate(); },
            () => { Set(beforeMeta, beforeAnimations, beforeImages, beforeStates, beforeSettings, beforeBlobs); Validate(); },
            true, true, before, new(targets[0], 0)))
            throw new InvalidOperationException("The import did not change the project.");
        foreach (var (image, _, _) in newImages) issuedImageIds.Add(image.Id);
        authoredImageSerial = serial;
        return targets;
    }
}
