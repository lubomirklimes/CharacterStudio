using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.Core;

/// <summary>Planned effect of one transform on its target frames.</summary>
/// <param name="ClippedFrames">Frames whose transformed artwork reaches outside the canvas; the pixels are kept in the images but not shown.</param>
public sealed record TransformReport(int Frames, int Layers, int MouthOverlays, int SharedImages, int ClippedFrames, long ClippedPixels, string ClippedSides,
    CanvasEditSummary Summary)
{
    public override string ToString() => $"{Frames} frame(s) · {Layers} layer(s)" + (MouthOverlays > 0 ? $" · {MouthOverlays} mouth overlay(s)" : "")
        + (SharedImages > 0 ? $" · {SharedImages} image(s) shared with frames outside the scope (copied)" : "")
        + (ClippedFrames > 0 ? $" · ⚠ {ClippedPixels:N0} px outside the canvas in {ClippedFrames} frame(s) ({ClippedSides})" : "");
}

/// <summary>
/// A2 Animation Transform: translate, uniformly scale and mirror existing frames as one logical edit. One transform is computed for
/// the whole scope and applied to every layer and mouth overlay of every target frame, so motion inside the animation is preserved.
/// Translation only moves layer offsets; scaling and mirroring create transformed indexed images through
/// <see cref="ProjectDocument.ApplyCanvasEdit"/> (copy-on-write for images shared with frames outside the scope, identical results
/// reused, palette and transparent index unchanged). Timing, sounds, branches, exits, states and other frame data are not touched.
/// </summary>
public static class ProjectAnimationTransform
{
    /// <summary>Builds the plan and report for <paramref name="targets"/> (animation, frame) pairs, which may span several animations.</summary>
    public static (CanvasEditPlan Plan, TransformReport Report) Plan(ProjectCanvasRenderer renderer, IEnumerable<(int Animation, int Frame)> targets, CanvasTransform transform)
    {
        ArgumentNullException.ThrowIfNull(renderer); ArgumentNullException.ThrowIfNull(transform); transform.Validate();
        var doc = renderer.Document; var model = doc.Model; var meta = model.Metadata; var plan = new CanvasEditPlan();
        var list = targets.Distinct().OrderBy(t => t.Animation).ThenBy(t => t.Frame).ToList();
        if (list.Count == 0) throw new ArgumentException("Choose at least one frame to transform.", nameof(targets));
        var scopeFrames = list.Select(t => model.Animations[t.Animation].Frames[t.Frame]).ToHashSet(ReferenceEqualityComparer.Instance);
        int layers = 0, mouths = 0, clippedFrames = 0; long clipped = 0; var sides = new SortedSet<string>(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (a, f) in list)
        {
            var frame = model.Animations[a].Frames[f]; long frameClipped = 0;
            for (int l = 0; l < frame.Layers.Count; l++)
            {
                var layer = frame.Layers[l]; var (x, y, w, h, visible) = Transform(renderer, layer.ImageId, layer.X, layer.Y, transform);
                plan.Layers.Add(new(a, f, l, transform.IsTranslationOnly ? null : new LayerContent(w, h, visible), Short(x), Short(y)));
                frameClipped += Clipped(visible, w, h, x, y, meta, sides); layers++; used.Add(layer.ImageId);
            }
            if (frame.MouthRecords.Length > 0)
            {
                var records = MouthOverlayRecords.Read(frame.MouthRecords);
                for (int r = 0; r < records.Count; r++)
                {
                    var record = records[r]; if (record.ImageIndex >= model.Images.Count) throw new NotSupportedException($"Frame {f + 1}: a mouth overlay refers to a missing image.");
                    string id = model.Images[(int)record.ImageIndex].Id; var (x, y, w, h, visible) = Transform(renderer, id, record.X, record.Y, transform);
                    plan.Mouths.Add(new(a, f, r, transform.IsTranslationOnly ? null : new LayerContent(w, h, visible), Short(x), Short(y))); mouths++; used.Add(id);
                }
            }
            if (frameClipped > 0) { clippedFrames++; clipped += frameClipped; }
        }
        // Images also used by frames outside the scope are copied, never changed for those frames.
        int shared = 0;
        if (!transform.IsTranslationOnly)
            foreach (string id in used)
                if (model.Animations.SelectMany(an => an.Frames).Any(fr => !scopeFrames.Contains(fr) && (fr.Layers.Any(l => l.ImageId == id)
                    || fr.MouthRecords.Length > 0 && MouthOverlayRecords.Read(fr.MouthRecords).Any(m => m.ImageIndex < model.Images.Count && model.Images[(int)m.ImageIndex].Id == id)))) shared++;
        var summary = doc.DescribeCanvasEdit(plan);
        return (plan, new(list.Count, layers, mouths, shared, clippedFrames, clipped, string.Join(", ", sides), summary));
    }

    /// <summary>The transformed composite of one frame: exactly the pixels <see cref="Plan"/> would commit, without changing the project.</summary>
    public static CanvasRaster PreviewFrame(ProjectCanvasRenderer renderer, int animation, int frame, CanvasTransform transform)
    {
        var model = renderer.Document.Model; var meta = model.Metadata; var frames = model.Animations[animation].Frames;
        int source = frame; while (source > 0 && frames[source].Layers.Count == 0) source--;
        var canvas = new byte[meta.Width * meta.Height]; if (meta.TransparentIndex != 0) canvas.AsSpan().Fill(meta.TransparentIndex);
        var layers = frames[source].Layers;
        for (int l = layers.Count - 1; l >= 0; l--)
        {
            var image = model.Images.Single(i => i.Id == layers[l].ImageId); if (image.Undecodable != null) break;
            var (x, y, w, h, visible) = Transform(renderer, layers[l].ImageId, layers[l].X, layers[l].Y, transform);
            for (int v = Math.Max(0, -y); v < h && y + v < meta.Height; v++)
                for (int u = Math.Max(0, -x); u < w && x + u < meta.Width; u++)
                { byte value = visible[v * w + u]; if (value != meta.TransparentIndex) canvas[(y + v) * meta.Width + x + u] = value; }
        }
        return CanvasRaster.FromIndices(meta.Width, meta.Height, canvas, meta.Palette, meta.TransparentIndex);
    }

    static (int X, int Y, int W, int H, byte[] Visible) Transform(ProjectCanvasRenderer renderer, string imageId, int x, int y, CanvasTransform transform)
    {
        var meta = renderer.Document.Model.Metadata;
        var pixels = renderer.Pixels(imageId);
        return transform.TransformImage(pixels.Visible, pixels.Width, pixels.Height, x, y, meta.Palette, meta.TransparentIndex);
    }

    static long Clipped(byte[] visible, int w, int h, int x, int y, ProjectMetadata meta, SortedSet<string> sides)
    {
        if (x >= 0 && y >= 0 && x + w <= meta.Width && y + h <= meta.Height) return 0;
        long count = 0;
        for (int v = 0; v < h; v++) for (int u = 0; u < w; u++)
        {
            if (visible[v * w + u] == meta.TransparentIndex) continue;
            int cx = x + u, cy = y + v; if (cx >= 0 && cy >= 0 && cx < meta.Width && cy < meta.Height) continue;
            count++; if (cx < 0) sides.Add("left"); if (cy < 0) sides.Add("top"); if (cx >= meta.Width) sides.Add("right"); if (cy >= meta.Height) sides.Add("bottom");
        }
        return count;
    }

    static short Short(int value) => value is >= short.MinValue and <= short.MaxValue ? (short)value
        : throw new ArgumentOutOfRangeException(nameof(value), "A transformed layer offset is outside -32768..32767.");

    /// <summary>Visible bounds of a frame's composite inside an optional measurement rectangle (to exclude props, shadows or effects).</summary>
    public static BoundsRect Measure(CanvasRaster raster, BoundsRect? within = null)
        => within is { IsEmpty: false } r ? raster.VisibleBounds(CanvasMask.FromRectangle(raster.Width, raster.Height, r)) : raster.VisibleBounds();
}
