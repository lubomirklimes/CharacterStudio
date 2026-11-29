using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.Core;

/// <summary>A composited source frame in character-canvas coordinates, with the layer that supplies each visible pixel.</summary>
/// <param name="Owner">Per canvas pixel: the frame layer index whose opaque pixel is visible, or -1 when transparent.</param>
/// <param name="SourceFrame">The frame whose layers are shown. A frame without layers holds the preceding pose, as in playback.</param>
/// <param name="Limitation">Why some layers are not drawn (undecodable image), or null.</param>
public sealed record FrameCanvas(int Animation, int Frame, CanvasRaster Raster, short[] Owner, int SourceFrame, string? Limitation)
{
    /// <summary>True when the frame has its own layers (it can be edited); false for hold frames and empty frames.</summary>
    public bool HasOwnLayers => SourceFrame == Frame && Owner.Length > 0;
}

/// <summary>Visible top-down indices of one image resource.</summary>
public sealed record ImagePixels(string ImageId, int Width, int Height, byte[] Visible);

/// <summary>
/// Composites project frames into indexed canvases. Layer order follows the native renderer (layer 0 in front), and an undecodable
/// image ends drawing of the layers in front of it, exactly like <see cref="ProjectDocument.DecodeAnimation"/>. Decoded image
/// indices are cached per renderer with a byte budget; create a new renderer after the project changes.
/// </summary>
public sealed class ProjectCanvasRenderer(ProjectDocument document, long cacheBytes = 64L * 1024 * 1024) : IFrameCanvasSource
{
    readonly Dictionary<string, ImagePixels> cache = new(StringComparer.Ordinal);
    readonly Dictionary<string, int> imageIndex = document.Model.Images.Select((i, n) => (i.Id, n)).ToDictionary(x => x.Id, x => x.n, StringComparer.Ordinal);
    long cached;
    public ProjectDocument Document { get; } = document;
    public int Width => Document.Model.Metadata.Width;
    public int Height => Document.Model.Metadata.Height;
    public byte TransparentIndex => Document.Model.Metadata.TransparentIndex;
    public IReadOnlyList<uint> Palette => Document.Model.Metadata.Palette;
    public bool IsReadOnly => false;
    public int AnimationCount => Document.Model.Animations.Count;
    public int FrameCount(int animation) => Document.Model.Animations[animation].Frames.Count;
    public string AnimationName(int animation) => Document.Model.Animations[animation].Name;

    /// <summary>B3 mouth comparison: the frame composited with one mouth overlay, or the overlay alone on the canvas, in palette indices.
    /// The rules are those of <see cref="MouthCompositor.ComposeFrame"/> (native layer order, Replace Body omits layer 0, overlay last,
    /// drawing stops at an undecodable image), so the colors equal <see cref="ProjectDocument.DecodeMouthFrame"/> exactly.</summary>
    public FrameCanvas RenderMouth(int animation, int frame, MouthShape shape, bool overlayOnly)
    {
        var f = Document.Model.Animations[animation].Frames[frame];
        var record = MouthCanvas.Select(f.MouthRecords, shape, frame, f.Layers.Count, Document.Model.Images.Count);
        if (record.ImageIndex >= Document.Model.Images.Count) throw new NotSupportedException($"Frame {frame + 1}: the {shape} overlay refers to a missing image.");
        var overlayImage = Document.Model.Images[(int)record.ImageIndex];
        ImagePixels? overlay = overlayImage.Undecodable != null ? null : Pixels(overlayImage.Id);
        var layers = f.Layers.Select(l => (Document.Model.Images[imageIndex[l.ImageId]].Undecodable != null ? null : Pixels(l.ImageId), (int)l.X, (int)l.Y)).ToArray();
        return MouthCanvas.Compose(animation, frame, Width, Height, TransparentIndex, Palette, layers, overlay, record, overlayOnly);
    }

    public FrameDetails Details(int animation, int frame)
    {
        var f = Document.Model.Animations[animation].Frames[frame];
        return new(f.DurationTicks, f.SoundId ?? (f.SoundSentinel == -1 ? "" : "sentinel " + f.SoundSentinel), f.Branches, f.ExitFrame,
            string.Join(";", f.Layers.Select(l => $"{l.ImageId}@{l.X},{l.Y}")), f.MouthRecords.Length > 0);
    }

    public string? ReturnAnimation(int animation) { var a = Document.Model.Animations[animation]; return a.ReturnType == 0 && a.ReturnName.Length > 0 ? a.ReturnName : null; }

    public IReadOnlyList<(ImagePixels? Image, int X, int Y)> LayerImages(int animation, int frame) =>
        Document.Model.Animations[animation].Frames[frame].Layers.Select(l => (Document.Model.Images[imageIndex[l.ImageId]].Undecodable != null ? null : (ImagePixels?)Pixels(l.ImageId), (int)l.X, (int)l.Y)).ToArray();

    public ImagePixels Pixels(string imageId)
    {
        if (cache.TryGetValue(imageId, out var hit)) return hit;
        var image = Document.Model.Images[imageIndex[imageId]];
        if (image.Undecodable != null) throw new NotSupportedException($"Image '{imageId}' cannot be decoded ({image.Undecodable}).");
        var padded = Document.ReadBlob(image.Indices); int stride = (image.Width + 3) & ~3; var visible = new byte[image.Width * image.Height];
        for (int y = 0; y < image.Height; y++) padded.AsSpan((image.Height - 1 - y) * stride, image.Width).CopyTo(visible.AsSpan(y * image.Width));
        var result = new ImagePixels(imageId, image.Width, image.Height, visible);
        if (cached + visible.Length > cacheBytes) { cache.Clear(); cached = 0; }
        cache[imageId] = result; cached += visible.Length; return result;
    }

    public FrameCanvas Render(int animation, int frame)
    {
        var frames = Document.Model.Animations[animation].Frames;
        if ((uint)frame >= (uint)frames.Count) throw new ArgumentOutOfRangeException(nameof(frame));
        int source = frame;
        while (source > 0 && frames[source].Layers.Count == 0) source--;
        var meta = Document.Model.Metadata; byte key = meta.TransparentIndex;
        var indices = new byte[Width * Height]; if (key != 0) indices.AsSpan().Fill(key);
        var owner = new short[Width * Height]; owner.AsSpan().Fill(-1);
        var layers = frames[source].Layers; string? limitation = null;
        // Paint from the last listed layer (back) to layer 0 (front); stop at an undecodable image like the native renderer.
        for (int l = layers.Count - 1; l >= 0; l--)
        {
            var layer = layers[l]; var image = Document.Model.Images[imageIndex[layer.ImageId]];
            if (image.Undecodable != null) { limitation = $"Layer {l + 1} image '{image.Id}' cannot be decoded; layers in front of it are not drawn."; break; }
            var pixels = Pixels(layer.ImageId);
            Paint(Width, Height, pixels, layer.X, layer.Y, key, indices, owner, (short)l);
        }
        var raster = CanvasRaster.FromIndices(Width, Height, indices, meta.Palette, key);
        return new(animation, frame, raster, layers.Count == 0 ? [] : owner, layers.Count == 0 ? -1 : source, limitation);
    }

    /// <summary>Paints one image's opaque pixels onto canvas indices, recording the owner layer. Shared by every canvas source.</summary>
    internal static void Paint(int width, int height, ImagePixels image, int x0, int y0, byte key, byte[] indices, short[] owner, short layer)
    {
        int left = Math.Max(0, x0), top = Math.Max(0, y0), right = Math.Min(width, x0 + image.Width), bottom = Math.Min(height, y0 + image.Height);
        for (int y = top; y < bottom; y++)
        {
            int s = (y - y0) * image.Width - x0, d = y * width;
            for (int x = left; x < right; x++)
            {
                byte value = image.Visible[s + x]; if (value == key) continue;
                indices[d + x] = value; owner[d + x] = layer;
            }
        }
    }

    /// <summary>Number of references to each image across the project: layer uses plus mouth-overlay uses.</summary>
    public static Dictionary<string, int> ImageUses(CharacterProject model)
    {
        var uses = model.Images.ToDictionary(i => i.Id, _ => 0, StringComparer.Ordinal);
        foreach (var a in model.Animations) foreach (var f in a.Frames)
        {
            foreach (var l in f.Layers) uses[l.ImageId]++;
            if (f.MouthRecords.Length == 0) continue;
            foreach (var m in MouthOverlayRecords.Read(f.MouthRecords)) if (m.ImageIndex < model.Images.Count) uses[model.Images[(int)m.ImageIndex].Id]++;
        }
        return uses;
    }
}
