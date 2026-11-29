using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.Tests;

public sealed class MultiFrameRepairTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-a4-" + Guid.NewGuid().ToString("N"));
    public MultiFrameRepairTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    static readonly string[] Body = ["..55..", ".5115.", "511115", "511115"];
    static readonly string[] Damaged = ["..55..", ".5135.", "511135", "511115"];
    static readonly int[] DefectFrames = [4, 9, 10, 20];
    static CanvasMask Region => CanvasMask.FromRectangle(14, 10, new(4, 2, 10, 6));

    /// <summary>30 frames walking right by one pixel every 10 frames is not used: the body stays put so the region is static; frames in
    /// <see cref="DefectFrames"/> carry a damaged image (9 and 10 share one, also used by frame 25 of another animation).</summary>
    static (ProjectDocument Doc, ProjectEditHistory History) Thirty()
    {
        var (doc, history) = RepairFixture.Create(14, 10);
        string good = RepairFixture.Image(doc, history, Body), padded = RepairFixture.Image(doc, history, [".......", "...55..", "..5115.", ".511115", ".511115"]);
        string damaged = RepairFixture.Image(doc, history, Damaged), shared = RepairFixture.Image(doc, history, Damaged);
        for (int f = 0; f < 30; f++)
        {
            if (f == 9 || f == 10) RepairFixture.Frame(doc, 0, f, (shared, 4, 2));
            else if (DefectFrames.Contains(f)) RepairFixture.Frame(doc, 0, f, (damaged, 4, 2));
            else if (f % 3 == 1) RepairFixture.Frame(doc, 0, f, (padded, 3, 1)); // same artwork, different crop and offset
            else RepairFixture.Frame(doc, 0, f, (good, 4, 2));
        }
        doc.Model.Animations.Add(new() { Name = "Other", StoredName = "Other", ReturnType = 2, Frames = [new() { DurationTicks = 10, ExitFrame = -2, Layers = [new() { ImageId = shared, X = 4, Y = 2 }] }] });
        return (doc, new ProjectEditHistory(doc.Model));
    }

    static IReadOnlyList<RegionAnalysis> Analyze(ProjectDocument doc, ComparisonOptions? options = null)
    {
        var renderer = new ProjectCanvasRenderer(doc); var reference = renderer.Render(0, 0).Raster;
        return ProjectRegionAnalysis.AnalyzeAsync(renderer, Enumerable.Range(1, 29).Select(f => (0, f)).ToArray(), reference, Region, options ?? new()).GetAwaiter().GetResult();
    }

    [Fact] public void AnalysisFindsExactlyTheControlledDefectsAcrossCropOffsets()
    {
        var (doc, _) = Thirty(); var results = Analyze(doc);
        Assert.Equal(DefectFrames, results.Where(r => r.Review == RegionReview.Different).Select(r => r.Frame));
        var defect = results.Single(r => r.Frame == 4);
        Assert.Equal(2, defect.Changed); Assert.Equal(new BoundsRect(7, 3, 9, 5), defect.Bounds); Assert.Equal(24, defect.Considered);
        Assert.Null(defect.Risk); Assert.Contains("Static-region inconsistency", defect.Describe(true)); Assert.Contains("candidate for review", defect.Describe(false));
        Assert.All(results.Where(r => r.Frame % 3 == 1 && !DefectFrames.Contains(r.Frame)), r => Assert.Equal(RegionReview.Identical, r.Review));
    }

    [Fact] public void MovingContentCrossingTheRegionIsFlaggedAsRisky()
    {
        var (doc, history) = RepairFixture.Create(14, 10);
        string body = RepairFixture.Image(doc, history, Body), hand = RepairFixture.Image(doc, history, "33", "33");
        RepairFixture.Frame(doc, 0, 0, (body, 4, 2));
        RepairFixture.Frame(doc, 0, 1, (hand, 3, 3), (body, 4, 2)); // a hand entering the region from the left edge
        var renderer = new ProjectCanvasRenderer(doc);
        var r = ProjectRegionAnalysis.AnalyzeFrame(renderer, 0, 1, renderer.Render(0, 0).Raster, Region, new());
        Assert.Equal(RegionReview.Different, r.Review); Assert.True(r.EdgeContact > 0); Assert.Contains("continues outside the region", r.Risk);
    }

    [Fact] public void BulkRepairIsOneUndoStepReusesResultsAndLeavesEverythingElseUnchanged()
    {
        var (doc, history) = Thirty(); var renderer = new ProjectCanvasRenderer(doc); var reference = renderer.Render(0, 0).Raster;
        var before = Enumerable.Range(0, 30).Select(f => renderer.Render(0, f).Raster).ToArray(); var other = renderer.Render(1, 0).Raster.CopyIndices();
        int images = doc.Model.Images.Count;
        var proposals = DefectFrames.Select(f => ProjectRegionRepair.Propose(renderer, 0, f, reference, Region)).ToArray();
        var summary = doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan(proposals), "Repair region in 4 frames");
        // Frames 4 and 20 use an image only they use (replaced in place); 9 and 10 share an image also used elsewhere: one copy, reused.
        Assert.Equal(1, summary.ImagesReplaced); Assert.Equal(1, summary.ImagesCreated); Assert.Equal(1, summary.ReusedResults); Assert.Equal(images + 1, doc.Model.Images.Count);
        var after = new ProjectCanvasRenderer(doc);
        Assert.All(Analyze(doc), r => Assert.Equal(RegionReview.Identical, r.Review));
        for (int f = 0; f < 30; f++)
        {
            var a = before[f]; var b = after.Render(0, f).Raster;
            for (int i = 0; i < a.PixelCount; i++) if (!Region[i]) Assert.Equal(a.IndexAt(i), b.IndexAt(i));
            if (!DefectFrames.Contains(f)) Assert.Equal(a.CopyIndices(), b.CopyIndices());
        }
        Assert.Equal(other, after.Render(1, 0).Raster.CopyIndices()); // the shared image keeps the defect where it was not repaired
        Assert.True(history.CanUndo); history.Undo();
        var undone = new ProjectCanvasRenderer(doc); for (int f = 0; f < 30; f++) Assert.Equal(before[f].CopyIndices(), undone.Render(0, f).Raster.CopyIndices());
        Assert.Equal(images, doc.Model.Images.Count); Assert.False(history.CanUndo);
        history.Redo(); Assert.All(Analyze(doc), r => Assert.Equal(RegionReview.Identical, r.Review));
    }

    [Fact] public void FailingBatchChangesNothing()
    {
        var (doc, history) = Thirty(); var renderer = new ProjectCanvasRenderer(doc);
        var good = ProjectRegionRepair.Propose(renderer, 0, 4, renderer.Render(0, 0).Raster, Region);
        var plan = ProjectRegionRepair.Plan([good]);
        plan.Layers.Add(new(0, 9, 0, new LayerContent(6, 4, Enumerable.Repeat((byte)200, 24).ToArray()), 4, 2)); // index 200 is not in the palette
        string before = string.Join("|", Enumerable.Range(0, 30).Select(f => Convert.ToHexString(renderer.Render(0, f).Raster.CopyIndices())));
        Assert.ThrowsAny<ArgumentException>(() => doc.ApplyCanvasEdit(history, plan, "Broken batch"));
        var check = new ProjectCanvasRenderer(doc);
        Assert.Equal(before, string.Join("|", Enumerable.Range(0, 30).Select(f => Convert.ToHexString(check.Render(0, f).Raster.CopyIndices()))));
        Assert.False(history.CanUndo); doc.Validate();
    }

    [Fact] public async Task AnalysisCanBeCancelledAndReportsProgressIncrementally()
    {
        var (doc, _) = Thirty(); var renderer = new ProjectCanvasRenderer(doc); using var cancel = new CancellationTokenSource(); int seen = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ProjectRegionAnalysis.AnalyzeAsync(renderer, Enumerable.Range(0, 30).Select(f => (0, f)).ToArray(),
            renderer.Render(0, 0).Raster, Region, new(), _ => { if (++seen == 5) cancel.Cancel(); return Task.CompletedTask; }, cancel.Token));
        Assert.Equal(5, seen);
    }

    [Fact] public async Task TwoHundredFramesAt512AreAnalyzedQuickly()
    {
        var doc = ProjectDocument.CreateAuthored(512, 512, RepairFixture.Palette, 0); var history = new ProjectEditHistory(doc.Model);
        var rows = Enumerable.Range(0, 380).Select(y => new string(Enumerable.Range(0, 220).Select(x => (char)('1' + (x * 7 + y * 3) % 6)).ToArray())).ToArray();
        string a = RepairFixture.Image(doc, history, rows), b = RepairFixture.Image(doc, history, rows.Select((r, y) => y == 200 ? "5" + r[1..] : r).ToArray());
        for (int f = 0; f < 200; f++) RepairFixture.Frame(doc, 0, f, (f % 17 == 3 ? b : a, 146, 80));
        var renderer = new ProjectCanvasRenderer(doc); var region = CanvasMask.FromRectangle(512, 512, new(140, 270, 300, 300));
        var started = System.Diagnostics.Stopwatch.StartNew();
        var results = await ProjectRegionAnalysis.AnalyzeAsync(renderer, Enumerable.Range(0, 200).Select(f => (0, f)).ToArray(), renderer.Render(0, 0).Raster, region, new());
        var elapsed = started.Elapsed;
        Assert.Equal(Enumerable.Range(0, 200).Where(f => f % 17 == 3), results.Where(r => r.Review == RegionReview.Different).Select(r => r.Frame));
        Assert.True(elapsed < TimeSpan.FromSeconds(10), elapsed.ToString());
    }

    [Fact] public void RepairedAnimationSurvivesSaveReopenAndCompile()
    {
        var (doc, history) = Thirty(); var renderer = new ProjectCanvasRenderer(doc); var reference = renderer.Render(0, 0).Raster;
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan(DefectFrames.Select(f => ProjectRegionRepair.Propose(renderer, 0, f, reference, Region))), "Repair");
        string saved = Path.Combine(root, "p"); doc.Save(saved); var reopened = ProjectDocument.Open(saved);
        Assert.All(Analyze(reopened), r => Assert.Equal(RegionReview.Identical, r.Review));
        string acs = Path.Combine(root, "a.acs"); AcsCompiler.Compile(reopened, acs); var compiled = AcsDocument.Open(acs);
        var x = reopened.DecodeAnimation(0); var y = compiled.DecodeAnimation(0);
        for (int f = 0; f < x.Frames.Count; f++) Assert.Equal(x.Frames[f].ToArray(), y.Frames[f].ToArray());
        Assert.Equal(x.DurationsMs, y.DurationsMs);
    }
}
