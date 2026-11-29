using System.Buffers.Binary;
using System.Security.Cryptography;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterStudio.Core;

/// <summary>Proposed indexed pixels of one image use (top-down visible indices).</summary>
public sealed record LayerContent(int Width, int Height, byte[] Visible)
{
    public bool SameAs(LayerContent other) => Width == other.Width && Height == other.Height && Visible.AsSpan().SequenceEqual(other.Visible);
    internal string Key => $"{Width}x{Height}:{Convert.ToHexString(SHA256.HashData(Visible))}";
}

/// <summary>A proposed change to one existing frame layer: new pixels (null keeps the image) and its canvas offset.</summary>
public sealed record LayerEdit(int Animation, int Frame, int Layer, LayerContent? Content, short X, short Y);

/// <summary>A proposed change to one mouth-overlay record: new pixels (null keeps the image) and its canvas position.</summary>
public sealed record MouthEdit(int Animation, int Frame, int Record, LayerContent? Content, short X, short Y);

/// <summary>
/// One logical canvas edit (animation transform, region repair, bulk repair). Image pixels are never changed in place:
/// an image used only by the edited uses, all receiving the same new pixels, is replaced at its own position (so mouth-overlay
/// indices stay valid and no orphan remains); any other change gets a new image (copy-on-write) and only the edited uses are
/// reassigned. Identical new pixels share one new image. <see cref="ModifySharedImages"/> explicitly replaces a shared image for
/// every use, including uses outside the edit.
/// </summary>
public sealed class CanvasEditPlan
{
    public List<LayerEdit> Layers { get; } = [];
    public List<MouthEdit> Mouths { get; } = [];
    public bool ModifySharedImages { get; init; }
}

/// <summary>What a committed (or previewed) plan did.</summary>
public sealed record CanvasEditSummary(int FramesChanged, int UsesChanged, int ImagesReplaced, int ImagesCreated, int SharedImagesCopied, int ReusedResults, int MovedOnly)
{
    public bool HasChanges => UsesChanged > 0;
    public override string ToString() => $"{FramesChanged} frame(s), {UsesChanged} image use(s) changed · {ImagesReplaced} image(s) replaced, {ImagesCreated} new"
        + (SharedImagesCopied > 0 ? $" ({SharedImagesCopied} shared image(s) copied for the edited frames only)" : "") + (ReusedResults > 0 ? $" · {ReusedResults} identical result(s) reused" : "")
        + (MovedOnly > 0 ? $" · {MovedOnly} moved without resampling" : "");
}

public sealed partial class ProjectDocument
{
    sealed record UseRef(bool Mouth, int Animation, int Frame, int Index);

    /// <summary>Describes how <paramref name="plan"/> would be committed, without changing the project.</summary>
    public CanvasEditSummary DescribeCanvasEdit(CanvasEditPlan plan) => Resolve(plan).Summary;

    /// <summary>Commits <paramref name="plan"/> as ONE history entry, after validating the complete result on a detached snapshot.
    /// Returns the summary; nothing changes when the plan has no effective change.</summary>
    public CanvasEditSummary ApplyCanvasEdit(ProjectEditHistory history, CanvasEditPlan plan, string label, int animation = -1,
        EditorSelection? beforeSelection = null, EditorSelection? afterSelection = null)
    {
        ArgumentNullException.ThrowIfNull(history); history.RequireProject(Model); ArgumentException.ThrowIfNullOrWhiteSpace(label);
        var resolved = Resolve(plan);
        if (!resolved.Summary.HasChanges) return resolved.Summary;
        long serial = authoredImageSerial;
        var prepared = resolved.Requests.Count == 0 ? [] : PrepareAuthoredImages(resolved.Requests, out serial);
        // Request r lands in image slot slot[r]: a replaced image keeps its position, new images follow the current list.
        int position = Model.Images.Count; var slot = new int[prepared.Count];
        foreach (var (index, request) in resolved.Swaps) slot[request] = index;
        for (int i = 0; i < resolved.Appends.Length; i++) slot[resolved.Appends[i]] = position + i;
        var swaps = resolved.Swaps.Select(s => (s.Index, Old: Model.Images[s.Index], New: prepared[s.Request].Image)).ToArray();
        var appends = resolved.Appends.Select(r => prepared[r].Image).ToArray();
        var added = prepared.Select(p => (p.Raw, p.RawBytes, p.Index, p.Padded)).ToArray();
        var layerChanges = resolved.LayerChanges.Select(c => (c.Use, c.BeforeId, c.BeforeX, c.BeforeY,
            AfterId: c.Request >= 0 ? prepared[c.Request].Image.Id : c.BeforeId, c.X, c.Y)).ToArray();
        var mouthChanges = resolved.MouthChanges.Select(f =>
        {
            byte[] after = f.Before;
            foreach (var r in f.Records) after = PatchMouth(after, r.Record, r.Request >= 0 ? slot[r.Request] : r.KeepIndex, r.X, r.Y);
            return (f.Animation, f.Frame, f.Before, After: after);
        }).ToArray();

        void Forward(CharacterProject model, Dictionary<string, byte[]> store)
        {
            foreach (var b in added) { store[b.Raw] = b.RawBytes; store[b.Index] = b.Padded; }
            foreach (var s in swaps) model.Images[s.Index] = s.New;
            foreach (var image in appends) model.Images.Add(image);
            foreach (var c in layerChanges) { var l = model.Animations[c.Use.Animation].Frames[c.Use.Frame].Layers[c.Use.Index]; l.ImageId = c.AfterId; l.X = c.X; l.Y = c.Y; }
            foreach (var c in mouthChanges) model.Animations[c.Animation].Frames[c.Frame].MouthRecords = c.After;
        }
        void Backward(CharacterProject model, Dictionary<string, byte[]> store, ProjectImage[] originals)
        {
            foreach (var c in mouthChanges) model.Animations[c.Animation].Frames[c.Frame].MouthRecords = c.Before;
            foreach (var c in layerChanges) { var l = model.Animations[c.Use.Animation].Frames[c.Use.Frame].Layers[c.Use.Index]; l.ImageId = c.BeforeId; l.X = c.BeforeX; l.Y = c.BeforeY; }
            if (model.Images.Count != position + appends.Length) throw new InvalidOperationException("The image list changed outside this edit's history.");
            model.Images.RemoveRange(position, appends.Length);
            for (int i = 0; i < swaps.Length; i++) model.Images[swaps[i].Index] = originals[i];
            foreach (var b in added) { store.Remove(b.Raw); store.Remove(b.Index); }
        }
        // Validate the exact result on a detached snapshot before entering history; nothing live changes on failure.
        var candidate = Snapshot();
        Forward(candidate.Model, candidate.blobs); candidate.Validate();
        var liveOriginals = swaps.Select(s => s.Old).ToArray();
        if (!history.ApplyMutation(animation, -1, label, () => Forward(Model, blobs), () => Backward(Model, blobs, liveOriginals), true, true, beforeSelection, afterSelection))
            throw new InvalidOperationException(label + " did not change the project.");
        foreach (var p in prepared) issuedImageIds.Add(p.Image.Id);
        authoredImageSerial = Math.Max(authoredImageSerial, serial);
        return resolved.Summary;
    }

    static byte[] PatchMouth(byte[] records, int record, int image, short x, short y)
    {
        var bytes = records.ToArray(); var r = bytes.AsSpan(record * 14, 14);
        if (image < 0) throw new InvalidOperationException("Mouth overlay image index is not representable.");
        BinaryPrimitives.WriteUInt32LittleEndian(r[2..], (uint)image); BinaryPrimitives.WriteInt16LittleEndian(r[6..], x); BinaryPrimitives.WriteInt16LittleEndian(r[8..], y);
        return bytes;
    }

    sealed record ResolvedLayer(UseRef Use, string BeforeId, short BeforeX, short BeforeY, int Request, short X, short Y);
    sealed record ResolvedMouthRecord(int Record, int Request, int KeepIndex, short X, short Y);
    sealed record ResolvedMouthFrame(int Animation, int Frame, byte[] Before, List<ResolvedMouthRecord> Records);
    sealed record ResolvedPlan(List<AuthoredImageRequest> Requests, (int Index, int Request)[] Swaps, int[] Appends,
        List<ResolvedLayer> LayerChanges, List<ResolvedMouthFrame> MouthChanges, CanvasEditSummary Summary);

    ResolvedPlan Resolve(CanvasEditPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var images = Model.Images.Select((i, n) => (i.Id, n)).ToDictionary(x => x.Id, x => x.n, StringComparer.Ordinal);
        var edits = new List<(UseRef Use, string ImageId, LayerContent? Content, short X, short Y)>();
        var seen = new HashSet<UseRef>();
        foreach (var e in plan.Layers)
        {
            var layer = Model.Animations[e.Animation].Frames[e.Frame].Layers[e.Layer];
            var use = new UseRef(false, e.Animation, e.Frame, e.Layer); if (!seen.Add(use)) throw new ArgumentException("A layer is edited twice in one plan.", nameof(plan));
            edits.Add((use, layer.ImageId, Effective(layer.ImageId, e.Content), e.X, e.Y));
        }
        foreach (var e in plan.Mouths)
        {
            var frame = Model.Animations[e.Animation].Frames[e.Frame]; var records = MouthOverlayRecords.Read(frame.MouthRecords);
            var use = new UseRef(true, e.Animation, e.Frame, e.Record); if (!seen.Add(use)) throw new ArgumentException("A mouth record is edited twice in one plan.", nameof(plan));
            long image = records[e.Record].ImageIndex;
            if (image >= Model.Images.Count) throw new NotSupportedException("A mouth overlay refers to a missing image and cannot be transformed.");
            edits.Add((use, Model.Images[(int)image].Id, Effective(Model.Images[(int)image].Id, e.Content), e.X, e.Y));
        }
        // Every use of each image in the project, to decide between replacing the image and copy-on-write.
        var uses = ProjectCanvasRenderer.ImageUses(Model);
        var requests = new List<AuthoredImageRequest>(); var requestByKey = new Dictionary<string, int>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var swaps = new List<(int Index, int Request)>(); var appends = new List<int>();
        int reused = 0, copied = 0, moved = 0;
        var target = new Dictionary<UseRef, int>();
        foreach (var group in edits.Where(e => e.Content != null).GroupBy(e => e.ImageId, StringComparer.Ordinal))
        {
            var contents = group.Select(e => e.Content!).ToList(); bool uniform = contents.All(c => c.SameAs(contents[0]));
            bool exclusive = uses[group.Key] == contents.Count;
            if (uniform && (exclusive || plan.ModifySharedImages))
            {
                int request = requests.Count; requests.Add(Request(contents[0], group.Key, names)); swaps.Add((images[group.Key], request));
                foreach (var e in group) target[e.Use] = request;
                continue;
            }
            copied++;
            foreach (var e in group)
            {
                string key = e.Content!.Key;
                if (!requestByKey.TryGetValue(key, out int request)) { request = requests.Count; requests.Add(Request(e.Content, group.Key, names)); requestByKey[key] = request; appends.Add(request); }
                else reused++;
                target[e.Use] = request;
            }
        }
        var layerChanges = new List<ResolvedLayer>(); var mouthFrames = new Dictionary<(int, int), ResolvedMouthFrame>(); var frames = new HashSet<(int, int)>();
        int mouthUses = 0;
        foreach (var e in edits)
        {
            int request = target.TryGetValue(e.Use, out int r) ? r : -1;
            if (e.Use.Mouth)
            {
                var frame = Model.Animations[e.Use.Animation].Frames[e.Use.Frame]; var record = MouthOverlayRecords.Read(frame.MouthRecords)[e.Use.Index];
                if (request < 0 && record.X == e.X && record.Y == e.Y) continue;
                if (request < 0) moved++;
                if (!mouthFrames.TryGetValue((e.Use.Animation, e.Use.Frame), out var group))
                    mouthFrames[(e.Use.Animation, e.Use.Frame)] = group = new(e.Use.Animation, e.Use.Frame, frame.MouthRecords, []);
                group.Records.Add(new(e.Use.Index, request, checked((int)record.ImageIndex), e.X, e.Y)); mouthUses++;
            }
            else
            {
                var layer = Model.Animations[e.Use.Animation].Frames[e.Use.Frame].Layers[e.Use.Index];
                if (request < 0 && layer.X == e.X && layer.Y == e.Y) continue;
                if (request < 0) moved++;
                layerChanges.Add(new(e.Use, layer.ImageId, layer.X, layer.Y, request, e.X, e.Y));
            }
            frames.Add((e.Use.Animation, e.Use.Frame));
        }
        // A replaced image gets a new ID: layer uses outside the plan (only possible with ModifySharedImages) follow it to the new image.
        // Mouth overlays refer to the image slot, which the replacement keeps.
        foreach (var (index, request) in swaps)
        {
            string id = Model.Images[index].Id;
            for (int a = 0; a < Model.Animations.Count; a++) for (int f = 0; f < Model.Animations[a].Frames.Count; f++)
            {
                var frameLayers = Model.Animations[a].Frames[f].Layers;
                for (int l = 0; l < frameLayers.Count; l++)
                {
                    if (frameLayers[l].ImageId != id || seen.Contains(new UseRef(false, a, f, l))) continue;
                    layerChanges.Add(new(new(false, a, f, l), id, frameLayers[l].X, frameLayers[l].Y, request, frameLayers[l].X, frameLayers[l].Y)); frames.Add((a, f));
                }
            }
        }
        var summary = new CanvasEditSummary(frames.Count, layerChanges.Count + mouthUses, swaps.Count, appends.Count, copied, reused, moved);
        return new(requests, swaps.ToArray(), appends.ToArray(), layerChanges, mouthFrames.Values.ToList(), summary);
    }

    /// <summary>A new version of an image is named after its source: "name-v2", "name-v3", … (an existing "-vN" suffix is replaced),
    /// so repeated repairs keep short, readable IDs.</summary>
    AuthoredImageRequest Request(LayerContent content, string sourceId, HashSet<string> reserved)
    {
        AuthoringDimensions(content.Width, content.Height);
        if (content.Visible.Length != content.Width * content.Height) throw new ArgumentException("Layer content must hold width × height indices.");
        string stem = ImageIdFromName(System.Text.RegularExpressions.Regex.Replace(sourceId, "-v[0-9]+$", "")) ?? "image";
        if (stem.Length > 40) stem = stem[..40].TrimEnd('-', '_');
        string name;
        for (int n = 2; ; n++)
        {
            name = $"{stem}-v{n}";
            if (!reserved.Contains(name) && !issuedImageIds.Contains(name) && !Model.Images.Any(i => i.Id.Equals(name, StringComparison.OrdinalIgnoreCase))) break;
        }
        reserved.Add(name);
        return new(content.Width, content.Height, content.Visible, name);
    }

    /// <summary>Content identical to the current image is no pixel change.</summary>
    LayerContent? Effective(string imageId, LayerContent? content)
    {
        if (content == null) return null;
        var image = Model.Images.Single(i => i.Id == imageId);
        if (image.Width != content.Width || image.Height != content.Height) return content;
        var padded = blobs[image.Indices.Path]; int stride = (image.Width + 3) & ~3;
        for (int y = 0; y < image.Height; y++)
            if (!padded.AsSpan((image.Height - 1 - y) * stride, image.Width).SequenceEqual(content.Visible.AsSpan(y * image.Width, image.Width))) return content;
        return null;
    }
}
