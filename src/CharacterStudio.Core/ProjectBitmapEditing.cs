using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.Core;

/// <summary>Where the Eyedropper reads a palette index.</summary>
public enum SampleSource { SelectedLayer, Composite, Reference }

/// <summary>A sampled palette index. <paramref name="Approximated"/> is true when an RGBA reference color had to be mapped to the nearest
/// palette entry; <paramref name="Layer"/> is the frame layer that supplied a composite pixel (-1 transparent, -2 a mouth overlay).</summary>
public sealed record SampledIndex(byte Index, bool Transparent, bool Approximated, int Layer, int Rgb);

/// <summary>
/// B2 bitmap editing on the character canvas. Every tool is expressed as a canvas region plus the palette index to write, and committed
/// through the A3 repair path (<see cref="ProjectRegionRepair.Propose"/> with a solid source): canvas pixels are mapped into the target
/// layer's cropped image, the image grows and its offset is adjusted when paint reaches outside it, other layers and frames are never
/// touched, and <see cref="ProjectDocument.ApplyCanvasEdit"/> provides copy-on-write for shared images and one Undo step. Pixel shapes
/// (line, rectangle, flood fill) reuse <see cref="IndexedPixelOperations"/>.
/// </summary>
public static class ProjectBitmapEditing
{
    /// <summary>The exact result of writing <paramref name="index"/> into <paramref name="layer"/> of a frame inside <paramref name="region"/>.
    /// Writing the transparent index erases; the composite then shows the layers behind it.</summary>
    public static RepairProposal ProposePaint(ProjectCanvasRenderer renderer, int animation, int frame, int layer, CanvasMask region, byte index)
    {
        ArgumentNullException.ThrowIfNull(renderer); ArgumentNullException.ThrowIfNull(region);
        var meta = renderer.Document.Model.Metadata;
        if (index != meta.TransparentIndex && index >= meta.Palette.Length) throw new ArgumentException($"Palette index {index} does not exist in this {meta.Palette.Length}-entry palette.", nameof(index));
        if (layer < 0) throw new ArgumentException("Choose the layer to paint on.", nameof(layer));
        var solid = new byte[meta.Width * meta.Height]; solid.AsSpan().Fill(index);
        var source = CanvasRaster.FromIndices(meta.Width, meta.Height, solid, meta.Palette, meta.TransparentIndex);
        return ProjectRegionRepair.Propose(renderer, animation, frame, source, region, new(RepairCopyMode.AllPixels, layer, false));
    }

    /// <summary>Canvas pixels of a 1-pixel line or rectangle between two canvas points, clipped to <paramref name="limit"/> when given.
    /// The shapes come from <see cref="IndexedPixelOperations"/>, so they equal the Indexed Pixel Editor's.</summary>
    public static CanvasMask Shape(int width, int height, string shape, int x0, int y0, int x1, int y1, CanvasMask? limit = null)
    {
        x0 = Math.Clamp(x0, 0, width - 1); x1 = Math.Clamp(x1, 0, width - 1); y0 = Math.Clamp(y0, 0, height - 1); y1 = Math.Clamp(y1, 0, height - 1);
        var blank = new byte[width * height];
        byte[] marked = shape switch
        {
            "line" => IndexedPixelOperations.Line(blank, width, height, x0, y0, x1, y1, 1),
            "rectangle" => IndexedPixelOperations.Rectangle(blank, width, height, x0, y0, x1, y1, 1, false),
            "filled" => IndexedPixelOperations.Rectangle(blank, width, height, x0, y0, x1, y1, 1, true),
            _ => throw new ArgumentException("Unknown shape.", nameof(shape)),
        };
        return FromMarks(width, height, marked, 1, limit);
    }

    /// <summary>
    /// Flood-fill region on ONE layer (never the composite): the 4-connected pixels around the start whose layer index equals the start's,
    /// in canvas coordinates. Pixels outside the layer's image count as transparent, so filling transparency can extend to the canvas or
    /// selection edge (the image then grows). The selection is a hard boundary: the fill never leaves it.
    /// </summary>
    public static CanvasMask FillRegion(ProjectCanvasRenderer renderer, int animation, int frame, int layer, int x, int y, CanvasMask? limit = null)
    {
        var layerCanvas = LayerCanvas(renderer, animation, frame, layer); int width = renderer.Width, height = renderer.Height;
        if ((uint)x >= (uint)width || (uint)y >= (uint)height) throw new ArgumentOutOfRangeException(nameof(x), "Fill must start inside the canvas.");
        int start = y * width + x; if (limit != null && !limit[start]) return new CanvasMask(width, height);
        byte old = layerCanvas[start];
        // 1 = may be filled (same index, inside the selection), 0 = boundary; fill 1 → 2 with the pixel editor's 4-connected fill.
        var candidates = new byte[width * height];
        for (int i = 0; i < candidates.Length; i++) candidates[i] = layerCanvas[i] == old && (limit == null || limit[i]) ? (byte)1 : (byte)0;
        var filled = IndexedPixelOperations.FloodFill(candidates, width, height, x, y, 2);
        return FromMarks(width, height, filled, 2, null);
    }

    /// <summary>One layer's indices placed on the canvas (transparent outside its image).</summary>
    public static byte[] LayerCanvas(ProjectCanvasRenderer renderer, int animation, int frame, int layer)
    {
        var meta = renderer.Document.Model.Metadata; var layers = renderer.Document.Model.Animations[animation].Frames[frame].Layers;
        if ((uint)layer >= (uint)layers.Count) throw new ArgumentOutOfRangeException(nameof(layer), $"Frame {frame + 1} has no layer {layer + 1}.");
        var l = layers[layer]; var pixels = renderer.Pixels(l.ImageId); var canvas = new byte[meta.Width * meta.Height];
        if (meta.TransparentIndex != 0) canvas.AsSpan().Fill(meta.TransparentIndex);
        for (int v = Math.Max(0, -l.Y); v < pixels.Height && l.Y + v < meta.Height; v++)
            for (int u = Math.Max(0, -l.X); u < pixels.Width && l.X + u < meta.Width; u++)
                canvas[(l.Y + v) * meta.Width + l.X + u] = pixels.Visible[v * pixels.Width + u];
        return canvas;
    }

    /// <summary>Indexed-aware Eyedropper. Layer and composite sampling return the stored palette index (never a nearest-color lookup, so
    /// duplicate palette colors stay distinct); a transparent pixel returns the project's actual transparent index. An RGBA reference is
    /// mapped to the nearest palette entry with the binary alpha threshold and reported as approximated. Nothing is changed.</summary>
    public static SampledIndex Sample(ProjectCanvasRenderer renderer, int animation, int frame, int layer, SampleSource source, int x, int y, CanvasRaster? reference = null)
    {
        var meta = renderer.Document.Model.Metadata; byte key = meta.TransparentIndex;
        if ((uint)x >= (uint)meta.Width || (uint)y >= (uint)meta.Height) throw new ArgumentOutOfRangeException(nameof(x), "Sample inside the canvas.");
        int i = y * meta.Width + x;
        SampledIndex Of(byte index, int owner) => new(index, index == key, false, owner, index == key || index >= meta.Palette.Length ? 0 : (int)(meta.Palette[index] & 0xFFFFFF));
        switch (source)
        {
            case SampleSource.SelectedLayer: return Of(LayerCanvas(renderer, animation, frame, layer)[i], layer);
            case SampleSource.Composite: { var canvas = renderer.Render(animation, frame); return Of((byte)canvas.Raster.IndexAt(i), canvas.Owner.Length == 0 ? -1 : canvas.Owner[i]); }
            default:
                if (reference == null) throw new ArgumentException("There is no reference to sample.", nameof(reference));
                if (!reference.IsOpaque(i)) return new(key, true, false, -1, 0);
                if (reference.IsIndexed) return Of((byte)reference.IndexAt(i), -1);
                int rgb = reference.Rgb(i); var pixel = RgbaBitmap.Adopt(1, 1, [(byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255]);
                var mapped = new PaletteMapper(meta.Palette, key).Map(pixel, 128);
                byte index = mapped.Indices[0]; return new(index, false, (int)(meta.Palette[index] & 0xFFFFFF) != rgb, -1, (int)(meta.Palette[index] & 0xFFFFFF));
        }
    }

    static CanvasMask FromMarks(int width, int height, byte[] marks, byte value, CanvasMask? limit)
    {
        var mask = new CanvasMask(width, height); int l = width, t = height, r = 0, b = 0;
        for (int i = 0; i < marks.Length; i++) if (marks[i] == value && (limit == null || limit[i])) { int x = i % width, y = i / width; l = Math.Min(l, x); t = Math.Min(t, y); r = Math.Max(r, x + 1); b = Math.Max(b, y + 1); }
        if (r <= l) return mask;
        // Build through rectangles per row run so bounds and counts stay consistent with the mask's own bookkeeping.
        for (int y = t; y < b; y++)
        {
            int x = l;
            while (x < r)
            {
                while (x < r && !(marks[y * width + x] == value && (limit == null || limit[y * width + x]))) x++;
                int start = x; while (x < r && marks[y * width + x] == value && (limit == null || limit[y * width + x])) x++;
                if (x > start) mask.SetRectangle(new(start, y, x, y + 1), true);
            }
        }
        return mask;
    }
}
