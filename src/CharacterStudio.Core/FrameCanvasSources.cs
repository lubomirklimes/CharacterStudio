using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.Core;

/// <summary>
/// Composites frames of a character into indexed canvases for comparison: an editable project (<see cref="ProjectCanvasRenderer"/>) or a
/// directly opened, read-only ACS (<see cref="AcsCanvasRenderer"/>). Both use the same compositing rules: native layer order (layer 0 in
/// front), hold frames show the preceding pose, and drawing stops at an undecodable image.
/// </summary>
public interface IFrameCanvasSource
{
    int Width { get; }
    int Height { get; }
    byte TransparentIndex { get; }
    IReadOnlyList<uint> Palette { get; }
    /// <summary>True for a directly opened ACS: comparison only, no editing.</summary>
    bool IsReadOnly { get; }
    int AnimationCount { get; }
    int FrameCount(int animation);
    string AnimationName(int animation);
    FrameCanvas Render(int animation, int frame);
    /// <summary>The frame with one mouth overlay (or the overlay alone). Throws <see cref="NotSupportedException"/> with the reason when the
    /// frame has no such overlay record or the record cannot be shown; another shape is never substituted.</summary>
    FrameCanvas RenderMouth(int animation, int frame, MouthShape shape, bool overlayOnly);
    /// <summary>Frame timing and control metadata (A5/A6: transient durations, duplicate frames, loop and transition context).</summary>
    FrameDetails Details(int animation, int frame);
    /// <summary>The animation the runtime returns to after this one (return type 0), or null.</summary>
    string? ReturnAnimation(int animation);
    /// <summary>The frame's own layers in record order (empty for hold frames): decoded pixels (null when undecodable) and canvas positions.</summary>
    IReadOnlyList<(ImagePixels? Image, int X, int Y)> LayerImages(int animation, int frame);
}

/// <summary>Timing and control facts of one frame. <paramref name="LayerKey"/> identifies the layer resources and positions (equal keys mean the
/// same images at the same places); <paramref name="Sound"/> is the sound reference ("" for none).</summary>
public sealed record FrameDetails(ushort DurationTicks, string Sound, IReadOnlyList<uint> Branches, short ExitFrame, string LayerKey, bool HasMouthOverlays);

/// <summary>Indexed mouth-overlay compositing shared by the project and ACS canvas sources.</summary>
public static class MouthCanvas
{
    /// <summary>Overlay pixels are owned by this pseudo layer in <see cref="FrameCanvas.Owner"/>.</summary>
    public const short OverlayOwner = -2;

    /// <summary>The record of <paramref name="shape"/>, validated with the same bounded contract as the mouth preview.</summary>
    public static MouthOverlayRecord Select(ReadOnlySpan<byte> recordBytes, MouthShape shape, int frame, int layerCount, long imageCount = MouthEligibility.SixteenBitImageRange)
    {
        if (!Enum.IsDefined(shape)) throw new ArgumentOutOfRangeException(nameof(shape));
        if (layerCount == 0) throw new NotSupportedException($"Frame {frame + 1} has no image layers of its own, so it has no mouth overlays.");
        if (recordBytes.Length == 0) throw new NotSupportedException($"Frame {frame + 1} has no mouth overlay records.");
        var records = MouthOverlayRecords.Read(recordBytes);
        // The one mouth rule (MouthEligibility.Check); the canvas reports a missing shape first, in its own words (DI-MOUTH-ERRORS).
        var check = MouthEligibility.Check(records, shape, layerCount, imageCount);
        if (check.Matches == 0) throw new NotSupportedException($"Frame {frame + 1} has no {shape} mouth overlay.");
        if (check.TooManyRecords || check.Matches != 1) throw new NotSupportedException($"Frame {frame + 1} has duplicate or excessive mouth records.");
        if (!check.CanDraw) throw new NotSupportedException($"Frame {frame + 1}: the {shape} record has unsupported flags.");
        return check.Record!;
    }

    /// <param name="layers">Frame layers in record order (layer 0 first); a null image is undecodable.</param>
    public static FrameCanvas Compose(int animation, int frame, int width, int height, byte key, IReadOnlyList<uint> palette,
        IReadOnlyList<(ImagePixels? Image, int X, int Y)> layers, ImagePixels? overlay, MouthOverlayRecord record, bool overlayOnly)
    {
        var indices = new byte[width * height]; if (key != 0) indices.AsSpan().Fill(key);
        var owner = new short[width * height]; owner.AsSpan().Fill(-1); string? limitation = null; bool stopped = false;
        if (!overlayOnly)
        {
            // MouthCompositor.ComposeFrame: back to front, Replace Body omits layer 0, the overlay is drawn last.
            int front = record.ReplaceFlag == 1 ? 1 : 0;
            for (int l = layers.Count - 1; l >= front; l--)
            {
                if (layers[l].Image is not { } image) { limitation = $"Layer {l + 1} cannot be decoded; layers in front of it and the overlay are not drawn."; stopped = true; break; }
                ProjectCanvasRenderer.Paint(width, height, image, layers[l].X, layers[l].Y, key, indices, owner, (short)l);
            }
        }
        if (!stopped)
        {
            if (overlay == null) limitation = "The overlay image cannot be decoded.";
            else ProjectCanvasRenderer.Paint(width, height, overlay, record.X, record.Y, key, indices, owner, OverlayOwner);
        }
        return new(animation, frame, CanvasRaster.FromIndices(width, height, indices, palette, key), owner, frame, limitation);
    }
}

/// <summary>
/// Read-only ACS frames as indexed canvases (B3 inspection): the original image indices are decoded from the opened file on demand and
/// cached with a byte budget. No project is created and nothing is written.
/// </summary>
public sealed class AcsCanvasRenderer(AcsDocument document, long cacheBytes = 64L * 1024 * 1024) : IFrameCanvasSource
{
    readonly Dictionary<uint, ImagePixels?> cache = [];
    long cached;
    public AcsDocument Document { get; } = document;
    Character C => Document.Character;
    public int Width => C.Width;
    public int Height => C.Height;
    public byte TransparentIndex => C.TransparentIndex;
    public IReadOnlyList<uint> Palette => C.Palette;
    public bool IsReadOnly => true;
    public int AnimationCount => C.Animations.Length;
    public int FrameCount(int animation) => C.Animations[animation].Frames.Length;
    public string AnimationName(int animation) => C.Animations[animation].Name;

    /// <summary>Visible indices of an image, or null when it cannot be decoded (it is then not drawn, as natively).</summary>
    public ImagePixels? Pixels(uint image)
    {
        if (cache.TryGetValue(image, out var hit)) return hit;
        ImagePixels? result;
        try { var (w, h, visible) = Document.DecodeImageIndices(image); result = new($"acs-{image}", w, h, visible); }
        catch (AcsFormatException ex) when (ex.IsUndecodableImage) { result = null; }
        long size = result?.Visible.Length ?? 0;
        if (cached + size > cacheBytes) { cache.Clear(); cached = 0; }
        cache[image] = result; cached += size; return result;
    }

    public FrameCanvas Render(int animation, int frame)
    {
        var frames = C.Animations[animation].Frames;
        if ((uint)frame >= (uint)frames.Length) throw new ArgumentOutOfRangeException(nameof(frame));
        int source = frame; while (source > 0 && frames[source].Layers.Length == 0) source--;
        byte key = TransparentIndex; var indices = new byte[Width * Height]; if (key != 0) indices.AsSpan().Fill(key);
        var owner = new short[Width * Height]; owner.AsSpan().Fill(-1); string? limitation = null;
        var layers = frames[source].Layers;
        for (int l = layers.Length - 1; l >= 0; l--)
        {
            if (Pixels(layers[l].Image) is not { } image) { limitation = $"Layer {l + 1} image {layers[l].Image} cannot be decoded; layers in front of it are not drawn."; break; }
            ProjectCanvasRenderer.Paint(Width, Height, image, layers[l].X, layers[l].Y, key, indices, owner, (short)l);
        }
        return new(animation, frame, CanvasRaster.FromIndices(Width, Height, indices, Palette, key), layers.Length == 0 ? [] : owner, layers.Length == 0 ? -1 : source, limitation);
    }

    public FrameDetails Details(int animation, int frame)
    {
        var f = C.Animations[animation].Frames[frame];
        return new(f.DurationTicks, f.Sound >= 0 ? "sound " + f.Sound : "", f.Branches, f.ExitFrame, string.Join(";", f.Layers.Select(l => $"{l.Image}@{l.X},{l.Y}")), f.MouthOverlayBytes.Length > 0);
    }

    public string? ReturnAnimation(int animation) { var a = C.Animations[animation]; return a.ReturnType == 0 && a.ReturnName.Length > 0 ? a.ReturnName : null; }

    public IReadOnlyList<(ImagePixels? Image, int X, int Y)> LayerImages(int animation, int frame) => C.Animations[animation].Frames[frame].Layers.Select(l => (Pixels(l.Image), (int)l.X, (int)l.Y)).ToArray();

    public FrameCanvas RenderMouth(int animation, int frame, MouthShape shape, bool overlayOnly)
    {
        var f = C.Animations[animation].Frames[frame];
        var record = MouthCanvas.Select(f.MouthOverlayBytes, shape, frame, f.Layers.Length, C.Images.Length);
        var layers = f.Layers.Select(l => (Pixels(l.Image), (int)l.X, (int)l.Y)).ToArray();
        return MouthCanvas.Compose(animation, frame, Width, Height, TransparentIndex, Palette, layers, Pixels(record.ImageIndex), record, overlayOnly);
    }
}
