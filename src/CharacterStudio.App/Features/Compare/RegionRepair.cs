using System.Windows.Media.Imaging;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App;

/// <summary>
/// A3 Region Repair in the Compare workspace: Copy Region from Reference (with a non-destructive preview that is the exact
/// committed result), the Restore Brush (reference pixels at the same canvas position) and the Clone Brush (pixels from a
/// user-defined source offset). All three use <see cref="ProjectRegionRepair"/> and commit through
/// <see cref="ProjectDocument.ApplyCanvasEdit"/>: one Undo step per repair or brush stroke, copy-on-write for shared images.
/// </summary>
public sealed partial class MainWindowViewModel
{
    RepairCopyMode repairMode = RepairCopyMode.AllPixels;
    int repairTargetLayer = -1;
    bool exactAcrossLayers, modifySharedImages, cloneFromReference, repairShowsChanges = true;
    RepairProposal? repairPreview;
    string repairInfo = "";
    CanvasMask? stroke;
    (int X, int Y)? cloneSource, cloneOffset;
    BitmapSource? strokePreview;
    (CanvasRaster Rgba, CanvasRaster Indexed, int Approximated)? mappedExternal;

    public static IReadOnlyList<ChoiceOption<RepairCopyMode>> RepairModeOptions { get; } =
        [new(RepairCopyMode.AllPixels, "All pixels (incl. transparent)"), new(RepairCopyMode.OpaqueOnly, "Opaque pixels only")];
    public RepairCopyMode RepairMode { get => repairMode; set { if (Set(ref repairMode, value)) RepairSettingsChanged(); } }
    /// <summary>Target layer options for the current frame: Auto, then each layer.</summary>
    public IReadOnlyList<ChoiceOption<int>> RepairLayerOptions => [new(-1, "Auto layer"), .. Enumerable.Range(0, EditableFrame?.Layers.Count ?? 0).Select(i => new ChoiceOption<int>(i, $"Layer {i + 1}"))];
    public int RepairTargetLayer { get => repairTargetLayer; set { if (Set(ref repairTargetLayer, value)) RepairSettingsChanged(); } }
    public bool ExactAcrossLayers { get => exactAcrossLayers; set { if (Set(ref exactAcrossLayers, value)) RepairSettingsChanged(); } }
    /// <summary>Explicitly change a shared image for every use (otherwise it is copied for the repaired frames only).</summary>
    public bool ModifySharedImages { get => modifySharedImages; set { if (Set(ref modifySharedImages, value)) RepairSettingsChanged(); } }
    /// <summary>Clone from the reference instead of the current frame.</summary>
    public bool CloneFromReference { get => cloneFromReference; set => Set(ref cloneFromReference, value); }
    /// <summary>Repair preview difference: true compares the proposal with the current frame (what changes); false with the reference (what remains).</summary>
    public bool RepairShowsChanges { get => repairShowsChanges; set { if (Set(ref repairShowsChanges, value)) { Changed(nameof(RepairShowsRemaining)); RefreshComparison(true); } } }
    public bool RepairShowsRemaining { get => !repairShowsChanges; set => RepairShowsChanges = !value; }
    public bool IsRepairPreviewActive => repairPreview != null;
    public RepairProposal? RepairPreview => repairPreview;
    public string RepairInfo { get => repairInfo; private set => Set(ref repairInfo, value); }
    public BitmapSource? StrokePreview { get => strokePreview; private set => Set(ref strokePreview, value); }
    public (int X, int Y)? CloneSource { get => cloneSource; private set { cloneSource = value; Changed(); } }

    public RelayCommand CopyRegionCommand { get; private set; } = null!;
    public RelayCommand ApplyRepairCommand { get; private set; } = null!;
    public RelayCommand CancelRepairCommand { get; private set; } = null!;

    void InitializeRegionRepair()
    {
        CopyRegionCommand = new(() => ProposeRegionRepair(), () => CanRepair && HasSelection && HasReference);
        ApplyRepairCommand = new(() => EditorTask = ApplyRepairPreviewAsync(), () => repairPreview is { IsApplicable: true } && CanRepair);
        CancelRepairCommand = new(() => CancelRepairPreview(), () => repairPreview != null);
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SelectedFrameIndex) or nameof(SelectedAnimationIndex) or nameof(LayerRows))
            { if (repairPreview != null && (repairPreview.Animation != selectedIndex || repairPreview.Frame != selectedFrame)) CancelRepairPreview(); Changed(nameof(RepairLayerOptions)); UpdateRepairInfo(); }
            if (e.PropertyName is nameof(CanAuthorFrames) or nameof(HasReference) or nameof(EditMode) or nameof(ReferenceText)) RefreshRepairCommands();
            if (e.PropertyName is nameof(ReferenceText) && repairPreview != null) RepairSettingsChanged();
        };
    }

    /// <summary>Repairs need an editable frame, no pending drafts, and no running operation.</summary>
    public bool CanRepair => editWorkspace && CanAuthorFrames && !transformActive && !IsInspectionOnly;

    void RefreshRepairCommands()
    {
        CopyRegionCommand?.Refresh(); ApplyRepairCommand?.Refresh(); CancelRepairCommand?.Refresh(); Changed(nameof(CanRepair));
        RefreshMultiFrameCommands();
    }

    void RepairSettingsChanged()
    {
        if (patchPreview != null) { PatchSettingsChanged(); UpdateRepairInfo(); return; }
        if (repairPreview != null) ProposeRegionRepair();
        UpdateRepairInfo();
    }

    void UpdateRepairInfo()
    {
        if (repairPreview != null) { RepairInfo = repairPreview.Summary; return; }
        if (EditableFrame is not { } frame || frame.Layers.Count == 0 || document?.Project is not { } project) { RepairInfo = ""; return; }
        var canvas = FrameCanvasOf(selectedIndex, selectedFrame);
        int layer = repairTargetLayer >= 0 ? Math.Min(repairTargetLayer, frame.Layers.Count - 1) : canvas != null && Selection is { } s ? ProjectRegionRepair.AutoLayer(canvas, s) : 0;
        string id = frame.Layers[layer].ImageId; int uses = ProjectCanvasRenderer.ImageUses(project.Model)[id];
        RepairInfo = $"Target: layer {layer + 1} · image '{id}'" + (uses > 1 ? $" · used {uses}× ({(modifySharedImages ? "every use changes" : "copied for this frame")})" : "");
    }

    /// <summary>The repair source in project palette indices: the reference frame, or the external PNG mapped to the palette.</summary>
    CanvasRaster? RepairSource(bool forClone = false)
    {
        if (forClone && !cloneFromReference) return FrameCanvasOf(selectedIndex, selectedFrame)?.Raster;
        var reference = ReferenceCanvas(); if (reference == null || document?.Project is not { } project) return null;
        if (reference.IsIndexed) return reference;
        if (mappedExternal is not { } m || !ReferenceEquals(m.Rgba, reference))
        { var (indexed, approximated) = ProjectRegionRepair.ToProjectPalette(reference, project.Model.Metadata); mappedExternal = m = (reference, indexed, approximated); }
        return m.Indexed;
    }

    /// <summary>Copy Region from Reference: builds the preview for the selection (nothing changes until Apply).</summary>
    public RepairProposal? ProposeRegionRepair()
    {
        if (!CanRepair || Selection is not { } region || RepairSource() is not { } source || CanvasRenderer is not { } renderer) { StructureStatus = "Select a region and a reference first (editable frame, Repair tab)."; return null; }
        try
        {
            var options = CurrentRepairOptions();
            repairPreview = ProjectRegionRepair.Propose(renderer, selectedIndex, selectedFrame, source, region, options);
            patchPreview = null; repairPreviewLabel = null; if (highlightKind == "patch") SetHighlight(null, "");
            repairPreviewOperation = new(PatchOperationKind.CopyRegion, "Copy region", region.Clone(), repairPreview.TargetLayer, Source: source, Mode: options.Mode, ExactAcrossLayers: options.ExactAcrossLayers);
            string mapped = referenceChoice == ReferenceChoice.External && mappedExternal is { Approximated: > 0 } m ? $" · {m.Approximated:N0} reference colors mapped to the nearest palette entry" : "";
            RepairInfo = repairPreview.Summary + mapped;
            if (compareView is CompareView.Blink or CompareView.Reference) CompareView = CompareView.PixelDifference;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { repairPreview = null; RepairInfo = "Cannot repair: " + ex.Message; }
        Changed(nameof(IsRepairPreviewActive)); Changed(nameof(RepairPreview)); RefreshRepairCommands(); RefreshComparison(true);
        return repairPreview;
    }

    RepairOptions CurrentRepairOptions(int offsetX = 0, int offsetY = 0) => new(repairMode, repairTargetLayer, exactAcrossLayers, offsetX, offsetY);

    public void CancelRepairPreview()
    {
        if (repairPreview == null) return;
        repairPreview = null; Changed(nameof(IsRepairPreviewActive)); Changed(nameof(RepairPreview)); RefreshRepairCommands(); UpdateRepairInfo(); RefreshComparison(true);
    }

    public async Task<bool> ApplyRepairPreviewAsync()
    {
        if (repairPreview is not { IsApplicable: true } proposal) return false;
        var operation = repairPreviewOperation;
        bool done = await CommitRepairAsync([proposal], repairPreviewLabel ?? $"Repair region (frame {proposal.Frame + 1})", operation: operation);
        if (done) { repairPreview = null; Changed(nameof(IsRepairPreviewActive)); Changed(nameof(RepairPreview)); RefreshRepairCommands(); UpdateRepairInfo(); }
        // A5/A6: a repaired finding is verified by analyzing its animation again.
        if (done && operation?.Kind == PatchOperationKind.DiagnosticRepair) await ReanalyzeAfterRepairAsync([proposal.Animation]);
        return done;
    }

    /// <summary>Commits proposals as one Undo step (shared with multi-frame repair).</summary>
    async Task<bool> CommitRepairAsync(IReadOnlyList<RepairProposal> proposals, string label, bool markRepaired = true, PatchOperation? operation = null)
    {
        var plan = ProjectRegionRepair.Plan(proposals, modifySharedImages);
        if (plan.Layers.Count == 0) { StructureStatus = "No change: the region already matches."; return false; }
        int animation = proposals.Select(p => p.Animation).Distinct().Count() == 1 ? proposals[0].Animation : -1; CanvasEditSummary? summary = null; committingRepair = true;
        try
        {
            bool done = await ApplyStructureAsync((p, h, before) => (summary = p.ApplyCanvasEdit(h, plan, label, animation, before, before)).HasChanges, (_, before) => before, true, label);
            if (done)
            {
                StructureStatus = $"{label} applied: {summary}.";
                // B4: a completed single-frame edit becomes the last edit (Repeat Last Edit, Copy Repair, capture).
                if (operation != null && proposals.Select(p => (p.Animation, p.Frame)).Distinct().Count() == 1)
                    RecordCompletedEdit(proposals.Count == 1 ? proposals[0] : ProjectRegionRepair.Merge(CanvasRenderer!, proposals[0].Animation, proposals[0].Frame, proposals), operation);
                // The analysis of other frames stays valid; only the repaired frames changed and are analyzed again.
                // A bitmap tool edit (not a repair) makes the analysis and any prepared review stale.
                if (analysis.Count > 0 && !markRepaired) InvalidateAnalysis();
                else if (analysis.Count > 0) { var changed = proposals.Select(p => (p.Animation, p.Frame)).ToArray(); foreach (var f in changed) { repairedFrames.Add(f); skippedFrames.Remove(f); } ReanalyzeFrames(changed); }
            }
            return done;
        }
        catch (Exception ex) when (IsExpected(ex) || ex is InvalidOperationException) { StructureStatus = ex.Message; return false; }
        finally { committingRepair = false; }
    }

    // ---- Restore and Clone brushes: one stroke = one Undo step ----

    bool BeginRepairStroke(int x, int y, bool alternate)
    {
        if (!CanRepair || CanvasSize() is not { } size) { StructureStatus = "Repair brushes need an editable frame with no pending drafts and no unapplied transform."; return false; }
        if (canvasTool == CanvasTool.CloneBrush && alternate) { CloneSource = (x, y); cloneOffset = null; StructureStatus = $"Clone source set at {x}, {y}."; return false; }
        if (canvasTool == CanvasTool.CloneBrush && cloneSource == null) { StructureStatus = "Alt+click to set the clone source first."; return false; }
        if (canvasTool == CanvasTool.RestoreBrush && !HasReference) { StructureStatus = "Choose a reference to restore from."; return false; }
        CancelRepairPreview();
        if (canvasTool == CanvasTool.CloneBrush && cloneOffset == null) cloneOffset = (x - cloneSource!.Value.X, y - cloneSource.Value.Y);
        stroke = new CanvasMask(size.Width, size.Height); stroke.Brush(x, y, brushSize, true, brushShape); lastStrokePoint = (x, y); UpdateStrokePreview(); return true;
    }

    (int X, int Y)? lastStrokePoint;
    void UpdateRepairStroke(int x, int y)
    {
        if (stroke == null || lastStrokePoint is not { } p) return;
        stroke.Stroke(p.X, p.Y, x, y, brushSize, true, brushShape); lastStrokePoint = (x, y); UpdateStrokePreview();
    }

    void EndRepairStroke(int x, int y)
    {
        if (stroke == null) return;
        UpdateRepairStroke(x, y); var mask = Selection is { } s ? stroke.Intersect(s) : stroke; bool clone = canvasTool == CanvasTool.CloneBrush;
        var offset = clone ? cloneOffset ?? (0, 0) : (0, 0);
        stroke = null; lastStrokePoint = null; StrokePreview = null;
        if (mask.IsEmpty) { StructureStatus = "The stroke is outside the selection; nothing changed."; return; }
        if (RepairSource(clone) is not { } source || CanvasRenderer is not { } renderer) return;
        try
        {
            var options = CurrentRepairOptions(offset.Item1, offset.Item2);
            var proposal = ProjectRegionRepair.Propose(renderer, selectedIndex, selectedFrame, source, mask, options);
            if (!proposal.IsApplicable) { StructureStatus = proposal.Summary; return; }
            var operation = new PatchOperation(clone ? PatchOperationKind.CloneBrush : PatchOperationKind.RestoreBrush, clone ? "Clone brush" : "Restore brush", mask, proposal.TargetLayer,
                OffsetX: options.OffsetX, OffsetY: options.OffsetY, Source: clone && !cloneFromReference ? null : source, SourceIsTarget: clone && !cloneFromReference, Mode: options.Mode, ExactAcrossLayers: options.ExactAcrossLayers);
            EditorTask = CommitRepairAsync([proposal], clone ? "Clone brush" : "Restore brush", operation: operation);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { StructureStatus = "Cannot repair: " + ex.Message; }
    }

    void CancelRepairStroke() { stroke = null; lastStrokePoint = null; StrokePreview = null; }

    /// <summary>Shows the pixels the stroke will write (source pixels inside the stroke and selection; transparent ones hatched).</summary>
    void UpdateStrokePreview()
    {
        if (stroke == null || CanvasSize() is not { } size) { StrokePreview = null; return; }
        bool clone = canvasTool == CanvasTool.CloneBrush; var source = RepairSource(clone); var offset = clone ? cloneOffset ?? (0, 0) : (0, 0);
        var pixels = new byte[size.Width * size.Height * 4]; var b = stroke.Bounds;
        for (int y = b.Top; y < b.Bottom; y++) for (int x = b.Left; x < b.Right; x++)
        {
            int i = y * size.Width + x; if (!stroke[i] || Selection is { } s && !s[i]) continue;
            int sx = x - offset.Item1, sy = y - offset.Item2, at = i * 4;
            if (source != null && (uint)sx < (uint)size.Width && (uint)sy < (uint)size.Height && source.IsOpaque(sy * size.Width + sx))
            { int c = source.Rgb(sy * size.Width + sx); pixels[at] = (byte)c; pixels[at + 1] = (byte)(c >> 8); pixels[at + 2] = (byte)(c >> 16); pixels[at + 3] = 255; }
            else if (repairMode == RepairCopyMode.AllPixels && ((x + y) & 1) == 0) { pixels[at] = 0xEC; pixels[at + 1] = 0xA3; pixels[at + 2] = 0x1C; pixels[at + 3] = 160; }
        }
        var bitmap = BitmapSource.Create(size.Width, size.Height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, size.Width * 4); bitmap.Freeze();
        StrokePreview = bitmap;
    }
}
