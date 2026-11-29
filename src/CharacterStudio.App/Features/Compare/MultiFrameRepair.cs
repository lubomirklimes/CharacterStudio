using System.ComponentModel;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App;

public enum RepairScope { CurrentFrame, NextFrame, PreviousFrame, FollowingFrames, PrecedingFrames, SelectedFrames, FrameRange, Animation, SelectedAnimations, Character }

/// <summary>Review category of a bulk row: nothing to do, a candidate for the operation, or not supported.</summary>
public enum BulkRowCategory { NoChange, Candidate, Unsupported }

/// <summary>One frame in a bulk review (the user can exclude it). Used by the A4 region repair, B4 repair propagation, B5 color replacement
/// and A6 diagnostic repairs: every kind shows the frame, its status, the exact proposed change, shared-image use and warnings.</summary>
public sealed class BulkRepairRow : INotifyPropertyChanged
{
    bool include;
    readonly string status, difference, silhouette, warning; readonly bool risky; readonly BulkRowCategory category; readonly RegionAnalysis? analysis;
    public BulkRepairRow(RegionAnalysis analysis, RepairProposal? proposal, bool include, bool expectedStatic, string animationName = "")
    {
        this.analysis = analysis; Proposal = proposal; this.include = include; AnimationName = animationName; Animation = analysis.Animation; Frame = analysis.Frame;
        status = analysis.Review switch { RegionReview.Identical => "Matches", RegionReview.Unsupported => "Not comparable", _ => expectedStatic ? "Static-region inconsistency" : "Different" };
        difference = analysis.Review == RegionReview.Different ? $"{analysis.Different:N0} px · {analysis.Percentage:0.#} %" : "";
        silhouette = analysis.OnlyCurrent + analysis.OnlyReference > 0 ? $"+{analysis.OnlyCurrent:N0} / −{analysis.OnlyReference:N0}" : "";
        warning = analysis.Risk ?? analysis.Limitation ?? analysis.Note ?? ""; risky = analysis.Risk != null;
        category = analysis.Review switch { RegionReview.Identical => BulkRowCategory.NoChange, RegionReview.Unsupported => BulkRowCategory.Unsupported, _ => BulkRowCategory.Candidate };
    }

    /// <summary>A row of another bulk operation (repair propagation, color replacement, diagnostic repair).</summary>
    public BulkRepairRow(int animation, int frame, string animationName, RepairProposal? proposal, bool include, BulkRowCategory category, string status, string difference,
        string warning = "", bool risky = false, string silhouette = "")
    {
        Animation = animation; Frame = frame; AnimationName = animationName; Proposal = proposal; this.include = include; this.category = category;
        this.status = status; this.difference = difference; this.warning = warning; this.risky = risky; this.silhouette = silhouette;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    /// <summary>The A4 region analysis of the frame (A4 rows only; see <see cref="HasAnalysis"/>).</summary>
    public RegionAnalysis Analysis => analysis ?? throw new InvalidOperationException("This review row has no region analysis.");
    public bool HasAnalysis => analysis != null;
    public RepairProposal? Proposal { get; }
    /// <summary>B4: the transfer result of a propagated repair (null otherwise).</summary>
    public PatchProposal? Patch { get; init; }
    public int Animation { get; }
    public int Frame { get; }
    public BulkRowCategory Category => category;
    /// <summary>Animation of the frame (results are grouped by animation).</summary>
    public string AnimationName { get; }
    public int Number => Frame + 1;
    public bool CanInclude => Proposal is { IsApplicable: true };
    public bool Include { get => include && CanInclude; set { if (include == value) return; include = value; PropertyChanged?.Invoke(this, new(nameof(Include))); } }
    public string Status => status;
    public string Difference => difference;
    public string Silhouette => silhouette;
    public string Repair => Proposal == null ? "" : Proposal.Refusal ?? (Proposal.ChangedPixels == 0 ? "no change" : $"{Proposal.ChangedPixels:N0} px on layer {Proposal.TargetLayer + 1}"
        + (Proposal.UnresolvedPixels > 0 ? $", {Proposal.UnresolvedPixels:N0} px still covered" : "") + (Proposal.ExpandsImage ? ", image grows" : ""));
    public string Shared => Proposal is { TargetImageUses: > 1 } p ? $"image used {p.TargetImageUses}×" : "";
    public string Warning => warning;
    public bool IsRisky => risky;
}

/// <summary>A bulk review other than the A4 region repair: the dialog's title, summary lines and the commit of the included rows.</summary>
public sealed record BulkReview(string Title, string Header, string Detail, Func<IReadOnlyList<BulkRepairRow>, Task<bool>> Apply, string ApplyLabel = "Apply to selected",
    string RiskyLabel = "Skip risky frames", string RiskyToolTip = "Exclude the highlighted frames");

/// <summary>
/// A4 Multi-Frame Repair, extended in B3 to several animations. The same selection, reference and A3 repair settings are reused across
/// frames: analysis of the region in every target frame (results shown on the timeline of the shown animation and grouped by animation in
/// the review), sequential review (Apply &amp; Next, Skip &amp; Next, Next Different Frame — which continues into the next animation of the
/// scope), and a reviewed bulk repair committed as ONE Undo step. Results are keyed by (animation, frame) and invalidated whenever their
/// inputs change. A difference is not a defect: differences, review candidates and declared static-region inconsistencies stay distinct.
/// </summary>
public sealed partial class MainWindowViewModel
{
    RepairScope repairScope = RepairScope.Animation;
    int repairRangeFrom = 1, repairRangeTo = 1;
    bool regionIsStatic;
    readonly Dictionary<(int Animation, int Frame), RegionAnalysis> analysis = [];
    readonly HashSet<(int Animation, int Frame)> repairedFrames = [], skippedFrames = [], bulkTargets = [];
    readonly List<(int Animation, int Frame)> analysisOrder = [];
    bool committingRepair;
    long analysisRevision = -1;
    string analysisSummary = "";
    CancellationTokenSource? analysisWork;

    public static IReadOnlyList<ChoiceOption<RepairScope>> RepairScopeOptions { get; } =
    [
        new(RepairScope.CurrentFrame, "Current frame"), new(RepairScope.NextFrame, "Next frame"), new(RepairScope.PreviousFrame, "Previous frame"),
        new(RepairScope.FollowingFrames, "All following frames"), new(RepairScope.PrecedingFrames, "All preceding frames"), new(RepairScope.SelectedFrames, "Selected frames"),
        new(RepairScope.FrameRange, "Frame range"), new(RepairScope.Animation, "Entire animation"), new(RepairScope.SelectedAnimations, "Selected animations"), new(RepairScope.Character, "Entire character"),
    ];
    public RepairScope RepairScope { get => repairScope; set { if (Set(ref repairScope, value)) { Changed(nameof(IsRepairRange)); Changed(nameof(IsRepairMultiAnimation)); RefreshMultiFrameCommands(); } } }
    public bool IsRepairRange => repairScope == RepairScope.FrameRange;
    public bool IsRepairMultiAnimation => repairScope is RepairScope.SelectedAnimations or RepairScope.Character;
    public int RepairRangeFrom { get => repairRangeFrom; set => Set(ref repairRangeFrom, Math.Max(1, value)); }
    public int RepairRangeTo { get => repairRangeTo; set => Set(ref repairRangeTo, Math.Max(1, value)); }
    /// <summary>The user states the region should not change between frames, so differences are reported as static-region inconsistencies.</summary>
    public bool RegionIsStatic { get => regionIsStatic; set { if (Set(ref regionIsStatic, value)) UpdateReviewMarkers(); } }
    public string AnalysisSummary { get => analysisSummary; private set => Set(ref analysisSummary, value); }
    public bool IsAnalyzing => analysisWork != null;
    public bool HasAnalysis => analysis.Count > 0;
    /// <summary>Analysis of a frame of the shown animation, or null.</summary>
    public RegionAnalysis? AnalysisOf(int frame) => analysis.GetValueOrDefault((selectedIndex, frame));
    /// <summary>Analysis of any (animation, frame), or null.</summary>
    public RegionAnalysis? AnalysisOf(int animation, int frame) => analysis.GetValueOrDefault((animation, frame));
    /// <summary>Analysis results grouped by animation name, in scope order (for reports and the review dialog).</summary>
    public IReadOnlyList<(string Animation, IReadOnlyList<RegionAnalysis> Frames)> AnalysisByAnimation() => analysisOrder.Where(analysis.ContainsKey).GroupBy(k => k.Animation)
        .Select(g => (CanvasSource?.AnimationName(g.Key) ?? $"#{g.Key}", (IReadOnlyList<RegionAnalysis>)g.Select(k => analysis[k]).ToArray())).ToArray();

    public RelayCommand AnalyzeRegionCommand { get; private set; } = null!;
    public RelayCommand CancelAnalysisCommand { get; private set; } = null!;
    public RelayCommand NextDifferentCommand { get; private set; } = null!;
    public RelayCommand PreviousDifferentCommand { get; private set; } = null!;
    public RelayCommand ApplyCurrentRepairCommand { get; private set; } = null!;
    public RelayCommand ApplyAndNextCommand { get; private set; } = null!;
    public RelayCommand ApplyAndPreviousCommand { get; private set; } = null!;
    public RelayCommand SkipAndNextCommand { get; private set; } = null!;
    public RelayCommand ReviewBulkRepairCommand { get; private set; } = null!;
    /// <summary>Raised with the prepared rows; the window shows the review dialog.</summary>
    public event Action<IReadOnlyList<BulkRepairRow>>? BulkRepairReviewRequested;
    /// <summary>Raised for the other bulk reviews (B4 propagation, B5 color replacement, A6 diagnostic repairs) with their own summary and commit.</summary>
    public event Action<BulkReview, IReadOnlyList<BulkRepairRow>>? BulkReviewRequested;
    /// <summary>Shows a bulk review (tests may handle the event instead of a dialog).</summary>
    internal void RequestBulkReview(BulkReview review, IReadOnlyList<BulkRepairRow> rows) => BulkReviewRequested?.Invoke(review, rows);

    void InitializeMultiFrameRepair()
    {
        AnalyzeRegionCommand = new(() => EditorTask = AnalyzeRegionAsync(), () => CanAnalyze && !IsAnalyzing);
        CancelAnalysisCommand = new(() => analysisWork?.Cancel(), () => IsAnalyzing);
        NextDifferentCommand = new(() => EditorTask = GoToDifferentAsync(1), () => HasAnalysis && NextDifferent(1) != null);
        PreviousDifferentCommand = new(() => EditorTask = GoToDifferentAsync(-1), () => HasAnalysis && NextDifferent(-1) != null);
        ApplyCurrentRepairCommand = new(() => EditorTask = ApplyAndMoveAsync(0), () => CanRepairHere);
        ApplyAndNextCommand = new(() => EditorTask = ApplyAndMoveAsync(1), () => CanRepairHere);
        ApplyAndPreviousCommand = new(() => EditorTask = ApplyAndMoveAsync(-1), () => CanRepairHere);
        SkipAndNextCommand = new(() => EditorTask = SkipAndNextAsync(), () => editWorkspace && selectedFrame >= 0 && (selectedFrame < FrameRows.Length - 1 || NextDifferent(1) != null));
        ReviewBulkRepairCommand = new(() => { var rows = PrepareBulkRepair(); if (rows != null) BulkRepairReviewRequested?.Invoke(rows); }, () => CanRepair && HasSelection && HasReference && !IsAnalyzing);
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(FrameRows)) { repairRangeTo = Math.Max(1, FrameRows.Length); Changed(nameof(RepairRangeTo)); UpdateReviewMarkers(); }
            if (e.PropertyName is nameof(SelectedFrameIndex) or nameof(FrameRows)) RefreshMultiFrameCommands();
            if (e.PropertyName is nameof(DifferenceTolerance) or nameof(CompareView)) InvalidateAnalysis();
            // Any other edit of the frames (pixels, layers, structure, Undo/Redo) makes the analysis stale.
            if (e.PropertyName is nameof(FrameRows) or nameof(CurrentImage) && !committingRepair && analysis.Count > 0 && (history?.Revision ?? -1) != analysisRevision) InvalidateAnalysis();
            if (e.PropertyName is nameof(ReferenceText) && analysis.Count > 0 && analysisReference != ReferenceIdentity()) InvalidateAnalysis();
        };
    }

    bool CanAnalyze => editWorkspace && CanCompare && !IsInspectionOnly && HasSelection && HasReference && selectedIndex >= 0;
    bool CanRepairHere => CanRepair && HasSelection && HasReference && !IsAnalyzing;

    void RefreshMultiFrameCommands()
    {
        foreach (var c in new[] { AnalyzeRegionCommand, CancelAnalysisCommand, NextDifferentCommand, PreviousDifferentCommand, ApplyCurrentRepairCommand, ApplyAndNextCommand, ApplyAndPreviousCommand, SkipAndNextCommand, ReviewBulkRepairCommand }) c?.Refresh();
        Changed(nameof(IsAnalyzing)); Changed(nameof(HasAnalysis));
    }

    string analysisReference = "";
    string ReferenceIdentity() => referenceChoice + "|" + ResolveReference() + "|" + externalReferencePath + "|" + externalPlacement + "|" + externalScale + "|" + externalX + "|" + externalY;

    /// <summary>Frames of the shown animation in a single-animation repair scope.</summary>
    public IReadOnlyList<int> RepairTargets(RepairScope scope) => RepairTargetPairs(scope).Where(t => t.Animation == selectedIndex).Select(t => t.Frame).ToArray();

    /// <summary>(animation, frame) targets of a repair scope; multi-animation scopes span the chosen animations or the whole character.
    /// The reference frame itself is never a target.</summary>
    public IReadOnlyList<(int Animation, int Frame)> RepairTargetPairs(RepairScope scope)
    {
        int count = FrameRows.Length, current = Math.Max(0, selectedFrame); if (selectedIndex < 0) return [];
        IEnumerable<(int, int)> pairs;
        if (scope is RepairScope.SelectedAnimations or RepairScope.Character) pairs = ScopeAnimationFrames(scope == RepairScope.Character);
        else
        {
            if (count == 0) return [];
            IEnumerable<int> frames = scope switch
            {
                RepairScope.CurrentFrame => [current],
                RepairScope.NextFrame => current + 1 < count ? [current + 1] : [],
                RepairScope.PreviousFrame => current > 0 ? [current - 1] : [],
                RepairScope.FollowingFrames => Enumerable.Range(current + 1, count - current - 1),
                RepairScope.PrecedingFrames => Enumerable.Range(0, current),
                RepairScope.SelectedFrames => TimelineSelection.Length > 0 ? TimelineSelection : [current],
                RepairScope.FrameRange => Enumerable.Range(Math.Min(repairRangeFrom, repairRangeTo) - 1, Math.Abs(repairRangeTo - repairRangeFrom) + 1).Where(f => f >= 0 && f < count),
                _ => Enumerable.Range(0, count),
            };
            pairs = frames.Distinct().Order().Select(f => (selectedIndex, f));
        }
        var reference = referenceChoice == ReferenceChoice.External ? null : ResolveReference();
        return pairs.Where(p => reference is not { } r || r != p).Distinct().ToArray();
    }

    ComparisonOptions AnalysisOptions => new(compareView == CompareView.IndexDifference ? DifferenceKind.PaletteIndex : compareView == CompareView.AlphaDifference ? DifferenceKind.Alpha : DifferenceKind.Pixel,
        compareView is CompareView.IndexDifference or CompareView.AlphaDifference ? 0 : differenceTolerance);

    /// <summary>Multi-animation work compares every animation with ONE locked reference; a relative reference would change per frame.</summary>
    bool RequireLockedReference(RepairScope scope)
    {
        if (scope is not (RepairScope.SelectedAnimations or RepairScope.Character) || referenceChoice is ReferenceChoice.Frame or ReferenceChoice.External) return true;
        StructureStatus = "Lock a reference frame (or load a reference PNG) before analyzing or repairing several animations."; return false;
    }

    /// <summary>Analyzes the selected region in every frame of the repair scope (the entire animation when the scope is a single frame).
    /// Frames are composited one at a time and not retained; the analysis can be cancelled and reports progress.</summary>
    public async Task AnalyzeRegionAsync()
    {
        if (!CanAnalyze || Selection is not { } region || ReferenceCanvas() is not { } reference || CanvasRenderer is not { } renderer) { StructureStatus = "Select a region and a reference in the Edit workspace first."; return; }
        var scope = repairScope is RepairScope.CurrentFrame or RepairScope.NextFrame or RepairScope.PreviousFrame ? RepairScope.Animation : repairScope;
        if (!RequireLockedReference(scope)) return;
        var targets = RepairTargetPairs(scope); var mask = region.Clone(); int animation = selectedIndex; var options = AnalysisOptions;
        analysisWork?.Cancel(); var work = analysisWork = new CancellationTokenSource(); RefreshMultiFrameCommands();
        ClearAnalysis(); analysisRevision = history?.Revision ?? -1; analysisReference = ReferenceIdentity(); analysisOrder.AddRange(targets);
        var started = System.Diagnostics.Stopwatch.StartNew(); int done = 0;
        try
        {
            await ProjectRegionAnalysis.AnalyzeAsync(renderer, targets, reference, mask, options, async r =>
            {
                analysis[(r.Animation, r.Frame)] = r; if (r.Animation == selectedIndex) UpdateReviewMarker(r.Frame);
                // Keep the window responsive on long scopes: yield to input and rendering every few frames.
                if (++done % 8 == 0) { AnalysisSummary = $"Analyzing… {done}/{targets.Count}"; await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background); }
                if (!ReferenceEquals(document?.Project, renderer.Document) || selectedIndex != animation) work.Cancel();
            }, work.Token);
            AnalysisSummary = DescribeAnalysis(started.ElapsedMilliseconds);
            StructureStatus = AnalysisSummary;
        }
        catch (OperationCanceledException) { ClearAnalysis(); AnalysisSummary = "Analysis cancelled."; StructureStatus = AnalysisSummary; }
        finally { if (ReferenceEquals(analysisWork, work)) analysisWork = null; work.Dispose(); RefreshMultiFrameCommands(); }
    }

    string DescribeAnalysis(long milliseconds)
    {
        int different = analysis.Values.Count(a => a.Review == RegionReview.Different), unsupported = analysis.Values.Count(a => a.Review == RegionReview.Unsupported);
        int animations = analysis.Keys.Select(k => k.Animation).Distinct().Count(), risky = analysis.Values.Count(a => a.Risk != null);
        string label = regionIsStatic ? "static-region inconsistencies" : "differ";
        return (animations > 1 ? $"{animations} animations · " : "") + $"{analysis.Count} frames analyzed in {milliseconds} ms: {analysis.Count - different - unsupported} match, {different} {label}"
            + (unsupported > 0 ? $", {unsupported} not comparable" : "") + (risky > 0 ? $" ({risky} risky)" : "")
            + (animations > 1 ? " · " + string.Join(", ", AnalysisByAnimation().Where(g => g.Frames.Any(a => a.Review == RegionReview.Different)).Select(g => $"{g.Animation} {g.Frames.Count(a => a.Review == RegionReview.Different)}")) : "");
    }

    /// <summary>Differing frames not yet repaired, in scope order.</summary>
    List<(int Animation, int Frame)> DifferentFrames() => analysisOrder.Where(k => analysis.TryGetValue(k, out var a) && a.Review == RegionReview.Different && !repairedFrames.Contains(k)).ToList();

    (int Animation, int Frame)? NextDifferent(int direction)
    {
        var frames = DifferentFrames(); if (frames.Count == 0) return null;
        // Position of the shown frame in scope order (animation order, then frame).
        int Compare((int A, int F) k) => k.A != selectedIndex ? analysisOrder.FindIndex(x => x.Animation == k.A).CompareTo(analysisOrder.FindIndex(x => x.Animation == selectedIndex)) : k.F.CompareTo(selectedFrame);
        bool known = analysisOrder.Any(k => k.Animation == selectedIndex);
        if (!known) return direction > 0 ? frames[0] : frames[^1];
        return direction > 0 ? frames.Cast<(int, int)?>().FirstOrDefault(k => Compare(k!.Value) > 0) : frames.Cast<(int, int)?>().LastOrDefault(k => Compare(k!.Value) < 0);
    }

    /// <summary>Moves to the next/previous differing frame of the shown animation (same-animation navigation; see <see cref="GoToDifferentAsync"/>).</summary>
    public bool GoToDifferent(int direction)
    {
        if (NextDifferent(direction) is not { } next || next.Animation != selectedIndex) { StructureStatus = direction > 0 ? "No later differing frame in this animation." : "No earlier differing frame in this animation."; return false; }
        SelectedFrameIndex = next.Frame; return true;
    }

    /// <summary>Moves to the next/previous differing frame, continuing into the next animation of the scope.</summary>
    public async Task<bool> GoToDifferentAsync(int direction)
    {
        if (NextDifferent(direction) is not { } next) { StructureStatus = direction > 0 ? "No later differing frame." : "No earlier differing frame."; return false; }
        await NavigateToFrameAsync(next.Animation, next.Frame); return true;
    }

    /// <summary>Shows (animation, frame), switching the animation first when needed.</summary>
    public async Task NavigateToFrameAsync(int animation, int frame)
    {
        if (animation != selectedIndex) { Animations.SelectedAnimationIndex = animation; if (selectedIndex != animation) SelectedAnimationIndex = animation; await SelectionTask; }
        if ((uint)frame < (uint)FrameRows.Length) SelectedFrameIndex = frame;
        UpdateReviewMarkers();
    }

    async Task SkipAndNextAsync()
    {
        if (selectedFrame < 0) return;
        skippedFrames.Add((selectedIndex, selectedFrame)); UpdateReviewMarker(selectedFrame);
        if (!await GoToDifferentAsync(1) && selectedFrame < FrameRows.Length - 1) SelectedFrameIndex = selectedFrame + 1;
    }

    /// <summary>Repairs the current frame (its own Undo step), then moves to the next/previous differing frame (direction ±1) or stays (0).</summary>
    public async Task<bool> ApplyAndMoveAsync(int direction)
    {
        if (!CanRepairHere || Selection is not { } region || RepairSource() is not { } source || CanvasRenderer is not { } renderer) return false;
        int frame = selectedFrame, animation = selectedIndex;
        var proposal = ProjectRegionRepair.Propose(renderer, animation, frame, source, region, CurrentRepairOptions());
        bool applied = false;
        if (proposal.IsApplicable) applied = await CommitRepairAsync([proposal], $"Repair region (frame {frame + 1})", operation: new(PatchOperationKind.CopyRegion, "Copy region", region.Clone(), proposal.TargetLayer, Source: source, Mode: repairMode, ExactAcrossLayers: exactAcrossLayers));
        else StructureStatus = $"Frame {frame + 1}: {proposal.Summary}";
        if (applied) { repairedFrames.Add((animation, frame)); skippedFrames.Remove((animation, frame)); ReanalyzeFrames([(animation, frame)]); }
        if (direction != 0 && !await GoToDifferentAsync(direction))
        {
            int next = frame + direction; if (next >= 0 && next < FrameRows.Length) SelectedFrameIndex = next;
        }
        return applied;
    }

    /// <summary>Builds the review rows for the repair scope: analysis plus the exact proposal for every target frame, grouped by animation.
    /// Frames are composited one at a time; only the proposals for differing frames are kept.</summary>
    public IReadOnlyList<BulkRepairRow>? PrepareBulkRepair()
    {
        if (!CanRepair || Selection is not { } region || RepairSource() is not { } source || ReferenceCanvas() is not { } reference || CanvasRenderer is not { } renderer)
        { StructureStatus = "Select a region and a reference in the Edit workspace first."; return null; }
        if (!RequireLockedReference(repairScope)) return null;
        var rows = new List<BulkRepairRow>(); var options = AnalysisOptions; var settings = CurrentRepairOptions();
        var targets = RepairTargetPairs(repairScope);
        ClearAnalysis(); analysisOrder.AddRange(targets); analysisRevision = history?.Revision ?? -1; analysisReference = ReferenceIdentity();
        foreach (var (a, f) in targets)
        {
            var result = ProjectRegionAnalysis.AnalyzeFrame(renderer, a, f, reference, region, options);
            var p = result.Review == RegionReview.Different ? ProjectRegionRepair.Propose(renderer, a, f, source, region, settings) : null;
            // Risky frames (different poses, moving content, incompatible geometry) are never preselected: the user includes them explicitly.
            var row = new BulkRepairRow(result, p, include: result.Review == RegionReview.Different && result.Risk == null, regionIsStatic, renderer.AnimationName(a)); rows.Add(row);
            analysis[(a, f)] = result; if (row.Include) bulkTargets.Add((a, f));
            row.PropertyChanged += (_, _) => { var k = (row.Animation, row.Frame); if (row.Include) bulkTargets.Add(k); else bulkTargets.Remove(k); if (k.Animation == selectedIndex) UpdateReviewMarker(k.Frame); };
        }
        UpdateReviewMarkers(); RefreshMultiFrameCommands(); AnalysisSummary = DescribeAnalysis(0).Replace(" in 0 ms", "");
        return rows;
    }

    /// <summary>Applies the included rows as ONE Undo step. Every proposal is validated together before anything changes; when the
    /// combined edit cannot be committed, nothing is changed.</summary>
    public async Task<bool> ApplyBulkRepairAsync(IReadOnlyList<BulkRepairRow> rows)
    {
        var chosen = rows.Where(r => r.Include && r.Proposal != null).Select(r => r.Proposal!).ToArray();
        if (chosen.Length == 0) { StructureStatus = "No frames selected for repair."; return false; }
        if ((history?.Revision ?? -1) != analysisRevision) { StructureStatus = "The project changed after the review was prepared; review again."; return false; }
        int animations = chosen.Select(p => p.Animation).Distinct().Count();
        bool done = await CommitRepairAsync(chosen, $"Repair region in {chosen.Length} frame{(chosen.Length == 1 ? "" : "s")}" + (animations > 1 ? $" of {animations} animations" : ""));
        bulkTargets.Clear();
        if (done) { foreach (var p in chosen) { repairedFrames.Add((p.Animation, p.Frame)); skippedFrames.Remove((p.Animation, p.Frame)); } ReanalyzeFrames(chosen.Select(p => (p.Animation, p.Frame))); }
        foreach (var r in rows.Where(r => !r.Include && r.HasAnalysis && r.Analysis.Review == RegionReview.Different)) skippedFrames.Add((r.Animation, r.Frame));
        UpdateReviewMarkers();
        return done;
    }

    /// <summary>Refreshes the analysis of frames that were just changed (the rest of the analysis stays valid: only these frames changed).</summary>
    void ReanalyzeFrames(IEnumerable<(int Animation, int Frame)> frames)
    {
        if (Selection is not { } region || ReferenceCanvas() is not { } reference || CanvasRenderer is not { } renderer) return;
        foreach (var k in frames) { analysis[k] = ProjectRegionAnalysis.AnalyzeFrame(renderer, k.Animation, k.Frame, reference, region, AnalysisOptions); if (k.Animation == selectedIndex) UpdateReviewMarker(k.Frame); }
        analysisRevision = history?.Revision ?? -1; RefreshMultiFrameCommands();
    }

    /// <summary>Analysis depends on the selection, reference, comparison settings and frame pixels; any change clears it (markers too).</summary>
    void InvalidateAnalysis()
    {
        if (analysis.Count == 0 && repairedFrames.Count == 0 && skippedFrames.Count == 0) return;
        ClearAnalysis(); AnalysisSummary = "Analysis cleared: the region, reference, comparison settings or frames changed.";
    }

    void ClearAnalysis()
    {
        analysis.Clear(); analysisOrder.Clear(); repairedFrames.Clear(); skippedFrames.Clear(); bulkTargets.Clear(); analysisRevision = -1;
        UpdateReviewMarkers(); RefreshMultiFrameCommands();
    }

    void UpdateReviewMarkers() { foreach (var row in FrameRows) UpdateReviewMarker(row.Index); }

    void UpdateReviewMarker(int frame)
    {
        if ((uint)frame >= (uint)FrameRows.Length) return;
        var review = FrameRows[frame].Review; var key = (selectedIndex, frame);
        if (!analysis.TryGetValue(key, out var a)) { review.Status = FrameReviewStatus.None; review.ToolTip = null; return; }
        review.Status = repairedFrames.Contains(key) ? FrameReviewStatus.Repaired : skippedFrames.Contains(key) ? FrameReviewStatus.Skipped
            : bulkTargets.Contains(key) ? FrameReviewStatus.Target : a.Review switch
        {
            RegionReview.Identical => FrameReviewStatus.Matching,
            RegionReview.Unsupported => FrameReviewStatus.Unsupported,
            _ => FrameReviewStatus.Different,
        };
        string status = review.Status switch { FrameReviewStatus.Repaired => "Repaired", FrameReviewStatus.Skipped => "Skipped", FrameReviewStatus.Target => "Selected repair target", _ => "" };
        review.ToolTip = $"Frame {frame + 1}: {a.Describe(regionIsStatic)}" + (status.Length > 0 ? $"\nStatus: {status}" : "")
            + (a.Review == RegionReview.Different ? "\nRepair: Apply & Next, or include it in a bulk repair." : "");
    }
}
