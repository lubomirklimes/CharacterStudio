using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.Core;

/// <summary>
/// A6 deterministic repair proposals for findings. Each method turns the finding's evidence mask on one frame into desired palette indices and
/// proposes them through the A3 repair path (each pixel in the layer that shows it, merged into one frame proposal), so previews equal
/// commits, layers are never flattened, shared images are copied on write and a confirmed set is one Undo step. The palette is never changed.
/// <list type="bullet">
/// <item>Replace from reference: the reference's pixels at the same canvas positions.</item>
/// <item>Dominant neighbor: the most frequent index among the 8-neighbors around the cluster that belong to the evidence class (the darker
/// contour samples for bright anomalies, lighter ones for dark anomalies); candidate pixels are excluded; ties take the lower index.</item>
/// <item>Nearest valid neighbor: every pixel takes the index of the nearest non-candidate opaque pixel (breadth-first from the cluster border,
/// neighbors visited in a fixed order), so a cluster spanning two colors keeps both.</item>
/// <item>Median: the per-channel median color of the evidence-class neighbors, mapped to the nearest existing palette entry (Euclidean RGB).</item>
/// <item>Selected index, Remove (the transparent index) and Fill hole (nearest valid neighbor for enclosed transparency).</item>
/// </list>
/// </summary>
public static class DiagnosticRepair
{
    public static string Label(RepairMethod method) => method switch
    {
        RepairMethod.ReplaceFromReference => "Replace from reference", RepairMethod.DominantNeighbor => "Dominant neighbor", RepairMethod.NearestNeighbor => "Nearest valid neighbor",
        RepairMethod.MedianNeighbor => "Neighborhood median", RepairMethod.SelectedIndex => "Selected palette index", RepairMethod.Remove => "Remove (transparent)",
        RepairMethod.FillHole => "Fill small hole", _ => "Open Transform",
    };

    /// <summary>The frames a repair of the finding applies to (every grouped frame).</summary>
    public static IReadOnlyList<int> Frames(DiagnosticIssue issue) => issue.Location.Frames.Count > 0 ? issue.Location.Frames : issue.Location.Frame >= 0 ? [issue.Location.Frame] : [];

    /// <summary>Proposes the repair of one finding on one frame. Returns null with the reason when the method does not apply.</summary>
    public static (RepairProposal? Proposal, string Detail) Propose(ProjectCanvasRenderer renderer, DiagnosticIssue issue, int frame, RepairMethod method, int selectedIndex = -1, CanvasRaster? reference = null)
        => ProposeFrame(renderer, [issue], frame, method, selectedIndex, reference);

    /// <summary>Repairs several findings of the SAME frame together (their desired pixels are combined, later findings win on overlaps) as one
    /// frame proposal, so a bulk repair never edits a layer twice.</summary>
    public static (RepairProposal? Proposal, string Detail) ProposeFrame(ProjectCanvasRenderer renderer, IReadOnlyList<DiagnosticIssue> issues, int frame, RepairMethod method, int selectedIndex = -1, CanvasRaster? reference = null)
    {
        ArgumentNullException.ThrowIfNull(renderer); ArgumentNullException.ThrowIfNull(issues); if (issues.Count == 0) return (null, "Nothing to repair.");
        if (method == RepairMethod.Transform) return (null, "Position and scale corrections are made in the Transform tab.");
        int a = issues[0].Location.Animation; if (issues.Any(i => i.Location.Animation != a)) throw new ArgumentException("Findings of one frame only.", nameof(issues));
        var canvas = renderer.Render(a, frame);
        if (!canvas.HasOwnLayers) return (null, canvas.SourceFrame >= 0 ? $"Frame {frame + 1} holds the pose of frame {canvas.SourceFrame + 1}; repair that frame." : $"Frame {frame + 1} has no image layers.");
        var desired = new Dictionary<int, byte>(); var details = new List<string>();
        foreach (var issue in issues)
        {
            var (values, detail) = Desired(renderer, canvas, issue, method, selectedIndex, reference);
            if (values == null) { if (issues.Count == 1) return (null, detail); details.Add(detail); continue; }
            foreach (var (p, v) in values) desired[p] = v; details.Add(detail);
        }
        if (desired.Count == 0) return (null, string.Join("; ", details.Distinct()));
        return Finish(renderer, a, frame, canvas, desired, string.Join("; ", details.Distinct()));
    }

    static (Dictionary<int, byte>? Values, string Detail) Desired(ProjectCanvasRenderer renderer, FrameCanvas canvas, DiagnosticIssue issue, RepairMethod method, int selectedIndex, CanvasRaster? reference)
    {
        if (issue.Mask is not { Count: > 0 } runs) return (null, "This finding has no pixel mask to repair.");
        var meta = renderer.Document.Model.Metadata; int w = meta.Width, h = meta.Height; byte key = meta.TransparentIndex; var raster = canvas.Raster;
        var mask = runs.Pixels(w).ToArray(); var inside = new HashSet<int>(mask); var desired = new Dictionary<int, byte>();
        switch (method)
        {
            case RepairMethod.ReplaceFromReference:
                if (reference is not { IsIndexed: true }) return (null, "Choose an indexed reference (a frame of this character) to replace from.");
                foreach (int p in mask) desired[p] = reference.IsOpaque(p) ? (byte)reference.IndexAt(p) : key;
                return (desired, Label(method));
            case RepairMethod.Remove:
                foreach (int p in mask) desired[p] = key; return (desired, Label(method));
            case RepairMethod.SelectedIndex:
                if (selectedIndex < 0 || selectedIndex > 255 || selectedIndex != key && selectedIndex >= meta.Palette.Length) return (null, "Choose a palette index first.");
                foreach (int p in mask) desired[p] = (byte)selectedIndex; return (desired, Label(method) + $" {selectedIndex}");
            case RepairMethod.DominantNeighbor:
            {
                var ring = Ring(raster, inside, w, h, Evidence(issue, raster, mask)); if (ring.Count == 0) return (null, "No suitable neighboring pixels.");
                byte index = (byte)ring.GroupBy(p => raster.IndexAt(p)).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
                foreach (int p in mask) desired[p] = index; return (desired, $"dominant neighbor index {index}");
            }
            case RepairMethod.MedianNeighbor:
            {
                var ring = Ring(raster, inside, w, h, Evidence(issue, raster, mask)); if (ring.Count == 0) return (null, "No suitable neighboring pixels.");
                int Channel(int shift) => (int)RasterAnalysis.Median(ring.Select(p => (double)(raster.Rgb(p) >> shift & 255)).ToArray());
                int median = Channel(16) << 16 | Channel(8) << 8 | Channel(0); var (index, distance) = ColorMatching.Nearest(meta.Palette, key, median);
                foreach (int p in mask) desired[p] = (byte)index;
                return (desired, $"median #{median:X6} → index {index}" + (distance > 0 ? $" (nearest palette color, {distance:0.#} away)" : ""));
            }
            case RepairMethod.NearestNeighbor or RepairMethod.FillHole:
            {
                // Breadth-first from the non-candidate opaque pixels into the cluster: each pixel inherits the index of the nearest valid neighbor.
                var value = new Dictionary<int, byte>(); var queue = new Queue<int>();
                foreach (int p in mask)
                    foreach (int q in Neighbors(p, w, h)) if (!inside.Contains(q) && raster.IsOpaque(q)) { value[p] = (byte)raster.IndexAt(q); queue.Enqueue(p); break; }
                while (queue.Count > 0)
                {
                    int p = queue.Dequeue();
                    foreach (int q in Neighbors(p, w, h)) if (inside.Contains(q) && !value.ContainsKey(q)) { value[q] = value[p]; queue.Enqueue(q); }
                }
                if (value.Count == 0) return (null, "No opaque neighboring pixels.");
                return (value, Label(method));
            }
            default: return (null, "Not a pixel repair.");
        }
    }

    static (RepairProposal?, string) Finish(ProjectCanvasRenderer renderer, int a, int frame, FrameCanvas canvas, Dictionary<int, byte> desired, string detail)
    {
        var meta = renderer.Document.Model.Metadata; int w = meta.Width, h = meta.Height; byte key = meta.TransparentIndex;
        var source = new byte[w * h]; if (key != 0) source.AsSpan().Fill(key); foreach (var (p, v) in desired) source[p] = v;
        var raster = CanvasRaster.FromIndices(w, h, source, meta.Palette, key); var all = CanvasMask.FromPixels(w, h, desired.Keys);
        // Each pixel is changed in the layer that shows it; a transparent pixel goes into the layer that shows most of the mask.
        int fallback = ProjectRegionRepair.AutoLayer(canvas, all);
        var proposals = desired.Keys.GroupBy(p => canvas.Owner.Length > 0 && canvas.Owner[p] >= 0 ? canvas.Owner[p] : fallback).OrderBy(g => g.Key)
            .Select(g => ProjectRegionRepair.Propose(renderer, a, frame, raster, CanvasMask.FromPixels(w, h, g), new(RepairCopyMode.AllPixels, g.Key, false))).ToList();
        if (proposals.FirstOrDefault(p => p.Refusal != null) is { } refused) return (null, refused.Refusal!);
        var merged = ProjectRegionRepair.Merge(renderer, a, frame, proposals);
        return merged.ChangedPixels == 0 ? (null, "The repair changes no visible pixel.") : (merged, $"{detail}: {merged.ChangedPixels:N0} px on frame {frame + 1}");
    }

    /// <summary>Which neighbors count as evidence: those darker by the rule's contrast for bright anomalies and halos (the contour samples, not the
    /// lighter fill around a line), lighter by the contrast for dark anomalies, all otherwise.</summary>
    static Func<int, bool> Evidence(DiagnosticIssue issue, CanvasRaster raster, int[] mask)
    {
        double mean = mask.Where(raster.IsOpaque).Select(p => ColorMatching.Luminance(raster.Rgb(p))).DefaultIfEmpty(128).Average();
        double contrast = issue.Evidence.FirstOrDefault(e => e.Name == "contrast")?.Threshold ?? 60;
        return issue.RuleId switch
        {
            "color.contour-contamination" or "color.bright-outlier" or "spatial.halo" => p => ColorMatching.Luminance(raster.Rgb(p)) <= mean - contrast,
            "color.dark-outlier" => p => ColorMatching.Luminance(raster.Rgb(p)) >= mean + contrast,
            _ => _ => true,
        };
    }

    static List<int> Ring(CanvasRaster raster, HashSet<int> inside, int w, int h, Func<int, bool> evidence)
    {
        var ring = new List<int>(); var seen = new HashSet<int>();
        foreach (int p in inside.Order()) foreach (int q in Neighbors(p, w, h)) if (!inside.Contains(q) && raster.IsOpaque(q) && seen.Add(q) && evidence(q)) ring.Add(q);
        return ring;
    }

    static IEnumerable<int> Neighbors(int p, int w, int h)
    {
        int x = p % w, y = p / w;
        foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (-1, -1), (1, -1), (-1, 1) })
        { int nx = x + dx, ny = y + dy; if ((uint)nx < (uint)w && (uint)ny < (uint)h) yield return ny * w + nx; }
    }
}
