using System.IO;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App.Tests;

/// <summary>Disk fixtures for the comparison/repair workspace: an authored indexed project with two animations.</summary>
internal sealed class RepairProject : IDisposable
{
    public static readonly uint[] Palette = [0x000000, 0xFF0000, 0x00FF00, 0x0000FF, 0xFF0000, 0x202020, 0xFFFFFF];
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "agentstudio-repair-" + Guid.NewGuid().ToString("N"));
    public string Directory => Path.Combine(Root, "project");

    /// <param name="frames">Frames of animation "Greet"; each has one layer: an image from rows of digits ('.' transparent) at (x, y).</param>
    public RepairProject(int width, int height, IEnumerable<(string[] Rows, int X, int Y)> frames, IEnumerable<(string[] Rows, int X, int Y)>? second = null,
        Action<ProjectDocument, ProjectEditHistory>? customize = null)
    {
        System.IO.Directory.CreateDirectory(Root);
        var doc = ProjectDocument.CreateAuthored(width, height, Palette, 0); var history = new ProjectEditHistory(doc.Model);
        // Images first (through history), then the frames that use them (direct fixture setup).
        var firstIds = frames.Select(f => (Id: Image(doc, history, f.Rows), f.X, f.Y)).ToList();
        var secondIds = second?.Select(f => (Id: Image(doc, history, f.Rows), f.X, f.Y)).ToList();
        void Fill(ProjectAnimation animation, List<(string Id, int X, int Y)> list)
        {
            animation.Frames.Clear();
            foreach (var (id, x, y) in list) animation.Frames.Add(new() { DurationTicks = 10, ExitFrame = -2, Layers = [new() { ImageId = id, X = (short)x, Y = (short)y }] });
        }
        Fill(doc.Model.Animations[0], firstIds);
        if (secondIds != null) { var wave = new ProjectAnimation { Name = "Wave", StoredName = "Wave", ReturnType = 2 }; doc.Model.Animations.Add(wave); Fill(wave, secondIds); }
        history = new ProjectEditHistory(doc.Model);
        customize?.Invoke(doc, history);
        doc.Save(Directory);
    }

    public static string Image(ProjectDocument doc, ProjectEditHistory history, string[] rows)
    {
        int w = rows[0].Length, h = rows.Length; var visible = new byte[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) visible[y * w + x] = rows[y][x] == '.' ? (byte)0 : (byte)(rows[y][x] - '0');
        return doc.AddIndexedImage(history, w, h, visible);
    }

    public static string Canvas(CanvasRaster r) => string.Join("\n", Enumerable.Range(0, r.Height).Select(y =>
        new string(Enumerable.Range(0, r.Width).Select(x => r.IsOpaque(y * r.Width + x) ? (char)('0' + r.IndexAt(y * r.Width + x)) : '.').ToArray())));

    public void Dispose() { try { System.IO.Directory.Delete(Root, true); } catch (IOException) { } }
}

public sealed class ComparisonWorkspaceTests
{
    static readonly string[] Body = ["1111", "1221", "1111"];
    static readonly string[] Defect = ["1111", "1231", "1111"];

    static RepairProject Project() => new(8, 6,
        [(Body, 2, 1), (Defect, 2, 1), (Body, 3, 1), (["..1111", "..1221", "..1111"], 0, 1)],
        [(Body, 2, 1), (Defect, 2, 2)]);

    [UiFact] public async Task CompareTabShowsDifferencesAndPreviewLeavesTheWorkspaceCleanly()
    {
        using var p = Project(); using var vm = new CharacterEditorViewModel(); await vm.OpenProjectAsync(p.Directory); await vm.SelectionTask;
        Assert.True(vm.CanCompare); Assert.True(vm.IsPreviewMode); Assert.False(vm.EditMode);
        // Preview | Edit. Compare is a tab of the Edit workspace; CompareMode opens it.
        vm.CompareMode = true; Assert.False(vm.IsPreviewMode); Assert.True(vm.EditMode); Assert.Equal(EditTab.Compare, vm.EditTab); Assert.NotNull(vm.CompareImage);
        vm.SelectedFrameIndex = 1; vm.CompareView = CompareView.PixelDifference;
        Assert.Equal(ReferenceChoice.Previous, vm.ReferenceChoice); Assert.Equal("Frame 1", vm.ReferenceText);
        Assert.Equal(1, vm.LastComparison!.Changed); Assert.Equal(new BoundsRect(4, 2, 5, 3), vm.CompareBounds); Assert.Contains("1 px differ", vm.CompareSummary);
        // Cropped image placed with a different offset and margin: identical on the canvas.
        vm.SelectedFrameIndex = 3; vm.ReferenceChoice = ReferenceChoice.First; Assert.True(vm.LastComparison!.Identical);
        // The Tools tab shows the plain frame (no comparison picture) unless the overlay is switched on; the comparison settings stay.
        vm.EditTab = EditTab.Tools; Assert.False(vm.CompareMode); Assert.True(vm.EditMode); Assert.Null(vm.CompareImage); Assert.True(vm.ShowsPlaybackPicture);
        vm.ShowComparisonInTools = true; Assert.NotNull(vm.CompareImage); Assert.Equal(CompareView.PixelDifference, vm.CompareView);
        vm.IsPreviewMode = true; Assert.False(vm.EditMode); Assert.False(vm.CompareMode); Assert.Null(vm.CompareImage);
        Assert.Equal(EditTab.Tools, vm.EditTab); // the tab is remembered for the next Edit
    }

    [UiFact] public async Task LockedReferenceStaysWhileNavigatingAndAcrossAnimations()
    {
        using var p = Project(); using var vm = new CharacterEditorViewModel(); await vm.OpenProjectAsync(p.Directory); await vm.SelectionTask;
        vm.CompareMode = true; vm.SelectedFrameIndex = 1; vm.ReferenceChoice = ReferenceChoice.Previous;
        vm.ReferenceLocked = true; Assert.Equal(ReferenceChoice.Frame, vm.ReferenceChoice); Assert.Equal((0, 0), vm.ResolveReference());
        vm.NextCompareFrameCommand.Execute(null); Assert.Equal(2, vm.SelectedFrameIndex); Assert.Equal((0, 0), vm.ResolveReference());
        Assert.True(vm.FrameRows[0].Review.IsReference); Assert.False(vm.FrameRows[1].Review.IsReference);
        vm.NextReferenceCommand.Execute(null); Assert.Equal((0, 1), vm.ResolveReference());
        vm.PreviousReferenceCommand.Execute(null); Assert.Equal((0, 0), vm.ResolveReference());
        // Cross-animation: the reference stays in Greet while Wave is shown.
        vm.SelectedAnimationIndex = 1; await vm.SelectionTask; vm.SelectedFrameIndex = 1; vm.CompareView = CompareView.PixelDifference;
        Assert.Equal((0, 0), vm.ResolveReference()); Assert.Contains("Greet", vm.ReferenceText);
        Assert.False(vm.LastComparison!.Identical); Assert.True(vm.LastComparison.OnlyCurrent > 0 && vm.LastComparison.OnlyReference > 0);
        // An unlocked relative reference follows the current frame.
        vm.ReferenceChoice = ReferenceChoice.Next; vm.SelectedFrameIndex = 0; Assert.Equal((1, 1), vm.ResolveReference()); Assert.False(vm.ReferenceLocked);
        vm.SetReferenceFrame(1, 0); Assert.True(vm.ReferenceLocked); Assert.Equal((1, 0), vm.ResolveReference());
        vm.ClearReferenceCommand.Execute(null); Assert.Null(vm.ResolveReference()); Assert.False(vm.HasReference); Assert.Equal("Choose a reference to compare.", vm.CompareSummary);
    }

    [UiFact] public async Task DeletedReferenceIsClearedExplicitlyAndMovedReferenceIsFollowed()
    {
        using var p = Project(); using var vm = new CharacterEditorViewModel(); await vm.OpenProjectAsync(p.Directory); await vm.SelectionTask;
        vm.CompareMode = true; vm.SetReferenceFrame(0, 2); vm.SelectedFrameIndex = 2;
        // Move frame 3 earlier: the reference follows its frame object.
        vm.MoveFrameEarlierCommand.Execute(null); await vm.EditorTask; Assert.Equal((0, 1), vm.ResolveReference());
        vm.UndoCommand.Execute(null); await vm.EditorTask; Assert.Equal((0, 2), vm.ResolveReference());
        vm.SelectedFrameIndex = 2; vm.DeleteFrameCommand.Execute(null); await vm.EditorTask;
        Assert.Null(vm.ResolveReference()); Assert.Equal(ReferenceChoice.None, vm.ReferenceChoice); Assert.Equal("Reference frame was deleted or replaced", vm.ReferenceText);
    }

    [UiFact] public async Task ProjectSwitchClearsReferenceSelectionAndBlink()
    {
        using var p = Project(); using var q = Project(); using var vm = new CharacterEditorViewModel(); await vm.OpenProjectAsync(p.Directory); await vm.SelectionTask;
        vm.CompareMode = true; vm.SetReferenceFrame(0, 0); vm.SelectRectangle(1, 1, 3, 2); vm.CompareView = CompareView.Blink;
        Assert.True(vm.IsBlinking); Assert.True(vm.HasSelection);
        vm.CompareView = CompareView.OnionSkin; Assert.False(vm.IsBlinking);
        vm.CompareView = CompareView.Blink; Assert.True(vm.IsBlinking);
        await vm.OpenProjectAsync(q.Directory); await vm.SelectionTask;
        Assert.False(vm.IsBlinking); Assert.False(vm.CompareMode); Assert.False(vm.HasSelection); Assert.Equal("No selection", vm.SelectionText); Assert.Null(vm.ResolveReference()); Assert.NotEqual(ReferenceChoice.Frame, vm.ReferenceChoice);
        vm.CompareView = CompareView.Blink; vm.CompareMode = true; vm.ReferenceChoice = ReferenceChoice.First; vm.SelectedFrameIndex = 1; Assert.True(vm.IsBlinking);
        vm.CompareMode = false; Assert.False(vm.IsBlinking);
    }

    [UiFact] public async Task ScopesCompareTheSelectionOrSelectedLayerOnly()
    {
        using var p = Project(); using var vm = new CharacterEditorViewModel(); await vm.OpenProjectAsync(p.Directory); await vm.SelectionTask;
        vm.CompareMode = true; vm.SelectedFrameIndex = 1; vm.CompareView = CompareView.PixelDifference;
        vm.SelectRectangle(0, 0, 3, 6); vm.CompareScope = CompareScope.Selection;
        Assert.True(vm.LastComparison!.Identical); Assert.Equal(18, vm.LastComparison.Considered);
        vm.SelectRectangle(4, 2, 1, 1); Assert.Equal(1, vm.LastComparison!.Different);
        vm.CompareScope = CompareScope.SelectedLayer; Assert.Equal(1, vm.LastComparison!.Different); Assert.Equal(48, vm.LastComparison.Considered);
        vm.CompareView = CompareView.IndexDifference; Assert.Null(vm.LastComparison!.Limitation);
    }

    [UiFact] public async Task ExternalPngReferenceIsReadOnlyAndUsesPaletteIndicesWhenTheyMatch()
    {
        using var p = Project(); using var vm = new CharacterEditorViewModel(); await vm.OpenProjectAsync(p.Directory); await vm.SelectionTask;
        var before = Directory.GetFiles(p.Directory, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllBytes);
        // An RGBA PNG of frame 1 exactly at canvas size.
        var canvas = vm.FrameCanvasOf(0, 0)!.Raster.ToBitmap(); string png = Path.Combine(p.Root, "master.png");
        PngExport.Write(png, canvas, CancellationToken.None, null);
        vm.CompareMode = true; vm.SelectedFrameIndex = 2; vm.CompareView = CompareView.PixelDifference;
        Assert.True(vm.LoadExternalReference(png)); Assert.Equal(ReferenceChoice.External, vm.ReferenceChoice); Assert.Contains("master.png", vm.ReferenceText);
        Assert.False(vm.LastComparison!.Identical); // frame 3 is shifted by one pixel
        vm.SelectedFrameIndex = 0; Assert.True(vm.LastComparison!.Identical);
        vm.CompareView = CompareView.IndexDifference; Assert.NotNull(vm.LastComparison!.Limitation); // RGBA PNG: colors compared instead
        Assert.False(vm.IsDirty); Assert.False(vm.LoadExternalReference(Path.Combine(p.Root, "missing.png")));
        foreach (var (file, bytes) in before) Assert.Equal(bytes, File.ReadAllBytes(file));
    }
}
