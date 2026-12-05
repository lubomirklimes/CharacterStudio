using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App.Tests;

/// <summary>In the Edit workspace: Select by Color and Magic Wand inside a named region with the selection modifiers, Replace Color
/// previews and commits (single frame and reviewed multi-frame), the status bar context, and no instructional text over the artwork.</summary>
public sealed class ColorToolsWorkflowTests
{
    static readonly string[] Face =
    [
        "............",
        ".555....555.",
        ".565....565.",
        ".555....555.",
        "..55556555..",
        "..51141115..",
        "..55555565..",
        "............",
    ];
    static readonly string[] FaceMoved = ["............", ".555....555.", ".565....565.", ".555....555.", "..55555555..", "..51111115..", "..55655555..", "............"];
    static int P(int x, int y) => y * 12 + x;

    static RepairProject Project() => new(12, 8, [(Face, 0, 0), (FaceMoved, 0, 0), (Face, 0, 0)], null, (doc, history) =>
        doc.SetRegionPresets(history, [ProjectDocument.CreateRegionPreset("region-001", "Mouth", CanvasMask.FromRectangle(12, 8, new(2, 4, 10, 7)))], "Mouth region"));

    static async Task<CharacterEditorViewModel> Open(RepairProject p)
    {
        var vm = new CharacterEditorViewModel(); await vm.OpenProjectAsync(p.Directory); await vm.SelectionTask;
        vm.EditMode = true; vm.EditTab = EditTab.Tools; return vm;
    }

    [UiFact] public async Task SelectByColorAndMagicWandOnlyChangeTheSelectionInsideTheRegion()
    {
        using var p = Project(); using var vm = await Open(p);
        vm.CanvasTool = CanvasTool.SelectColor; Assert.True(vm.IsColorSelectTool); Assert.Equal(EditTab.Tools, vm.EditTab);
        vm.ColorLimit = "preset:region-001"; vm.ColorMatchMode = ColorMatchMode.ExactIndex;
        long revision = vm.IsDirty ? 1 : 0;
        Assert.False(vm.BeginCanvasGesture(6, 4)); // a click: no drag gesture
        Assert.Equal([P(6, 4), P(8, 6)], vm.Selection!.Pixels().ToArray()); Assert.False(vm.IsDirty); // the eye highlights are outside the region
        Assert.Contains("2 px match index 6 inside 'Mouth'", vm.ActivityText);
        // Shift adds the duplicate red by exact RGB; Alt subtracts; Shift+Alt intersects.
        vm.ColorMatchMode = ColorMatchMode.ExactRgb; vm.BeginCanvasGesture(4, 5, add: true); Assert.Contains(P(5, 5), vm.Selection!.Pixels());
        vm.ColorMatchMode = ColorMatchMode.ExactIndex; vm.BeginCanvasGesture(5, 5, subtract: true); Assert.DoesNotContain(P(5, 5), vm.Selection!.Pixels()); Assert.Contains(P(4, 5), vm.Selection.Pixels());
        vm.BeginCanvasGesture(6, 4, add: true, subtract: true); Assert.Equal([P(6, 4), P(8, 6)], vm.Selection!.Pixels().ToArray());
        // Magic Wand: connected outline pixels only, clipped to the region.
        vm.CanvasTool = CanvasTool.MagicWand; vm.BeginCanvasGesture(2, 4); var wand = vm.Selection!;
        Assert.True(wand.Count > 10); Assert.True(wand.Pixels().All(i => i / 12 >= 4 && i / 12 <= 6)); Assert.DoesNotContain(P(6, 4), wand.Pixels());
        // Invert and the outline toggle are selection-only too.
        int before = vm.Selection!.Count; vm.InvertSelectionCommand.Execute(null); Assert.Equal(96 - before, vm.Selection!.Count);
        vm.ShowSelectionOutline = false; Assert.Null(vm.SelectionOverlay); vm.ShowSelectionOutline = true; Assert.NotNull(vm.SelectionOverlay);
        Assert.False(vm.IsDirty); Assert.False(vm.UndoCommand.CanExecute(null));
    }

    [UiFact] public async Task ReplaceColorPreviewsAppliesAndUndoesAndAMultiFrameScopeIsReviewed()
    {
        using var p = Project(); using var vm = await Open(p);
        vm.SelectedLayerIndex = 0; vm.CanvasTool = CanvasTool.SelectColor; vm.ColorLimit = "preset:region-001"; vm.BeginCanvasGesture(6, 4);
        vm.ActivePaletteIndex = 5; vm.ReplaceTarget = ColorTarget.Index; Assert.True(vm.PreviewReplaceColorCommand.CanExecute(null));
        var preview = vm.PreviewReplaceColor()!; Assert.Equal(2, preview.Matches.Count); Assert.True(vm.IsRepairPreviewActive); Assert.True(vm.HasHighlightOverlay); Assert.False(vm.IsDirty);
        Assert.True(await vm.ApplyRepairPreviewAsync());
        var f0 = vm.FrameCanvasOf(0, 0)!.Raster; Assert.Equal(5, f0.IndexAt(P(6, 4))); Assert.Equal(5, f0.IndexAt(P(8, 6))); Assert.Equal(6, f0.IndexAt(P(2, 2)));
        Assert.Contains("Replace color", vm.LastEditText); Assert.True(vm.LastEdit!.CanReplay); // the rule can be replayed on other frames
        vm.UndoCommand.Execute(null); await vm.EditorTask; Assert.Equal(6, vm.FrameCanvasOf(0, 0)!.Raster.IndexAt(P(6, 4)));
        // Entire animation: the rule is evaluated per frame (frame 2 has its bright pixel elsewhere) and reviewed before one Undo step.
        (BulkReview Review, IReadOnlyList<BulkRepairRow> Rows)? shown = null; vm.BulkReviewRequested += (r, rows) => shown = (r, rows);
        vm.ReplaceScope = RepairScope.Animation; vm.PreviewReplaceColor();
        var (review, rows) = shown!.Value; Assert.Equal(3, rows.Count(r => r.Include)); Assert.Contains("evaluated in every frame", review.Detail);
        Assert.True(await review.Apply(rows));
        Assert.Equal(5, vm.FrameCanvasOf(0, 1)!.Raster.IndexAt(P(4, 6))); Assert.Equal(5, vm.FrameCanvasOf(0, 2)!.Raster.IndexAt(P(6, 4)));
        Assert.Equal(6, vm.FrameCanvasOf(0, 1)!.Raster.IndexAt(P(9, 2)));
        vm.UndoCommand.Execute(null); await vm.EditorTask; Assert.Equal(6, vm.FrameCanvasOf(0, 1)!.Raster.IndexAt(P(4, 6))); Assert.Equal(6, vm.FrameCanvasOf(0, 2)!.Raster.IndexAt(P(6, 4)));
    }

    [UiFact] public async Task TheStatusBarCarriesToolAndPixelContextWithoutOverwritingActivity()
    {
        using var p = Project(); using var vm = await Open(p);
        vm.CanvasTool = CanvasTool.Brush; vm.BrushSize = 9; Assert.Contains("Brush · 9 px round", vm.ToolStatusText); Assert.Contains("200 %", vm.ToolStatusText);
        vm.CanvasTool = CanvasTool.Pencil; vm.ActivePaletteIndex = 6; vm.SelectRectangle(2, 4, 8, 3);
        Assert.Contains("Pencil", vm.ToolStatusText); Assert.Contains("6 · #FFFFFF", vm.ToolStatusText); Assert.Contains("sel 8×3", vm.ToolStatusText);
        string activity = vm.ActivityText;
        vm.UpdateCanvasCursor(6, 4); Assert.Equal("6, 4 · index 6 #FFFFFF · layer 1", vm.CursorText);
        vm.UpdateCanvasCursor(0, 0); Assert.Equal("0, 0 · transparent (index 0)", vm.CursorText);
        Assert.Equal(activity, vm.ActivityText); // pointer updates never replace operation messages
        vm.SelectedFrameIndex = 1; vm.UpdateCanvasCursor(4, 6); Assert.StartsWith("4, 6 · index 6", vm.CursorText);
        vm.EditMode = false; Assert.Equal("", vm.ToolStatusText); Assert.False(vm.HasCursorText);
    }

    [UiFact] public async Task NoInstructionalTooltipOrStatusChipCoversTheArtwork()
    {
        using var p = Project();
        var window = new CharacterEditorWindow { Width = 1400, Height = 900, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        try
        {
            var vm = (CharacterEditorViewModel)window.DataContext; await vm.OpenPathAsync(Path.Combine(p.Directory, ProjectStore.ManifestName)); await vm.SelectionTask;
            var surface = (FrameworkElement)window.Named("CharacterSurface"); var viewport = (FrameworkElement)window.Named("PreviewViewport");
            void Check(string state)
            {
                window.UpdateLayout();
                Assert.Null(((FrameworkElement)window.Named("LayerCanvas")).ToolTip); Assert.Null(((FrameworkElement)window.Named("CompareCanvas")).ToolTip);
                foreach (var e in Descendants(viewport).OfType<FrameworkElement>()) Assert.True(e.ToolTip == null, $"{state}: {e.GetType().Name} '{e.Name}' over the artwork has a tooltip: {e.ToolTip}");
                Assert.DoesNotContain(Descendants(viewport).OfType<TextBlock>(), t => t.IsVisible && !string.IsNullOrWhiteSpace(t.Text));
            }
            Check("Preview");
            vm.EditMode = true; foreach (var tab in new[] { EditTab.Tools, EditTab.Compare, EditTab.Transform, EditTab.Repair }) { vm.EditTab = tab; vm.CompareView = CompareView.PixelDifference; Check(tab.ToString()); }
            // The comparison result lives in the status bar, not on the canvas.
            vm.EditTab = EditTab.Compare; vm.SelectedFrameIndex = 1; window.UpdateLayout();
            var chip = (FrameworkElement)window.Named("CanvasStatus"); Assert.True(chip.IsVisible); Assert.Contains(Ancestors(chip), a => a is StatusBar);
            Assert.DoesNotContain(Ancestors(chip), a => ReferenceEquals(a, viewport));
            Assert.Contains("differ", ((TextBlock)window.Named("CanvasStatusText")).Text);
        }
        finally { ((CharacterEditorViewModel)window.DataContext).UnsavedChangesPrompt = () => Task.FromResult(UnsavedChoice.Discard); window.Close(); }
    }

    static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) { var c = VisualTreeHelper.GetChild(root, i); yield return c; foreach (var d in Descendants(c)) yield return d; }
    }
    static IEnumerable<DependencyObject> Ancestors(DependencyObject e) { for (var p = VisualTreeHelper.GetParent(e); p != null; p = VisualTreeHelper.GetParent(p)) yield return p; }
}
