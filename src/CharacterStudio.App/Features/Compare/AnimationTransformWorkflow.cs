using System.Globalization;
using System.Windows.Threading;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App;

public enum TransformScope { CurrentFrame, SelectedFrames, FrameRange, Animation, SelectedAnimations, Character }
public enum TransformOrigin { CanvasCenter, CharacterAnchor, ReferenceAnchor, Custom }
public enum TransformAlignment { CenterHorizontally, CenterVertically, Left, Right, Top, Bottom, ReferenceCenter, ReferenceBaseline, MatchReferenceHeight, MatchReferenceWidth, Anchor, Baseline }
/// <summary>B3: for several animations, apply one identical transform, or measure each animation separately for the chosen alignment.</summary>
public enum TransformAnimationPolicy { IdenticalTransform, MeasuredPerAnimation }
/// <summary>Direct-manipulation handles of the Transform tab (B1).</summary>
public enum TransformHandle { None, Move, ScaleTopLeft, ScaleTopRight, ScaleBottomLeft, ScaleBottomRight, Pivot }

/// <summary>A guide drawn over the canvas while a transform is previewed (canvas pixels).</summary>
public sealed record CanvasGuide(BoundsRect Rect, string Kind);

/// <summary>
/// A2 Animation Transform as the integrated Transform tab (B1). While the tab is open, the canvas shows the transformed current frame
/// (computed by <see cref="ProjectAnimationTransform.PreviewFrame"/>, the same pixels Apply commits) against the original frame or the
/// reference, with guides for the measured, transformed and reference bounds, the pivot and the anchor/baseline, and handles to move,
/// scale and re-pivot directly. Canvas gestures change the same values as the numeric fields, in character-canvas coordinates, and one
/// transform is always computed for the whole scope. Nothing changes until Apply, which commits the scope as one Undo step.
/// </summary>
public sealed partial class MainWindowViewModel
{
    bool transformActive, transformSuspended, transformMirrorX, transformMirrorY, transformCompareOriginal = true, transformUseSelection;
    double transformScale = 100;
    int transformOffsetX, transformOffsetY, transformRangeFrom = 1, transformRangeTo = 1, transformMeasureFrame = 1, anchorX, baselineY;
    double customOriginX, customOriginY;
    TransformScope transformScope = TransformScope.Animation;
    TransformOrigin transformOrigin = TransformOrigin.CharacterAnchor;
    TransformAnimationPolicy transformPolicy = TransformAnimationPolicy.IdenticalTransform;
    ScaleMethod transformMethod = ScaleMethod.Nearest;
    string transformReport = "", transformWarning = "", transformDetails = "";
    DispatcherTimer? transformReportTimer;
    IReadOnlyList<CanvasGuide> transformGuides = [];
    ProjectDocument? transformProject;
    // Per-animation recipe (MeasuredPerAnimation): the alignment chosen for each axis and for the scale.
    TransformAlignment? recipeX, recipeY, recipeScale;
    (TransformHandle Handle, double X, double Y, double Scale, int OffsetX, int OffsetY, TransformOrigin Origin, double OriginX, double OriginY)? transformGesture;
    bool applyingTransformRecipe;

    /// <summary>Asks the user to confirm a risky apply (clipping) or a destructive choice. Set by the window; tests may replace it.</summary>
    public Func<string, Task<bool>>? ConfirmPrompt { get; set; }
    public RelayCommand TransformAnimationCommand { get; private set; } = null!;

    public static IReadOnlyList<ChoiceOption<TransformScope>> TransformScopeOptions { get; } =
    [
        new(TransformScope.CurrentFrame, "Current frame"), new(TransformScope.SelectedFrames, "Selected frames"), new(TransformScope.FrameRange, "Frame range"), new(TransformScope.Animation, "Entire animation"),
        new(TransformScope.SelectedAnimations, "Selected animations"), new(TransformScope.Character, "Entire character"),
    ];
    public static IReadOnlyList<ChoiceOption<TransformOrigin>> TransformOriginOptions { get; } =
        [new(TransformOrigin.CanvasCenter, "Canvas center"), new(TransformOrigin.CharacterAnchor, "Character anchor (bottom center)"), new(TransformOrigin.ReferenceAnchor, "Reference anchor"), new(TransformOrigin.Custom, "Custom pivot")];
    public static IReadOnlyList<ChoiceOption<ScaleMethod>> TransformMethodOptions { get; } = [new(ScaleMethod.Nearest, "Nearest neighbor"), new(ScaleMethod.Smooth, "Smooth (keep outline)")];
    public static IReadOnlyList<ChoiceOption<TransformAnimationPolicy>> TransformPolicyOptions { get; } =
        [new(TransformAnimationPolicy.IdenticalTransform, "One identical transform"), new(TransformAnimationPolicy.MeasuredPerAnimation, "Measure each animation")];

    public bool IsTransformActive => transformActive;
    public TransformScope TransformScope { get => transformScope; set { if (Set(ref transformScope, value)) { Changed(nameof(IsTransformRange)); Changed(nameof(IsTransformMultiAnimation)); TransformChanged(); } } }
    public bool IsTransformRange => transformScope == TransformScope.FrameRange;
    public bool IsTransformMultiAnimation => transformScope is TransformScope.SelectedAnimations or TransformScope.Character;
    /// <summary>Several animations: one identical transform for all, or each animation measured separately for the chosen alignment.
    /// The meaning never changes silently: it is this explicit choice, shown next to the scope.</summary>
    public TransformAnimationPolicy TransformPolicy { get => transformPolicy; set { if (Set(ref transformPolicy, value)) { if (value == TransformAnimationPolicy.IdenticalTransform) ClearRecipe(); Changed(nameof(TransformRecipeText)); TransformChanged(); } } }
    bool PerAnimation => IsTransformMultiAnimation && transformPolicy == TransformAnimationPolicy.MeasuredPerAnimation;
    public string TransformRecipeText => !PerAnimation ? "" : recipeX == null && recipeY == null && recipeScale == null ? "Per animation: choose an alignment"
        : "Per animation: " + string.Join(", ", new[] { recipeScale is { } s ? "scale ← " + s : null, recipeX is { } x ? "X ← " + x : null, recipeY is { } y ? "Y ← " + y : null }.Where(t => t != null));
    public double TransformScale { get => transformScale; set { if (double.IsFinite(value) && Set(ref transformScale, Math.Clamp(Math.Round(value, 2), CanvasTransform.MinScale * 100, CanvasTransform.MaxScale * 100))) { if (!applyingTransformRecipe) recipeScale = null; TransformChanged(); } } }
    public int TransformOffsetX { get => transformOffsetX; set { if (Set(ref transformOffsetX, Math.Clamp(value, -4096, 4096))) { if (!applyingTransformRecipe) recipeX = null; TransformChanged(); } } }
    public int TransformOffsetY { get => transformOffsetY; set { if (Set(ref transformOffsetY, Math.Clamp(value, -4096, 4096))) { if (!applyingTransformRecipe) recipeY = null; TransformChanged(); } } }
    public bool TransformMirrorX { get => transformMirrorX; set { if (Set(ref transformMirrorX, value)) TransformChanged(); } }
    public bool TransformMirrorY { get => transformMirrorY; set { if (Set(ref transformMirrorY, value)) TransformChanged(); } }
    public ScaleMethod TransformMethod { get => transformMethod; set { if (Set(ref transformMethod, value)) TransformChanged(); } }
    public TransformOrigin TransformOrigin { get => transformOrigin; set { if (Set(ref transformOrigin, value)) { Changed(nameof(IsCustomOrigin)); TransformChanged(); } } }
    public bool IsCustomOrigin => transformOrigin == TransformOrigin.Custom;
    public double CustomOriginX { get => customOriginX; set { if (double.IsFinite(value) && Set(ref customOriginX, Math.Round(value, 1))) TransformChanged(); } }
    public double CustomOriginY { get => customOriginY; set { if (double.IsFinite(value) && Set(ref customOriginY, Math.Round(value, 1))) TransformChanged(); } }
    /// <summary>One-based inclusive frame range for <see cref="TransformScope.FrameRange"/>.</summary>
    public int TransformRangeFrom { get => transformRangeFrom; set { if (Set(ref transformRangeFrom, Math.Max(1, value))) TransformChanged(); } }
    public int TransformRangeTo { get => transformRangeTo; set { if (Set(ref transformRangeTo, Math.Max(1, value))) TransformChanged(); } }
    /// <summary>One-based frame whose geometry is measured for alignment (not necessarily the first frame).</summary>
    public int TransformMeasureFrame { get => transformMeasureFrame; set { if (Set(ref transformMeasureFrame, Math.Clamp(value, 1, Math.Max(1, FrameRows.Length)))) TransformChanged(); } }
    /// <summary>Measure only inside the selection rectangle, so props, shadows, hats or effects can be excluded.</summary>
    public bool TransformUseSelection { get => transformUseSelection; set { if (Set(ref transformUseSelection, value)) TransformChanged(); } }
    public int AnchorX { get => anchorX; set { if (Set(ref anchorX, value)) TransformChanged(); } }
    public int BaselineY { get => baselineY; set { if (Set(ref baselineY, value)) TransformChanged(); } }
    /// <summary>True: compare the transformed frame with the untransformed frame; false: with the comparison reference.</summary>
    public bool TransformCompareOriginal { get => transformCompareOriginal; set { if (Set(ref transformCompareOriginal, value)) { Changed(nameof(TransformCompareReference)); RefreshComparison(true); } } }
    public bool TransformCompareReference { get => !transformCompareOriginal; set => TransformCompareOriginal = !value; }
    /// <summary>Compact one-line report (affected frames and layers); the full text is in <see cref="TransformDetails"/>.</summary>
    public string TransformReport { get => transformReport; private set => Set(ref transformReport, value); }
    public string TransformWarning { get => transformWarning; private set { if (Set(ref transformWarning, value)) Changed(nameof(HasTransformWarning)); } }
    public bool HasTransformWarning => transformWarning.Length > 0;
    public string TransformDetails { get => transformDetails; private set => Set(ref transformDetails, value); }
    public bool HasPendingTransform => (transformActive || transformSuspended) && !IsIdentityValues;
    bool IsIdentityValues => transformScale == 100 && transformOffsetX == 0 && transformOffsetY == 0 && !transformMirrorX && !transformMirrorY;
    public string TransformOriginText => CurrentTransform() is { } t ? string.Create(CultureInfo.InvariantCulture, $"pivot {t.OriginX + t.OffsetX:0.#}, {t.OriginY + t.OffsetY:0.#}") : "";
    public IReadOnlyList<CanvasGuide> TransformGuides { get => transformGuides; private set => Set(ref transformGuides, value); }
    public RelayCommand ApplyTransformCommand { get; private set; } = null!;
    public RelayCommand ResetTransformCommand { get; private set; } = null!;
    public RelayCommand CancelTransformCommand { get; private set; } = null!;
    public RelayCommand<TransformAlignment> AlignTransformCommand { get; private set; } = null!;

    void InitializeAnimationTransform()
    {
        // Every command that opens Transform Animation activates the Edit workspace and its Transform tab.
        TransformAnimationCommand = new(() => BeginTransform(), () => CanAuthorFrames && FrameRows.Length > 0);
        ApplyTransformCommand = new(() => EditorTask = ApplyTransformAsync(), () => transformActive && CanAuthorFrames);
        ResetTransformCommand = new(ResetTransform, () => transformActive);
        CancelTransformCommand = new(CancelTransform, () => transformActive);
        AlignTransformCommand = new(a => AlignTransform(a), _ => transformActive);
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(CanAuthorFrames) or nameof(FrameRows)) { TransformAnimationCommand.Refresh(); ApplyTransformCommand.Refresh(); }
            if (transformActive && e.PropertyName is nameof(FrameRows) && transformRangeTo != FrameRows.Length)
            {
                // Another animation (or a changed frame count): the range and measurement frame follow it.
                transformRangeFrom = 1; transformRangeTo = Math.Max(1, FrameRows.Length); transformMeasureFrame = Math.Clamp(transformMeasureFrame, 1, Math.Max(1, FrameRows.Length));
                Changed(nameof(TransformRangeFrom)); Changed(nameof(TransformRangeTo)); Changed(nameof(TransformMeasureFrame));
            }
            if (transformActive && e.PropertyName is nameof(SelectedFrameIndex) or nameof(SelectedAnimationIndex) or nameof(TimelineSelection) or nameof(FrameRows)) TransformChanged();
            if ((transformActive || transformSuspended) && e.PropertyName is nameof(LoadedCharacter) or nameof(IsProject) && document?.Project == null) EndTransform();
        };
    }

    /// <summary>Opens the Transform tab of the Edit workspace and starts (or resumes) the transform session for the selected animation.</summary>
    public bool BeginTransform()
    {
        if (!CanAuthorFrames || document?.Project == null) { StructureStatus = StructureAuthoringHint; return false; }
        if (!editWorkspace) EditMode = true;
        if (!editWorkspace) return false;
        if (editTab != EditTab.Transform) EditTab = EditTab.Transform;
        if (!transformActive) StartTransformSession();
        return transformActive;
    }

    /// <summary>Starts the session. Values of a suspended, unapplied transform of the same project are resumed, never applied.</summary>
    bool StartTransformSession()
    {
        if (!CanAuthorFrames || document?.Project is not { } project) { StructureStatus = StructureAuthoringHint; return false; }
        var m = project.Model.Metadata; bool resume = transformSuspended && ReferenceEquals(transformProject, project);
        transformActive = true; transformSuspended = false; transformProject = project;
        if (!resume)
        {
            transformScale = 100; transformOffsetX = transformOffsetY = 0; transformMirrorX = transformMirrorY = false; ClearRecipe();
            transformRangeFrom = 1; transformRangeTo = FrameRows.Length; transformMeasureFrame = Math.Max(1, selectedFrame + 1);
            customOriginX = m.Width / 2.0; customOriginY = m.Height / 2.0;
            var measured = MeasuredBounds(); anchorX = measured.IsEmpty ? m.Width / 2 : (measured.Left + measured.Right) / 2; baselineY = measured.IsEmpty ? m.Height : measured.Bottom;
        }
        foreach (var name in new[] { nameof(TransformScale), nameof(TransformOffsetX), nameof(TransformOffsetY), nameof(TransformMirrorX), nameof(TransformMirrorY), nameof(TransformRangeFrom),
            nameof(TransformRangeTo), nameof(TransformMeasureFrame), nameof(CustomOriginX), nameof(CustomOriginY), nameof(AnchorX), nameof(BaselineY), nameof(IsTransformActive), nameof(TransformRecipeText) }) Changed(name);
        if (compareView is not (CompareView.OnionSkin or CompareView.PixelDifference or CompareView.AlphaDifference or CompareView.SideBySide)) CompareView = CompareView.OnionSkin;
        RefreshTransformCommands(); TransformChanged(); RefreshRepairCommands();
        if (resume && !IsIdentityValues) StructureStatus = "Resumed the unapplied transform.";
        return true;
    }

    /// <summary>Leaving the Transform tab: the preview stops, the values stay unapplied for later. Nothing is committed.</summary>
    void SuspendTransform()
    {
        if (!transformActive) return;
        CancelTransformGesture();
        transformActive = false; transformSuspended = true; transformReportTimer?.Stop(); TransformGuides = []; TransformReport = ""; TransformWarning = ""; TransformDetails = "";
        Changed(nameof(IsTransformActive)); Changed(nameof(HasPendingTransform)); RefreshTransformCommands(); RefreshRepairCommands();
        if (!IsIdentityValues) StructureStatus = "The transform was not applied. Open the Transform tab to apply or reset it.";
    }

    /// <summary>Ends the session and forgets its values (project closed).</summary>
    public void EndTransform()
    {
        if (!transformActive && !transformSuspended) return;
        transformActive = false; transformSuspended = false; transformReportTimer?.Stop(); TransformGuides = []; TransformReport = ""; TransformWarning = ""; TransformDetails = "";
        Changed(nameof(IsTransformActive)); Changed(nameof(HasPendingTransform)); RefreshTransformCommands(); RefreshComparison(true);
    }

    /// <summary>Cancel: discards the unapplied transform and returns to the Compare tab.</summary>
    void CancelTransform()
    {
        ResetTransform(); StructureStatus = "Transform cancelled; nothing was applied.";
        if (editTab == EditTab.Transform) EditTab = EditTab.Compare;
    }

    void RefreshTransformCommands() { ApplyTransformCommand.Refresh(); ResetTransformCommand.Refresh(); CancelTransformCommand.Refresh(); AlignTransformCommand.Refresh(); }

    void ResetTransform()
    {
        transformScale = 100; transformOffsetX = transformOffsetY = 0; transformMirrorX = transformMirrorY = false; ClearRecipe();
        foreach (var name in new[] { nameof(TransformScale), nameof(TransformOffsetX), nameof(TransformOffsetY), nameof(TransformMirrorX), nameof(TransformMirrorY) }) Changed(name);
        TransformChanged();
    }

    void ClearRecipe() { recipeX = recipeY = recipeScale = null; Changed(nameof(TransformRecipeText)); }

    /// <summary>The transform as configured for the shown animation, or null when no session is active.</summary>
    public CanvasTransform? CurrentTransform() => transformActive ? TransformFor(selectedIndex) : null;

    /// <summary>The transform of one animation: identical for every animation, or (per-animation policy) the recipe applied to that
    /// animation's own measurement frame. Axes without a recipe keep the numeric values.</summary>
    CanvasTransform? TransformFor(int animation)
    {
        if (document?.Project is not { } project) return null;
        var m = project.Model.Metadata; var measured = MeasuredBounds(animation); var reference = ReferenceBounds();
        double scale = transformScale / 100; int dx = transformOffsetX, dy = transformOffsetY;
        if (PerAnimation && animation != selectedIndex && !measured.IsEmpty)
        {
            var (s, x, y) = ComputeAlignment(measured, reference, m, recipeScale, recipeX, recipeY, scale, dx, dy, animation); scale = s; dx = x; dy = y;
        }
        (double X, double Y) origin = OriginFor(measured, reference, m);
        return new(scale, transformMirrorX, transformMirrorY, origin.X, origin.Y, dx, dy, transformMethod);
    }

    (double X, double Y) OriginFor(BoundsRect measured, BoundsRect reference, ProjectMetadata m) => transformOrigin switch
    {
        TransformOrigin.CanvasCenter => (m.Width / 2.0, m.Height / 2.0),
        TransformOrigin.CharacterAnchor when !measured.IsEmpty => ((measured.Left + measured.Right) / 2.0, measured.Bottom),
        TransformOrigin.ReferenceAnchor when !reference.IsEmpty => ((reference.Left + reference.Right) / 2.0, reference.Bottom),
        TransformOrigin.Custom => (customOriginX, customOriginY),
        _ => (m.Width / 2.0, m.Height / 2.0),
    };

    BoundsRect? MeasurementRect => transformUseSelection && Selection is { } s ? s.Bounds : null;

    /// <summary>Visible bounds of the measurement frame (optionally only inside the selection rectangle).</summary>
    public BoundsRect MeasuredBounds() => MeasuredBounds(selectedIndex);

    BoundsRect MeasuredBounds(int animation)
    {
        int frames = CanvasSource is { } s && (uint)animation < (uint)s.AnimationCount ? s.FrameCount(animation) : 0; if (frames == 0) return BoundsRect.Empty;
        return FrameCanvasOf(animation, Math.Clamp(transformMeasureFrame - 1, 0, frames - 1))?.Raster is { } r ? ProjectAnimationTransform.Measure(r, MeasurementRect) : BoundsRect.Empty;
    }

    /// <summary>Visible bounds of the comparison reference (frame or approved external artwork) inside the same measurement rectangle,
    /// or the whole reference when nothing of it is inside that rectangle.</summary>
    public BoundsRect ReferenceBounds()
    {
        var reference = ReferenceCanvas();
        if (reference == null) return BoundsRect.Empty;
        // The measurement rectangle excludes props from both sides; a reference with nothing inside it is measured whole.
        var inside = ProjectAnimationTransform.Measure(reference, MeasurementRect);
        return inside.IsEmpty ? ProjectAnimationTransform.Measure(reference) : inside;
    }

    /// <summary>Target frames of the session's scope; multi-animation scopes span the chosen animations or the whole character.</summary>
    public IReadOnlyList<(int Animation, int Frame)> TransformTargets()
    {
        if (transformScope is TransformScope.SelectedAnimations or TransformScope.Character) return ScopeAnimationFrames(transformScope == TransformScope.Character).ToArray();
        int count = FrameRows.Length; if (count == 0 || selectedIndex < 0) return [];
        IEnumerable<int> frames = transformScope switch
        {
            TransformScope.CurrentFrame => [Math.Max(0, selectedFrame)],
            TransformScope.SelectedFrames => TimelineSelection.Length > 0 ? TimelineSelection : [Math.Max(0, selectedFrame)],
            TransformScope.FrameRange => Enumerable.Range(Math.Min(transformRangeFrom, transformRangeTo) - 1, Math.Abs(transformRangeTo - transformRangeFrom) + 1).Where(f => f >= 0 && f < count),
            _ => Enumerable.Range(0, count),
        };
        return frames.Distinct().Order().Select(f => (selectedIndex, f)).ToArray();
    }

    /// <summary>Applies one alignment operation by changing the offsets (and the scale for the match operations). With the per-animation
    /// policy the operation is also recorded, so every other animation is aligned from its own measurement.</summary>
    public bool AlignTransform(TransformAlignment alignment)
    {
        if (!transformActive || document?.Project is not { } project) return false;
        var m = project.Model.Metadata; var measured = MeasuredBounds(); var reference = ReferenceBounds();
        if (measured.IsEmpty) { StructureStatus = "The measurement frame has no visible pixels in the measurement area."; return false; }
        bool needsReference = alignment is TransformAlignment.ReferenceCenter or TransformAlignment.ReferenceBaseline or TransformAlignment.MatchReferenceHeight or TransformAlignment.MatchReferenceWidth;
        if (needsReference && reference.IsEmpty) { StructureStatus = "Choose a comparison reference (frame or PNG) to align to."; return false; }
        TransformAlignment? scaleOp = alignment is TransformAlignment.MatchReferenceHeight or TransformAlignment.MatchReferenceWidth ? alignment : null;
        TransformAlignment? xOp = alignment is TransformAlignment.CenterHorizontally or TransformAlignment.Left or TransformAlignment.Right or TransformAlignment.ReferenceCenter or TransformAlignment.Anchor ? alignment : null;
        TransformAlignment? yOp = alignment is TransformAlignment.CenterVertically or TransformAlignment.Top or TransformAlignment.Bottom or TransformAlignment.ReferenceCenter or TransformAlignment.ReferenceBaseline or TransformAlignment.Anchor or TransformAlignment.Baseline ? alignment : null;
        var (s, x, y) = ComputeAlignment(measured, reference, m, scaleOp, xOp, yOp, transformScale / 100, transformOffsetX, transformOffsetY, selectedIndex);
        applyingTransformRecipe = true;
        try { TransformScale = s * 100; TransformOffsetX = x; TransformOffsetY = y; }
        finally { applyingTransformRecipe = false; }
        if (PerAnimation) { if (scaleOp != null) recipeScale = scaleOp; if (xOp != null) recipeX = xOp; if (yOp != null) recipeY = yOp; Changed(nameof(TransformRecipeText)); TransformChanged(); }
        return true;
    }

    /// <summary>The scale and offsets that perform the given alignments for one measured frame (the math of the A2 alignment buttons).</summary>
    (double Scale, int X, int Y) ComputeAlignment(BoundsRect measured, BoundsRect reference, ProjectMetadata m, TransformAlignment? scaleOp, TransformAlignment? xOp, TransformAlignment? yOp,
        double scale, int offsetX, int offsetY, int animation)
    {
        if (scaleOp != null && !reference.IsEmpty)
            scale = Math.Clamp(scaleOp == TransformAlignment.MatchReferenceHeight ? (double)reference.Height / measured.Height : (double)reference.Width / measured.Width, CanvasTransform.MinScale, CanvasTransform.MaxScale);
        var origin = OriginFor(measured, reference, m);
        var b = new CanvasTransform(scale, transformMirrorX, transformMirrorY, origin.X, origin.Y).MapRect(measured);
        double cx = (b.Left + b.Right) / 2.0, cy = (b.Top + b.Bottom) / 2.0;
        static int Round(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);
        int x = xOp switch
        {
            TransformAlignment.CenterHorizontally => Round(m.Width / 2.0 - cx), TransformAlignment.Left => -b.Left, TransformAlignment.Right => m.Width - b.Right,
            TransformAlignment.ReferenceCenter when !reference.IsEmpty => Round((reference.Left + reference.Right) / 2.0 - cx), TransformAlignment.Anchor => Round(anchorX - cx), _ => offsetX,
        };
        int y = yOp switch
        {
            TransformAlignment.CenterVertically => Round(m.Height / 2.0 - cy), TransformAlignment.Top => -b.Top, TransformAlignment.Bottom => m.Height - b.Bottom,
            TransformAlignment.ReferenceCenter when !reference.IsEmpty => Round((reference.Top + reference.Bottom) / 2.0 - cy), TransformAlignment.ReferenceBaseline when !reference.IsEmpty => reference.Bottom - b.Bottom,
            TransformAlignment.Anchor or TransformAlignment.Baseline => baselineY - b.Bottom, _ => offsetY,
        };
        return (scale, x, y);
    }

    void TransformChanged()
    {
        if (!transformActive) { Changed(nameof(HasPendingTransform)); return; }
        Changed(nameof(TransformOriginText)); Changed(nameof(HasPendingTransform)); UpdateTransformGuides(); RefreshComparison(true);
        TransformReport = "Calculating…"; TransformWarning = "";
        transformReportTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => { transformReportTimer!.Stop(); UpdateTransformReport(); }, Dispatcher.CurrentDispatcher);
        transformReportTimer.Stop(); transformReportTimer.Start();
    }

    /// <summary>The plan for the whole scope: one transform for one animation; for several animations, one transform per animation
    /// (identical, or measured per animation), merged into one plan that commits as one Undo step.</summary>
    (CanvasEditPlan Plan, TransformReport Report) PlanTransform(ProjectCanvasRenderer renderer)
    {
        var targets = TransformTargets(); if (targets.Count == 0) throw new ArgumentException("Choose at least one frame to transform.");
        var groups = targets.GroupBy(t => t.Animation).ToArray();
        if (groups.Length == 1 || !PerAnimation) return ProjectAnimationTransform.Plan(renderer, targets, TransformFor(selectedIndex)!);
        var plan = new CanvasEditPlan(); int frames = 0, layers = 0, mouths = 0, shared = 0, clippedFrames = 0; long clipped = 0; var sides = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var group in groups)
        {
            var (part, report) = ProjectAnimationTransform.Plan(renderer, group.ToArray(), TransformFor(group.Key)!);
            plan.Layers.AddRange(part.Layers); plan.Mouths.AddRange(part.Mouths);
            frames += report.Frames; layers += report.Layers; mouths += report.MouthOverlays; shared += report.SharedImages; clippedFrames += report.ClippedFrames; clipped += report.ClippedPixels;
            foreach (var side in report.ClippedSides.Split(", ", StringSplitOptions.RemoveEmptyEntries)) sides.Add(side);
        }
        return (plan, new(frames, layers, mouths, shared, clippedFrames, clipped, string.Join(", ", sides), renderer.Document.DescribeCanvasEdit(plan)));
    }

    /// <summary>Plans the whole scope now (the tab shows it after a short pause in typing). Returns the report, or null when the plan is refused.</summary>
    public TransformReport? UpdateTransformReport()
    {
        if (CurrentTransform() is not { } t || CanvasRenderer is not { } renderer) return null;
        try
        {
            var (_, report) = PlanTransform(renderer);
            int animations = TransformTargets().Select(x => x.Animation).Distinct().Count();
            TransformReport = (t.IsIdentity && !PerAnimation ? "No change · " : "") + (animations > 1 ? $"{animations} animations · " : "") + $"{report.Frames} frame(s) · {report.Layers} layer(s)"
                + (report.MouthOverlays > 0 ? $" · {report.MouthOverlays} mouth" : "") + (report.ClippedFrames > 0 ? " · ⚠ clipping" : "");
            TransformDetails = report.ToString() + (t.IsTranslationOnly && !PerAnimation ? " · layer offsets only, no resampling" : " · " + report.Summary) + (PerAnimation ? "\n" + TransformRecipeText : "");
            TransformWarning = report.ClippedFrames > 0 ? $"{report.ClippedPixels:N0} pixels would fall outside the {renderer.Width}×{renderer.Height} canvas ({report.ClippedSides}). They stay in the images but are not shown." : "";
            return report;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or InvalidOperationException) { TransformReport = "Cannot transform: " + ex.Message; TransformDetails = TransformReport; TransformWarning = ""; return null; }
    }

    void UpdateTransformGuides()
    {
        if (CurrentTransform() is not { } t) { TransformGuides = []; return; }
        var guides = new List<CanvasGuide>(); var measured = MeasuredBounds(); var reference = ReferenceBounds();
        if (!measured.IsEmpty) { guides.Add(new(measured, "measured")); guides.Add(new(t.MapRect(measured), "transformed")); }
        if (!reference.IsEmpty) guides.Add(new(reference, "reference"));
        if (MeasurementRect is { } area) guides.Add(new(area, "measurement"));
        // The pivot is drawn where it is on the transformed artwork: the origin plus the offset.
        double px = t.OriginX + t.OffsetX, py = t.OriginY + t.OffsetY;
        guides.Add(new(new((int)Math.Floor(px), (int)Math.Floor(py), (int)Math.Floor(px) + 1, (int)Math.Floor(py) + 1), "origin"));
        guides.Add(new(new(anchorX, baselineY, anchorX + 1, baselineY + 1), "anchor"));
        TransformGuides = guides;
    }

    /// <summary>The pivot point on the canvas (origin plus offset), or null without a session.</summary>
    public (double X, double Y)? TransformPivot => CurrentTransform() is { } t ? (t.OriginX + t.OffsetX, t.OriginY + t.OffsetY) : null;
    /// <summary>The transformed bounds of the measurement frame (the handle rectangle), or empty.</summary>
    public BoundsRect TransformedBounds => CurrentTransform() is { } t && MeasuredBounds() is { IsEmpty: false } m ? t.MapRect(m) : BoundsRect.Empty;

    // ---- Direct manipulation (canvas coordinates; numeric values stay synchronized because gestures set the same properties) ----

    public TransformHandle HitTestTransform(double x, double y, double tolerance)
    {
        if (!transformActive || TransformPivot is not { } pivot) return TransformHandle.None;
        if (Math.Abs(x - pivot.X) <= tolerance && Math.Abs(y - pivot.Y) <= tolerance) return TransformHandle.Pivot;
        var b = TransformedBounds;
        return HitTestBox(b, x, y, tolerance, false) switch
        {
            SelectionHandle.TopLeft => TransformHandle.ScaleTopLeft, SelectionHandle.TopRight => TransformHandle.ScaleTopRight,
            SelectionHandle.BottomLeft => TransformHandle.ScaleBottomLeft, SelectionHandle.BottomRight => TransformHandle.ScaleBottomRight,
            SelectionHandle.Move => TransformHandle.Move, _ => TransformHandle.None,
        };
    }

    public bool BeginTransformGesture(TransformHandle handle, double x, double y)
    {
        if (!transformActive || handle == TransformHandle.None || CurrentTransform() is not { } t) return false;
        transformGesture = (handle, x, y, transformScale, transformOffsetX, transformOffsetY, transformOrigin, t.OriginX, t.OriginY); return true;
    }

    public void UpdateTransformGesture(double x, double y)
    {
        if (transformGesture is not { } g) return;
        switch (g.Handle)
        {
            case TransformHandle.Move:
                TransformOffsetX = g.OffsetX + (int)Math.Round(x - g.X, MidpointRounding.AwayFromZero); TransformOffsetY = g.OffsetY + (int)Math.Round(y - g.Y, MidpointRounding.AwayFromZero); break;
            case TransformHandle.Pivot:
            {
                // The shown pivot (origin + offset) follows the pointer while the artwork stays put: with s·p + (1 − s)·O + offset fixed,
                // the origin moves by Δ/s and the offset by Δ(1 − 1/s), rounded to whole pixels (at most ½ px of artwork shift).
                double s = g.Scale / 100, dx = x - g.X, dy = y - g.Y;
                if (transformOrigin != TransformOrigin.Custom) { transformOrigin = TransformOrigin.Custom; Changed(nameof(TransformOrigin)); Changed(nameof(IsCustomOrigin)); }
                customOriginX = Math.Round(g.OriginX + dx / s, 1); customOriginY = Math.Round(g.OriginY + dy / s, 1); Changed(nameof(CustomOriginX)); Changed(nameof(CustomOriginY));
                applyingTransformRecipe = true;
                try
                {
                    TransformOffsetX = g.OffsetX + (int)Math.Round(dx * (1 - 1 / s), MidpointRounding.AwayFromZero);
                    TransformOffsetY = g.OffsetY + (int)Math.Round(dy * (1 - 1 / s), MidpointRounding.AwayFromZero);
                }
                finally { applyingTransformRecipe = false; }
                TransformChanged(); break;
            }
            default:
            {
                // Proportional scale about the pivot: the corner follows the pointer projected onto the pivot→corner diagonal.
                double fx = g.OriginX + g.OffsetX, fy = g.OriginY + g.OffsetY, vx = g.X - fx, vy = g.Y - fy, length = vx * vx + vy * vy;
                if (length < 1e-6) return;
                double factor = ((x - fx) * vx + (y - fy) * vy) / length;
                TransformScale = Math.Clamp(g.Scale * factor, CanvasTransform.MinScale * 100, CanvasTransform.MaxScale * 100); break;
            }
        }
    }

    public void EndTransformGesture() { transformGesture = null; }

    /// <summary>Restores the values from before the drag (Esc during a drag).</summary>
    public void CancelTransformGesture()
    {
        if (transformGesture is not { } g) return;
        transformGesture = null; transformScale = g.Scale; transformOffsetX = g.OffsetX; transformOffsetY = g.OffsetY;
        if (transformOrigin != g.Origin) { transformOrigin = g.Origin; Changed(nameof(TransformOrigin)); Changed(nameof(IsCustomOrigin)); }
        if (g.Origin == TransformOrigin.Custom) { customOriginX = g.OriginX; customOriginY = g.OriginY; Changed(nameof(CustomOriginX)); Changed(nameof(CustomOriginY)); }
        foreach (var name in new[] { nameof(TransformScale), nameof(TransformOffsetX), nameof(TransformOffsetY) }) Changed(name);
        TransformChanged();
    }

    /// <summary>Esc in the Transform tab: cancels the drag, or (without a drag) resets the unapplied transform.</summary>
    public void EscapeTransform()
    {
        if (transformGesture != null) { CancelTransformGesture(); return; }
        if (transformActive && !IsIdentityValues) { ResetTransform(); StructureStatus = "Unapplied transform reset."; }
    }

    /// <summary>The transformed preview of the current frame, or null when no session is active or the frame is outside the scope.</summary>
    CanvasRaster? TransformPreview(FrameCanvas current)
    {
        if (CurrentTransform() is not { } t || CanvasRenderer is not { } renderer || !TransformTargets().Contains((current.Animation, current.Frame))) return null;
        try { return ProjectAnimationTransform.PreviewFrame(renderer, current.Animation, current.Frame, t); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { TransformReport = "Cannot preview: " + ex.Message; return null; }
    }

    public async Task<bool> ApplyTransformAsync()
    {
        if (CurrentTransform() is not { } t || CanvasRenderer is not { } renderer) return false;
        var targets = TransformTargets();
        (CanvasEditPlan Plan, TransformReport Report) planned;
        try { planned = PlanTransform(renderer); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or InvalidOperationException) { StructureStatus = "Cannot transform: " + ex.Message; return false; }
        if (t.IsIdentity && !PerAnimation) { StructureStatus = "No change: the transform is the identity."; return false; }
        int animations = targets.Select(x => x.Animation).Distinct().Count();
        if (animations > 1 && ConfirmPrompt != null && !await ConfirmPrompt($"Transform {targets.Count} frames in {animations} animations ({(PerAnimation ? "each animation measured separately: " + TransformRecipeText : "one identical transform")})?\n\nThis is one Undo step."))
        { StructureStatus = "Transform not applied."; return false; }
        if (planned.Report.ClippedFrames > 0 && ConfirmPrompt != null
            && !await ConfirmPrompt($"{planned.Report.ClippedPixels:N0} pixels in {planned.Report.ClippedFrames} frame(s) would fall outside the canvas ({planned.Report.ClippedSides}).\n\nThey stay in the images (moving the animation back restores them) but are not shown. Apply anyway?"))
        { StructureStatus = "Transform not applied."; return false; }
        int animation = animations == 1 ? targets[0].Animation : -1;
        string label = $"Transform animation ({targets.Count} frame{(targets.Count == 1 ? "" : "s")}" + (animations > 1 ? $", {animations} animations)" : ")");
        try
        {
            bool done = await ApplyStructureAsync((p, h, before) => p.ApplyCanvasEdit(h, planned.Plan, label, animation, before, before).HasChanges, (_, before) => before, true, label);
            // The applied transform is now part of the frames: the session returns to the identity so Apply cannot repeat it by accident.
            if (done) { ResetTransform(); StructureStatus = $"{label} applied: {planned.Report.Summary}."; }
            return done;
        }
        catch (Exception ex) when (IsExpected(ex) || ex is InvalidOperationException) { StructureStatus = ex.Message; return false; }
    }
}
