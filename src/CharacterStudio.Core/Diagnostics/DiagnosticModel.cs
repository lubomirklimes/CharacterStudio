using System.Security.Cryptography;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.Core;

/// <summary>How serious a finding is if it is real. Independent of <see cref="IssueConfidence"/>. (Not the authoring
/// <see cref="DiagnosticSeverity"/> of <see cref="ProjectDiagnostics"/>, which describes compile readiness.)</summary>
public enum IssueSeverity { Error, Warning, Suggestion, Info }

/// <summary>How well the evidence supports the finding. Deterministic: an exact measurement against an explicit expectation (for example a pixel
/// differs from a fixed reference). High/Medium/Low: heuristic judgments about artwork quality; they are descriptive levels, NOT calibrated
/// probabilities.</summary>
public enum IssueConfidence { Deterministic, High, Medium, Low }

public enum IssueCategory { Structural, RegionConsistency, Spatial, Temporal, Continuity }

/// <summary>Deterministic repair proposals offered for findings (they reuse the A3/B4/B5 repair path; nothing is applied automatically).</summary>
public enum RepairMethod { ReplaceFromReference, DominantNeighbor, NearestNeighbor, MedianNeighbor, SelectedIndex, Remove, FillHole, Transform }

/// <summary>One measured value with its threshold, for the evidence list of a finding.</summary>
public sealed record DiagnosticMeasure(string Name, double Value, double? Threshold = null, string Unit = "")
{
    public override string ToString() => $"{Name}: {Format(Value)}{Unit}" + (Threshold is { } t ? $" (threshold {Format(t)}{Unit})" : "");
    static string Format(double v) => Math.Abs(v - Math.Round(v)) < 1e-9 ? ((long)Math.Round(v)).ToString("N0") : v.ToString("0.##");
}

/// <summary>A compact pixel mask: row runs inside its bounds, bounded in size (a finding never keeps a full canvas mask).</summary>
public sealed class MaskRuns
{
    readonly (int Y, int X0, int X1)[] runs;
    public const int MaxPixels = 65536;
    MaskRuns((int, int, int)[] runs, BoundsRect bounds, int count, bool truncated) { this.runs = runs; Bounds = bounds; Count = count; Truncated = truncated; }
    public BoundsRect Bounds { get; }
    public int Count { get; }
    /// <summary>True when the source had more than <see cref="MaxPixels"/> pixels and only the first ones are kept.</summary>
    public bool Truncated { get; }
    public static MaskRuns FromPixels(int width, IEnumerable<int> pixels)
    {
        var sorted = pixels.Distinct().Order().ToList(); bool truncated = sorted.Count > MaxPixels; if (truncated) sorted = sorted.Take(MaxPixels).ToList();
        var list = new List<(int, int, int)>(); int i = 0;
        while (i < sorted.Count)
        {
            int y = sorted[i] / width, x0 = sorted[i] % width, x1 = x0 + 1; i++;
            while (i < sorted.Count && sorted[i] / width == y && sorted[i] % width == x1) { x1++; i++; }
            list.Add((y, x0, x1));
        }
        return new(list.ToArray(), RasterAnalysis.BoundsOf(sorted, width), sorted.Count, truncated);
    }
    public static MaskRuns FromMask(CanvasMask mask) => FromPixels(mask.Width, mask.Pixels());
    public IEnumerable<int> Pixels(int width) { foreach (var (y, x0, x1) in runs) for (int x = x0; x < x1; x++) yield return y * width + x; }
    public CanvasMask ToMask(int width, int height) => CanvasMask.FromPixels(width, height, Pixels(width));
}

/// <summary>Where a finding is: animation and frame (and the grouped frames), layer, image, pixel, bounds, named region, reference and mouth overlay.</summary>
public sealed record DiagnosticLocation(int Animation, int Frame, int FrameEnd = -1)
{
    public string AnimationName { get; init; } = "";
    /// <summary>Every affected frame when identical findings of consecutive frames were grouped.</summary>
    public IReadOnlyList<int> Frames { get; init; } = [];
    public int Layer { get; init; } = -1;
    public string? ImageId { get; init; }
    public BoundsRect Bounds { get; init; } = BoundsRect.Empty;
    public (int X, int Y)? Pixel { get; init; }
    public string? RegionId { get; init; }
    public string? RegionName { get; init; }
    public int ReferenceAnimation { get; init; } = -1;
    public int ReferenceFrame { get; init; } = -1;
    public string? MouthShape { get; init; }
    public string FrameText => Frame < 0 ? "Animation" : FrameEnd > Frame ? $"Frames {Frame + 1}–{FrameEnd + 1}" : $"Frame {Frame + 1}";
}

/// <summary>
/// One diagnostic finding with its stable rule ID, explanation, evidence, compact mask and suggested repairs. Identity: <see cref="Key"/>
/// (rule, animation name, frame, region and bounds) identifies a finding within and across runs; <see cref="Fingerprint"/> hashes the evidence
/// pixels (positions and palette indices), so a persistent suppression of one finding stops matching when the artwork there changes.
/// </summary>
/// <summary>A canvas point of a finding: <see cref="Kind"/> <c>stored</c> (a value read from the file) or <c>estimate</c> (computed).</summary>
public sealed record DiagnosticMarker(double X, double Y, string Kind, string Label);

public sealed record DiagnosticIssue(string RuleId, string Title, string Explanation, IssueSeverity Severity, IssueConfidence Confidence, IssueCategory Category,
    DiagnosticLocation Location, IReadOnlyList<DiagnosticMeasure> Evidence, MaskRuns? Mask, IReadOnlyList<RepairMethod> Suggestions)
{
    public string Fingerprint { get; init; } = "";
    /// <summary>Short evidence line for compact rows ("Neck · 124 changed pixels").</summary>
    public string Headline { get; init; } = "";
    /// <summary>Suggested transform offset (position jitter) or other numeric hint, when reliable.</summary>
    public (int Dx, int Dy)? SuggestedOffset { get; init; }
    /// <summary>Points to mark on the canvas for this finding (phase 5G: the stored mouth anchor and the geometric estimate). Transient,
    /// like the finding itself; never stored in the project.</summary>
    public IReadOnlyList<DiagnosticMarker> Markers { get; init; } = [];
    public string Key => $"{RuleId}|{Location.AnimationName}|{Location.Frame}|{Location.RegionId}|{Location.Bounds.Left},{Location.Bounds.Top},{Location.Bounds.Width},{Location.Bounds.Height}";
    public bool IsHeuristic => Confidence != IssueConfidence.Deterministic;

    public static string HashPixels(CanvasRaster raster, MaskRuns? mask)
    {
        if (mask == null) return "";
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); Span<byte> buffer = stackalloc byte[5];
        foreach (int p in mask.Pixels(raster.Width))
        {
            BitConverter.TryWriteBytes(buffer, p); buffer[4] = (byte)(raster.IsOpaque(p) ? raster.IndexAt(p) : 255); hash.AppendData(buffer);
        }
        return Convert.ToHexString(hash.GetHashAndReset())[..16];
    }
}
