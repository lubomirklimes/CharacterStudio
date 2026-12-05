using System.Windows.Media.Imaging;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App;

/// <summary>
/// Repair Propagation. Every completed edit of one frame (bitmap tool stroke, Restore/Clone brush stroke, Copy Region, Replace Color,
/// pasted or diagnostic repair) is kept as the "last edit": a <see cref="RepairPatch"/> with the exact canvas indices before and after and the
/// operation's parameters. A repair of several operations is captured with Start/Finish Capture (the frame before the first operation is
/// compared with the frame after the last one, so Undo inside the capture is accounted for). Normal editing never needs a capture.
///
/// Semantics: Repeat Last Edit and Paste Repair transfer the RESULTING pixels (Changed pixels, the default), the whole selection of the
/// repaired frame (Entire selection), or re-execute the recorded operation (Replay, for single replayable operations). Transfers classify
/// every patch pixel of the target as compatible / already repaired / conflicting by exact palette index (visual color equivalence only when
/// chosen explicitly) and are conservative by default: conflicting pixels are never overwritten. Every paste is previewed (Apply/Cancel,
/// conflicts highlighted on the canvas) and is its own Undo step; Propagate Repair… reviews all targets of a scope in the bulk review
/// dialog and commits the confirmed frames as ONE Undo step through <see cref="ProjectDocument.ApplyCanvasEdit"/>.
/// The copied repair belongs to the open document and its canvas and palette; it is cleared when another document opens and refused when the
/// canvas or palette changed.
/// </summary>
public sealed partial class CharacterEditorViewModel
{
    RepairPatch? lastEdit, copiedRepair;
    PreviewSource? lastEditDocument, copiedDocument;
    (ProjectAnimation Animation, ProjectFrame Frame, CanvasRaster Before, List<PatchOperation> Operations)? capture;
    RepairTransferMode transferMode = RepairTransferMode.ChangedPixels;
    PatchConflictPolicy conflictPolicy = PatchConflictPolicy.SkipConflictingPixels;
    bool patchByColor;
    PatchProposal? patchPreview;
    PatchOperation? repairPreviewOperation;
    string? repairPreviewLabel;
    BitmapSource? highlightOverlay;
    string highlightKind = "";

    public static IReadOnlyList<ChoiceOption<RepairTransferMode>> TransferModeOptions { get; } =
        [new(RepairTransferMode.ChangedPixels, "Changed pixels only"), new(RepairTransferMode.EntireSelection, "Entire selection"), new(RepairTransferMode.ReplayOperation, "Replay operation")];
    public static IReadOnlyList<ChoiceOption<PatchConflictPolicy>> ConflictPolicyOptions { get; } =
        [new(PatchConflictPolicy.SkipConflictingPixels, "Skip conflicting pixels"), new(PatchConflictPolicy.SkipConflictingFrames, "Skip frames with conflicts"), new(PatchConflictPolicy.Overwrite, "Overwrite conflicts (review)")];

    /// <summary>What Paste, Repeat and Propagate transfer (Changed pixels by default).</summary>
    public RepairTransferMode RepairTransferMode { get => transferMode; set { if (Set(ref transferMode, value)) PatchSettingsChanged(); } }
    /// <summary>How conflicting target pixels are treated (conservative by default).</summary>
    public PatchConflictPolicy PatchConflictPolicy { get => conflictPolicy; set { if (Set(ref conflictPolicy, value)) PatchSettingsChanged(); } }
    /// <summary>Explicit visual-color equivalence: different indices with identical displayed colors count as equal in conflict detection.</summary>
    public bool PatchMatchByColor { get => patchByColor; set { if (Set(ref patchByColor, value)) PatchSettingsChanged(); } }
    public RepairPatch? CopiedRepair => copiedRepair;
    public RepairPatch? LastEdit => lastEdit;
    public bool HasCopiedRepair => copiedRepair != null;
    public bool IsCapturingRepair => capture != null;
    /// <summary>Compact summary of the copied repair (source frame, changed pixels, size, operations).</summary>
    public string CopiedRepairText => copiedRepair == null ? "No copied repair" : "Copied: " + copiedRepair.Summary;
    public string LastEditText => lastEdit == null ? "No completed edit yet" : "Last edit: " + lastEdit.Summary;
    public string CaptureText => capture is { } c ? $"Capturing {c.Operations.Count} operation(s) on {c.Animation.Name} frame {c.Animation.Frames.IndexOf(c.Frame) + 1}" : "";
    /// <summary>Canvas highlight of the propagation conflict classification or diagnostic evidence (canvas size; null when none).</summary>
    public BitmapSource? HighlightOverlay { get => highlightOverlay; private set => Set(ref highlightOverlay, value); }
    public bool HasHighlightOverlay => highlightOverlay != null;
    /// <summary>The highlight is drawn in the Edit workspace only (never over Preview playback).</summary>
    public bool ShowsHighlightOverlay => editWorkspace && highlightOverlay != null;
    public PatchProposal? PatchPreview => patchPreview;

    public RelayCommand CopyRepairCommand { get; private set; } = null!;
    public RelayCommand PasteRepairCommand { get; private set; } = null!;
    public RelayCommand PasteRepairNextCommand { get; private set; } = null!;
    public RelayCommand PasteRepairPreviousCommand { get; private set; } = null!;
    public RelayCommand RepeatLastEditCommand { get; private set; } = null!;
    public RelayCommand PropagateRepairCommand { get; private set; } = null!;
    public RelayCommand ToggleCaptureCommand { get; private set; } = null!;
    public RelayCommand ClearCopiedRepairCommand { get; private set; } = null!;

    void InitializeRepairPropagation()
    {
        CopyRepairCommand = new(() => CopyRepair(), () => CanRepair && (capture != null || lastEdit != null && ReferenceEquals(lastEditDocument, document)));
        PasteRepairCommand = new(() => PasteRepair(), () => CanRepair && copiedRepair != null);
        PasteRepairNextCommand = new(() => EditorTask = PasteRepairToAsync(1), () => CanRepair && copiedRepair != null && selectedFrame < FrameRows.Length - 1);
        PasteRepairPreviousCommand = new(() => EditorTask = PasteRepairToAsync(-1), () => CanRepair && copiedRepair != null && selectedFrame > 0);
        RepeatLastEditCommand = new(() => RepeatLastEdit(), () => CanRepair && lastEdit != null && ReferenceEquals(lastEditDocument, document));
        PropagateRepairCommand = new(() => { var rows = PreparePropagation(); if (rows != null) RequestBulkReview(rows.Value.Review, rows.Value.Rows); }, () => CanRepair && copiedRepair != null && !IsAnalyzing);
        ToggleCaptureCommand = new(() => { if (capture == null) StartRepairCapture(); else FinishRepairCapture(); }, () => CanRepair || capture != null);
        ClearCopiedRepairCommand = new(() => { copiedRepair = null; copiedDocument = null; CancelPatchPreview(); RepairPatchChanged(); StructureStatus = "The copied repair was cleared."; }, () => copiedRepair != null);
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SelectedFrameIndex) or nameof(SelectedAnimationIndex) or nameof(FrameRows))
            { if (patchPreview != null && (patchPreview.Animation != selectedIndex || patchPreview.Frame != selectedFrame)) CancelPatchPreview(); RefreshPatchCommands(); }
            if (e.PropertyName is nameof(CanRepair) or nameof(IsAnalyzing) or nameof(EditMode)) RefreshPatchCommands();
            if (e.PropertyName is nameof(IsRepairPreviewActive) && repairPreview == null) { patchPreview = null; repairPreviewOperation = null; repairPreviewLabel = null; if (highlightKind == "patch") SetHighlight(null, ""); }
        };
    }

    void RefreshPatchCommands()
    {
        foreach (var c in new[] { CopyRepairCommand, PasteRepairCommand, PasteRepairNextCommand, PasteRepairPreviousCommand, RepeatLastEditCommand, PropagateRepairCommand, ToggleCaptureCommand, ClearCopiedRepairCommand }) c?.Refresh();
    }

    void RepairPatchChanged()
    {
        foreach (var name in new[] { nameof(CopiedRepair), nameof(LastEdit), nameof(HasCopiedRepair), nameof(CopiedRepairText), nameof(LastEditText), nameof(IsCapturingRepair), nameof(CaptureText) }) Changed(name);
        RefreshPatchCommands();
    }

    /// <summary>Clears the copied repair, the last edit and a capture (a new document session).</summary>
    void ResetRepairPropagation()
    {
        lastEdit = copiedRepair = null; lastEditDocument = copiedDocument = null; capture = null; patchPreview = null; repairPreviewOperation = null; repairPreviewLabel = null;
        SetHighlight(null, ""); RepairPatchChanged();
    }

    PatchTransfer CurrentTransfer() => new(transferMode, conflictPolicy, patchByColor, repairTargetLayer, exactAcrossLayers);

    /// <summary>Called after every committed single-frame edit: records it as the last edit and, during a capture of that frame, as one of
    /// the captured operations.</summary>
    void RecordCompletedEdit(RepairProposal proposal, PatchOperation operation)
    {
        if (CanvasRenderer is not { } renderer || document?.Project is not { } project) return;
        try
        {
            var patch = ProjectRepairPropagation.FromProposal(renderer, proposal, operation, Selection);
            lastEdit = patch; lastEditDocument = document;
            if (capture is { } c && ReferenceEquals(project.Model.Animations.ElementAtOrDefault(proposal.Animation), c.Animation) && ReferenceEquals(c.Animation.Frames.ElementAtOrDefault(proposal.Frame), c.Frame))
                c.Operations.Add(operation);
        }
        catch (ArgumentException) { lastEdit = null; }
        RepairPatchChanged();
    }

    /// <summary>Start Capture: remembers the current frame as it is now. Finish Capture turns every change made to it since into one repair.</summary>
    public bool StartRepairCapture()
    {
        if (!CanRepair || document?.Project is not { } project || FrameCanvasOf(selectedIndex, selectedFrame) is not { } canvas) { StructureStatus = "Select an editable frame in the Edit workspace to capture a repair."; return false; }
        if (!canvas.HasOwnLayers) { StructureStatus = $"Frame {selectedFrame + 1} has no layers of its own; capture the frame whose pose it holds."; return false; }
        var animation = project.Model.Animations[selectedIndex];
        capture = (animation, animation.Frames[selectedFrame], canvas.Raster, []);
        StructureStatus = $"Capturing a repair on {animation.Name} frame {selectedFrame + 1}: edit it with any tools, then Finish Capture."; RepairPatchChanged(); return true;
    }

    /// <summary>Finish Capture: the difference between the captured frame before the first operation and now becomes the copied repair.</summary>
    public RepairPatch? FinishRepairCapture()
    {
        if (capture is not { } c) return null;
        capture = null;
        try
        {
            if (document?.Project is not { } project || CanvasRenderer is not { } renderer) return null;
            int a = project.Model.Animations.IndexOf(c.Animation), f = a < 0 ? -1 : c.Animation.Frames.IndexOf(c.Frame);
            if (f < 0) { StructureStatus = "The captured frame was deleted or replaced; nothing was captured."; return null; }
            var after = FrameCanvasOf(a, f)!.Raster; var changes = CanvasPatch.Capture(c.Before, after);
            if (changes.IsEmpty) { StructureStatus = "The captured frame did not change; nothing was captured."; return null; }
            var selectionPatch = Selection is { } s ? CanvasPatch.Capture(c.Before, after, s, s) : null;
            int layer = c.Operations.Select(o => o.Layer).Distinct().Count() == 1 ? c.Operations[0].Layer : -1;
            IReadOnlyList<PatchOperation> ops = c.Operations.Count == 0 ? [new(PatchOperationKind.CapturedRepair, "Captured repair", null, layer)] : c.Operations.ToArray();
            var patch = new RepairPatch(changes, selectionPatch, a, f, c.Animation.Name, layer, ops, ProjectRepairPropagation.PaletteKey(project)) { SourceLayerCount = c.Frame.Layers.Count };
            copiedRepair = patch; copiedDocument = document; lastEdit = patch; lastEditDocument = document;
            StructureStatus = $"Captured and copied the repair: {patch.Summary}."; return patch;
        }
        finally { RepairPatchChanged(); }
    }

    /// <summary>Copy Repair: copies the captured repair (finishing a running capture) or the last completed edit.</summary>
    public RepairPatch? CopyRepair()
    {
        if (capture != null) return FinishRepairCapture();
        if (lastEdit == null || !ReferenceEquals(lastEditDocument, document)) { StructureStatus = "There is no completed edit to copy yet."; return null; }
        if (lastEdit.Changes.IsEmpty) { StructureStatus = "The last edit changed no visible pixels; there is nothing to copy."; return null; }
        copiedRepair = lastEdit; copiedDocument = document; RepairPatchChanged();
        StructureStatus = $"Repair copied: {copiedRepair.Summary}."; return copiedRepair;
    }

    /// <summary>Paste Repair: previews the copied repair on the current frame (conflicts highlighted); Apply commits it as one Undo step.</summary>
    public PatchProposal? PasteRepair() => PreviewPatch(copiedRepair, "Paste repair");

    /// <summary>Repeat Last Edit: previews the last completed edit on the current frame with the current transfer settings.</summary>
    public PatchProposal? RepeatLastEdit() => PreviewPatch(lastEdit != null && ReferenceEquals(lastEditDocument, document) ? lastEdit : null, "Repeat last edit");

    /// <summary>Paste Repair to the next (+1) or previous (−1) frame: moves there and previews the paste.</summary>
    public async Task<PatchProposal?> PasteRepairToAsync(int direction)
    {
        int target = selectedFrame + Math.Sign(direction); if (copiedRepair == null || (uint)target >= (uint)FrameRows.Length) return null;
        await NavigateToFrameAsync(selectedIndex, target); return PasteRepair();
    }

    PatchProposal? PreviewPatch(RepairPatch? patch, string label)
    {
        if (patch == null) { StructureStatus = label == "Repeat last edit" ? "There is no completed edit to repeat yet." : "Copy a repair first."; return null; }
        if (!CanRepair || CanvasRenderer is not { } renderer) { StructureStatus = "Pasting a repair needs an editable frame in the Edit workspace."; return null; }
        CancelRepairPreview();
        var result = ProjectRepairPropagation.Propose(renderer, selectedIndex, selectedFrame, patch, CurrentTransfer());
        patchPreview = result; ShowPatchHighlight(result);
        string where = $"frame {selectedFrame + 1}";
        if (!result.IsApplicable)
        {
            RepairInfo = $"{label} to {where}: " + (result.State == PatchTargetState.AlreadyRepaired ? "already repaired" : result.Detail);
            StructureStatus = RepairInfo + (result.Classification is { } k ? $" ({k.Summary})" : "") + "."; RefreshComparison(true); return result;
        }
        repairPreview = result.Proposal; repairPreviewLabel = $"{label} ({where})";
        repairPreviewOperation = new(PatchOperationKind.PastedRepair, label, null, result.Proposal!.TargetLayer);
        RepairInfo = $"{label} preview: {result.Detail} · {result.Proposal.Summary}";
        if (compareView is CompareView.Blink or CompareView.Reference) CompareView = CompareView.PixelDifference;
        Changed(nameof(IsRepairPreviewActive)); Changed(nameof(RepairPreview)); RefreshRepairCommands(); RefreshComparison(true);
        StructureStatus = $"{label}: preview on {where} — {result.Detail}. Apply or Cancel."; return result;
    }

    void CancelPatchPreview()
    {
        bool had = patchPreview != null; patchPreview = null;
        if (repairPreviewOperation is { Kind: PatchOperationKind.PastedRepair }) CancelRepairPreview();
        if (had && highlightKind == "patch") SetHighlight(null, "");
    }

    void PatchSettingsChanged()
    {
        if (patchPreview != null && repairPreviewLabel is { } label) PreviewPatch(copiedRepair ?? lastEdit, label.StartsWith("Repeat", StringComparison.Ordinal) ? "Repeat last edit" : "Paste repair");
    }

    /// <summary>Paints the classification of a transfer on the canvas: compatible green, already repaired blue, conflicts red.</summary>
    void ShowPatchHighlight(PatchProposal result)
    {
        if (result.Classification is not { } k || CanvasSize() is not { } size) { SetHighlight(null, ""); return; }
        var pixels = new byte[size.Width * size.Height * 4];
        for (int i = 0; i < k.Patch.Count; i++)
        {
            int at = k.Patch.Pixels[i] * 4;
            var (b, g, r, a) = k[i] switch { PatchPixelState.Compatible => (0x6B, 0xB3, 0x2F, 150), PatchPixelState.AlreadyApplied => (0xE1, 0x7D, 0x2F, 110), _ => (0x4D, 0x48, 0xE5, 235) };
            pixels[at] = (byte)b; pixels[at + 1] = (byte)g; pixels[at + 2] = (byte)r; pixels[at + 3] = (byte)a;
        }
        var bitmap = BitmapSource.Create(size.Width, size.Height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, size.Width * 4); bitmap.Freeze();
        SetHighlight(bitmap, "patch");
    }

    void SetHighlight(BitmapSource? bitmap, string kind)
    {
        highlightKind = bitmap == null ? "" : kind; HighlightOverlay = bitmap; Changed(nameof(HasHighlightOverlay)); Changed(nameof(ShowsHighlightOverlay));
    }

    /// <summary>Propagate Repair…: the copied repair transferred to every frame of the repair scope. Frames of other animations are never
    /// preselected (the same canvas coordinates need not show the same anatomy there); conflicting frames are preselected only when the
    /// policy skips their conflicting pixels.</summary>
    public (BulkReview Review, IReadOnlyList<BulkRepairRow> Rows)? PreparePropagation()
    {
        if (copiedRepair is not { } patch || !CanRepair || CanvasRenderer is not { } renderer) { StructureStatus = "Copy a repair first (editable project, Edit workspace)."; return null; }
        CancelRepairPreview();
        var targets = RepairTargetPairs(repairScope).ToList(); var transfer = CurrentTransfer(); long revision = history?.Revision ?? -1;
        var rows = new List<BulkRepairRow>();
        foreach (var (a, f) in targets)
        {
            var result = ProjectRepairPropagation.Propose(renderer, a, f, patch, transfer);
            bool otherAnimation = a != patch.SourceAnimation, isSource = a == patch.SourceAnimation && f == patch.SourceFrame;
            bool include = result.IsApplicable && !otherAnimation && !(result.Classification?.Conflicts > 0 && transfer.Policy == PatchConflictPolicy.Overwrite);
            var category = result.State switch { PatchTargetState.AlreadyRepaired or PatchTargetState.NothingToApply => BulkRowCategory.NoChange, PatchTargetState.Unsupported => BulkRowCategory.Unsupported, _ => BulkRowCategory.Candidate };
            string status = isSource ? "Source frame" : result.State switch
            {
                PatchTargetState.Compatible => "Compatible", PatchTargetState.AlreadyRepaired => "Already repaired", PatchTargetState.PartlyConflicting => "Compatible, some conflicts",
                PatchTargetState.Conflicting => "Conflicting", PatchTargetState.NothingToApply => "Nothing to apply", _ => "Unsupported",
            };
            string counts = result.Classification is { } k ? $"{k.Compatible:N0} ok · {k.AlreadyApplied:N0} done · {k.Conflicts:N0} conflict" : "";
            string warning = (otherAnimation ? "Other animation: check that the region shows the same content. " : "") + (result.State is PatchTargetState.Unsupported or PatchTargetState.Conflicting ? result.Detail : result.Classification?.Conflicts > 0 ? result.Detail : "");
            rows.Add(new(a, f, renderer.AnimationName(a), result.Proposal, include, category, status, counts, warning.Trim(), otherAnimation || result.Classification?.Conflicts > 0) { Patch = result });
        }
        int compatible = rows.Count(r => r.Patch!.State == PatchTargetState.Compatible), done = rows.Count(r => r.Patch!.State == PatchTargetState.AlreadyRepaired);
        int conflicting = rows.Count(r => r.Patch!.Classification?.Conflicts > 0), unsupported = rows.Count(r => r.Patch!.State == PatchTargetState.Unsupported);
        int animations = rows.Select(r => r.Animation).Distinct().Count(), shared = rows.Count(r => r.Proposal is { TargetImageUses: > 1 });
        string header = (animations > 1 ? $"{animations} animations · " : "") + $"{rows.Count} target frame(s): {compatible} compatible, {done} already repaired, {conflicting} with conflicts, {unsupported} unsupported";
        string detail = $"Repair: {patch.Summary} · Transfer: {TransferModeOptions.First(o => o.Value == transfer.Mode).Label} · Conflicts: {ConflictPolicyOptions.First(o => o.Value == transfer.Policy).Label}"
            + (transfer.ByColor ? " · visual color equivalence" : " · exact palette indices")
            + (shared > 0 ? $" · {shared} frame(s) use a shared image: " + (modifySharedImages ? "it changes for EVERY use" : "copied for the repaired frames only (copy-on-write; identical results share one image)") : "")
            + (animations > 1 ? ". Frames of other animations are not preselected: include them only where the region shows the same content." : ".");
        var review = new BulkReview("Propagate Repair", header, detail, chosen => ApplyPropagationAsync(chosen, patch, revision), "Apply to selected", "Skip highlighted", "Exclude frames with conflicts or of other animations");
        AnalysisSummary = header;
        return (review, rows);
    }

    /// <summary>Commits the included propagation rows as ONE Undo step; nothing changes when the project changed after the review was prepared
    /// or the combined edit fails validation.</summary>
    public async Task<bool> ApplyPropagationAsync(IReadOnlyList<BulkRepairRow> rows, RepairPatch patch, long revision)
    {
        var chosen = rows.Where(r => r.Include && r.Proposal != null).Select(r => r.Proposal!).ToArray();
        if (chosen.Length == 0) { StructureStatus = "No frames selected for the repair."; return false; }
        if ((history?.Revision ?? -1) != revision) { StructureStatus = "The project changed after the review was prepared; review again."; return false; }
        int animations = chosen.Select(p => p.Animation).Distinct().Count();
        return await CommitRepairAsync(chosen, $"Propagate repair to {chosen.Length} frame{(chosen.Length == 1 ? "" : "s")}" + (animations > 1 ? $" of {animations} animations" : ""), markRepaired: false);
    }
}
