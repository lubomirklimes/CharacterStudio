using CharacterRuntime.Acs;
using CharacterRuntime.Core;
namespace CharacterStudio.Core;

/// <summary>One imported frame: visible palette indices (top-down rows) placed at an offset on the character canvas.</summary>
public sealed record IndexedFrameImport(int Width, int Height, byte[] Visible, ushort DurationTicks, short X = 0, short Y = 0);

/// <summary>Imports a sequence of indexed frames (for example from an animated GIF) as authored images and source frames.
/// Everything happens in one reversible history entry, so a single Undo removes the frames and the images it created.
/// Identical frames share one image. The project's palette and storage format are unchanged.</summary>
public sealed partial class ProjectDocument
{
    public const int MaxImportedFrames = 1024;

    /// <summary>Creates animation <paramref name="newAnimationName"/> or, when it is null, replaces the frames of
    /// <paramref name="replaceAnimation"/>. Returns the animation index.</summary>
    public int ImportIndexedAnimation(ProjectEditHistory history, IReadOnlyList<IndexedFrameImport> frames, string? newAnimationName, int replaceAnimation = -1, EditorSelection? selection = null)
    {
        RequireAuthoringHistory(history); ArgumentNullException.ThrowIfNull(frames);
        if (frames.Count is < 1 or > MaxImportedFrames) throw new ArgumentException($"Import 1..{MaxImportedFrames} frames.", nameof(frames));
        if (Model.Metadata.Palette.Length is < 1 or > 256) throw new InvalidOperationException("Importing requires an existing ordered palette with 1..256 entries.");
        byte key = Model.Metadata.TransparentIndex;
        foreach (var f in frames)
        {
            ArgumentNullException.ThrowIfNull(f); AuthoringDimensions(f.Width, f.Height);
            if (f.Visible.Length != f.Width * f.Height) throw new ArgumentException("Each frame needs exactly width × height indices.", nameof(frames));
            foreach (byte sample in f.Visible) if (sample != key && sample >= Model.Metadata.Palette.Length) throw new ArgumentException("A frame references an unavailable palette index.", nameof(frames));
        }
        bool create = newAnimationName != null;
        ProjectAnimation? owner = null;
        if (create) { RequireKnownNameCatalog(); RequireAnimationName(newAnimationName!); AuthoringCapacity(frames.Count, frames.Count, true); }
        else
        {
            owner = AuthoringAnimation(replaceAnimation); RequireKnownAnimation(owner);
            AuthoringCapacity(frames.Count - owner.Frames.Count, frames.Count - owner.Frames.Sum(f => (long)f.Layers.Count));
        }
        var before = SelectionBefore(selection, create ? 0 : replaceAnimation);

        // One authored image per distinct frame raster; repeated frames reuse it.
        var images = new List<(ProjectImage Image, byte[] Raw, byte[] Padded)>();
        var imageForFrame = new string[frames.Count];
        var byContent = new Dictionary<string, string>(StringComparer.Ordinal);
        long serial = authoredImageSerial;
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < frames.Count; i++)
        {
            var f = frames[i]; int stride = (f.Width + 3) & ~3; var padded = new byte[stride * f.Height];
            for (int y = 0; y < f.Height; y++) f.Visible.AsSpan(y * f.Width, f.Width).CopyTo(padded.AsSpan((f.Height - 1 - y) * stride));
            string content = $"{f.Width}x{f.Height}:{ProjectStore.Hash(padded)}";
            if (byContent.TryGetValue(content, out string? existing)) { imageForFrame[i] = existing; continue; }
            string id, rawPath, indexPath;
            while (true)
            {
                id = $"authored-image-{serial:D6}"; rawPath = $"images/{id}.bin"; indexPath = $"images/{id}.indices";
                bool used = reserved.Contains(id) || issuedImageIds.Contains(id) || Model.Images.Any(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                    || Model.Sounds.Any(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) || Model.Opaque.Any(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
                    || ProjectValidation.Blobs(Model).Any(b => b.Path.Equals(rawPath, StringComparison.OrdinalIgnoreCase) || b.Path.Equals(indexPath, StringComparison.OrdinalIgnoreCase));
                serial = checked(serial + 1);
                if (!used) break;
            }
            reserved.Add(id);
            byte[] raw = AuthoredSeed(f.Width, f.Height, padded, key);
            images.Add((new ProjectImage { Id = id, IsAuthored = true, Width = (ushort)f.Width, Height = (ushort)f.Height,
                Original = new() { Path = rawPath, Bytes = raw.Length, Sha256 = ProjectStore.Hash(raw) }, Indices = new() { Path = indexPath, Bytes = padded.Length, Sha256 = ProjectStore.Hash(padded) } }, raw, padded));
            byContent[content] = id; imageForFrame[i] = id;
        }
        List<ProjectFrame> NewFrames() => frames.Select((f, i) => new ProjectFrame
        {
            DurationTicks = f.DurationTicks, ExitFrame = -2, SoundSentinel = -1,
            Layers = [new ProjectLayer { ImageId = imageForFrame[i], X = f.X, Y = f.Y }]
        }).ToList();
        string label = create ? "Import animation" : "Replace animation frames";

        // Validate the complete result on a detached candidate before touching the live project or history.
        var candidate = Snapshot();
        foreach (var (image, raw, padded) in images) { candidate.Model.Images.Add(image); candidate.blobs.Add(image.Original.Path, raw); candidate.blobs.Add(image.Indices.Path, padded); }
        if (create) candidate.Model.Animations.Add(new() { Name = newAnimationName!, StoredName = newAnimationName!, ReturnType = 2, Frames = NewFrames() });
        else candidate.Model.Animations[replaceAnimation].Frames = NewFrames();
        candidate.Validate();

        int imagePosition = Model.Images.Count;
        var liveFrames = NewFrames();
        var oldAnimations = Model.Animations; var oldFrames = owner?.Frames;
        var newAnimation = create ? new ProjectAnimation { Name = newAnimationName!, StoredName = newAnimationName!, ReturnType = 2, Frames = liveFrames } : null;
        var afterAnimations = create ? oldAnimations.Append(newAnimation!).ToList() : oldAnimations;
        int target = create ? oldAnimations.Count : replaceAnimation;
        void Attach()
        {
            if (Model.Images.Count != imagePosition) throw new InvalidOperationException("Image assets changed outside the import history.");
            foreach (var (image, raw, padded) in images) { Model.Images.Add(image); blobs.Add(image.Original.Path, raw); blobs.Add(image.Indices.Path, padded); }
            if (create) Model.Animations = afterAnimations; else owner!.Frames = liveFrames;
            Validate();
        }
        void Detach()
        {
            if (create) Model.Animations = oldAnimations; else owner!.Frames = oldFrames!;
            if (Model.Images.Count != imagePosition + images.Count) throw new InvalidOperationException("Image assets changed outside the import history.");
            for (int i = images.Count - 1; i >= 0; i--) { var (image, _, _) = images[i]; Model.Images.RemoveAt(imagePosition + i); blobs.Remove(image.Original.Path); blobs.Remove(image.Indices.Path); }
            Validate();
        }
        if (!history.ApplyMutation(-1, -1, label, Attach, Detach, true, true, before, new(target, 0)))
            throw new InvalidOperationException("The import did not change the project.");
        foreach (var (image, _, _) in images) issuedImageIds.Add(image.Id);
        authoredImageSerial = serial;
        return target;
    }
}
