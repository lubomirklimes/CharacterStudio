using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.Core;

/// <summary>Review classification of one frame's region. A difference is a candidate for review, not proof of damage.</summary>
public enum RegionReview { Identical, Different, Unsupported }

/// <summary>Deterministic comparison of one frame's selected region with the reference.</summary>
/// <param name="EdgeContact">Differing region pixels whose neighbor just outside the region differs too: the difference crosses the region
/// edge (a moving hand, a shifted silhouette), so replacing only the region would leave a seam.</param>
/// <param name="Risk">Why replacing this region may overwrite intended content, or null.</param>
public sealed record RegionAnalysis(int Animation, int Frame, RegionReview Review, int Considered, int Changed, int OnlyCurrent, int OnlyReference,
    BoundsRect Bounds, int EdgeContact, string? Risk, string? Limitation)
{
    public int Different => Changed + OnlyCurrent + OnlyReference;
    public double Percentage => Considered == 0 ? 0 : 100.0 * Different / Considered;
    public bool IsCandidate => Review == RegionReview.Different;
    /// <summary>Informational remark (for example a large share of the region differs); not a risk by itself.</summary>
    public string? Note { get; init; }
    public string Describe(bool expectedStatic) => Review switch
    {
        RegionReview.Unsupported => "Not comparable: " + Limitation,
        RegionReview.Identical => $"Matches the reference ({Considered:N0} px)",
        _ => $"{(expectedStatic ? "Static-region inconsistency" : "Differs (candidate for review)")}: {Different:N0} px ({Percentage:0.##} %)"
            + (OnlyCurrent + OnlyReference > 0 ? $", silhouette +{OnlyCurrent:N0}/−{OnlyReference:N0}" : "") + $", bounds {Bounds}" + (Note != null ? " · " + Note : "") + (Risk != null ? " · ⚠ " + Risk : ""),
    };
}

/// <summary>
/// A4 selected-region analysis across frames: for each target frame, the region is compared with the reference using the A1 comparison
/// (exact or with a color tolerance), restricted to the region's bounding box. Frames are composited one at a time and not retained.
/// This is not automatic defect detection: results are differences to review, with explicit risk notes where replacing the region
/// could overwrite moving content.
/// </summary>
public static class ProjectRegionAnalysis
{
    /// <summary>A large share of the region differs: probably another pose or intended content.</summary>
    public const double LargeChangePercent = 40;

    public static RegionAnalysis AnalyzeFrame(IFrameCanvasSource renderer, int animation, int frame, CanvasRaster reference, CanvasMask region, ComparisonOptions options)
    {
        FrameCanvas canvas;
        try { canvas = renderer.Render(animation, frame); }
        catch (NotSupportedException ex) { return new(animation, frame, RegionReview.Unsupported, 0, 0, 0, 0, BoundsRect.Empty, 0, null, ex.Message); }
        string? limitation = !canvas.HasOwnLayers ? (canvas.SourceFrame >= 0 ? $"holds the pose of frame {canvas.SourceFrame + 1}" : "no image layers") : canvas.Limitation;
        var result = FrameComparison.Compare(canvas.Raster, reference, options, region);
        // A difference that continues across the region boundary means the content there moves or differs beyond the selection
        // (a hand, a shifted silhouette): replacing only the region would leave a seam. Differences inside the region do not count.
        int edge = 0; var b = region.Bounds; int width = region.Width, height = region.Height; var current = canvas.Raster;
        bool Differs(int x, int y)
        {
            int i = y * width + x; bool a = current.IsOpaque(i), r = reference.IsOpaque(i);
            if (a != r) return true; if (!a || options.Kind == DifferenceKind.Alpha) return false;
            if (options.Kind == DifferenceKind.PaletteIndex && current.IsIndexed && reference.IsIndexed) return current.IndexAt(i) != reference.IndexAt(i);
            int c = current.Rgb(i), d = reference.Rgb(i);
            return Math.Abs((c >> 16 & 255) - (d >> 16 & 255)) > options.Tolerance || Math.Abs((c >> 8 & 255) - (d >> 8 & 255)) > options.Tolerance || Math.Abs((c & 255) - (d & 255)) > options.Tolerance;
        }
        bool CrossesAt(int x, int y) => (uint)x < (uint)width && (uint)y < (uint)height && !region.Contains(x, y) && Differs(x, y);
        for (int y = b.Top; y < b.Bottom; y++) for (int x = b.Left; x < b.Right; x++)
        {
            if (!region[y * width + x] || result[y * width + x] == PixelDifference.Same) continue;
            if (CrossesAt(x - 1, y) || CrossesAt(x + 1, y) || CrossesAt(x, y - 1) || CrossesAt(x, y + 1)) edge++;
        }
        string? risk = edge > 0 ? $"the difference continues outside the region at {edge:N0} edge px (moving content?)" : null;
        string? note = !result.Identical && result.Percentage >= LargeChangePercent ? $"{result.Percentage:0} % of the region differs" : null;
        // Hold frames and frames with an undecodable image cannot be repaired here; they are reported, never silently skipped.
        var review = limitation != null ? RegionReview.Unsupported : result.Identical ? RegionReview.Identical : RegionReview.Different;
        return new(animation, frame, review, result.Considered, result.Changed, result.OnlyCurrent, result.OnlyReference, result.Bounds, edge, risk, limitation) { Note = note };
    }

    /// <summary>Analyzes frames in order; <paramref name="progress"/> receives each result (for incremental display) and may yield.</summary>
    public static async Task<IReadOnlyList<RegionAnalysis>> AnalyzeAsync(IFrameCanvasSource renderer, IReadOnlyList<(int Animation, int Frame)> targets, CanvasRaster reference,
        CanvasMask region, ComparisonOptions options, Func<RegionAnalysis, Task>? progress = null, CancellationToken cancellation = default)
    {
        var results = new List<RegionAnalysis>(targets.Count);
        foreach (var (a, f) in targets)
        {
            cancellation.ThrowIfCancellationRequested();
            var r = AnalyzeFrame(renderer, a, f, reference, region, options); results.Add(r);
            if (progress != null) await progress(r);
        }
        return results;
    }
}
