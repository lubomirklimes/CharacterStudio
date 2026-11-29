using System.Diagnostics;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.Core;

/// <summary>What to analyze: the canvas source (editable project or read-only ACS), the resolved profile, the target frames, the named regions
/// (region presets of this canvas size), category/rule filters and the suppressions in force.</summary>
public sealed class DiagnosticRequest
{
    public required IFrameCanvasSource Source { get; init; }
    public required ResolvedProfile Profile { get; init; }
    public required IReadOnlyList<(int Animation, int Frame)> Targets { get; init; }
    /// <summary>Editable project (structural validation, states); null for a read-only ACS.</summary>
    public ProjectDocument? Project { get; init; }
    /// <summary>Read-only ACS (structural checks of its frames, states); null for a project.</summary>
    public AcsDocument? Acs { get; init; }
    public IReadOnlyDictionary<string, (CanvasMask Mask, string Name)> Regions { get; init; } = new Dictionary<string, (CanvasMask, string)>();
    public IReadOnlySet<IssueCategory>? Categories { get; init; }
    public IReadOnlySet<string>? OnlyRules { get; init; }
    public IReadOnlyList<DiagnosticSuppression> Suppressions { get; init; } = [];
    /// <summary>Finding keys ignored for this session ("ignore once").</summary>
    public IReadOnlySet<string> Ignored { get; init; } = new HashSet<string>();
    public int MaxIssues { get; init; } = 5000;
    /// <summary>Most findings of one rule on one frame (the largest/most severe are kept).</summary>
    public int MaxPerRuleFrame { get; init; } = 25;
    /// <summary>Phase 5G: also run the mouth anchor inspection (<c>mouth.anchor</c>) for this run, regardless of the profile.</summary>
    public bool IncludeMouthAnchors { get; init; }
}

public sealed record DiagnosticRunResult(IReadOnlyList<DiagnosticIssue> Issues, int FramesAnalyzed, int AnimationsAnalyzed, long Milliseconds, int Suppressed, int Ignored, bool Truncated, IReadOnlyList<string> Notes);

/// <summary>
/// A5/A6 diagnostic runner. Frames are composited by the canvas source on the caller's thread (the project renderer is not thread-safe) and
/// handed to the pixel detectors as immutable rasters on worker threads; only a sliding window of five frame canvases is kept per animation,
/// plus small per-frame measurements. Image-only spatial results are reused for frames with identical composites. Analysis never changes
/// the project. Findings of identical evidence on consecutive frames are grouped; suppressions and caps are applied at the end.
/// Temporal rules evaluate the source frame order; branches and exit routes are reported, not simulated.
/// </summary>
public static class DiagnosticRunner
{
    sealed record Facts(int Frame, bool Own, ulong Hash, FrameGeometry Whole, FrameGeometry? Region, FrameDetails Details, int Visible, string? Limitation);

    public static async Task<DiagnosticRunResult> RunAsync(DiagnosticRequest request, Func<string, int, int, Task>? progress = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(request); var watch = Stopwatch.StartNew(); var issues = new List<DiagnosticIssue>(); var notes = new List<string>();
        var source = request.Source; var profile = request.Profile; int analyzed = 0, total = request.Targets.Count;
        bool On(string id) => profile.Enabled(id) && (request.Categories == null || request.Categories.Contains(DiagnosticCatalog.Rule(id).Category)) && (request.OnlyRules == null || request.OnlyRules.Contains(id));
        var animations = request.Targets.Select(t => t.Animation).Distinct().ToArray();
        if (On("structure.validation")) issues.AddRange(Structural(request, animations, cancellation));
        if ((request.IncludeMouthAnchors || profile.Enabled("mouth.anchor")) && (request.Categories == null || request.Categories.Contains(IssueCategory.Structural)) && (request.OnlyRules == null || request.OnlyRules.Contains("mouth.anchor")))
            issues.AddRange(MouthAnchors(request, cancellation));
        foreach (var group in request.Targets.GroupBy(t => t.Animation))
        {
            cancellation.ThrowIfCancellationRequested();
            analyzed += await AnalyzeAnimation(request, On, group.Key, group.Select(t => t.Frame).ToHashSet(), issues, notes, async done => { if (progress != null) await progress(source.AnimationName(group.Key), analyzed + done, total); }, cancellation);
        }
        // Group identical spatial findings on consecutive frames, then apply suppressions, session ignores and caps.
        var grouped = Group(issues);
        int suppressed = 0, ignored = 0; var kept = new List<DiagnosticIssue>();
        foreach (var issue in grouped)
        {
            if (request.Suppressions.Any(s => s.Matches(issue))) { suppressed++; continue; }
            if (request.Ignored.Contains(issue.Key)) { ignored++; continue; }
            kept.Add(issue);
        }
        bool truncated = kept.Count > request.MaxIssues;
        var ordered = kept.OrderBy(i => i.Severity).ThenBy(i => i.Location.Animation).ThenBy(i => i.Location.Frame).ThenBy(i => i.RuleId).Take(request.MaxIssues).ToArray();
        if (truncated) notes.Add($"Only the first {request.MaxIssues:N0} of {kept.Count:N0} findings are shown; narrow the scope or the rules.");
        return new(ordered, analyzed, animations.Length, watch.ElapsedMilliseconds, suppressed, ignored, truncated, notes);
    }

    static string[] Spatial = ["color.contour-contamination", "color.bright-outlier", "color.dark-outlier", "color.local-outlier", "spatial.isolated-pixels", "spatial.transparent-holes", "spatial.halo", "spatial.background-residue", "spatial.clipping"];

    static IReadOnlyList<DiagnosticIssue> Group(List<DiagnosticIssue> issues)
    {
        var result = new List<DiagnosticIssue>(); var done = new HashSet<DiagnosticIssue>(ReferenceEqualityComparer.Instance);
        foreach (var bucket in issues.Where(i => Spatial.Contains(i.RuleId) && i.Location.Frame >= 0).GroupBy(i => (i.RuleId, i.Location.Animation, i.Location.Bounds, i.Fingerprint)))
        {
            var frames = bucket.OrderBy(i => i.Location.Frame).ToList(); int start = 0;
            for (int k = 1; k <= frames.Count; k++)
            {
                if (k < frames.Count && frames[k].Location.Frame == frames[k - 1].Location.Frame + 1) continue;
                var run = frames.GetRange(start, k - start); var first = run[0];
                result.Add(run.Count == 1 ? first : first with
                {
                    Location = first.Location with { FrameEnd = run[^1].Location.Frame, Frames = run.Select(i => i.Location.Frame).ToArray() },
                    Evidence = [.. first.Evidence, new("frames with the same evidence", run.Count)],
                });
                foreach (var i in run) done.Add(i); start = k;
            }
        }
        result.AddRange(issues.Where(i => !done.Contains(i)));
        return result;
    }

    // ---------------------------------------------------------------------------------------------------------------- structural
    /// <summary>Phase 5G: one Info finding per run of consecutive frames with identical mouth anchor measurements. Read-only.</summary>
    static IEnumerable<DiagnosticIssue> MouthAnchors(DiagnosticRequest request, CancellationToken cancellation)
    {
        var character = request.Project?.ToPlaybackCharacter() ?? request.Acs?.Character;
        if (character == null) yield break;
        (int, int)? Size(uint image)
        {
            if (request.Project is { } p) return image < p.Model.Images.Count ? (p.Model.Images[(int)image].Width, p.Model.Images[(int)image].Height) : null;
            if (request.Acs is { } d && image < d.Character.Images.Length) { try { var i = d.DecodeIndexedImage(image); return (i.Width, i.Height); } catch (AcsFormatException) { return null; } }
            return null;
        }
        var frames = MouthAnchorDiagnostics.Measure(character, request.Targets, Size, (a, f, s) => MouthAnchorDiagnostics.OpaqueBounds(request.Source, a, f, s), cancellation);
        foreach (var animation in frames.GroupBy(m => m.Animation))
        {
            var list = animation.ToList();
            int distinct = list.Select(m => m.Stored).Distinct().Count();
            static string Signature(MouthAnchorFrame m) => string.Join(";", m.Records.Select(r => $"{r.Shape}:{r.X},{r.Y},{r.Width}x{r.Height}@{r.AnchorX},{r.AnchorY}|{r.Opaque}")) + "|" + m.MouthRectangle;
            for (int start = 0; start < list.Count;)
            {
                int end = start;
                while (end + 1 < list.Count && list[end + 1].Frame == list[end].Frame + 1 && Signature(list[end + 1]) == Signature(list[start])) end++;
                var m = list[start]; var frameList = list.Skip(start).Take(end - start + 1).Select(x => x.Frame).ToArray();
                string state = m.Zero ? "zero (0,0) — no stored anchor" : !m.Consistent ? "differs between the frame's mouth shapes" : m.Inside ? "inside the mouth rectangle" : "outside the mouth rectangle";
                string headline = m.Zero ? $"Anchor 0,0 · estimate {m.CenterX:0.#},{m.CenterY:0.#}" : $"Anchor {m.Stored.X},{m.Stored.Y} · estimate {m.CenterX:0.#},{m.CenterY:0.#} · Δ {m.DeltaX:0.#},{m.DeltaY:0.#}";
                var evidence = new List<DiagnosticMeasure>
                {
                    new("Stored anchor X", m.Stored.X), new("Stored anchor Y", m.Stored.Y), new("Estimated center X", m.CenterX), new("Estimated center Y", m.CenterY),
                    new("ΔX (stored − estimate)", m.DeltaX), new("ΔY (stored − estimate)", m.DeltaY), new("Distance", m.Distance, Unit: " px"),
                    new("Mouth shapes", m.Records.Count), new("Shapes with the same anchor", m.Records.Count(r => (r.AnchorX, r.AnchorY) == m.Stored)),
                    new("Distinct anchors in the animation", distinct),
                };
                string detail = $"Stored anchor words {m.Stored.X},{m.Stored.Y} ({state}); mouth rectangle {m.MouthRectangle} (union of the overlays' opaque pixels"
                    + (m.Records.Any(r => !r.Opaque.IsEmpty) ? "" : "; none readable, overlay image rectangles used") + $"), geometric center {m.CenterX:0.##},{m.CenterY:0.##}. "
                    + "The center is a geometric estimate, not the correct ACS anchor: what Microsoft Agent uses these words for is unverified (research U-04). Nothing is changed. "
                    + string.Join("; ", m.Records.Select(r => $"{r.Shape} at {r.X},{r.Y} size {r.Width}×{r.Height}, anchor {r.AnchorX},{r.AnchorY}")) + ".";
                yield return new DiagnosticIssue("mouth.anchor", "Mouth anchor (diagnostic)", detail, IssueSeverity.Info, IssueConfidence.Deterministic, IssueCategory.Structural,
                    new(m.Animation, frameList[0], frameList.Length > 1 ? frameList[^1] : -1) { AnimationName = m.AnimationName, Frames = frameList.Length > 1 ? frameList : [], Bounds = m.MouthRectangle, Pixel = (m.Stored.X, m.Stored.Y) },
                    evidence, null, [])
                {
                    Headline = headline,
                    Markers = [new(m.Stored.X, m.Stored.Y, "stored", "Stored anchor"), new(m.CenterX, m.CenterY, "estimate", "Geometric center (estimate)")],
                };
                start = end + 1;
            }
        }
    }

    static IEnumerable<DiagnosticIssue> Structural(DiagnosticRequest request, int[] animations, CancellationToken cancellation)
    {
        var source = request.Source;
        DiagnosticIssue Make(IssueSeverity severity, string code, string message, int a, int f) => new("structure.validation", "Structural integrity: " + code, message, severity, IssueConfidence.Deterministic,
            IssueCategory.Structural, new(a, f) { AnimationName = a >= 0 && a < source.AnimationCount ? source.AnimationName(a) : "" }, [], null, []) { Headline = message };
        if (request.Project is { } project)
        {
            foreach (var d in ProjectDiagnostics.Analyze(project, cancellation))
            {
                if (d.Animation >= 0 && !animations.Contains(d.Animation)) continue;
                yield return Make(d.Severity switch { DiagnosticSeverity.Error => IssueSeverity.Error, DiagnosticSeverity.Warning => IssueSeverity.Warning, _ => IssueSeverity.Suggestion }, d.Code, d.Message, d.Animation, d.Frame);
            }
            yield break;
        }
        // Read-only ACS: control targets of the analyzed animations (undecodable images are reported while compositing).
        foreach (int a in animations)
            for (int f = 0; f < source.FrameCount(a); f++)
            {
                var d = source.Details(a, f); int n = source.FrameCount(a);
                // Informational (phase 8, 7C N5 / 7D A3-A4): Microsoft Agent 6.1 and CharacterRuntime accept these values.
                foreach (uint b in d.Branches) if ((b & 65535) >= n) yield return Make(IssueSeverity.Suggestion, "branch-target", $"Frame {f + 1} branches to frame {(b & 65535) + 1}, which does not exist; its probability interval continues sequentially.", a, f);
                if (d.Branches.Sum(b => (long)(b >> 16)) is var total and > 100) yield return Make(IssueSeverity.Suggestion, "branch-total", $"Frame {f + 1} branch probabilities add up to {total}%; later records get only what remains of 100 %.", a, f);
                if (d.ExitFrame >= n) yield return Make(IssueSeverity.Suggestion, "exit-target", $"Frame {f + 1} exits to frame {d.ExitFrame + 1}, past the last frame; it ends the exit path.", a, f);
                else if (d.ExitFrame < -2) yield return Make(IssueSeverity.Suggestion, "exit-field", $"Frame {f + 1} has exit value {d.ExitFrame}; it ends the exit path like -1.", a, f);
            }
    }

    // ---------------------------------------------------------------------------------------------------------------- per animation
    static async Task<int> AnalyzeAnimation(DiagnosticRequest request, Func<string, bool> on, int a, HashSet<int> targets, List<DiagnosticIssue> issues, List<string> notes,
        Func<int, Task> progress, CancellationToken cancellation)
    {
        var source = request.Source; var profile = request.Profile; int n = source.FrameCount(a), w = source.Width, h = source.Height; string name = source.AnimationName(a);
        // Region expectations that apply to this animation, with their masks.
        var expectations = new List<(RegionExpectationData Data, CanvasMask Mask, string Name)>();
        foreach (var e in profile.Regions.Where(e => e.Animations == null || e.Animations.Any(x => x.Equals(name, StringComparison.OrdinalIgnoreCase))))
        {
            if (!request.Regions.TryGetValue(e.RegionId, out var region))
            { issues.Add(ConfigIssue(RegionRule(e.Mode), a, name, $"Region '{e.RegionId}' of the profile no longer exists (deleted, renamed or of another canvas size); its expectation is not evaluated.", e.RegionId)); continue; }
            expectations.Add((e, region.Mask, region.Name));
        }
        CanvasMask? Union(IEnumerable<CanvasMask> masks) { CanvasMask? u = null; foreach (var m in masks) u = u == null ? m.Clone() : u.Union(m); return u; }
        var excluded = Union(expectations.Where(e => e.Data.Mode == "excluded").Select(e => e.Mask));
        var unstable = Union(expectations.Where(e => e.Data.Mode is "excluded" or "may-change").Select(e => e.Mask));
        bool temporal = on("temporal.pixel-flicker") || on("temporal.contour-anomaly") || on("region.flicker") && expectations.Any(e => Stable(e.Data.Mode));
        bool geometry = on("temporal.position-jitter") || on("temporal.scale-jitter"), duplicates = on("temporal.duplicate-frames");
        var needed = new SortedSet<int>(targets.Where(f => f >= 0 && f < n));
        if (temporal || geometry || duplicates) foreach (int f in targets.ToArray()) for (int d = -2; d <= 2; d++) if (f + d >= 0 && f + d < n) needed.Add(f + d);
        var facts = new Dictionary<int, Facts>(); var window = new SortedDictionary<int, CanvasRaster>(); var spatialCache = new Dictionary<ulong, List<DiagnosticIssue>>();
        string? jitterRegionId = profile.Rules["temporal.position-jitter"].RegionId ?? profile.Rules["temporal.scale-jitter"].RegionId; CanvasMask? jitterRegion = null;
        if (jitterRegionId != null && request.Regions.TryGetValue(jitterRegionId, out var jr)) jitterRegion = jr.Mask;
        var stateAnimations = StateAnimations(request);
        int done = 0;
        foreach (int f in needed)
        {
            cancellation.ThrowIfCancellationRequested();
            FrameCanvas canvas;
            try { canvas = source.Render(a, f); }
            catch (Exception ex) when (ex is NotSupportedException or AcsFormatException or KeyNotFoundException)
            {
                if (targets.Contains(f) && on("structure.validation")) issues.Add(new("structure.validation", "Frame cannot be composited", ex.Message, IssueSeverity.Error, IssueConfidence.Deterministic, IssueCategory.Structural, new(a, f) { AnimationName = name }, [], null, []) { Headline = ex.Message });
                continue;
            }
            var raster = canvas.Raster; int visible = 0; for (int i = 0; i < raster.PixelCount; i++) if (raster.IsOpaque(i)) visible++;
            facts[f] = new(f, canvas.HasOwnLayers, RasterAnalysis.Hash(raster), ArtworkDetectors.Geometry(raster), jitterRegion != null ? ArtworkDetectors.Geometry(raster, jitterRegion) : null, source.Details(a, f), visible, canvas.Limitation);
            window[f] = raster; foreach (int old in window.Keys.Where(k => k < f - 4).ToArray()) window.Remove(old);
            if (targets.Contains(f))
            {
                if (canvas.Limitation != null && on("structure.validation"))
                    issues.Add(new("structure.validation", "Undecodable image", canvas.Limitation, IssueSeverity.Error, IssueConfidence.Deterministic, IssueCategory.Structural, new(a, f) { AnimationName = name }, [], null, []) { Headline = canvas.Limitation });
                // Spatial detectors on an immutable raster, off the caller's thread; identical composites reuse the result.
                ulong hash = facts[f].Hash;
                if (!spatialCache.TryGetValue(hash, out var spatial))
                {
                    if (spatialCache.Count > 64) spatialCache.Clear();
                    spatial = await Task.Run(() => SpatialRules(request, on, raster, excluded, a, name, cancellation), cancellation);
                    spatialCache[hash] = spatial;
                }
                foreach (var s in spatial) issues.Add(s with { Location = s.Location with { Frame = f } });
                if (on("spatial.clipping")) issues.AddRange(Clipping(source, a, f, name, raster, stateAnimations.Contains(name)));
                foreach (var e in expectations.Where(e => e.Data.Mode is "static" or "reference" or "color" or "silhouette")) RegionRule(request, on, e, a, f, n, name, issues);
                done++; await progress(done);
            }
            // Temporal: a one-frame transient centered on f−1 and a two-frame transient on f−2..f−1.
            if (temporal && targets.Contains(f - 1) && window.TryGetValue(f - 2, out var before1) && window.TryGetValue(f - 1, out var center1))
                await Transient(request, on, a, name, [f - 1], before1, [center1], raster, facts, unstable, expectations, issues, cancellation);
            if (temporal && (targets.Contains(f - 2) || targets.Contains(f - 1)) && window.TryGetValue(f - 3, out var before2) && window.TryGetValue(f - 2, out var b1) && window.TryGetValue(f - 1, out var b2)
                && (request.Profile.Setting("temporal.pixel-flicker", "maxFrames") >= 2))
                await Transient(request, on, a, name, [f - 2, f - 1], before2, [b1, b2], raster, facts, unstable, expectations, issues, cancellation);
        }
        if (geometry) Jitter(request, on, a, name, n, targets, facts, jitterRegionId, issues);
        if (duplicates) Duplicates(a, name, targets, facts, issues);
        foreach (var s in profile.Sequences.Where(s => s.Animation.Equals(name, StringComparison.OrdinalIgnoreCase))) Sequence(request, on, s, a, n, name, issues, cancellation);
        return done;
    }

    static bool Stable(string mode) => mode is "static" or "reference" or "color" or "silhouette";
    static string RegionRule(string mode) => mode switch { "reference" => "region.reference", "color" => "region.color", "silhouette" => "region.silhouette", _ => "region.static" };

    static DiagnosticIssue ConfigIssue(string rule, int a, string name, string message, string? region = null) =>
        new(rule, "Expectation cannot be evaluated", message, IssueSeverity.Warning, IssueConfidence.Deterministic, DiagnosticCatalog.Rule(rule).Category, new(a, -1) { AnimationName = name, RegionId = region }, [], null, []) { Headline = message };

    static HashSet<string> StateAnimations(DiagnosticRequest request)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<(string State, IEnumerable<string> Animations)> states = request.Project != null ? request.Project.Model.States.Select(s => (s.Name, (IEnumerable<string>)s.Animations))
            : request.Acs != null ? request.Acs.Character.States.Select(s => (s.Key, (IEnumerable<string>)s.Value)) : [];
        foreach (var (state, list) in states) if (state.Equals("Showing", StringComparison.OrdinalIgnoreCase) || state.Equals("Hiding", StringComparison.OrdinalIgnoreCase)) set.UnionWith(list);
        return set;
    }

    // ---------------------------------------------------------------------------------------------------------------- spatial
    static List<DiagnosticIssue> SpatialRules(DiagnosticRequest request, Func<string, bool> on, CanvasRaster raster, CanvasMask? excluded, int a, string name, CancellationToken cancellation)
    {
        var profile = request.Profile; var list = new List<DiagnosticIssue>(); int w = raster.Width;
        CanvasMask? Limit(string rule) => profile.Rules[rule].RegionId is { } id && request.Regions.TryGetValue(id, out var r) ? r.Mask : null;
        string? RegionId(string rule) => profile.Rules[rule].RegionId is { } id && request.Regions.ContainsKey(id) ? id : null;
        DiagnosticLocation At(BoundsRect b, string rule) => new(a, -1) { AnimationName = name, Bounds = b, RegionId = RegionId(rule), RegionName = RegionId(rule) is { } id ? request.Regions[id].Name : null };
        DiagnosticIssue Finish(DiagnosticIssue i) => i with { Fingerprint = DiagnosticIssue.HashPixels(raster, i.Mask) };
        double S(string rule, string key) => profile.Setting(rule, key);
        foreach (var (rule, kind) in new[] { ("color.contour-contamination", ColorAnomalyKind.ContourContamination), ("color.bright-outlier", ColorAnomalyKind.Bright), ("color.dark-outlier", ColorAnomalyKind.Dark), ("color.local-outlier", ColorAnomalyKind.Color) })
        {
            if (!on(rule)) continue; cancellation.ThrowIfCancellationRequested();
            var settings = new LocalColorSettings((int)S(rule, "radius"), kind == ColorAnomalyKind.Color ? 80 : S(rule, "contrast"), S(rule, "support"), 5, (int)S(rule, "maxCluster"),
                kind == ColorAnomalyKind.Color ? S(rule, "distance") : 120, (int)S(rule, "uniqueRadius"), S(rule, "uniqueTolerance"),
                Bright: kind == ColorAnomalyKind.Bright, Dark: kind == ColorAnomalyKind.Dark, LocalColor: kind == ColorAnomalyKind.Color, Contour: kind == ColorAnomalyKind.ContourContamination);
            foreach (var anomaly in ArtworkDetectors.LocalColor(raster, settings, Limit(rule), excluded, cancellation).Where(x => x.Kind == kind).OrderByDescending(x => x.Contrast).Take(request.MaxPerRuleFrame))
            {
                var mask = MaskRuns.FromPixels(w, anomaly.Pixels); string colors = string.Join(", ", anomaly.Colors.Select(c => $"#{c:X6}")), indices = string.Join(", ", anomaly.Indices);
                var (title, severity, confidence, what) = kind switch
                {
                    ColorAnomalyKind.ContourContamination => ("Bright pixels in a dark contour", IssueSeverity.Warning, IssueConfidence.Medium, "light pixels interrupting a dark contour"),
                    ColorAnomalyKind.Bright => ("Bright pixel outlier", IssueSeverity.Suggestion, IssueConfidence.Low, "pixels much brighter than their neighborhood"),
                    ColorAnomalyKind.Dark => ("Dark pixel outlier", IssueSeverity.Info, IssueConfidence.Low, "pixels much darker than their neighborhood"),
                    _ => ("Unusual local color", IssueSeverity.Info, IssueConfidence.Low, "pixels whose color differs strongly from the local median"),
                };
                list.Add(Finish(new(rule, title,
                    $"{anomaly.Pixels.Length} {what}: index {indices} ({colors}), luminance {anomaly.Luminance:0} against a neighborhood median of {anomaly.NeighborhoodMedian:0}"
                    + (anomaly.ContourGeometry ? "; darker samples lie on both sides along a line (a contour), not around a dark disk" : "")
                    + "; the color does not occur in the surrounding artwork. The measurement is exact; whether the pixels are unwanted is a judgment — intended highlights can look the same.",
                    severity, confidence, IssueCategory.Spatial, At(anomaly.Bounds, rule),
                    [new("pixels", anomaly.Pixels.Length, settings.MaxCluster), new("luminance", anomaly.Luminance), new("neighborhood median", anomaly.NeighborhoodMedian), new("contrast", anomaly.Contrast, settings.Contrast),
                     new("supporting neighbors", Math.Round(anomaly.SupportShare * 100), settings.Support * 100, " %"), new("dominant neighbor index", anomaly.DominantNeighborIndex)],
                    mask, [RepairMethod.DominantNeighbor, RepairMethod.NearestNeighbor, RepairMethod.MedianNeighbor, RepairMethod.SelectedIndex, RepairMethod.ReplaceFromReference])
                    { Headline = $"{anomaly.Pixels.Length} px · L {anomaly.Luminance:0} vs {anomaly.NeighborhoodMedian:0} · index {indices}" }));
            }
        }
        if (on("spatial.isolated-pixels"))
        {
            const string rule = "spatial.isolated-pixels";
            foreach (var c in ArtworkDetectors.IsolatedComponents(raster, (int)S(rule, "maxSize"), (int)S(rule, "minDistance"), S(rule, "eightConnected") != 0, Limit(rule), excluded).Take(request.MaxPerRuleFrame))
                list.Add(Finish(new(rule, c.Pixels.Length == 1 ? "Isolated pixel" : "Small disconnected component",
                    $"{c.Pixels.Length} opaque pixel(s) separated from the artwork by {(c.Distance < 0 ? "more than 8" : c.Distance.ToString())} px (index {string.Join(", ", c.Indices)}). Stars, sparkles or props can be intentional.",
                    c.Pixels.Length <= 2 ? IssueSeverity.Warning : IssueSeverity.Suggestion, c.Pixels.Length <= 2 ? IssueConfidence.Medium : IssueConfidence.Low, IssueCategory.Spatial, At(c.Bounds, rule),
                    [new("pixels", c.Pixels.Length, S(rule, "maxSize")), new("distance to artwork", c.Distance, S(rule, "minDistance"), " px")], MaskRuns.FromPixels(w, c.Pixels), [RepairMethod.Remove, RepairMethod.ReplaceFromReference])
                    { Headline = $"{c.Pixels.Length} px · {(c.Distance < 0 ? ">8" : c.Distance.ToString())} px from the artwork" }));
        }
        if (on("spatial.transparent-holes"))
        {
            const string rule = "spatial.transparent-holes";
            foreach (var c in ArtworkDetectors.Holes(raster, (int)S(rule, "maxSize"), Limit(rule), excluded).Take(request.MaxPerRuleFrame))
                list.Add(Finish(new(rule, "Transparent hole", $"{c.Pixels.Length} transparent pixel(s) enclosed by artwork (not connected to the canvas border). Larger enclosed openings are not reported.",
                    IssueSeverity.Warning, IssueConfidence.Medium, IssueCategory.Spatial, At(c.Bounds, rule), [new("pixels", c.Pixels.Length, S(rule, "maxSize"))], MaskRuns.FromPixels(w, c.Pixels),
                    [RepairMethod.FillHole, RepairMethod.ReplaceFromReference]) { Headline = $"{c.Pixels.Length} px enclosed" }));
        }
        if (on("spatial.halo"))
        {
            const string rule = "spatial.halo";
            foreach (var c in ArtworkDetectors.Halo(raster, S(rule, "contrast"), S(rule, "maxSaturation"), (int)S(rule, "depth"), (int)S(rule, "maxCluster"), Limit(rule), excluded).OrderByDescending(c => c.Pixels.Length).Take(request.MaxPerRuleFrame))
            {
                bool border = c.EdgeShare >= 0.4;
                list.Add(Finish(new(rule, border ? "Light border (probably intentional)" : "Halo or fringe candidate",
                    $"{c.Pixels.Length} light, desaturated edge pixel(s) brighter than the artwork just inside by {c.Contrast:0} on average"
                    + (border ? $"; they form {c.EdgeShare * 100:0} % of the silhouette edge, which suggests an intentional light outline." : "; possible remains of a removed background."),
                    border ? IssueSeverity.Info : IssueSeverity.Suggestion, IssueConfidence.Low, IssueCategory.Spatial, At(c.Bounds, rule),
                    [new("pixels", c.Pixels.Length), new("contrast", c.Contrast, S(rule, "contrast")), new("saturation", Math.Round(c.MeanSaturation, 2), S(rule, "maxSaturation")), new("share of the edge", Math.Round(c.EdgeShare * 100, 1), 40, " %")],
                    MaskRuns.FromPixels(w, c.Pixels), [RepairMethod.Remove, RepairMethod.NearestNeighbor, RepairMethod.ReplaceFromReference]) { Headline = $"{c.Pixels.Length} edge px · contrast {c.Contrast:0}" }));
            }
        }
        if (on("spatial.background-residue"))
        {
            const string rule = "spatial.background-residue"; int bg = (int)S(rule, "backgroundRgb");
            foreach (var c in ArtworkDetectors.BackgroundResidue(raster, bg < 0 ? null : bg, S(rule, "tolerance"), (int)S(rule, "maxSize"), (int)S(rule, "borderDistance"), excluded).Take(request.MaxPerRuleFrame))
                list.Add(Finish(new(rule, "Background residue candidate", $"{c.Pixels.Length} pixel(s) " + (c.Distance >= 0 ? $"near the canvas border ({c.Distance} px)" : "in the configured background color") + ". A background-like color alone is not proof.",
                    IssueSeverity.Info, IssueConfidence.Low, IssueCategory.Spatial, At(c.Bounds, rule), [new("pixels", c.Pixels.Length, S(rule, "maxSize"))], MaskRuns.FromPixels(w, c.Pixels), [RepairMethod.Remove]) { Headline = $"{c.Pixels.Length} px" }));
        }
        return list;
    }

    static IEnumerable<DiagnosticIssue> Clipping(IFrameCanvasSource source, int a, int f, string name, CanvasRaster raster, bool showOrHide)
    {
        int w = source.Width, h = source.Height; var layers = source.LayerImages(a, f); bool clipped = false;
        for (int l = 0; l < layers.Count; l++)
        {
            var (image, x, y) = layers[l]; if (image == null || x >= 0 && y >= 0 && x + image.Width <= w && y + image.Height <= h) continue;
            int outside = 0; byte key = source.TransparentIndex;
            for (int v = 0; v < image.Height; v++) for (int u = 0; u < image.Width; u++)
            {
                int cx = x + u, cy = y + v; if ((uint)cx < (uint)w && (uint)cy < (uint)h) continue;
                if (image.Visible[v * image.Width + u] != key) outside++;
            }
            var rect = new BoundsRect(x, y, x + image.Width, y + image.Height); clipped |= outside > 0;
            yield return new("spatial.clipping", outside > 0 ? "Artwork outside the canvas" : "Layer extends beyond the canvas",
                outside > 0 ? $"Layer {l + 1} has {outside:N0} opaque pixel(s) outside the {w}×{h} canvas; they are never displayed." + (showOrHide ? " This animation is a Showing/Hiding animation, where moving off the canvas can be intended." : "")
                            : $"Layer {l + 1}'s image rectangle extends beyond the canvas, but only its transparent pixels are outside.",
                outside > 0 && !showOrHide ? IssueSeverity.Warning : IssueSeverity.Info, IssueConfidence.Deterministic, IssueCategory.Spatial,
                new(a, f) { AnimationName = name, Layer = l, ImageId = image.ImageId, Bounds = rect }, [new("opaque pixels outside", outside), new("layer width", image.Width, null, " px"), new("layer height", image.Height, null, " px")], null, [RepairMethod.Transform])
            { Headline = outside > 0 ? $"layer {l + 1}: {outside:N0} px outside" : $"layer {l + 1}: transparent overhang" };
        }
        if (clipped) yield break;
        int touching = 0;
        for (int x = 0; x < w; x++) { if (raster.IsOpaque(x)) touching++; if (raster.IsOpaque((h - 1) * w + x)) touching++; }
        for (int y = 1; y < h - 1; y++) { if (raster.IsOpaque(y * w)) touching++; if (raster.IsOpaque(y * w + w - 1)) touching++; }
        if (touching > 0)
            yield return new("spatial.clipping", "Artwork touches the canvas edge", $"{touching:N0} visible pixel(s) lie on the canvas border. Touching the edge is not proof of clipping (no layer pixels are outside).",
                IssueSeverity.Info, IssueConfidence.High, IssueCategory.Spatial, new(a, f) { AnimationName = name, Bounds = new(0, 0, w, h) }, [new("edge pixels", touching)], null, []) { Headline = $"{touching:N0} px on the canvas edge" };
    }

    // ---------------------------------------------------------------------------------------------------------------- region expectations
    static (int Animation, int Frame)? ResolveReference(IFrameCanvasSource source, FrameReferenceData? reference, int a, int f, int n, out string? problem)
    {
        problem = null; var r = reference ?? new FrameReferenceData { Policy = "first" };
        switch (r.Policy)
        {
            case "first": return (a, 0);
            case "last": return (a, n - 1);
            case "previous": return f > 0 ? (a, f - 1) : null;
            default:
                int other = r.Animation == null ? a : Enumerable.Range(0, source.AnimationCount).FirstOrDefault(i => source.AnimationName(i).Equals(r.Animation, StringComparison.OrdinalIgnoreCase), -1);
                if (other < 0) { problem = $"the reference animation '{r.Animation}' no longer exists"; return null; }
                if (r.Frame >= source.FrameCount(other)) { problem = $"the reference frame {r.Frame + 1} of '{source.AnimationName(other)}' no longer exists"; return null; }
                if (r.Fingerprint != null && DiagnosticCatalog.FrameFingerprint(source, other, r.Frame) != r.Fingerprint)
                { problem = $"frame {r.Frame + 1} of '{source.AnimationName(other)}' changed since it was chosen as the reference (frames replaced, reordered or edited); confirm the reference again"; return null; }
                return (other, r.Frame);
        }
    }

    static void RegionRule(DiagnosticRequest request, Func<string, bool> on, (RegionExpectationData Data, CanvasMask Mask, string Name) e, int a, int f, int n, string name, List<DiagnosticIssue> issues)
    {
        string rule = RegionRule(e.Data.Mode); if (!on(rule)) return; var source = request.Source;
        var reference = ResolveReference(source, e.Data.Reference ?? (e.Data.Mode == "reference" ? null : new() { Policy = "first" }), a, f, n, out var problem);
        if (problem != null) { if (f == request.Targets.Where(t => t.Animation == a).Min(t => t.Frame)) issues.Add(ConfigIssue(rule, a, name, $"Region '{e.Name}': {problem}.", e.Data.RegionId)); return; }
        if (reference is not { } r || r == (a, f)) return;
        var refCanvas = source.Render(r.Animation, r.Frame).Raster; var current = source.Render(a, f).Raster;
        var options = new ComparisonOptions(e.Data.Mode == "silhouette" ? DifferenceKind.Alpha : DifferenceKind.Pixel, (int)e.Data.Tolerance);
        var analysis = ProjectRegionAnalysis.AnalyzeFrame(source, a, f, refCanvas, e.Mask, options);
        if (analysis.Review != RegionReview.Different) return;
        var comparison = FrameComparison.Compare(current, refCanvas, options, e.Mask);
        bool Relevant(PixelDifference d) => e.Data.Mode switch { "color" => d == PixelDifference.Changed, "silhouette" => d != PixelDifference.Changed, _ => true };
        var pixels = e.Mask.Pixels().Where(p => comparison[p] != PixelDifference.Same && Relevant(comparison[p])).ToList();
        if (pixels.Count <= e.Data.MaxChangedPixels || pixels.Count == 0) return;
        string refText = r.Animation == a ? $"frame {r.Frame + 1}" : $"{source.AnimationName(r.Animation)} frame {r.Frame + 1}";
        var (title, detail) = e.Data.Mode switch
        {
            "reference" => ("Reference mismatch", $"differs from the approved reference ({refText})"),
            "color" => ("Region color change", $"has {analysis.Changed:N0} recolored pixel(s) against {refText}"),
            "silhouette" => ("Region silhouette change", $"has {analysis.OnlyCurrent:N0} unexpected opaque and {analysis.OnlyReference:N0} unwanted transparent pixel(s) against {refText}"),
            _ => ("Static region inconsistency", $"is expected to stay static but differs from {refText}"),
        };
        var mask = MaskRuns.FromPixels(source.Width, pixels);
        issues.Add(new DiagnosticIssue(rule, title, $"Region '{e.Name}' {detail}: {pixels.Count:N0} px ({100.0 * pixels.Count / Math.Max(1, analysis.Considered):0.##} % of the region), bounds {RasterAnalysis.BoundsOf(pixels, source.Width)}."
                + (analysis.Risk != null ? $" Note: {analysis.Risk}." : "") + " The comparison is exact against the configured expectation.",
            IssueSeverity.Warning, IssueConfidence.Deterministic, IssueCategory.RegionConsistency,
            new(a, f) { AnimationName = name, Bounds = mask.Bounds, RegionId = e.Data.RegionId, RegionName = e.Name, ReferenceAnimation = r.Animation, ReferenceFrame = r.Frame },
            [new("changed pixels", pixels.Count, e.Data.MaxChangedPixels), new("changed %", Math.Round(100.0 * pixels.Count / Math.Max(1, analysis.Considered), 2), null, " %"), new("recolored", analysis.Changed),
             new("added (opaque only here)", analysis.OnlyCurrent), new("removed (transparent here)", analysis.OnlyReference), new("tolerance", e.Data.Tolerance)],
            mask, [RepairMethod.ReplaceFromReference]) { Headline = $"{e.Name} · {pixels.Count:N0} changed pixels", Fingerprint = DiagnosticIssue.HashPixels(current, mask) });
    }

    // ---------------------------------------------------------------------------------------------------------------- temporal
    static async Task Transient(DiagnosticRequest request, Func<string, bool> on, int a, string name, int[] centers, CanvasRaster before, CanvasRaster[] middle, CanvasRaster after,
        Dictionary<int, Facts> facts, CanvasMask? unstable, List<(RegionExpectationData Data, CanvasMask Mask, string Name)> expectations, List<DiagnosticIssue> issues, CancellationToken cancellation)
    {
        var profile = request.Profile; int w = request.Source.Width; int first = centers[0], last = centers[^1];
        if (centers.Any(c => !facts.ContainsKey(c))) return;
        int ticks = centers.Sum(c => facts[c].Details.DurationTicks); int visible = Math.Max(1, facts[first].Visible);
        var current = middle[0]; var extra = middle.Length > 1 ? middle[1..] : null;
        string frames = centers.Length == 1 ? $"frame {first + 1}" : $"frames {first + 1}–{last + 1}";
        foreach (var (rule, alpha) in new[] { ("temporal.pixel-flicker", false), ("temporal.contour-anomaly", true) })
        {
            if (!on(rule) || centers.Length > 1 && rule == "temporal.contour-anomaly") continue;
            if (ticks > profile.Setting(rule, "maxTicks")) continue;
            var (clusters, changed) = await Task.Run(() => ArtworkDetectors.Transient(before, current, after, alpha, (int)profile.Setting(rule, "maxCluster"), unstable, extra,
                alpha ? 0 : profile.Setting(rule, "minColorDistance")), cancellation);
            // A transient is judged only when the rest of the frame stays put: when more than motionShare of the visible pixels change, coherent
            // motion passes through (a gesture's turning point, a blink) and the clusters are not reported at all.
            double limit = Math.Max(64, profile.Setting(rule, "motionShare") * visible); if (changed > limit) continue;
            bool motion = changed > clusters.Sum(c => c.Pixels.Length) * 4;
            foreach (var c in clusters.OrderByDescending(c => c.Pixels.Length).Take(request.MaxPerRuleFrame))
            {
                var mask = MaskRuns.FromPixels(w, c.Pixels);
                string what = alpha ? (c.Added >= c.Removed ? $"a {c.Added} px protrusion" : $"a {c.Removed} px indentation") : $"{c.Pixels.Length} px change color";
                issues.Add(new(rule, alpha ? "Contour anomaly" : "Temporal pixel flicker",
                    $"In {frames} ({ticks * 10} ms) {what}, while frames {first} and {last + 2} agree there." + (motion ? $" Other pixels change in this frame too ({changed:N0} px in all), so this may belong to intended motion." : "")
                    + " Blinks, sparkles and other intended short events look the same; mark such regions as 'may change' in the profile.",
                    motion ? IssueSeverity.Info : IssueSeverity.Warning, motion ? IssueConfidence.Low : IssueConfidence.Medium, IssueCategory.Temporal,
                    new(a, first, centers.Length > 1 ? last : -1) { AnimationName = name, Bounds = c.Bounds, Frames = centers, ReferenceAnimation = a, ReferenceFrame = first - 1 },
                    [new("pixels", c.Pixels.Length, profile.Setting(rule, "maxCluster")), new("duration", ticks * 10, profile.Setting(rule, "maxTicks") * 10, " ms"), new("added", c.Added), new("removed", c.Removed), new("recolored", c.Recolored),
                     new("frame change (all pixels)", changed, Math.Round(limit))],
                    mask, [RepairMethod.ReplaceFromReference, RepairMethod.NearestNeighbor]) { Headline = $"{what} for {ticks * 10} ms", Fingerprint = DiagnosticIssue.HashPixels(current, mask) });
            }
        }
        // Region flicker: a stable region differs only in the transient frames.
        if (!on("region.flicker") || ticks > profile.Setting("region.flicker", "maxTicks")) return;
        int tolerance = (int)profile.Setting("region.flicker", "tolerance");
        foreach (var e in expectations.Where(e => Stable(e.Data.Mode)))
        {
            if (!FrameComparison.Compare(after, before, new(DifferenceKind.Pixel, tolerance), e.Mask).Identical) continue;
            var change = FrameComparison.Compare(current, before, new(DifferenceKind.Pixel, tolerance), e.Mask);
            if (change.Different < profile.Setting("region.flicker", "minPixels")) continue;
            var mask = MaskRuns.FromPixels(w, e.Mask.Pixels().Where(p => change[p] != PixelDifference.Same));
            issues.Add(new("region.flicker", "Region flicker", $"Region '{e.Name}' changes in {frames} ({ticks * 10} ms) and returns to its previous appearance in frame {last + 2}: {change.Different:N0} px.",
                IssueSeverity.Warning, IssueConfidence.High, IssueCategory.Temporal,
                new(a, first, centers.Length > 1 ? last : -1) { AnimationName = name, Bounds = change.Bounds, Frames = centers, RegionId = e.Data.RegionId, RegionName = e.Name, ReferenceAnimation = a, ReferenceFrame = first - 1 },
                [new("changed pixels", change.Different, profile.Setting("region.flicker", "minPixels")), new("duration", ticks * 10, profile.Setting("region.flicker", "maxTicks") * 10, " ms")],
                mask, [RepairMethod.ReplaceFromReference]) { Headline = $"{e.Name} · {change.Different:N0} px for {ticks * 10} ms", Fingerprint = DiagnosticIssue.HashPixels(current, mask) });
        }
    }

    static void Jitter(DiagnosticRequest request, Func<string, bool> on, int a, string name, int n, HashSet<int> targets, Dictionary<int, Facts> facts, string? regionId, List<DiagnosticIssue> issues)
    {
        var profile = request.Profile; bool region = regionId != null && facts.Values.All(f => f.Region is { Empty: false });
        FrameGeometry G(int f) => region ? facts[f].Region!.Value : facts[f].Whole;
        bool Has(int f) => facts.TryGetValue(f, out var x) && !(region ? x.Region is not { Empty: false } : x.Whole.Empty);
        foreach (int f in targets.Order())
        {
            if (!Has(f) || !Has(f - 1) || !Has(f + 1)) continue;
            var (p, c, nx) = (G(f - 1), G(f), G(f + 1)); bool hasP2 = Has(f - 2), hasN2 = Has(f + 2);
            if (on("temporal.position-jitter"))
            {
                double t = profile.Setting("temporal.position-jitter", "threshold");
                double dx = c.AnchorX - (p.AnchorX + nx.AnchorX) / 2, dy = c.Bottom - (p.Bottom + nx.Bottom) / 2;
                bool neighborsAgree = Math.Abs(p.AnchorX - nx.AnchorX) <= t / 2 && Math.Abs(p.Bottom - nx.Bottom) <= t / 2;
                bool stable = (!hasP2 || Math.Abs(G(f - 2).AnchorX - p.AnchorX) <= t / 2 && Math.Abs(G(f - 2).Bottom - p.Bottom) <= t / 2)
                    && (!hasN2 || Math.Abs(G(f + 2).AnchorX - nx.AnchorX) <= t / 2 && Math.Abs(G(f + 2).Bottom - nx.Bottom) <= t / 2);
                if (neighborsAgree && stable && (Math.Abs(dx) >= t || Math.Abs(dy) >= t))
                    issues.Add(new("temporal.position-jitter", "Position jitter",
                        $"Frame {f + 1} is displaced by {dx:+0.#;−0.#;0} px horizontally and {dy:+0.#;−0.#;0} px vertically while frames {f} and {f + 2} agree" + (region ? $" (measured on region '{request.Regions[regionId!].Name}')." : " (anchor = centroid of the lowest 15 % of the visible pixels; baseline = visible bottom).")
                        + " Jumps and walks with a consistent trajectory are not reported.",
                        IssueSeverity.Warning, region ? IssueConfidence.Medium : IssueConfidence.Low, IssueCategory.Temporal,
                        new(a, f) { AnimationName = name, RegionId = region ? regionId : null, Bounds = new((int)Math.Floor(c.AnchorX) - 4, (int)c.Bottom - 4, (int)Math.Floor(c.AnchorX) + 5, (int)c.Bottom + 1) },
                        [new("dx", Math.Round(dx, 1), t, " px"), new("dy", Math.Round(dy, 1), t, " px"), new("anchor X (prev/this/next)", Math.Round(c.AnchorX, 1)), new("previous anchor X", Math.Round(p.AnchorX, 1)), new("next anchor X", Math.Round(nx.AnchorX, 1)),
                         new("baseline (this)", c.Bottom), new("previous baseline", p.Bottom), new("next baseline", nx.Bottom)], null, [RepairMethod.Transform])
                    { Headline = $"dx {dx:+0.#;−0.#;0} · dy {dy:+0.#;−0.#;0} px", SuggestedOffset = ((int)Math.Round(-dx), (int)Math.Round(-dy)) });
            }
            if (on("temporal.scale-jitter"))
            {
                double t = profile.Setting("temporal.scale-jitter", "thresholdPercent") / 100, mean = (p.Height + nx.Height) / 2; if (mean <= 0) continue;
                double change = (c.Height - mean) / mean; bool agree = Math.Abs(p.Height - nx.Height) / mean <= t / 2;
                bool stable = (!hasP2 || Math.Abs(G(f - 2).Height - p.Height) / mean <= t / 2) && (!hasN2 || Math.Abs(G(f + 2).Height - nx.Height) / mean <= t / 2);
                if (agree && stable && Math.Abs(change) >= t)
                    issues.Add(new("temporal.scale-jitter", "Scale jitter",
                        $"Frame {f + 1}'s visible height is {c.Height:0} px against {p.Height:0}/{nx.Height:0} in the neighbors ({change * 100:+0.#;−0.#} %)" + (region ? $" in region '{request.Regions[regionId!].Name}'." : ".")
                        + " Raised arms, hats or props also change the whole-character height; prefer a stable region (profile rule setting).",
                        IssueSeverity.Warning, region ? IssueConfidence.Medium : IssueConfidence.Low, IssueCategory.Temporal,
                        new(a, f) { AnimationName = name, RegionId = region ? regionId : null, Bounds = new((int)(c.AnchorX - c.Width / 2), (int)c.Top, (int)(c.AnchorX + c.Width / 2), (int)c.Bottom) },
                        [new("height change", Math.Round(change * 100, 1), t * 100, " %"), new("height", c.Height, null, " px"), new("previous height", p.Height, null, " px"), new("next height", nx.Height, null, " px"), new("width", c.Width, null, " px")],
                        null, [RepairMethod.Transform]) { Headline = $"height {change * 100:+0.#;−0.#} %" });
            }
        }
    }

    static void Duplicates(int a, string name, HashSet<int> targets, Dictionary<int, Facts> facts, List<DiagnosticIssue> issues)
    {
        var frames = facts.Keys.Order().ToArray(); int i = 0;
        while (i < frames.Length)
        {
            int j = i; while (j + 1 < frames.Length && frames[j + 1] == frames[j] + 1 && facts[frames[j + 1]].Own && facts[frames[i]].Own && facts[frames[j + 1]].Hash == facts[frames[i]].Hash) j++;
            if (j > i && Enumerable.Range(frames[i], j - i + 1).Any(targets.Contains))
            {
                var run = Enumerable.Range(frames[i], j - i + 1).Select(f => facts[f]).ToArray();
                bool sameLayers = run.All(r => r.Details.LayerKey == run[0].Details.LayerKey), sameTiming = run.All(r => r.Details.DurationTicks == run[0].Details.DurationTicks);
                bool sounds = run.Any(r => r.Details.Sound.Length > 0), controls = run.Any(r => r.Details.Branches.Count > 0 || r.Details.ExitFrame != -2);
                issues.Add(new("temporal.duplicate-frames", "Duplicate frames",
                    $"Frames {frames[i] + 1}–{frames[j] + 1} show identical artwork ({(sameLayers ? "the same layer images and positions" : "different layer records with an identical result")}); durations {(sameTiming ? "are equal" : "differ (" + string.Join(", ", run.Select(r => r.Details.DurationTicks * 10 + " ms")) + ")")}"
                    + (sounds ? "; a frame plays a sound" : "") + (controls ? "; branches or exit routes are present" : "") + ". Repeated artwork is often intentional (timing, sound sync); nothing is merged or deleted.",
                    IssueSeverity.Info, IssueConfidence.Deterministic, IssueCategory.Temporal, new(a, frames[i], frames[j]) { AnimationName = name, Frames = run.Select(r => r.Frame).ToArray() },
                    [new("frames", run.Length), new("same layer records", sameLayers ? 1 : 0), new("same durations", sameTiming ? 1 : 0), new("with sound", run.Count(r => r.Details.Sound.Length > 0)), new("with controls", run.Count(r => r.Details.Branches.Count > 0 || r.Details.ExitFrame != -2))],
                    null, []) { Headline = $"{run.Length} identical frames" + (sameTiming ? "" : " · different timing") });
            }
            i = j + 1;
        }
    }

    // ---------------------------------------------------------------------------------------------------------------- sequences
    static void Sequence(DiagnosticRequest request, Func<string, bool> on, SequenceExpectationData s, int a, int n, string name, List<DiagnosticIssue> issues, CancellationToken cancellation)
    {
        var source = request.Source; string rule = s.Kind switch { "start-pose" => "pose.start", "loop" => "loop.seam", "transition" => "transition.continuity", _ => "pose.end" };
        if (!on(rule) || n == 0) return;
        CanvasMask? region = null; string regionText = "";
        if (s.RegionId != null)
        {
            if (!request.Regions.TryGetValue(s.RegionId, out var r)) { issues.Add(ConfigIssue(rule, a, name, $"Region '{s.RegionId}' no longer exists; the {s.Kind} expectation is not evaluated.", s.RegionId)); return; }
            region = r.Mask; regionText = $" in region '{r.Name}'";
        }
        var options = new ComparisonOptions(DifferenceKind.Pixel, (int)s.Tolerance);
        if (s.Kind == "loop")
        {
            int from = s.FromFrame < 0 ? 0 : Math.Min(s.FromFrame, n - 1), to = s.ToFrame < 0 ? n - 1 : Math.Min(s.ToFrame, n - 1); if (to <= from) return;
            var adjacent = new List<double>(); CanvasRaster? previous = null;
            for (int f = from; f <= to; f++) { cancellation.ThrowIfCancellationRequested(); var r = source.Render(a, f).Raster; if (previous != null) adjacent.Add(FrameComparison.Compare(r, previous, options, region).Different); previous = r; }
            var seam = FrameComparison.Compare(source.Render(a, from).Raster, source.Render(a, to).Raster, options, region);
            if (seam.Different <= s.MaxChangedPixels) return;
            double median = RasterAnalysis.Median(adjacent.ToArray()), factor = request.Profile.Setting("loop.seam", "seamFactor"); bool visible = seam.Different > factor * Math.Max(1, median);
            bool controls = Enumerable.Range(from, to - from + 1).Any(f => source.Details(a, f).Branches.Count > 0 || source.Details(a, f).ExitFrame != -2);
            issues.Add(new(rule, visible ? "Loop seam discontinuity" : "Loop endpoints differ",
                $"The last ({to + 1}) and first ({from + 1}) frames of the loop differ by {seam.Different:N0} px{regionText}; ordinary adjacent frames differ by {median:0} px (median)."
                + (visible ? " The seam change is much larger than the ordinary motion: a visible jump is likely." : " This is comparable to ordinary motion, so a smooth loop is still possible; identical endpoints are not required.")
                + " Evaluated in source-frame order" + (controls ? "; branches or exit routes in this range can create other playback paths that are not simulated." : "."),
                visible ? IssueSeverity.Warning : IssueSeverity.Info, visible ? IssueConfidence.Medium : IssueConfidence.Deterministic, IssueCategory.Continuity,
                new(a, to) { AnimationName = name, Bounds = seam.Bounds, RegionId = s.RegionId, ReferenceAnimation = a, ReferenceFrame = from },
                [new("seam pixels", seam.Different, s.MaxChangedPixels), new("median adjacent change", Math.Round(median)), new("seam factor", Math.Round(seam.Different / Math.Max(1, median), 1), factor)],
                MaskRuns.FromPixels(source.Width, Enumerable.Range(0, seam.Width * seam.Height).Where(p => seam[p] != PixelDifference.Same)), [RepairMethod.ReplaceFromReference])
            { Headline = $"seam {seam.Different:N0} px vs {median:0} px typical" });
            return;
        }
        int frame = s.Kind == "start-pose" ? 0 : s.Kind == "transition" && s.FromFrame >= 0 ? Math.Min(s.FromFrame, n - 1) : n - 1;
        var target = s.Target ?? new FrameReferenceData { Policy = "frame", Animation = s.Animation, Frame = 0 };
        if (s.Kind == "transition" && target.Animation == null) { issues.Add(ConfigIssue(rule, a, name, "The transition has no following animation.")); return; }
        var resolved = ResolveReference(source, target, a, frame, n, out var problem);
        if (resolved is not { } t) { issues.Add(ConfigIssue(rule, a, name, $"The {s.Kind} target cannot be used: {problem ?? "not found"}.")); return; }
        var result = FrameComparison.Compare(source.Render(a, frame).Raster, source.Render(t.Animation, t.Frame).Raster, options, region);
        if (result.Different <= s.MaxChangedPixels) return;
        string other = $"{source.AnimationName(t.Animation)} frame {t.Frame + 1}";
        var (title, text) = s.Kind switch
        {
            "start-pose" => ("Start pose mismatch", $"Frame 1 should start in the pose of {other}"),
            "transition" => ("Transition discontinuity", $"Frame {frame + 1} should continue into {other} (source order; the runtime return path is not simulated)"),
            _ => ("End pose mismatch", $"The last frame ({frame + 1}) should return to the pose of {other}"),
        };
        issues.Add(new(rule, title, $"{text}{regionText}, but {result.Different:N0} px differ ({result.Percentage:0.##} %, bounds {result.Bounds}).", IssueSeverity.Warning, IssueConfidence.Deterministic, IssueCategory.Continuity,
            new(a, frame) { AnimationName = name, Bounds = result.Bounds, RegionId = s.RegionId, ReferenceAnimation = t.Animation, ReferenceFrame = t.Frame },
            [new("changed pixels", result.Different, s.MaxChangedPixels), new("silhouette added", result.OnlyCurrent), new("silhouette removed", result.OnlyReference), new("tolerance", s.Tolerance)],
            MaskRuns.FromPixels(source.Width, Enumerable.Range(0, result.Width * result.Height).Where(p => result[p] != PixelDifference.Same)), [RepairMethod.ReplaceFromReference, RepairMethod.Transform])
        { Headline = $"{result.Different:N0} px differ from {other}" });
    }

    /// <summary>Transition suggestions derived from the ACS return metadata (return type 0: after A the runtime returns to B): A's last frame →
    /// B's first frame. Only unambiguous names are suggested; nothing is inferred from animation names.</summary>
    public static IReadOnlyList<SequenceExpectationData> SuggestTransitions(IFrameCanvasSource source)
    {
        var result = new List<SequenceExpectationData>();
        for (int a = 0; a < source.AnimationCount; a++)
        {
            if (source.ReturnAnimation(a) is not { } target) continue;
            var matches = Enumerable.Range(0, source.AnimationCount).Where(i => source.AnimationName(i).Equals(target, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (matches.Length != 1 || matches[0] == a || source.FrameCount(matches[0]) == 0) continue;
            result.Add(new() { Kind = "transition", Animation = source.AnimationName(a), Target = new() { Policy = "frame", Animation = source.AnimationName(matches[0]), Frame = 0, Fingerprint = DiagnosticCatalog.FrameFingerprint(source, matches[0], 0) } });
        }
        return result;
    }
}
