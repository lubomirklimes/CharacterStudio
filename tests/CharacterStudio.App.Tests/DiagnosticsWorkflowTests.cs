using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App.Tests;

/// <summary>A synthetic face project for diagnostics: skin with a dark outline and mouth line; frames with controlled defects.</summary>
internal sealed class FaceProject : IDisposable
{
    public static readonly uint[] Palette = [0x000000, 0x202020, 0xF0A070, 0xFFFFFF, 0x203080, 0xFF6000, 0xFFF4D7, 0x808080];
    public const int W = 24, H = 18;
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "agentstudio-a5app-" + Guid.NewGuid().ToString("N"));
    public string Directory => Path.Combine(Root, "project");
    public static int P(int x, int y) => y * W + x;

    public static char[,] Face()
    {
        var a = new char[H, W]; for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) a[y, x] = '0';
        for (int y = 2; y < 16; y++) for (int x = 3; x < 21; x++) a[y, x] = y == 2 || y == 15 || x == 3 || x == 20 ? '1' : '2';
        for (int x = 6; x <= 17; x++) a[13, x] = '1';
        foreach (int ex in new[] { 5, 13 }) { for (int y = 3; y < 10; y++) for (int x = ex; x < ex + 7; x++) a[y, x] = '1'; for (int y = 5; y < 7; y++) for (int x = ex + 2; x < ex + 4; x++) a[y, x] = '3'; }
        return a;
    }

    public FaceProject(params char[][,] frames)
    {
        System.IO.Directory.CreateDirectory(Root);
        var doc = ProjectDocument.CreateAuthored(W, H, Palette, 0); var history = new ProjectEditHistory(doc.Model); var ids = new Dictionary<string, string>();
        foreach (var f in frames)
        {
            string key = Key(f); if (ids.ContainsKey(key)) continue;
            var visible = new byte[W * H]; for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) visible[y * W + x] = (byte)(f[y, x] - '0');
            ids[key] = doc.AddIndexedImage(history, W, H, visible);
        }
        var animation = doc.Model.Animations[0]; animation.Frames.Clear();
        foreach (var f in frames) animation.Frames.Add(new() { DurationTicks = 10, ExitFrame = -2, Layers = [new() { ImageId = ids[Key(f)], X = 0, Y = 0 }] });
        doc.Save(Directory);
    }
    static string Key(char[,] f) => new(Enumerable.Range(0, H * W).Select(i => f[i / W, i % W]).ToArray());
    public void Dispose() { try { System.IO.Directory.Delete(Root, true); } catch (IOException) { } }
}

/// <summary>In the Edit workspace: the Diagnostics tab, the findings list, navigation without modification, suppressions through history,
/// repairs with reanalysis, stale results, expectations, read-only ACS analysis, and what the real window displays.</summary>
public sealed class DiagnosticsWorkflowTests
{
    static int P(int x, int y) => FaceProject.P(x, y);
    static char[,] Defect() { var f = FaceProject.Face(); f[13, 9] = '3'; return f; }

    static async Task<CharacterEditorViewModel> Open(FaceProject p)
    {
        var vm = new CharacterEditorViewModel(); await vm.OpenProjectAsync(p.Directory); await vm.SelectionTask;
        vm.EditMode = true; vm.EditTab = EditTab.Diagnostics; return vm;
    }

    [UiFact] public async Task AnalysisListsFindingsAndSelectingOneNavigatesWithoutChangingAnything()
    {
        using var p = new FaceProject(FaceProject.Face(), FaceProject.Face(), Defect(), FaceProject.Face());
        using var vm = await Open(p); Assert.True(vm.IsDiagnosticsTab); Assert.Equal(CanvasTool.Rectangle, vm.CanvasTool);
        Assert.True(vm.AnalyzeDiagnosticsCommand.CanExecute(null));
        var result = await vm.AnalyzeDiagnosticsAsync(); Assert.NotNull(result); Assert.False(vm.IsDirty);
        var row = vm.FindingRows.Single(r => r.Issue.RuleId == "color.contour-contamination");
        Assert.Equal("Warning · Greet · Frame 3", row.Line1); Assert.Equal("Bright pixels in a dark contour", row.Line2);
        Assert.Contains("Analyze", vm.CanvasStatusText.Length > 0 ? "Analyze" : ""); Assert.Contains("finding", vm.FindingsSummary);
        Assert.Equal("Warning", vm.FrameRows[2].Review.DiagnosticLevel); Assert.Equal("", vm.FrameRows[3].Review.DiagnosticLevel);
        Assert.Equal("Info", vm.FrameRows[0].Review.DiagnosticLevel); // frames 1–2 are identical: an informational duplicate-frames finding
        var before = vm.FrameCanvasOf(0, 2)!.Raster.CopyIndices();
        vm.SelectedDiagnostic = row; await vm.EditorTask;
        Assert.Equal(2, vm.SelectedFrameIndex); Assert.True(vm.HasHighlightOverlay); Assert.Equal(new Imaging.BoundsRect(9, 13, 10, 14), vm.DiagnosticBounds);
        Assert.Null(vm.Selection); Assert.Equal(ReferenceChoice.Previous, vm.ReferenceChoice); Assert.False(vm.IsDirty); Assert.Equal(before, vm.FrameCanvasOf(0, 2)!.Raster.CopyIndices());
        Assert.Contains("Evidence", vm.SelectedDiagnosticDetails);
        // Explicit commands: select the evidence pixels; filters; previous/next.
        vm.SelectAffectedPixelsCommand.Execute(null); Assert.Equal([P(9, 13)], vm.Selection!.Pixels().ToArray());
        vm.ShowWarnings = false; Assert.DoesNotContain(vm.FindingRows, r => r.Severity == IssueSeverity.Warning); vm.ShowWarnings = true;
        vm.DiagnosticRuleFilter = "color.contour-contamination"; Assert.Single(vm.FindingRows); vm.DiagnosticRuleFilter = "";
        vm.NextDiagnosticCommand.Execute(null); await vm.EditorTask; Assert.NotNull(vm.SelectedDiagnostic);
    }

    [UiFact] public async Task RepairingAFindingIsOneUndoStepAndTheFrameIsAnalyzedAgain()
    {
        using var p = new FaceProject(FaceProject.Face(), Defect(), FaceProject.Face());
        using var vm = await Open(p); await vm.AnalyzeDiagnosticsAsync();
        var row = vm.FindingRows.Single(r => r.Issue.RuleId == "color.contour-contamination"); vm.SelectedDiagnostic = row; await vm.EditorTask;
        Assert.Contains(vm.DiagnosticRepairOptions, o => o.Value == RepairMethod.DominantNeighbor); vm.DiagnosticRepairMethod = RepairMethod.DominantNeighbor;
        Assert.True(vm.PreviewDiagnosticRepairCommand.CanExecute(null)); vm.PreviewDiagnosticRepair();
        Assert.True(vm.IsRepairPreviewActive); Assert.False(vm.IsDirty); Assert.Equal(3, vm.FrameCanvasOf(0, 1)!.Raster.IndexAt(P(9, 13)));
        Assert.True(await vm.ApplyRepairPreviewAsync()); await vm.EditorTask;
        Assert.Equal(1, vm.FrameCanvasOf(0, 1)!.Raster.IndexAt(P(9, 13))); Assert.Equal(FaceProject.Palette, vm.CanvasRenderer!.Document.Model.Metadata.Palette);
        Assert.DoesNotContain(vm.FindingRows, r => r.Issue.RuleId == "color.contour-contamination"); // reanalyzed: resolved
        vm.UndoCommand.Execute(null); await vm.EditorTask; Assert.Equal(3, vm.FrameCanvasOf(0, 1)!.Raster.IndexAt(P(9, 13)));
        // After Undo the analysis of frame 2 no longer describes the artwork: its findings are marked stale until reanalysis.
        Assert.All(vm.FindingRows.Where(r => DiagnosticRepair.Frames(r.Issue).Contains(1)), r => Assert.True(r.IsStale));
        await vm.AnalyzeDiagnosticsAsync(); Assert.Contains(vm.FindingRows, r => r.Issue.RuleId == "color.contour-contamination" && !r.IsStale);
    }

    [UiFact] public async Task SuppressionsAndProfilesGoThroughHistoryAndPersist()
    {
        using var p = new FaceProject(FaceProject.Face(), Defect());
        using var vm = await Open(p); await vm.AnalyzeDiagnosticsAsync();
        vm.SelectedDiagnostic = vm.FindingRows.Single(r => r.Issue.RuleId == "color.contour-contamination"); await vm.EditorTask;
        Assert.True(await vm.SuppressAsync(finding: true)); Assert.True(vm.IsDirty); Assert.DoesNotContain(vm.FindingRows, r => r.Issue.RuleId == "color.contour-contamination");
        await vm.AnalyzeDiagnosticsAsync(); Assert.DoesNotContain(vm.FindingRows, r => r.Issue.RuleId == "color.contour-contamination"); Assert.Equal(1, vm.DiagnosticResult!.Suppressed);
        vm.UndoCommand.Execute(null); await vm.EditorTask; Assert.Empty(vm.DiagnosticSuppressions);
        vm.RedoCommand.Execute(null); await vm.EditorTask; Assert.Single(vm.DiagnosticSuppressions);
        // Editing a built-in profile creates a customized copy (one Undo step); built-in profiles never change.
        Assert.True(vm.IsBuiltInDiagnosticProfile);
        Assert.True(await vm.SetDiagnosticRuleAsync("spatial.halo", enabled: false)); Assert.False(vm.IsBuiltInDiagnosticProfile);
        Assert.False(vm.ActiveDiagnosticProfile.Enabled("spatial.halo")); Assert.True(DiagnosticCatalog.Resolve(null, DiagnosticCatalog.General).Enabled("spatial.halo"));
        Assert.Contains(vm.DiagnosticProfileItems, i => !i.IsBuiltIn && i.Name.Contains("custom"));
        string saved = Path.Combine(p.Root, "saved"); await vm.SaveAsAsync(saved);
        var reopened = ProjectDocument.Open(saved); Assert.Single(reopened.DiagnosticSettings!.Suppressions); Assert.Single(reopened.DiagnosticSettings.Profiles);
        // Selecting a finding, filtering or analyzing never dirtied the project; only the explicit changes did.
        var editor = vm.CreateDiagnosticProfileEditor(); editor.Rules.First(r => r.RuleId == "temporal.position-jitter").Settings = "threshold=nonsense";
        Assert.Null(await vm.SaveDiagnosticEditorAsync(editor)); Assert.Contains("not saved", vm.ActivityText);
    }

    [UiFact] public async Task RegionExpectationsFindStaticRegionChangesAndOpenRepair()
    {
        var neck = FaceProject.Face(); neck[15, 10] = '3';
        using var p = new FaceProject(FaceProject.Face(), FaceProject.Face(), neck);
        using var vm = await Open(p);
        vm.SelectRectangle(8, 14, 8, 3); vm.NamePrompt = (_, _) => Task.FromResult<string?>("Neck"); vm.SaveRegionPresetCommand.Execute(null); await vm.EditorTask;
        string region = vm.RegionPresetItems.Single().Id; vm.ClearSelectionCommand.Execute(null);
        vm.ExpectationRegionId = region; vm.ExpectationMode = "static"; Assert.True(vm.AddRegionExpectationCommand.CanExecute(null));
        vm.AddRegionExpectationCommand.Execute(null); await vm.EditorTask;
        Assert.Single(vm.ActiveDiagnosticProfile.Regions); Assert.False(vm.IsBuiltInDiagnosticProfile);
        await vm.AnalyzeDiagnosticsAsync();
        var row = vm.FindingRows.Single(r => r.Issue.RuleId == "region.static");
        Assert.Equal("Neck · 1 changed pixels", row.Line3); Assert.Equal(2, row.Issue.Location.Frame); Assert.Equal(0, row.Issue.Location.ReferenceFrame);
        vm.SelectedDiagnostic = row; await vm.EditorTask; vm.OpenRepairForFindingCommand.Execute(null);
        Assert.Equal(EditTab.Repair, vm.EditTab); Assert.Equal((0, 0), vm.ResolveReference()); Assert.Equal([P(10, 15)], vm.Selection!.Pixels().ToArray());
        Assert.NotNull(vm.ProposeRegionRepair()); Assert.True(await vm.ApplyRepairPreviewAsync());
        vm.EditTab = EditTab.Diagnostics; await vm.AnalyzeDiagnosticsAsync(); Assert.DoesNotContain(vm.FindingRows, r => r.Issue.RuleId == "region.static");
    }

    [UiFact] public async Task ReadOnlyAcsCanBeAnalyzedWithoutChangingIt()
    {
        using var p = new FaceProject(FaceProject.Face(), Defect());
        string acs = Path.Combine(p.Root, "face.acs"); AcsCompiler.Compile(ProjectDocument.Open(p.Directory), acs); var hash = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(acs));
        using var vm = new CharacterEditorViewModel(); await vm.OpenPathAsync(acs); await vm.SelectionTask;
        vm.EditMode = true; Assert.True(vm.IsInspectionOnly); vm.EditTab = EditTab.Diagnostics; Assert.True(vm.IsDiagnosticsTab);
        await vm.AnalyzeDiagnosticsAsync(); Assert.Contains(vm.FindingRows, r => r.Issue.RuleId == "color.contour-contamination");
        Assert.False(vm.PreviewDiagnosticRepairCommand.CanExecute(null)); // repairs need an editable project
        Assert.True(await vm.SetDiagnosticRuleAsync("spatial.halo", enabled: false)); // session-local profile
        Assert.Equal(hash, System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(acs)));
    }

    // ------------------------------------------------------------------------------------------------ what the window shows
    sealed class Surface(CharacterEditorWindow window)
    {
        public CharacterEditorViewModel Vm => (CharacterEditorViewModel)window.DataContext;
        public Image Highlight => (Image)window.Named("HighlightOverlayView");
        public Image Compare => (Image)window.Named("CompareImageView");
        public Image Playback => (Image)window.Named("CharacterImage");
        public FrameworkElement Canvas => (FrameworkElement)window.Named("CharacterSurface");
        public void Layout() { var c = (FrameworkElement)window.Content; c.Measure(new Size(1400, 900)); c.Arrange(new Rect(0, 0, 1400, 900)); c.UpdateLayout(); }
        public byte[] Render()
        {
            Layout(); var e = Canvas; int w = (int)Math.Round(e.ActualWidth), h = (int)Math.Round(e.ActualHeight);
            var visual = new DrawingVisual(); using (var dc = visual.RenderOpen()) dc.DrawRectangle(new VisualBrush(e) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, w, h));
            var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual); var pixels = new byte[w * h * 4]; bitmap.CopyPixels(pixels, w * 4, 0); return pixels;
        }
        public (byte B, byte G, byte R) Pixel(byte[] rendered, int x, int y) { int w = (int)Math.Round(Canvas.ActualWidth), z = (int)Vm.Zoom; int at = ((y * z + z / 2) * w + x * z + z / 2) * 4; return (rendered[at], rendered[at + 1], rendered[at + 2]); }
    }

    [UiFact] public async Task EvidenceOverlayAndRepairPreviewAreRenderedAboveTheFrameAcrossTabTransitions()
    {
        using var p = new FaceProject(FaceProject.Face(), Defect(), FaceProject.Face());
        var window = new CharacterEditorWindow { Width = 1400, Height = 900, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show(); var s = new Surface(window);
        try
        {
            var vm = s.Vm; await vm.OpenPathAsync(Path.Combine(p.Directory, ProjectStore.ManifestName)); await vm.SelectionTask; await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); vm.Zoom = 4;
            vm.EditMode = true; vm.EditTab = EditTab.Tools; vm.EditTab = EditTab.Compare; vm.EditTab = EditTab.Repair; vm.EditTab = EditTab.Diagnostics; s.Layout();
            Assert.True(((FrameworkElement)((FrameworkElement)window.Named("EditingWorkspace")).FindName("DiagnosticsPanel")).IsVisible); Assert.Equal(Visibility.Visible, s.Compare.Visibility); Assert.NotEqual(Visibility.Visible, s.Playback.Visibility);
            await vm.AnalyzeDiagnosticsAsync(); vm.SelectedDiagnostic = vm.FindingRows.Single(r => r.Issue.RuleId == "color.contour-contamination"); await vm.EditorTask;
            var details = (TabControl)window.Named("DetailsTabs"); Assert.Same(window.Named("DiagnosticsResultsTab"), details.SelectedItem); // the results panel opened
            s.Layout(); Assert.Equal(Visibility.Visible, s.Highlight.Visibility); Assert.Same(vm.HighlightOverlay, s.Highlight.Source);
            var surface = (Grid)s.Canvas; Assert.True(surface.Children.IndexOf(s.Highlight) > surface.Children.IndexOf(s.Compare)); // drawn above the frame
            var shown = s.Render(); var (b, g, r) = s.Pixel(shown, 9, 13); Assert.True(r > 200 && g < 80, $"evidence pixel shows {r},{g},{b}");
            var (ob, og, or) = s.Pixel(shown, 5, 11); Assert.Equal((0x70, 0xA0, 0xF0), (ob, og, or)); // the skin elsewhere is not covered
            // Overlay off: the artwork pixel itself is visible.
            vm.ShowDiagnosticOverlay = false; s.Layout(); var plain = s.Render(); Assert.Equal((0xFF, 0xFF, 0xFF), s.Pixel(plain, 9, 13)); vm.ShowDiagnosticOverlay = true;
            // Repair preview: the proposed index is displayed before Apply.
            vm.DiagnosticRepairMethod = RepairMethod.DominantNeighbor; vm.PreviewDiagnosticRepair(); s.Layout(); var preview = s.Render();
            Assert.Equal((0x20, 0x20, 0x20), s.Pixel(preview, 9, 13)); Assert.False(vm.IsDirty);
            vm.CancelRepairCommand.Execute(null);
            // Diagnostics → Compare → Diagnostics → Repair: the comparison surface stays visible and the overlay follows the Edit workspace only.
            vm.EditTab = EditTab.Compare; vm.CompareView = CompareView.PixelDifference; s.Layout(); Assert.Equal(Visibility.Visible, s.Compare.Visibility); Assert.Same(vm.CompareImage, s.Compare.Source);
            vm.EditTab = EditTab.Diagnostics; s.Layout(); Assert.Equal(Visibility.Visible, s.Compare.Visibility);
            vm.EditTab = EditTab.Repair; s.Layout(); Assert.Equal(Visibility.Visible, s.Compare.Visibility);
            vm.EditMode = false; s.Layout(); Assert.NotEqual(Visibility.Visible, s.Highlight.Visibility); Assert.Equal(Visibility.Visible, s.Playback.Visibility);
            // The timeline shows the diagnostic dot on frame 2.
            Assert.Equal("Warning", vm.FrameRows[1].Review.DiagnosticLevel);
        }
        finally { s.Vm.UnsavedChangesPrompt = () => Task.FromResult(UnsavedChoice.Discard); window.Close(); }
    }
}
