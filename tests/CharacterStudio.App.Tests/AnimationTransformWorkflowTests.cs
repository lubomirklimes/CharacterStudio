using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App.Tests;

public sealed class AnimationTransformWorkflowTests
{
    // A 4×3 body that walks right by one pixel per frame, plus a hat (a prop) above it in frame 1 only.
    static readonly string[] Body = ["5555", "5115", "5555"];
    static RepairProject Project() => new(20, 14, [(Body, 3, 6), (Body, 4, 6), (Body, 5, 6)], [(Body, 8, 9)]);

    static async Task<CharacterEditorViewModel> Open(RepairProject p)
    {
        var vm = new CharacterEditorViewModel(); await vm.OpenProjectAsync(p.Directory); await vm.SelectionTask; return vm;
    }

    [UiFact] public async Task PreviewIsNonDestructiveAndApplyIsOneUndoStep()
    {
        using var p = Project(); using var vm = await Open(p);
        Assert.True(vm.TransformAnimationCommand.CanExecute(null)); Assert.True(vm.BeginTransform());
        Assert.True(vm.EditMode); Assert.Equal(EditTab.Transform, vm.EditTab); Assert.True(vm.IsTransformActive); // The Transform tab of the Edit workspace
        vm.TransformOffsetX = 2; vm.TransformOffsetY = -1;
        // The preview differs from the original, but nothing was changed.
        Assert.False(vm.LastComparison!.Identical); Assert.False(vm.IsDirty);
        var report = vm.UpdateTransformReport()!; Assert.Equal(3, report.Frames); Assert.Equal(0, report.ClippedFrames);
        Assert.Contains("layer offsets only", vm.TransformDetails); Assert.Contains("3 frame(s)", vm.TransformReport);
        var before = vm.FrameCanvasOf(0, 1)!.Raster.CopyIndices();
        Assert.True(await vm.ApplyTransformAsync()); Assert.True(vm.IsDirty);
        var project = ProjectFromVm(vm);
        Assert.Equal([(short)5, 6, 7], project.Model.Animations[0].Frames.Select(f => f.Layers[0].X));
        Assert.Equal((short)8, project.Model.Animations[1].Frames[0].Layers[0].X); // other animations untouched
        vm.UndoCommand.Execute(null); await vm.EditorTask;
        Assert.Equal(before, vm.FrameCanvasOf(0, 1)!.Raster.CopyIndices()); Assert.False(vm.IsDirty);
        vm.RedoCommand.Execute(null); await vm.EditorTask; Assert.Equal((short)6, ProjectFromVm(vm).Model.Animations[0].Frames[1].Layers[0].X);
        vm.EndTransform(); Assert.False(vm.IsTransformActive);
    }

    [UiFact] public async Task ClippingNeedsConfirmationAndSelectedFramesScopeLeavesOthers()
    {
        using var p = Project(); using var vm = await Open(p); vm.BeginTransform();
        string? asked = null; vm.ConfirmPrompt = text => { asked = text; return Task.FromResult(false); };
        vm.TransformOffsetX = 15; Assert.NotEmpty(vm.UpdateTransformReport() is { ClippedFrames: > 0 } ? "clipped" : "");
        Assert.Contains("outside", vm.TransformWarning);
        Assert.False(await vm.ApplyTransformAsync()); Assert.Contains("outside the canvas", asked); Assert.False(vm.IsDirty);
        vm.TransformOffsetX = 0; vm.TransformScale = 200; vm.TransformOrigin = TransformOrigin.CharacterAnchor;
        vm.SetTimelineSelection([0, 2], 2); vm.TransformScope = TransformScope.SelectedFrames;
        Assert.Equal(new[] { (0, 0), (0, 2) }, vm.TransformTargets());
        vm.ConfirmPrompt = _ => Task.FromResult(true);
        Assert.True(await vm.ApplyTransformAsync());
        var model = ProjectFromVm(vm).Model;
        Assert.Equal((ushort)4, model.Images.Single(i => i.Id == model.Animations[0].Frames[1].Layers[0].ImageId).Width); // frame 2 untouched
        Assert.Equal((ushort)8, model.Images.Single(i => i.Id == model.Animations[0].Frames[0].Layers[0].ImageId).Width);
        // The character anchor (bottom center of the measured frame) stayed fixed: the scaled frame's bottom is still row 9.
        Assert.Equal(9, vm.FrameCanvasOf(0, 2)!.Raster.VisibleBounds().Bottom);
    }

    [UiFact] public async Task AlignmentUsesTheChosenMeasurementFrameReferenceAndSelection()
    {
        using var p = Project(); using var vm = await Open(p); vm.BeginTransform();
        vm.TransformMeasureFrame = 2; Assert.Equal(new BoundsRect(4, 6, 8, 9), vm.MeasuredBounds());
        Assert.True(vm.AlignTransform(TransformAlignment.CenterHorizontally)); Assert.Equal(4, vm.TransformOffsetX);
        Assert.True(vm.AlignTransform(TransformAlignment.Bottom)); Assert.Equal(5, vm.TransformOffsetY);
        // Reference: Wave frame 1 (body at 8, 9).
        vm.SetReferenceFrame(1, 0); vm.TransformOffsetX = vm.TransformOffsetY = 0;
        Assert.True(vm.AlignTransform(TransformAlignment.ReferenceCenter)); Assert.Equal((4, 3), (vm.TransformOffsetX, vm.TransformOffsetY));
        vm.TransformOffsetY = 0; Assert.True(vm.AlignTransform(TransformAlignment.ReferenceBaseline)); Assert.Equal(3, vm.TransformOffsetY);
        Assert.True(vm.AlignTransform(TransformAlignment.MatchReferenceHeight)); Assert.Equal(100, vm.TransformScale);
        // Measurement limited to the selection: only the left two columns are measured.
        vm.SelectRectangle(0, 0, 6, 14); vm.TransformUseSelection = true; Assert.Equal(new BoundsRect(4, 6, 6, 9), vm.MeasuredBounds());
        vm.AnchorX = 10; vm.BaselineY = 12; vm.TransformOffsetX = vm.TransformOffsetY = 0;
        Assert.True(vm.AlignTransform(TransformAlignment.Anchor)); Assert.Equal((5, 3), (vm.TransformOffsetX, vm.TransformOffsetY));
        Assert.Contains(vm.TransformGuides, g => g.Kind == "measurement"); Assert.Contains(vm.TransformGuides, g => g.Kind == "reference");
    }

    [UiFact] public async Task MirrorWithPreviewMatchesTheCommittedFramesAndSurvivesSaveReopen()
    {
        using var p = Project(); using var vm = await Open(p); vm.BeginTransform();
        vm.TransformMirrorX = true; vm.TransformOrigin = TransformOrigin.CanvasCenter; vm.CompareView = CompareView.PixelDifference;
        vm.SelectedFrameIndex = 1; var preview = PreviewIndices(vm);
        Assert.True(await vm.ApplyTransformAsync()); vm.EndTransform();
        Assert.Equal(preview, vm.FrameCanvasOf(0, 1)!.Raster.CopyIndices());
        Assert.True(await vm.SaveAsync()); var reopened = ProjectDocument.Open(p.Directory);
        Assert.Equal(preview, new ProjectCanvasRenderer(reopened).Render(0, 1).Raster.CopyIndices());
    }

    static byte[] PreviewIndices(CharacterEditorViewModel vm) =>
        ProjectAnimationTransform.PreviewFrame(vm.CanvasRenderer!, 0, vm.SelectedFrameIndex, vm.CurrentTransform()!).CopyIndices();

    static ProjectDocument ProjectFromVm(CharacterEditorViewModel vm) => vm.CanvasRenderer!.Document;
}
