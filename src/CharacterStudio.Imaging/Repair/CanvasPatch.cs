using CharacterRuntime.Acs;
namespace CharacterStudio.Imaging.Repair;

/// <summary>How one patch pixel relates to a target frame (B4 conflict detection).</summary>
public enum PatchPixelState : byte
{
    /// <summary>The target still shows the original (pre-repair) value: the repair applies cleanly.</summary>
    Compatible = 0,
    /// <summary>The target already shows the repaired value: nothing to change.</summary>
    AlreadyApplied = 1,
    /// <summary>The target differs from both values: intentional difference or other content; never overwritten by default.</summary>
    Conflict = 2,
}

/// <summary>
/// B4 repair patch: a compact record of changed canvas pixels of one frame, in character-canvas coordinates (never cropped image
/// coordinates, so it can be applied to frames whose layer images have other sizes and offsets). For each pixel it keeps the exact
/// composited palette index before and after the edit; the transparent index is stored explicitly, so a pixel made transparent is a
/// change like any other. Only the changed pixels (and, optionally, the pixels of a selection) are stored, not full frames.
/// </summary>
public sealed class CanvasPatch
{
    readonly int[] pixels; readonly byte[] before, after;
    public int Width { get; }
    public int Height { get; }
    public byte TransparentIndex { get; }
    /// <summary>Bounding rectangle of the stored pixels.</summary>
    public BoundsRect Bounds { get; }
    /// <summary>Stored canvas pixel indices (row-major, ascending).</summary>
    public IReadOnlyList<int> Pixels => pixels;
    public IReadOnlyList<byte> Before => before;
    public IReadOnlyList<byte> After => after;
    public int Count => pixels.Length;
    /// <summary>Stored pixels whose value actually changed (the rest belong to an included selection).</summary>
    public int ChangedCount { get; }
    public bool IsEmpty => pixels.Length == 0;

    CanvasPatch(int width, int height, byte key, int[] pixels, byte[] before, byte[] after)
    {
        Width = width; Height = height; TransparentIndex = key; this.pixels = pixels; this.before = before; this.after = after;
        int l = width, t = height, r = 0, b = 0, changed = 0;
        for (int i = 0; i < pixels.Length; i++)
        {
            int x = pixels[i] % width, y = pixels[i] / width; l = Math.Min(l, x); t = Math.Min(t, y); r = Math.Max(r, x + 1); b = Math.Max(b, y + 1);
            if (before[i] != after[i]) changed++;
        }
        Bounds = r > l ? new(l, t, r, b) : BoundsRect.Empty; ChangedCount = changed;
    }

    /// <summary>The pixels that differ between two indexed canvases of one frame, plus every pixel of <paramref name="include"/> (used to transfer a
    /// complete selection, including its unchanged and transparent pixels). <paramref name="limit"/> restricts the changed pixels.</summary>
    public static CanvasPatch Capture(CanvasRaster before, CanvasRaster after, CanvasMask? include = null, CanvasMask? limit = null)
    {
        ArgumentNullException.ThrowIfNull(before); ArgumentNullException.ThrowIfNull(after);
        if (!before.IsIndexed || !after.IsIndexed) throw new ArgumentException("Patches need indexed canvases.");
        if (before.Width != after.Width || before.Height != after.Height) throw new ArgumentException("Both canvases must have the same size.");
        if (before.TransparentIndex != after.TransparentIndex) throw new ArgumentException("Both canvases must use the same transparent index.");
        var a = before.IndexSpan; var b = after.IndexSpan; var list = new List<int>();
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i] && (limit == null || limit[i]) || include != null && include[i]) list.Add(i);
        var px = list.ToArray(); var bv = new byte[px.Length]; var av = new byte[px.Length];
        for (int i = 0; i < px.Length; i++) { bv[i] = a[px[i]]; av[i] = b[px[i]]; }
        return new(before.Width, before.Height, before.TransparentIndex, px, bv, av);
    }

    /// <summary>A patch from explicit values (tests, persistence of a copied repair within the session).</summary>
    public static CanvasPatch FromValues(int width, int height, byte transparentIndex, IReadOnlyList<(int Pixel, byte Before, byte After)> values)
    {
        var sorted = values.OrderBy(v => v.Pixel).ToArray();
        for (int i = 1; i < sorted.Length; i++) if (sorted[i].Pixel == sorted[i - 1].Pixel) throw new ArgumentException("A pixel is listed twice.", nameof(values));
        if (sorted.Any(v => (uint)v.Pixel >= (uint)(width * height))) throw new ArgumentOutOfRangeException(nameof(values));
        return new(width, height, transparentIndex, sorted.Select(v => v.Pixel).ToArray(), sorted.Select(v => v.Before).ToArray(), sorted.Select(v => v.After).ToArray());
    }

    /// <summary>Classifies every stored pixel against <paramref name="target"/>. Index comparison is the default and is exact (duplicate palette
    /// colors are distinct). <paramref name="byColor"/> explicitly treats different indices with identical displayed colors (and any two
    /// transparent pixels) as equal.</summary>
    public PatchClassification Classify(CanvasRaster target, bool byColor = false)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Width != Width || target.Height != Height) throw new ArgumentException("The target canvas has another size.", nameof(target));
        if (!target.IsIndexed) throw new ArgumentException("The target must be an indexed canvas.", nameof(target));
        var states = new byte[pixels.Length]; int compatible = 0, already = 0, conflict = 0;
        var palette = target.Palette; byte key = target.TransparentIndex;
        bool Equal(byte a, byte b)
        {
            if (a == b) return true; if (!byColor) return false;
            bool ta = a == key, tb = b == key; if (ta || tb) return ta && tb;
            return a < palette.Count && b < palette.Count && (palette[a] & 0xFFFFFF) == (palette[b] & 0xFFFFFF);
        }
        for (int i = 0; i < pixels.Length; i++)
        {
            byte value = (byte)target.IndexAt(pixels[i]);
            var s = Equal(value, after[i]) ? PatchPixelState.AlreadyApplied : Equal(value, before[i]) ? PatchPixelState.Compatible : PatchPixelState.Conflict;
            states[i] = (byte)s;
            if (s == PatchPixelState.Compatible) compatible++; else if (s == PatchPixelState.AlreadyApplied) already++; else conflict++;
        }
        return new(this, states, compatible, already, conflict, byColor);
    }

    /// <summary>A canvas raster holding the repaired values at the stored pixels (the transparent index elsewhere): the source of a repair.</summary>
    public CanvasRaster AfterRaster(IReadOnlyList<uint> palette)
    {
        var indices = new byte[Width * Height]; if (TransparentIndex != 0) indices.AsSpan().Fill(TransparentIndex);
        for (int i = 0; i < pixels.Length; i++) indices[pixels[i]] = after[i];
        return CanvasRaster.FromIndices(Width, Height, indices, palette, TransparentIndex);
    }

    /// <summary>The stored pixels as a mask, optionally only those the predicate accepts (by position in <see cref="Pixels"/>).</summary>
    public CanvasMask ToMask(Func<int, bool>? include = null)
    {
        var chosen = new List<int>(pixels.Length);
        for (int i = 0; i < pixels.Length; i++) if (include == null || include(i)) chosen.Add(pixels[i]);
        return CanvasMask.FromPixels(Width, Height, chosen);
    }

    public string Describe() => IsEmpty ? "no pixels" : $"{ChangedCount:N0} changed px" + (Count > ChangedCount ? $" ({Count:N0} px with the selection)" : "") + $" · {Bounds.Width}×{Bounds.Height} at {Bounds.Left},{Bounds.Top}";
}

/// <summary>Per-pixel conflict classification of a patch against one target frame.</summary>
public sealed class PatchClassification
{
    readonly byte[] states;
    internal PatchClassification(CanvasPatch patch, byte[] states, int compatible, int already, int conflict, bool byColor)
    { Patch = patch; this.states = states; Compatible = compatible; AlreadyApplied = already; Conflicts = conflict; ByColor = byColor; }
    public CanvasPatch Patch { get; }
    public int Compatible { get; }
    public int AlreadyApplied { get; }
    public int Conflicts { get; }
    /// <summary>True when visual (RGB) equivalence was used instead of exact indices.</summary>
    public bool ByColor { get; }
    public PatchPixelState this[int position] => (PatchPixelState)states[position];
    public bool IsFullyApplied => Compatible == 0 && Conflicts == 0;
    /// <summary>Pixels in the given state as a canvas mask.</summary>
    public CanvasMask Mask(PatchPixelState state) => Patch.ToMask(i => states[i] == (byte)state);
    public BoundsRect ConflictBounds => Conflicts == 0 ? BoundsRect.Empty : Mask(PatchPixelState.Conflict).Bounds;
    public string Summary => $"{Compatible:N0} compatible, {AlreadyApplied:N0} already repaired, {Conflicts:N0} conflicting" + (ByColor ? " (visual color equivalence)" : "");
}
