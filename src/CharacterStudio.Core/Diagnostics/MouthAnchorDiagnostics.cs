using CharacterRuntime.Acs;
using CharacterStudio.Imaging;

namespace CharacterStudio.Core;

/// <summary>One mouth overlay record of a frame with its geometry: stored position, the overlay image size and, when its pixels could be
/// read, the bounds of its opaque pixels in canvas coordinates.</summary>
public sealed record MouthAnchorRecord(MouthShape Shape, short X, short Y, int Width, int Height, short AnchorX, short AnchorY, BoundsRect Opaque);

/// <summary>
/// The mouth anchor measurements of one frame (phase 5G, research R2-1 / F-02 / G-04 / U-04): the two stored ACS 2.x mouth words that are
/// read as an "anchor" point, the mouth rectangle (union of the overlays' opaque pixels; the overlay images' rectangles when no pixel can be
/// read) and its geometric center in pixel coordinates (the middle of its first and last pixel, the same units as the stored words), their difference, whether every record of the frame stores the same point, and whether the point is
/// zero. The center is a <b>geometric estimate</b>, not the correct ACS anchor: the purpose of the stored words is unverified.
/// </summary>
public sealed record MouthAnchorFrame(int Animation, string AnimationName, int Frame, IReadOnlyList<MouthAnchorRecord> Records,
    BoundsRect ImageRectangle, BoundsRect MouthRectangle, double CenterX, double CenterY)
{
    /// <summary>Every record of the frame stores the same anchor words.</summary>
    public bool Consistent => Records.Select(r => (r.AnchorX, r.AnchorY)).Distinct().Count() == 1;
    /// <summary>The stored point (the first record's words; see <see cref="Consistent"/>).</summary>
    public (short X, short Y) Stored => (Records[0].AnchorX, Records[0].AnchorY);
    /// <summary>All stored words are zero (the value CharacterStudio and Double Agent write for new records, and the ACS 1.5 conversion default).</summary>
    public bool Zero => Records.All(r => r.AnchorX == 0 && r.AnchorY == 0);
    public double DeltaX => Stored.X - CenterX;
    public double DeltaY => Stored.Y - CenterY;
    public double Distance => Math.Sqrt(DeltaX * DeltaX + DeltaY * DeltaY);
    /// <summary>The stored point lies inside the mouth rectangle (inclusive of its last pixel).</summary>
    public bool Inside => !MouthRectangle.IsEmpty && Stored.X >= MouthRectangle.Left && Stored.X < MouthRectangle.Right && Stored.Y >= MouthRectangle.Top && Stored.Y < MouthRectangle.Bottom;
}

/// <summary>Read-only computation of <see cref="MouthAnchorFrame"/> measurements. It never changes a project or a record, never writes metadata
/// and never feeds a runtime behavior: anchors are only inspected.</summary>
public static class MouthAnchorDiagnostics
{
    /// <summary>Measures every requested frame that carries mouth records. <paramref name="opaque"/> returns the canvas-coordinate opaque bounds
    /// of one overlay (for example from the overlay-only mouth rendering of a canvas source), or null when its pixels cannot be read.</summary>
    public static IReadOnlyList<MouthAnchorFrame> Measure(Character character, IEnumerable<(int Animation, int Frame)> frames,
        Func<uint, (int Width, int Height)?> imageSize, Func<int, int, MouthShape, BoundsRect?> opaque, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(character);
        var result = new List<MouthAnchorFrame>();
        foreach (var (a, f) in frames.Distinct().OrderBy(t => t.Animation).ThenBy(t => t.Frame))
        {
            cancellation.ThrowIfCancellationRequested();
            if ((uint)a >= (uint)character.Animations.Length || (uint)f >= (uint)character.Animations[a].Frames.Length) continue;
            var bytes = character.Animations[a].Frames[f].MouthOverlayBytes;
            if (bytes.Length == 0 || bytes.Length % 14 != 0) continue;
            var records = new List<MouthAnchorRecord>();
            foreach (var r in MouthOverlayRecords.Read(bytes))
            {
                var size = imageSize(r.ImageIndex) ?? (0, 0);
                BoundsRect bounds = BoundsRect.Empty;
                if (r.Type <= 6) { try { bounds = opaque(a, f, (MouthShape)r.Type) ?? BoundsRect.Empty; } catch (Exception ex) when (ex is NotSupportedException or AcsFormatException) { } }
                records.Add(new((MouthShape)r.Type, r.X, r.Y, size.Width, size.Height, r.UnknownX, r.UnknownY, bounds));
            }
            var images = Union(records.Where(r => r.Width > 0 && r.Height > 0).Select(r => new BoundsRect(r.X, r.Y, r.X + r.Width, r.Y + r.Height)));
            var mouth = Union(records.Select(r => r.Opaque).Where(b => !b.IsEmpty));
            if (mouth.IsEmpty) mouth = images;
            result.Add(new(a, character.Animations[a].Name, f, records.AsReadOnly(), images, mouth,
                mouth.IsEmpty ? 0 : (mouth.Left + mouth.Right - 1) / 2.0, mouth.IsEmpty ? 0 : (mouth.Top + mouth.Bottom - 1) / 2.0));
        }
        return result.AsReadOnly();
    }

    static BoundsRect Union(IEnumerable<BoundsRect> rects)
    {
        int l = int.MaxValue, t = int.MaxValue, r = int.MinValue, b = int.MinValue;
        foreach (var x in rects) { l = Math.Min(l, x.Left); t = Math.Min(t, x.Top); r = Math.Max(r, x.Right); b = Math.Max(b, x.Bottom); }
        return l == int.MaxValue ? BoundsRect.Empty : new(l, t, r, b);
    }

    /// <summary>The opaque bounds of an overlay-only mouth rendering in canvas coordinates.</summary>
    public static BoundsRect? OpaqueBounds(IFrameCanvasSource source, int animation, int frame, MouthShape shape)
    {
        var canvas = source.RenderMouth(animation, frame, shape, overlayOnly: true).Raster;
        var pixels = new List<int>(); int count = canvas.Width * canvas.Height;
        for (int p = 0; p < count; p++) if (canvas.IsOpaque(p)) pixels.Add(p);
        return pixels.Count == 0 ? null : CharacterStudio.Imaging.Repair.RasterAnalysis.BoundsOf(pixels, canvas.Width);
    }
}
