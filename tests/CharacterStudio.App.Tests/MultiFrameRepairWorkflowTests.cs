using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App.Tests;

public sealed class MultiFrameRepairWorkflowTests
{
    static readonly string[] Good = ["..55..", ".5115.", "511115", "511115"];
    static readonly string[] Bad = ["..55..", ".5135.", "511135", "511115"];
    static readonly string[] Hand = ["..55..", ".5115.", "333115", "333115"]; // moving content crossing the region edge
    static readonly int[] Defects = [3, 7, 8, 15, 22];

    static RepairProject Project() => new(14, 10, Enumerable.Range(0, 30).Select(f => (f == 26 ? Hand : Defects.Contains(f) ? Bad : Good, 4, 2)));

    static async Task<CharacterEditorViewModel> Open(RepairProject p)
    {
        var vm = new CharacterEditorViewModel(); await vm.OpenProjectAsync(p.Directory); await vm.SelectionTask;
        vm.CompareMode = true; vm.SetReferenceFrame(0, 0); vm.SelectRectangle(5, 2, 5, 4); vm.CompareView = CompareView.PixelDifference; return vm;
    }

    [UiFact] public async Task AnalysisMarksTheTimelineAndNextDifferentFrameNavigates()
    {
        using var p = Project(); using var vm = await Open(p);
        Assert.True(vm.AnalyzeRegionCommand.CanExecute(null)); await vm.AnalyzeRegionAsync();
        Assert.Contains("29 frames analyzed", vm.AnalysisSummary); Assert.Contains("6 differ", vm.AnalysisSummary); Assert.Contains("1 risky", vm.AnalysisSummary);
        Assert.Equal(FrameReviewStatus.Matching, vm.FrameRows[1].Review.Status); Assert.True(vm.FrameRows[0].Review.IsReference);
        Assert.Equal(FrameReviewStatus.Different, vm.FrameRows[3].Review.Status); Assert.Contains("2 px", vm.FrameRows[3].Review.ToolTip);
        Assert.Contains("continues outside the region", vm.FrameRows[26].Review.ToolTip);
        vm.RegionIsStatic = true; Assert.Contains("Static-region inconsistency", vm.FrameRows[3].Review.ToolTip);
        vm.SelectedFrameIndex = 0;
        var visited = new List<int>(); while (vm.NextDifferentCommand.CanExecute(null)) { vm.NextDifferentCommand.Execute(null); visited.Add(vm.SelectedFrameIndex); }
        Assert.Equal([3, 7, 8, 15, 22, 26], visited);
        vm.PreviousDifferentCommand.Execute(null); Assert.Equal(22, vm.SelectedFrameIndex);
        // Changing the region invalidates the analysis and its markers.
        vm.SelectRectangle(5, 3, 4, 2); Assert.False(vm.HasAnalysis); Assert.Equal(FrameReviewStatus.None, vm.FrameRows[3].Review.Status);
    }

    [UiFact] public async Task ApplyAndNextRepairsOneFrameAtATimeAndKeepsTheSetup()
    {
        using var p = Project(); using var vm = await Open(p); await vm.AnalyzeRegionAsync();
        vm.SelectedFrameIndex = 0; vm.NextDifferentCommand.Execute(null); Assert.Equal(3, vm.SelectedFrameIndex);
        Assert.True(await vm.ApplyAndMoveAsync(1)); Assert.Equal(7, vm.SelectedFrameIndex);
        Assert.Equal(FrameReviewStatus.Repaired, vm.FrameRows[3].Review.Status); Assert.True(vm.HasAnalysis); Assert.True(vm.HasSelection); Assert.Equal((0, 0), vm.ResolveReference());
        vm.SkipAndNextCommand.Execute(null); Assert.Equal(8, vm.SelectedFrameIndex); Assert.Equal(FrameReviewStatus.Skipped, vm.FrameRows[7].Review.Status);
        Assert.True(await vm.ApplyAndMoveAsync(1)); Assert.Equal(15, vm.SelectedFrameIndex);
        // Each explicit application is its own Undo step.
        vm.UndoCommand.Execute(null); await vm.EditorTask;
        Assert.NotEqual(vm.FrameCanvasOf(0, 0)!.Raster.CopyIndices(), vm.FrameCanvasOf(0, 8)!.Raster.CopyIndices());
        Assert.Equal(vm.FrameCanvasOf(0, 0)!.Raster.CopyIndices(), vm.FrameCanvasOf(0, 3)!.Raster.CopyIndices());
    }

    [UiFact] public async Task BulkReviewExcludesRiskyFramesAndAppliesOneUndoStep()
    {
        using var p = Project(); using var vm = await Open(p);
        var before = Enumerable.Range(0, 30).Select(f => vm.FrameCanvasOf(0, f)!.Raster.CopyIndices()).ToArray();
        vm.RepairScope = RepairScope.Animation; var rows = vm.PrepareBulkRepair()!;
        Assert.Equal(29, rows.Count); Assert.Equal(6, rows.Count(r => r.Analysis.Review == RegionReview.Different));
        Assert.Equal(Defects, rows.Where(r => r.Include).Select(r => r.Analysis.Frame)); // the risky hand frame is not selected
        var hand = rows.Single(r => r.Analysis.Frame == 26); Assert.True(hand.IsRisky); Assert.True(hand.CanInclude); Assert.False(hand.Include);
        Assert.Equal(FrameReviewStatus.Target, vm.FrameRows[3].Review.Status);
        rows.Single(r => r.Analysis.Frame == 15).Include = false; Assert.Equal(FrameReviewStatus.Different, vm.FrameRows[15].Review.Status);
        Assert.True(await vm.ApplyBulkRepairAsync(rows));
        foreach (int f in new[] { 3, 7, 8, 22 }) Assert.Equal(before[0], vm.FrameCanvasOf(0, f)!.Raster.CopyIndices());
        Assert.Equal(before[15], vm.FrameCanvasOf(0, 15)!.Raster.CopyIndices()); Assert.Equal(before[26], vm.FrameCanvasOf(0, 26)!.Raster.CopyIndices());
        Assert.Equal(FrameReviewStatus.Repaired, vm.FrameRows[7].Review.Status); Assert.Equal(FrameReviewStatus.Skipped, vm.FrameRows[15].Review.Status);
        vm.UndoCommand.Execute(null); await vm.EditorTask;
        for (int f = 0; f < 30; f++) Assert.Equal(before[f], vm.FrameCanvasOf(0, f)!.Raster.CopyIndices());
        vm.RedoCommand.Execute(null); await vm.EditorTask; Assert.Equal(before[0], vm.FrameCanvasOf(0, 22)!.Raster.CopyIndices());
        Assert.True(await vm.SaveAsync()); var reopened = new ProjectCanvasRenderer(ProjectDocument.Open(p.Directory));
        Assert.Equal(before[0], reopened.Render(0, 8).Raster.CopyIndices());
    }

    [UiFact] public async Task ScopesAndStaleReviewsAreHandled()
    {
        using var p = Project(); using var vm = await Open(p); vm.SelectedFrameIndex = 10;
        Assert.Equal([10], vm.RepairTargets(RepairScope.CurrentFrame)); Assert.Equal([11], vm.RepairTargets(RepairScope.NextFrame)); Assert.Equal([9], vm.RepairTargets(RepairScope.PreviousFrame));
        Assert.Equal(Enumerable.Range(11, 19), vm.RepairTargets(RepairScope.FollowingFrames)); Assert.Equal(Enumerable.Range(1, 9), vm.RepairTargets(RepairScope.PrecedingFrames)); // frame 1 is the reference
        vm.RepairRangeFrom = 5; vm.RepairRangeTo = 9; Assert.Equal([4, 5, 6, 7, 8], vm.RepairTargets(RepairScope.FrameRange));
        vm.SetTimelineSelection([3, 7, 12], 12); Assert.Equal([3, 7, 12], vm.RepairTargets(RepairScope.SelectedFrames));
        vm.RepairScope = RepairScope.SelectedFrames; var rows = vm.PrepareBulkRepair()!; Assert.Equal(3, rows.Count);
        // Another edit after the review: applying the stale review is refused.
        Assert.True(vm.ApplyTimelineDuration([12], 20));
        Assert.False(await vm.ApplyBulkRepairAsync(rows)); Assert.Contains("review again", vm.ActivityText);
    }
}
