using System.Windows.Media.Imaging;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App;

/// <summary>
/// Color selection and replacement in the Tools tab. Select by Color (all matching pixels) and Magic Wand (matching pixels connected to
/// the clicked one, 4- or 8-connected) only change the SELECTION: they never touch artwork or history. Matching is by exact palette index
/// (duplicate colors stay distinct), exact RGB, similar color (Euclidean RGB distance up to the tolerance) or transparency (the actual
/// transparent index). The rule is evaluated on the visible frame or the selected layer, inside a limit: the whole canvas, the current
/// selection, or a named region preset (for example "Mouth"). Shift adds, Alt subtracts, Shift+Alt intersects, like the rectangle selection.
///
/// Replace Color evaluates the same rule independently in every frame of its scope (a rule, not the coordinates of the first frame) inside
/// the same limit, replaces matching pixels with an explicit/active palette index, the transparent index or the reference pixels, edits
/// each pixel in the layer that shows it (or only the selected layer), never changes the palette, previews the affected pixels, and commits
/// one frame (Apply) or a reviewed multi-frame set as one Undo step.
/// </summary>
public sealed partial class CharacterEditorViewModel
{
    ColorMatchMode colorMatchMode = ColorMatchMode.ExactIndex;
    double colorTolerance = 40;
    ColorSource colorSource = ColorSource.VisibleFrame;
    string colorLimit = "selection";
    bool wandEightConnected, showSelectionOutline = true, replaceOwnLayerOnly;
    ColorTarget replaceTarget = ColorTarget.Index;
    RepairScope replaceScope = RepairScope.CurrentFrame;
    ColorRule? colorRule; CanvasMask? colorRuleLimit; string colorRuleLimitName = ""; ColorSource colorRuleSource; int colorRuleLayer = -1;
    List<(double X, double Y)>? lasso;
    SelectionCombine lassoMode;

    public static IReadOnlyList<ChoiceOption<ColorMatchMode>> ColorMatchOptions { get; } =
        [new(ColorMatchMode.ExactIndex, "Exact index"), new(ColorMatchMode.ExactRgb, "Exact RGB"), new(ColorMatchMode.Similar, "Similar color"), new(ColorMatchMode.Transparent, "Transparent")];
    public static IReadOnlyList<ChoiceOption<ColorSource>> ColorSourceOptions { get; } = [new(ColorSource.VisibleFrame, "Visible frame"), new(ColorSource.SelectedLayer, "Selected layer")];
    public static IReadOnlyList<ChoiceOption<ColorTarget>> ReplaceTargetOptions { get; } =
        [new(ColorTarget.Index, "Active index"), new(ColorTarget.Transparent, "Transparent"), new(ColorTarget.Reference, "Reference pixels")];

    public ColorMatchMode ColorMatchMode { get => colorMatchMode; set { if (Set(ref colorMatchMode, value)) { Changed(nameof(UsesColorTolerance)); ColorSettingsChanged(); } } }
    /// <summary>Similar color: the largest Euclidean RGB distance still selected (0–255 on the slider; 441.7 is black to white).</summary>
    public double ColorTolerance { get => colorTolerance; set { if (Set(ref colorTolerance, Math.Clamp(Math.Round(value), 0, 255))) ColorSettingsChanged(); } }
    public bool UsesColorTolerance => colorMatchMode == ColorMatchMode.Similar;
    public ColorSource ColorSource { get => colorSource; set { if (Set(ref colorSource, value)) ColorSettingsChanged(); } }
    /// <summary>"canvas", "selection" or "preset:&lt;id&gt;": where color selection and replacement may act.</summary>
    public string ColorLimit { get => colorLimit; set { if (Set(ref colorLimit, value ?? "selection")) ColorSettingsChanged(); } }
    public IReadOnlyList<ChoiceOption<string>> ColorLimitOptions => [new("canvas", "Whole canvas"), new("selection", "Current selection"),
        .. RegionPresetItems.Where(p => p.IsCompatible).Select(p => new ChoiceOption<string>("preset:" + p.Id, "Region: " + p.Name))];
    public bool WandEightConnected { get => wandEightConnected; set => Set(ref wandEightConnected, value); }
    /// <summary>Draw the selection outline and mask tint on the canvas (off hides them for unobstructed inspection; the selection stays).</summary>
    public bool ShowSelectionOutline { get => showSelectionOutline; set { if (Set(ref showSelectionOutline, value)) SelectionChanged(duringGesture: true); } }
    public ColorTarget ReplaceTarget { get => replaceTarget; set { if (Set(ref replaceTarget, value)) ColorSettingsChanged(); } }
    public RepairScope ReplaceScope { get => replaceScope; set { if (Set(ref replaceScope, value)) { Changed(nameof(IsReplaceMultiFrame)); RefreshColorCommands(); } } }
    public bool IsReplaceMultiFrame => replaceScope != RepairScope.CurrentFrame;
    /// <summary>Visible-frame rules: change only pixels shown by the selected layer (others are reported and left unchanged).</summary>
    public bool ReplaceOwnLayerOnly { get => replaceOwnLayerOnly; set { if (Set(ref replaceOwnLayerOnly, value)) ColorSettingsChanged(); } }
    public bool IsColorSelectTool => canvasTool is CanvasTool.SelectColor or CanvasTool.MagicWand;
    public bool IsMagicWandTool => canvasTool == CanvasTool.MagicWand;
    /// <summary>The layer picker group yields its place to the color settings while a color tool is active.</summary>
    public bool IsNotColorSelectTool => !IsColorSelectTool;
    public bool UsesColorRule => IsColorSelectTool || colorRule != null && canvasTool == CanvasTool.Eyedropper;
    public bool HasColorRule => colorRule != null;
    public string ColorRuleText => colorRule == null ? "Click a pixel to sample its color" : CurrentReplacement()?.Describe() ?? colorRule.Describe();
    /// <summary>Lasso points in canvas coordinates while the lasso is dragged (drawn by the view).</summary>
    public IReadOnlyList<(double X, double Y)> LassoPoints => lasso ?? [];

    public RelayCommand InvertSelectionCommand { get; private set; } = null!;
    public RelayCommand PreviewReplaceColorCommand { get; private set; } = null!;

    void InitializeColorSelection()
    {
        InvertSelectionCommand = new(() => InvertSelection(), () => editWorkspace && CanCompare);
        PreviewReplaceColorCommand = new(() => PreviewReplaceColor(), () => CanRepair && colorRule != null);
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(RegionPresetItems)) Changed(nameof(ColorLimitOptions));
            if (e.PropertyName is nameof(EditMode) or nameof(CanCompare) or nameof(CanRepair) or nameof(HasColorRule)) RefreshColorCommands();
            if (e.PropertyName is nameof(LoadedCharacter)) { colorRule = null; colorRuleLimit = null; Changed(nameof(HasColorRule)); Changed(nameof(ColorRuleText)); }
        };
    }

    void RefreshColorCommands() { InvertSelectionCommand?.Refresh(); PreviewReplaceColorCommand?.Refresh(); }

    void ColorSettingsChanged()
    {
        Changed(nameof(ColorRuleText));
        // A visible replacement preview follows its settings.
        if (repairPreviewOperation is { Kind: PatchOperationKind.ReplaceColor } && repairPreview != null) PreviewReplaceColor();
    }

    /// <summary>Inverts the selection (an empty selection becomes the whole canvas).</summary>
    public void InvertSelection()
    {
        if (CanvasSize() is not { } size) return;
        var current = Selection ?? new CanvasMask(size.Width, size.Height); EnsureSelection().Assign(current.Invert()); SelectionChanged();
        StructureStatus = $"Selection inverted: {SelectionText}.";
    }

    (CanvasMask? Mask, string Name) ResolveColorLimit()
    {
        if (colorLimit == "canvas" || CanvasSize() is not { } size) return (null, "");
        if (colorLimit.StartsWith("preset:", StringComparison.Ordinal) && document?.Project?.RegionPresets.FirstOrDefault(p => "preset:" + p.Id == colorLimit) is { } preset)
            return (ProjectDocument.RegionPresetMask(preset, size.Width, size.Height, out _), preset.Name);
        return Selection is { } s ? (s.Clone(), "selection") : (null, "");
    }

    CanvasRaster? ColorRaster(ColorSource source, out int layer, out string? problem)
    {
        layer = -1; problem = null;
        if (source == ColorSource.VisibleFrame) return FrameCanvasOf(selectedIndex, selectedFrame)?.Raster;
        if (CanvasRenderer is not { } renderer) { problem = "Layer sources need an editable project."; return null; }
        if (PaintLayer(out var why) is not int l) { problem = why; return null; }
        layer = l; return ProjectColorEditing.SourceRaster(renderer, selectedIndex, selectedFrame, ColorSource.SelectedLayer, l);
    }

    /// <summary>Select by Color / Magic Wand at canvas pixel (x, y), combined with the selection by <paramref name="mode"/>. Artwork is never changed.</summary>
    public CanvasMask? SelectColorAt(int x, int y, SelectionCombine mode)
    {
        if (CanvasSize() is not { } size) return null;
        var raster = ColorRaster(colorSource, out int layer, out var problem);
        if (raster == null) { StructureStatus = "Cannot select by color: " + (problem ?? "no frame."); return null; }
        int pixel = y * size.Width + x;
        try
        {
            var rule = ColorMatching.Sample(raster, pixel, raster.IsIndexed ? colorMatchMode : colorMatchMode == ColorMatchMode.ExactIndex ? ColorMatchMode.ExactRgb : colorMatchMode, colorTolerance);
            var (limit, limitName) = ResolveColorLimit();
            var found = canvasTool == CanvasTool.MagicWand ? ColorMatching.SelectContiguous(raster, pixel, rule, limit, wandEightConnected) : ColorMatching.Select(raster, rule, limit);
            colorRule = rule; colorRuleLimit = limit; colorRuleLimitName = limitName; colorRuleSource = colorSource; colorRuleLayer = layer;
            Changed(nameof(HasColorRule)); Changed(nameof(ColorRuleText)); Changed(nameof(UsesColorRule));
            var current = Selection ?? new CanvasMask(size.Width, size.Height);
            var combined = mode == SelectionCombine.Replace ? found : current.Combine(found, mode);
            EnsureSelection().Assign(combined); SelectionChanged(); RefreshColorCommands();
            string what = canvasTool == CanvasTool.MagicWand ? $"Magic Wand ({(wandEightConnected ? 8 : 4)}-connected)" : "Select by Color";
            StructureStatus = $"{what}: {found.Count:N0} px match {rule.Describe()}" + (limit != null ? $" inside {(limitName == "selection" ? "the selection" : "'" + limitName + "'")}" : "")
                + (mode != SelectionCombine.Replace ? $" · {mode.ToString().ToLowerInvariant()} → {Selection?.Count ?? 0:N0} px selected" : "") + (rule.Mode == ColorMatchMode.Transparent && colorMatchMode != ColorMatchMode.Transparent ? " (the sampled pixel is transparent)" : "") + ".";
            return found;
        }
        catch (ArgumentException ex) { StructureStatus = "Cannot select by color: " + ex.Message; return null; }
    }

    /// <summary>The replacement for the current settings and the last sampled rule (null without a rule).</summary>
    ColorReplacement? CurrentReplacement()
    {
        if (colorRule == null) return null;
        CanvasRaster? reference = replaceTarget == ColorTarget.Reference ? RepairSource() : null;
        return new(colorRule, colorRuleSource, colorRuleLimit, replaceTarget, ActivePaletteIndex, reference, colorRuleLayer, colorRuleLimitName == "selection" ? "" : colorRuleLimitName);
    }

    /// <summary>Replace Color: previews the current frame (Apply/Cancel) or opens the review for a multi-frame scope.</summary>
    public ColorReplaceResult? PreviewReplaceColor()
    {
        if (!CanRepair || CanvasRenderer is not { } renderer || CurrentReplacement() is not { } replacement) { StructureStatus = "Sample a color with Select by Color or the Magic Wand first (editable frame)."; return null; }
        if (replacement.Target == ColorTarget.Reference && replacement.Reference == null) { StructureStatus = "Choose a reference to replace from."; return null; }
        int restrict = replaceOwnLayerOnly && replacement.Source == ColorSource.VisibleFrame ? PaintLayer(out _) ?? -1 : -1;
        if (replaceScope != RepairScope.CurrentFrame) { ReviewReplaceColor(renderer, replacement, restrict); return null; }
        CancelRepairPreview();
        try
        {
            var result = ProjectColorEditing.ProposeReplace(renderer, selectedIndex, selectedFrame, replacement, restrict);
            ShowReplaceHighlight(result);
            if (result.Proposal is not { IsApplicable: true } proposal) { RepairInfo = "Replace color: " + result.Detail; StructureStatus = $"Replace color on frame {selectedFrame + 1}: {result.Detail}; nothing to apply."; return result; }
            repairPreview = proposal; patchPreview = null; repairPreviewLabel = $"Replace color (frame {selectedFrame + 1})";
            repairPreviewOperation = new(PatchOperationKind.ReplaceColor, "Replace color", result.Matches, proposal.TargetLayer, Replacement: replacement);
            RepairInfo = "Replace color preview: " + result.Detail + (proposal.TargetImageUses > 1 ? $" · image used {proposal.TargetImageUses}× ({(modifySharedImages ? "every use changes" : "copied for this frame")})" : "");
            Changed(nameof(IsRepairPreviewActive)); Changed(nameof(RepairPreview)); RefreshRepairCommands(); RefreshComparison(true);
            StructureStatus = $"Replace color preview on frame {selectedFrame + 1}: {result.Detail}. Apply or Cancel."; return result;
        }
        catch (ArgumentException ex) { StructureStatus = "Cannot replace: " + ex.Message; return null; }
    }

    void ReviewReplaceColor(ProjectCanvasRenderer renderer, ColorReplacement replacement, int restrict)
    {
        CancelRepairPreview(); long revision = history?.Revision ?? -1; var rows = new List<BulkRepairRow>();
        foreach (var (a, f) in RepairTargetPairs(replaceScope))
        {
            var r = ProjectColorEditing.ProposeReplace(renderer, a, f, replacement, restrict);
            bool candidate = r.Proposal is { IsApplicable: true };
            var category = candidate ? BulkRowCategory.Candidate : r.Proposal?.Refusal != null || r.Detail.Contains("pose", StringComparison.Ordinal) || r.Detail.Contains("no image layers", StringComparison.Ordinal) ? BulkRowCategory.Unsupported : BulkRowCategory.NoChange;
            rows.Add(new(a, f, renderer.AnimationName(a), r.Proposal, candidate, category, candidate ? "Matches" : category == BulkRowCategory.Unsupported ? "Unsupported" : "No match", $"{r.Matches.Count:N0} px",
                r.SkippedOtherLayers > 0 ? $"{r.SkippedOtherLayers:N0} px of other layers left unchanged" : r.Proposal?.UnresolvedPixels > 0 ? r.Detail : "", r.SkippedOtherLayers > 0));
        }
        int frames = rows.Count(r => r.CanInclude), pixels = rows.Where(r => r.CanInclude).Sum(r => r.Proposal!.ChangedPixels), shared = rows.Count(r => r.Proposal is { TargetImageUses: > 1 });
        string header = $"{rows.Count} frame(s) evaluated: {frames} with matching pixels, {pixels:N0} px change";
        string detail = $"Rule: {replacement.Describe()}. The rule is evaluated in every frame on its own pixels; the palette is not changed"
            + (shared > 0 ? $" · {shared} frame(s) use a shared image: " + (modifySharedImages ? "it changes for EVERY use" : "copied for the changed frames only") : "") + ".";
        RequestBulkReview(new("Replace Color", header, detail, chosen => ApplyReplaceColorAsync(chosen, revision), "Replace in selected", "Skip highlighted", "Exclude frames where pixels of other layers matched"), rows);
    }

    async Task<bool> ApplyReplaceColorAsync(IReadOnlyList<BulkRepairRow> rows, long revision)
    {
        var chosen = rows.Where(r => r.Include && r.Proposal != null).Select(r => r.Proposal!).ToArray();
        if (chosen.Length == 0) { StructureStatus = "No frames selected for the replacement."; return false; }
        if ((history?.Revision ?? -1) != revision) { StructureStatus = "The project changed after the review was prepared; review again."; return false; }
        return await CommitRepairAsync(chosen, $"Replace color in {chosen.Length} frame{(chosen.Length == 1 ? "" : "s")}", markRepaired: false);
    }

    /// <summary>Affected pixels of a replacement: their new color, or a magenta hatch for pixels that become transparent.</summary>
    void ShowReplaceHighlight(ColorReplaceResult result)
    {
        if (CanvasSize() is not { } size || result.Matches.IsEmpty) { SetHighlight(null, ""); return; }
        var pixels = new byte[size.Width * size.Height * 4]; var after = result.Proposal?.Result;
        foreach (int p in result.Matches.Pixels())
        {
            int at = p * 4, x = p % size.Width, y = p / size.Width;
            if (after != null && after.IsOpaque(p)) { int c = after.Rgb(p); pixels[at] = (byte)c; pixels[at + 1] = (byte)(c >> 8); pixels[at + 2] = (byte)(c >> 16); pixels[at + 3] = 255; }
            else { pixels[at] = 0x8A; pixels[at + 1] = 0x21; pixels[at + 2] = 0xE0; pixels[at + 3] = (byte)(((x + y) & 1) == 0 ? 220 : 90); }
        }
        var bitmap = BitmapSource.Create(size.Width, size.Height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, size.Width * 4); bitmap.Freeze();
        SetHighlight(bitmap, "patch");
    }

    // ---- Lasso ----
    void BeginLasso(int x, int y, SelectionCombine mode) { lasso = [(x + 0.5, y + 0.5)]; lassoMode = mode; Changed(nameof(LassoPoints)); }
    void UpdateLasso(int x, int y)
    {
        if (lasso == null) return; var last = lasso[^1];
        if (Math.Abs(last.X - (x + 0.5)) + Math.Abs(last.Y - (y + 0.5)) >= 1) { lasso.Add((x + 0.5, y + 0.5)); Changed(nameof(LassoPoints)); }
    }
    void EndLasso(int x, int y)
    {
        if (lasso == null || CanvasSize() is not { } size) return;
        UpdateLasso(x, y); var points = lasso; lasso = null; Changed(nameof(LassoPoints));
        var drawn = CanvasMask.FromPolygon(size.Width, size.Height, points);
        var current = Selection ?? new CanvasMask(size.Width, size.Height);
        EnsureSelection().Assign(lassoMode == SelectionCombine.Replace ? drawn : current.Combine(drawn, lassoMode)); SelectionChanged();
        StructureStatus = $"Lasso: {drawn.Count:N0} px ({lassoMode.ToString().ToLowerInvariant()}) → {SelectionText}.";
    }
    void CancelLasso() { if (lasso == null) return; lasso = null; Changed(nameof(LassoPoints)); }
}
