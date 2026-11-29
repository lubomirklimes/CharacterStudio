using System.Security.Cryptography;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.Core;

/// <summary>What a pasted or propagated repair transfers to a target frame.</summary>
public enum RepairTransferMode
{
    /// <summary>Only the pixels the original repair actually changed, with their resolved resulting indices (default).</summary>
    ChangedPixels,
    /// <summary>The complete selection of the repaired frame (including its unchanged and transparent pixels): a region replacement.</summary>
    EntireSelection,
    /// <summary>The original operation is executed again on the target with its recorded parameters (for example the Restore Brush stroke
    /// with the reference pixels captured when it was done). Not available for every operation.</summary>
    ReplayOperation,
}

/// <summary>How a transfer treats target pixels that differ from both the original and the repaired value.</summary>
public enum PatchConflictPolicy
{
    /// <summary>Apply only where the target still shows the original value; conflicting pixels are left unchanged (default).</summary>
    SkipConflictingPixels,
    /// <summary>Do not change a frame at all when any of its pixels conflict.</summary>
    SkipConflictingFrames,
    /// <summary>Write every patch pixel, conflicts included. Only after an explicit review.</summary>
    Overwrite,
}

/// <summary>Kinds of completed editing operations that can be repeated or copied.</summary>
public enum PatchOperationKind { Pencil, Brush, Eraser, Line, Rectangle, FilledRectangle, Fill, RestoreBrush, CloneBrush, CopyRegion, ReplaceColor, PastedRepair, DiagnosticRepair, CapturedRepair }

/// <summary>Parameters of one completed operation, kept so it can be replayed. <paramref name="Source"/> is the exact indexed source the
/// operation read (the locked reference of a Restore Brush stroke, captured when the stroke was done), so a replay never silently uses a
/// reference that changed afterwards.</summary>
public sealed record PatchOperation(PatchOperationKind Kind, string Label, CanvasMask? Region, int Layer, int Index = -1, int OffsetX = 0, int OffsetY = 0,
    CanvasRaster? Source = null, bool SourceIsTarget = false, RepairCopyMode Mode = RepairCopyMode.AllPixels, bool ExactAcrossLayers = false, ColorReplacement? Replacement = null)
{
    /// <summary>Replay re-executes the operation on another frame. A flood fill depends on the target's own connected area and a pasted,
    /// captured or diagnostic repair has no single source operation, so they are not replayable.</summary>
    public bool CanReplay => Kind is not (PatchOperationKind.Fill or PatchOperationKind.PastedRepair or PatchOperationKind.DiagnosticRepair or PatchOperationKind.CapturedRepair)
        && (Region != null || Replacement != null);
    public string? ReplayRefusal => CanReplay ? null : Kind switch
    {
        PatchOperationKind.Fill => "A flood fill depends on each frame's own connected area; replay is not available (copy the changed pixels instead).",
        PatchOperationKind.CapturedRepair => "A repair captured from several operations has no single operation to replay; it transfers its resulting pixels.",
        _ => "This repair has no source operation to replay; it transfers its resulting pixels.",
    };
}

/// <summary>A completed repair or edit in reusable form: its exact canvas changes on the source frame, optionally the whole selection,
/// and the operations that produced it. Scoped to one character canvas and palette.</summary>
public sealed record RepairPatch(CanvasPatch Changes, CanvasPatch? Selection, int SourceAnimation, int SourceFrame, string AnimationName, int SourceLayer,
    IReadOnlyList<PatchOperation> Operations, string PaletteKey)
{
    /// <summary>Number of layers of the source frame. The source layer number is used on a target only when the target frame has the same
    /// layer structure (the same number of layers); otherwise the layer that shows most of the pixels is used.</summary>
    public int SourceLayerCount { get; init; }
    public bool CanReplay => Operations.Count == 1 && Operations[0].CanReplay;
    public string? ReplayRefusal => Operations.Count == 1 ? Operations[0].ReplayRefusal : "A repair of several operations transfers its resulting pixels; replay needs a single operation.";
    public string Summary => $"{AnimationName} frame {SourceFrame + 1} · {Changes.ChangedCount:N0} px · {Changes.Bounds.Width}×{Changes.Bounds.Height}"
        + (Operations.Count > 1 ? $" · {Operations.Count} operations" : Operations.Count == 1 ? $" · {Operations[0].Label}" : "");
}

/// <param name="TargetLayer">-1: the layer the source edit changed when the target frame has it, otherwise the layer that shows most of the
/// patch pixels (the A3 Auto layer). Otherwise that layer number.</param>
public sealed record PatchTransfer(RepairTransferMode Mode = RepairTransferMode.ChangedPixels, PatchConflictPolicy Policy = PatchConflictPolicy.SkipConflictingPixels,
    bool ByColor = false, int TargetLayer = -1, bool ExactAcrossLayers = false);

/// <summary>Review state of one target frame of a paste or propagation.</summary>
public enum PatchTargetState { Compatible, AlreadyRepaired, Conflicting, PartlyConflicting, Unsupported, NothingToApply }

/// <summary>The exact result of transferring a patch to one frame: the classification, the A3 proposal (null when nothing is applied) and
/// the review state.</summary>
public sealed record PatchProposal(int Animation, int Frame, PatchTargetState State, PatchClassification? Classification, RepairProposal? Proposal, string Detail)
{
    public bool IsApplicable => Proposal is { IsApplicable: true };
}

/// <summary>
/// B4 repair propagation. A patch is applied through the A3 repair path: its repaired values become the indexed source of
/// <see cref="ProjectRegionRepair.Propose"/> restricted to the pixels the conflict policy allows, so canvas pixels are mapped into each target
/// layer's own cropped image (other sizes and offsets are handled, images grow when needed), layers are never flattened, and the commit
/// through <see cref="ProjectDocument.ApplyCanvasEdit"/> provides copy-on-write for shared images, reuse of identical results and one Undo step.
/// </summary>
public static class ProjectRepairPropagation
{
    /// <summary>Identity of a canvas size, transparent index and palette; a patch is refused on any other.</summary>
    public static string PaletteKey(int width, int height, IReadOnlyList<uint> palette, byte key)
    {
        var bytes = new byte[palette.Count * 4]; for (int i = 0; i < palette.Count; i++) BitConverter.TryWriteBytes(bytes.AsSpan(i * 4), palette[i]);
        return $"{width}x{height}:{key}:{Convert.ToHexString(SHA256.HashData(bytes))[..16]}";
    }

    public static string PaletteKey(ProjectDocument document) { var m = document.Model.Metadata; return PaletteKey(m.Width, m.Height, m.Palette, m.TransparentIndex); }

    /// <summary>Builds the patch of a completed proposal (its composite before and after), with the selection snapshot for Entire Selection transfers.</summary>
    public static RepairPatch FromProposal(ProjectCanvasRenderer renderer, RepairProposal proposal, PatchOperation operation, CanvasMask? selection)
    {
        var changes = CanvasPatch.Capture(proposal.Original, proposal.Result);
        var whole = selection is { IsEmpty: false } ? CanvasPatch.Capture(proposal.Original, proposal.Result, selection, selection) : null;
        return new(changes, whole, proposal.Animation, proposal.Frame, renderer.AnimationName(proposal.Animation), proposal.TargetLayer, [operation], PaletteKey(renderer.Document))
        { SourceLayerCount = renderer.Document.Model.Animations[proposal.Animation].Frames[proposal.Frame].Layers.Count };
    }

    /// <summary>Why the patch cannot be used with this document (other canvas size, transparent index or palette), or null.</summary>
    public static string? Incompatibility(RepairPatch patch, ProjectDocument document) => patch.PaletteKey == PaletteKey(document) ? null
        : "The copied repair belongs to a canvas or palette that differs from this character's; copy the repair again.";

    public static PatchProposal Propose(ProjectCanvasRenderer renderer, int animation, int frame, RepairPatch patch, PatchTransfer? transfer = null)
    {
        ArgumentNullException.ThrowIfNull(renderer); ArgumentNullException.ThrowIfNull(patch); transfer ??= new();
        PatchProposal Unsupported(string why) => new(animation, frame, PatchTargetState.Unsupported, null, null, why);
        if (Incompatibility(patch, renderer.Document) is { } incompatible) return Unsupported(incompatible);
        FrameCanvas canvas;
        try { canvas = renderer.Render(animation, frame); }
        catch (NotSupportedException ex) { return Unsupported(ex.Message); }
        if (!canvas.HasOwnLayers) return Unsupported(canvas.SourceFrame >= 0 ? $"holds the pose of frame {canvas.SourceFrame + 1}; repair that frame" : "has no image layers");
        if (canvas.Limitation != null) return Unsupported(canvas.Limitation);
        var layers = renderer.Document.Model.Animations[animation].Frames[frame].Layers;
        var meta = renderer.Document.Model.Metadata;
        if (transfer.Mode == RepairTransferMode.ReplayOperation) return Replay(renderer, animation, frame, patch, transfer, canvas);
        var p = transfer.Mode == RepairTransferMode.EntireSelection ? patch.Selection : patch.Changes;
        if (p == null) return Unsupported("The copied repair has no selection to transfer; use Changed pixels.");
        var classification = p.Classify(canvas.Raster, transfer.ByColor);
        if (classification.IsFullyApplied) return new(animation, frame, PatchTargetState.AlreadyRepaired, classification, null, "already repaired");
        if (classification.Conflicts > 0 && transfer.Policy == PatchConflictPolicy.SkipConflictingFrames)
            return new(animation, frame, PatchTargetState.Conflicting, classification, null, $"skipped: {classification.Conflicts:N0} conflicting px");
        bool overwrite = transfer.Policy == PatchConflictPolicy.Overwrite;
        var region = p.ToMask(i => classification[i] == PatchPixelState.Compatible || overwrite && classification[i] == PatchPixelState.Conflict);
        if (region.IsEmpty) return new(animation, frame, PatchTargetState.Conflicting, classification, null, $"nothing applies: {classification.Conflicts:N0} conflicting px skipped");
        int layer = MapLayer(transfer.TargetLayer, patch.SourceLayerCount == layers.Count ? patch.SourceLayer : -1, layers.Count, canvas, region);
        var proposal = ProjectRegionRepair.Propose(renderer, animation, frame, p.AfterRaster(meta.Palette), region, new(RepairCopyMode.AllPixels, layer, transfer.ExactAcrossLayers));
        var state = classification.Conflicts == 0 ? PatchTargetState.Compatible : overwrite ? PatchTargetState.Conflicting : PatchTargetState.PartlyConflicting;
        if (proposal.Refusal != null) return new(animation, frame, PatchTargetState.Unsupported, classification, proposal, proposal.Refusal);
        if (proposal.ChangedPixels == 0) state = PatchTargetState.NothingToApply;
        string detail = $"{region.Count:N0} px to apply" + (classification.AlreadyApplied > 0 ? $", {classification.AlreadyApplied:N0} already repaired" : "")
            + (classification.Conflicts > 0 ? overwrite ? $", {classification.Conflicts:N0} conflicting px OVERWRITTEN" : $", {classification.Conflicts:N0} conflicting px left unchanged" : "");
        return new(animation, frame, state, classification, proposal, detail);
    }

    static int MapLayer(int requested, int sourceLayer, int layerCount, FrameCanvas canvas, CanvasMask region)
    {
        if (requested >= 0) return requested;
        if (sourceLayer >= 0 && sourceLayer < layerCount) return sourceLayer;
        return ProjectRegionRepair.AutoLayer(canvas, region);
    }

    static PatchProposal Replay(ProjectCanvasRenderer renderer, int animation, int frame, RepairPatch patch, PatchTransfer transfer, FrameCanvas canvas)
    {
        if (!patch.CanReplay) return new(animation, frame, PatchTargetState.Unsupported, null, null, patch.ReplayRefusal ?? "Replay is not available.");
        var op = patch.Operations[0]; var layers = renderer.Document.Model.Animations[animation].Frames[frame].Layers;
        var classification = patch.Changes.Classify(canvas.Raster, transfer.ByColor);
        RepairProposal proposal;
        switch (op.Kind)
        {
            case PatchOperationKind.RestoreBrush or PatchOperationKind.CopyRegion or PatchOperationKind.CloneBrush:
            {
                var source = op.SourceIsTarget ? canvas.Raster : op.Source ?? throw new InvalidOperationException("The operation has no recorded source.");
                int layer = MapLayer(transfer.TargetLayer, patch.SourceLayerCount == layers.Count ? op.Layer : -1, layers.Count, canvas, op.Region!);
                proposal = ProjectRegionRepair.Propose(renderer, animation, frame, source, op.Region!, new(op.Mode, layer, op.ExactAcrossLayers || transfer.ExactAcrossLayers, op.OffsetX, op.OffsetY));
                break;
            }
            case PatchOperationKind.ReplaceColor:
            {
                var result = ProjectColorEditing.ProposeReplace(renderer, animation, frame, op.Replacement!, transfer.TargetLayer >= 0 ? transfer.TargetLayer : -1);
                if (result.Proposal == null) return new(animation, frame, PatchTargetState.NothingToApply, classification, null, result.Detail);
                proposal = result.Proposal; break;
            }
            default:
            {
                int layer = transfer.TargetLayer >= 0 ? transfer.TargetLayer : op.Layer;
                if ((uint)layer >= (uint)layers.Count) return new(animation, frame, PatchTargetState.Unsupported, classification, null, $"has no layer {layer + 1} to replay the {op.Label.ToLowerInvariant()} on");
                proposal = ProjectBitmapEditing.ProposePaint(renderer, animation, frame, layer, op.Region!, (byte)op.Index);
                break;
            }
        }
        if (proposal.Refusal != null) return new(animation, frame, PatchTargetState.Unsupported, classification, proposal, proposal.Refusal);
        if (proposal.ChangedPixels == 0) return new(animation, frame, PatchTargetState.AlreadyRepaired, classification, null, "replay changes nothing");
        return new(animation, frame, PatchTargetState.Compatible, classification, proposal, $"replay: {proposal.ChangedPixels:N0} px change (recomputed from the recorded operation)");
    }
}
