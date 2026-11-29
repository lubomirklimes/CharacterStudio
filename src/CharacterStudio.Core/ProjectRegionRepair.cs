using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.Core;

/// <summary>Whether transparent source pixels are copied (removing protrusions, halos and wrong silhouettes) or skipped.</summary>
public enum RepairCopyMode { AllPixels, OpaqueOnly }

/// <param name="TargetLayer">Frame layer that receives the pixels; -1 picks the layer that owns most visible pixels in the region (layer 0 when none).</param>
/// <param name="ExactAcrossLayers">Also clear the region in the other layers where they would hide the repair or show through a restored
/// transparent pixel, so the composite equals the source exactly. Off: only the target layer changes and the mismatch is reported.</param>
/// <param name="OffsetX">Source-to-target offset: target canvas pixel p takes source pixel p − offset (0 for Restore, the clone offset for Clone).</param>
public sealed record RepairOptions(RepairCopyMode Mode = RepairCopyMode.AllPixels, int TargetLayer = -1, bool ExactAcrossLayers = false, int OffsetX = 0, int OffsetY = 0);

/// <summary>
/// The exact result of repairing one frame: the layer pixel changes (in canvas-aligned image coordinates), the predicted composite and
/// its statistics. It is computed without changing the project; committing its <see cref="Edits"/> produces exactly <see cref="Result"/>.
/// </summary>
public sealed record RepairProposal(int Animation, int Frame, IReadOnlyList<LayerEdit> Edits, CanvasRaster Original, CanvasRaster Result,
    int ChangedPixels, int UnresolvedPixels, int TargetLayer, string TargetImageId, int TargetImageUses, bool ExpandsImage, string? Refusal)
{
    public bool IsApplicable => Refusal == null && ChangedPixels > 0;
    public string Summary => Refusal ?? (ChangedPixels == 0 ? "No change: the region already matches." :
        $"{ChangedPixels:N0} px change on layer {TargetLayer + 1}" + (ExpandsImage ? " (image grows)" : "")
        + (TargetImageUses > 1 ? $" · image '{TargetImageId}' is used {TargetImageUses}×" : "")
        + (UnresolvedPixels > 0 ? $" · ⚠ {UnresolvedPixels:N0} px still differ because other layers cover or show through" : ""));
}

/// <summary>
/// A3 Region Repair: copies pixels from a source canvas (a reference frame, the current frame for cloning, or an external reference
/// already mapped to the project palette) into the selected region of a target frame. Everything is computed in character-canvas
/// coordinates and mapped into the target layer's cropped image; the image grows (with its layer offset adjusted) when the repair
/// reaches outside it, without changing any other canvas pixel. Multi-layer frames are never flattened.
/// </summary>
public static class ProjectRegionRepair
{
    public static RepairProposal Propose(ProjectCanvasRenderer renderer, int animation, int frame, CanvasRaster source, CanvasMask region, RepairOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(region); options ??= new();
        var model = renderer.Document.Model; var meta = model.Metadata; byte key = meta.TransparentIndex;
        if (source.Width != meta.Width || source.Height != meta.Height || region.Width != meta.Width || region.Height != meta.Height)
            throw new ArgumentException("Source and region must have the character canvas size.");
        if (!source.IsIndexed) throw new ArgumentException("Map an RGBA source to the project palette first (ToProjectPalette).", nameof(source));
        var canvas = renderer.Render(animation, frame);
        RepairProposal Refuse(string why) => new(animation, frame, [], canvas.Raster, canvas.Raster, 0, 0, -1, "", 0, false, why);
        if (region.IsEmpty) return Refuse("Select the region to repair.");
        if (!canvas.HasOwnLayers) return Refuse(canvas.SourceFrame >= 0
            ? $"Frame {frame + 1} has no layers of its own; it shows the pose of frame {canvas.SourceFrame + 1}. Repair that frame instead."
            : $"Frame {frame + 1} has no image layers.");
        if (canvas.Limitation != null) return Refuse("Not repairable: " + canvas.Limitation);
        var layers = model.Animations[animation].Frames[frame].Layers;
        int target = options.TargetLayer >= 0 ? options.TargetLayer : AutoLayer(canvas, region);
        if (target >= layers.Count) return Refuse($"Frame {frame + 1} has no layer {target + 1}.");
        int width = meta.Width, height = meta.Height;
        // Desired value per region pixel: -1 = leave unchanged.
        var desired = new short[width * height]; desired.AsSpan().Fill(-1); var area = region.Bounds; bool any = false;
        for (int y = area.Top; y < area.Bottom; y++) for (int x = area.Left; x < area.Right; x++)
        {
            int i = y * width + x; if (!region[i]) continue;
            int sx = x - options.OffsetX, sy = y - options.OffsetY; if ((uint)sx >= (uint)width || (uint)sy >= (uint)height) continue;
            int s = sy * width + sx; bool opaque = source.IsOpaque(s);
            if (!opaque && options.Mode == RepairCopyMode.OpaqueOnly) continue;
            desired[i] = opaque ? (short)source.IndexAt(s) : key; any = true;
        }
        var uses = ProjectCanvasRenderer.ImageUses(model);
        string targetId = layers[target].ImageId;
        if (!any) return new(animation, frame, [], canvas.Raster, canvas.Raster, 0, 0, target, targetId, uses[targetId], false, null);

        // Working copies of the layers that may change, in canvas placement.
        var work = new Dictionary<int, (int X, int Y, int W, int H, byte[] Px)>();
        (int X, int Y, int W, int H, byte[] Px) Layer(int l)
        {
            if (work.TryGetValue(l, out var w)) return w;
            var p = renderer.Pixels(layers[l].ImageId); return work[l] = (layers[l].X, layers[l].Y, p.Width, p.Height, p.Visible.ToArray());
        }
        // Grow the target image to cover every opaque pixel that has to be written outside it.
        var t = Layer(target); int left = t.X, top = t.Y, right = t.X + t.W, bottom = t.Y + t.H;
        for (int y = area.Top; y < area.Bottom; y++) for (int x = area.Left; x < area.Right; x++)
        {
            short d = desired[y * width + x]; if (d < 0 || d == key) continue;
            left = Math.Min(left, x); top = Math.Min(top, y); right = Math.Max(right, x + 1); bottom = Math.Max(bottom, y + 1);
        }
        bool expands = left != t.X || top != t.Y || right != t.X + t.W || bottom != t.Y + t.H;
        if (expands)
        {
            int nw = right - left, nh = bottom - top;
            if (nw > ProjectDocument.MaxAuthoringDimension || nh > ProjectDocument.MaxAuthoringDimension) return Refuse("The repaired layer image would exceed 2048 px.");
            var grown = new byte[nw * nh]; if (key != 0) grown.AsSpan().Fill(key);
            for (int y = 0; y < t.H; y++) t.Px.AsSpan(y * t.W, t.W).CopyTo(grown.AsSpan((y + t.Y - top) * nw + t.X - left));
            t = work[target] = (left, top, nw, nh, grown);
        }
        void Write(int l, int x, int y, byte value)
        {
            var w = Layer(l); int u = x - w.X, v = y - w.Y;
            if ((uint)u < (uint)w.W && (uint)v < (uint)w.H) w.Px[v * w.W + u] = value;
        }
        for (int y = area.Top; y < area.Bottom; y++) for (int x = area.Left; x < area.Right; x++)
        {
            short d = desired[y * width + x]; if (d < 0) continue;
            Write(target, x, y, (byte)d);
            if (!options.ExactAcrossLayers) continue;
            // Layers in front of the target would hide it; layers behind would show through a restored transparent pixel.
            for (int l = 0; l < layers.Count; l++)
            {
                if (l == target || l > target && d != key) continue;
                var p = renderer.Pixels(layers[l].ImageId); int u = x - layers[l].X, v = y - layers[l].Y;
                if ((uint)u < (uint)p.Width && (uint)v < (uint)p.Height && (work.TryGetValue(l, out var w) ? w.Px[v * w.W + u] : p.Visible[v * p.Width + u]) != key) Write(l, x, y, key);
            }
        }
        // Predicted composite with the changed layers, and its statistics.
        var result = new byte[width * height]; if (key != 0) result.AsSpan().Fill(key);
        for (int l = layers.Count - 1; l >= 0; l--)
        {
            var (x0, y0, w, h, px) = work.TryGetValue(l, out var c) ? c : (layers[l].X, layers[l].Y, renderer.Pixels(layers[l].ImageId).Width, renderer.Pixels(layers[l].ImageId).Height, renderer.Pixels(layers[l].ImageId).Visible);
            for (int v = Math.Max(0, -y0); v < h && y0 + v < height; v++)
                for (int u = Math.Max(0, -x0); u < w && x0 + u < width; u++) { byte value = px[v * w + u]; if (value != key) result[(y0 + v) * width + x0 + u] = value; }
        }
        var original = canvas.Raster.CopyIndices(); int changed = 0, unresolved = 0;
        for (int i = 0; i < result.Length; i++)
        {
            if (result[i] != original[i]) changed++;
            if (desired[i] >= 0 && result[i] != (byte)desired[i]) unresolved++;
        }
        var edits = work.Select(kv => new LayerEdit(animation, frame, kv.Key, new LayerContent(kv.Value.W, kv.Value.H, kv.Value.Px), Short(kv.Value.X), Short(kv.Value.Y))).ToList();
        return new(animation, frame, edits, canvas.Raster, CanvasRaster.FromIndices(width, height, result, meta.Palette, key), changed, unresolved, target, targetId, uses[targetId], expands, null);
    }

    /// <summary>Merges proposals for DIFFERENT layers of one frame into one proposal whose result is the frame composited with all their
    /// layer changes (B5 owner-layer replacements, A6 multi-layer repairs). A single proposal is returned unchanged.</summary>
    public static RepairProposal Merge(ProjectCanvasRenderer renderer, int animation, int frame, IReadOnlyList<RepairProposal> proposals)
    {
        ArgumentNullException.ThrowIfNull(proposals); if (proposals.Count == 0) throw new ArgumentException("Nothing to merge.", nameof(proposals));
        if (proposals.Count == 1) return proposals[0];
        if (proposals.Any(p => p.Animation != animation || p.Frame != frame)) throw new ArgumentException("Only proposals of one frame can be merged.", nameof(proposals));
        var edits = proposals.SelectMany(p => p.Edits).ToList();
        if (edits.Select(e => e.Layer).Distinct().Count() != edits.Count) throw new ArgumentException("Merged proposals must change different layers.", nameof(proposals));
        var meta = renderer.Document.Model.Metadata; int width = meta.Width, height = meta.Height; byte key = meta.TransparentIndex;
        var layers = renderer.Document.Model.Animations[animation].Frames[frame].Layers; var byLayer = edits.ToDictionary(e => e.Layer);
        var result = new byte[width * height]; if (key != 0) result.AsSpan().Fill(key); var owner = new short[width * height];
        for (int l = layers.Count - 1; l >= 0; l--)
        {
            ImagePixels pixels; int x0, y0;
            if (byLayer.TryGetValue(l, out var e) && e.Content != null) { pixels = new("", e.Content.Width, e.Content.Height, e.Content.Visible); x0 = e.X; y0 = e.Y; }
            else { pixels = renderer.Pixels(layers[l].ImageId); x0 = layers[l].X; y0 = layers[l].Y; }
            ProjectCanvasRenderer.Paint(width, height, pixels, x0, y0, key, result, owner, (short)l);
        }
        var original = proposals[0].Original; int changed = 0; for (int i = 0; i < result.Length; i++) if (result[i] != original.IndexAt(i)) changed++;
        var first = proposals[0];
        return new(animation, frame, edits, original, CanvasRaster.FromIndices(width, height, result, meta.Palette, key), changed, proposals.Sum(p => p.UnresolvedPixels),
            first.TargetLayer, first.TargetImageId, proposals.Max(p => p.TargetImageUses), proposals.Any(p => p.ExpandsImage), null);
    }

    /// <summary>One plan for several proposals (one Undo step); refused and empty proposals are skipped.</summary>
    public static CanvasEditPlan Plan(IEnumerable<RepairProposal> proposals, bool modifySharedImages = false)
    {
        var plan = new CanvasEditPlan { ModifySharedImages = modifySharedImages };
        foreach (var p in proposals.Where(p => p.IsApplicable)) plan.Layers.AddRange(p.Edits);
        return plan;
    }

    /// <summary>Maps an RGBA reference (such as Master.png) to the project palette with the binary alpha threshold, never changing the palette.
    /// Returns the indexed raster and the number of pixels whose color had to be approximated.</summary>
    public static (CanvasRaster Raster, int Approximated) ToProjectPalette(CanvasRaster rgba, ProjectMetadata meta)
    {
        if (rgba.IsIndexed) return (rgba, 0);
        var mapping = new PaletteMapper(meta.Palette, meta.TransparentIndex).Map(rgba.ToBitmap(), 128);
        return (CanvasRaster.FromIndices(rgba.Width, rgba.Height, mapping.Indices, meta.Palette, meta.TransparentIndex), mapping.ApproximatePixels);
    }

    /// <summary>The layer that owns most visible pixels inside the region (layer 0 when the region has none).</summary>
    public static int AutoLayer(FrameCanvas canvas, CanvasMask region)
    {
        var counts = new Dictionary<int, int>(); var area = region.Bounds; int width = canvas.Raster.Width;
        for (int y = area.Top; y < area.Bottom; y++) for (int x = area.Left; x < area.Right; x++)
        { int i = y * width + x; if (region[i] && canvas.Owner[i] >= 0) counts[canvas.Owner[i]] = counts.GetValueOrDefault(canvas.Owner[i]) + 1; }
        return counts.Count == 0 ? 0 : counts.OrderByDescending(c => c.Value).ThenBy(c => c.Key).First().Key;
    }

    static short Short(int value) => value is >= short.MinValue and <= short.MaxValue ? (short)value : throw new ArgumentOutOfRangeException(nameof(value));
}
