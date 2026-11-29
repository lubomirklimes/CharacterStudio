using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

// Timeline indicators, Lip-sync preview guidance, Branch & exit diagnostics and the Playback → editor links.
public sealed class PlaybackDiagnosticsTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-diagnostics-" + Guid.NewGuid().ToString("N"));
    static byte[] Mouth(params MouthShape[] shapes) => shapes.SelectMany(s => new byte[] { (byte)s, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }).ToArray();

    public PlaybackDiagnosticsTests()
    {
        Directory.CreateDirectory(root);
        ProjectBlob Blob(string path, byte[] bytes) { File.WriteAllBytes(Path.Combine(root, path), bytes); return new() { Path = path, Bytes = bytes.Length, Sha256 = ProjectStore.Hash(bytes) }; }
        ProjectLayer Layer() => new() { ImageId = "image" };
        var model = new CharacterProject
        {
            SourceSha256 = new string('0', 64), SourceBytes = 96,
            Metadata = new() { Major = 2, Minor = 1, Width = 2, Height = 1, TransparentIndex = 0, Palette = [0, 0x00ff0000] },
            Animations =
            [
                // Speak: 1 two layers · 2 sound + exit forward · 3 mouth overlays · 4 a 50% branch back to frame 1.
                new() { Name = "Speak", StoredName = "SPEAK", ReturnType = 2, Frames =
                [
                    new() { DurationTicks = 10, ExitFrame = -2, Layers = [Layer(), Layer()] },
                    new() { DurationTicks = 10, ExitFrame = 3, SoundId = "sound", Layers = [Layer()] },
                    new() { DurationTicks = 10, ExitFrame = -2, MouthRecords = Mouth(MouthShape.Closed, MouthShape.Wide1), Layers = [Layer()] },
                    new() { DurationTicks = 10, ExitFrame = -2, Branches = [(50u << 16) | 0u], Layers = [Layer()] },
                ] },
                // Plain: an exit route to the next frame is the same as continuing, so nothing is marked.
                new() { Name = "Plain", StoredName = "PLAIN", ReturnType = 2, Frames =
                [
                    new() { DurationTicks = 10, ExitFrame = 1, Layers = [Layer()] },
                    new() { DurationTicks = 10, ExitFrame = -2, Layers = [Layer()] },
                ] },
            ]
        };
        model.Images.Add(new() { Id = "image", Width = 2, Height = 1, Original = Blob("original.bin", [1, 2, 0, 1, 0, 0, 4, 0, 0, 0, 1, 0, 0, 0]), Indices = Blob("indices.bin", [1, 0, 0, 0]) });
        model.Sounds.Add(new() { Id = "sound", Checksum = 1, Original = Blob("sound.bin", [0x52, 0x49, 0x46, 0x46, 0xff, 0, 2, 7]) });
        File.WriteAllBytes(Path.Combine(root, ProjectStore.ManifestName), JsonSerializer.SerializeToUtf8Bytes(model, ProjectStore.Json));
    }
    public void Dispose() => Directory.Delete(root, true);

    async Task<MainWindowViewModel> Open(Func<double> clock, int animation = 0)
    {
        var vm = new MainWindowViewModel(milliseconds: clock); await vm.OpenProjectAsync(root);
        vm.SelectedAnimationIndex = animation; await vm.SelectionTask; return vm;
    }

    [UiFact] public async Task TimelineIndicatorsShowConfiguredDataOnlyAndFollowEdits()
    {
        double time = 0; using var vm = await Open(() => time);
        var rows = vm.FrameRows;
        Assert.False(rows[0].Markers.Any);
        Assert.True(rows[1].Markers.HasSound); Assert.Contains("Sound 1", rows[1].Markers.Sound);
        Assert.True(rows[1].Markers.HasExit); Assert.Contains("frame 4", rows[1].Markers.Exit);
        Assert.True(rows[2].Markers.HasMouth); Assert.Contains("Closed, Wide1", rows[2].Markers.Mouth); Assert.False(rows[2].Markers.HasSound);
        Assert.True(rows[3].Markers.HasBranch); Assert.Contains("50% → frame 1", rows[3].Markers.Branch); Assert.Contains("50% continues", rows[3].Markers.Branch);
        Assert.False(rows[3].Markers.HasExit); // the last frame's default exit simply ends
        Assert.Contains("Mouth overlays", rows[2].ToolTip);

        vm.SelectedAnimationIndex = 1; await vm.SelectionTask;
        Assert.All(vm.FrameRows, r => Assert.False(r.Markers.Any));

        // Removing both mouth records clears the indicator; Undo restores it.
        vm.SelectedAnimationIndex = 0; await vm.SelectionTask; vm.SelectedFrameIndex = 2;
        foreach (var shape in new[] { MouthShape.Closed, MouthShape.Wide1 })
        { vm.MouthEditorShape = shape; Assert.True(vm.RemoveMouthEditorCommand.CanExecute(null)); vm.RemoveMouthEditorCommand.Execute(null); await vm.EditorTask; }
        Assert.False(vm.FrameRows[2].Markers.HasMouth);
        vm.UndoCommand.Execute(null); await vm.EditorTask; vm.UndoCommand.Execute(null); await vm.EditorTask;
        Assert.True(vm.FrameRows[2].Markers.HasMouth);
    }

    [UiFact] public async Task LipSyncExplainsUnsupportedFramesAndFindsTheNearestMouthFrame()
    {
        double time = 0; using var vm = await Open(() => time);
        vm.SelectedFrameIndex = 0;
        Assert.True(vm.HasMouthFrameReason); Assert.Equal("Frame 1 has no mouth overlays.", vm.MouthFrameReason);
        Assert.All(vm.MouthPoses, p => { Assert.False(p.Available); Assert.NotEmpty(p.ToolTip); });
        Assert.False(vm.MouthDemoCommand.CanExecute(null)); Assert.False(vm.ClearMouthCommand.CanExecute(null));
        Assert.True(vm.FindMouthFrameCommand.CanExecute(null)); Assert.Contains("frame 3", vm.FindMouthFrameHint);

        vm.FindMouthFrameCommand.Execute(null);
        Assert.Equal(2, vm.SelectedFrameIndex); Assert.False(vm.HasMouthFrameReason); Assert.False(vm.FindMouthFrameCommand.CanExecute(null));
        Assert.Equal("Frame 3 of Speak", vm.MouthSourceText);
        Assert.Equal(new[] { MouthShape.Closed, MouthShape.Wide1 }, vm.MouthPoses.Where(p => p.Available).Select(p => p.Shape));
        Assert.Contains("Mouth overlays", vm.MouthPoses.First(p => !p.Available).Reason);

        vm.SelectedMouthShape = MouthShape.Wide1; vm.MouthCommand.Execute(null); await vm.MouthTask; time = 1; vm.Tick();
        Assert.Equal(MouthShape.Wide1, vm.ActiveMouthShape); Assert.True(vm.MouthPoses.Single(p => p.Shape == MouthShape.Wide1).Active);
        Assert.Contains("Showing mouth pose Wide1 on frame 3", vm.MouthStatusText);
        Assert.True(vm.ClearMouthCommand.CanExecute(null));
        // Editing from Playback opens the overlay editor on the same frame and shape.
        Assert.True(vm.CanEditMouthOverlaysFromPlayback); vm.PrepareMouthOverlayNavigation();
        Assert.Equal(2, vm.SelectedFrameIndex); Assert.Equal(MouthShape.Wide1, vm.MouthEditorShape);
        vm.ClearMouthCommand.Execute(null); Assert.Null(vm.ActiveMouthShape); Assert.False(vm.ClearMouthCommand.CanExecute(null));

        // Frame 2 (one layer, no records) gets the same reason as frame 1: layer count no longer matters (Gate L).
        vm.SelectedFrameIndex = 1; Assert.Equal("Frame 2 has no mouth overlays.", vm.MouthFrameReason);
        // An animation without any mouth frame explains that Find mouth frame has nowhere to go.
        vm.SelectedAnimationIndex = 1; await vm.SelectionTask;
        Assert.True(vm.HasMouthFrameReason); Assert.False(vm.FindMouthFrameCommand.CanExecute(null)); Assert.Contains("No frame of Plain", vm.FindMouthFrameHint);
    }

    [UiFact] public async Task BranchAndExitShowDestinationsAndReportTheTransitionTaken()
    {
        double time = 0; using var vm = await Open(() => time);
        vm.SelectedFrameIndex = 3;
        var branch = Assert.Single(vm.SelectedFrameBranchLinks); Assert.Equal("50% → Frame 1", branch.Text); Assert.Equal("50% continues in order", vm.SelectedFrameBranchRemainderText);
        Assert.Equal("Last frame — the animation ends", vm.SelectedFrameNextText); Assert.False(vm.HasSelectedFrameExitLink);
        Assert.True(branch.Go.CanExecute(null)); branch.Go.Execute(null); Assert.Equal(0, vm.SelectedFrameIndex);
        Assert.Equal("Frame 2", vm.SelectedFrameNextText); Assert.False(vm.HasSelectedFrameBranches); Assert.Equal("Not set — continues in order", vm.SelectedFrameExitNote);
        vm.SelectedFrameIndex = 1; Assert.Equal("Frame 4", vm.SelectedFrameExitLink!.Text); vm.SelectedFrameExitLink.Go.Execute(null); Assert.Equal(3, vm.SelectedFrameIndex);
        vm.SelectedAnimationIndex = 1; await vm.SelectionTask; Assert.Equal("(same as continuing in order)", vm.SelectedFrameExitNote);
        vm.SelectedAnimationIndex = 0; await vm.SelectionTask;

        // Test exit route says why it is unavailable until branching playback is running.
        Assert.True(vm.SequentialPreview); Assert.False(vm.ExitCommand.CanExecute(null)); Assert.Contains("Turn on Preview with branching", vm.ExitTestHint);
        vm.SemanticPreview = true; await vm.SelectionTask;
        Assert.False(vm.SequentialPreview); Assert.False(vm.ExitCommand.CanExecute(null)); Assert.Contains("Press Play", vm.ExitTestHint);
        vm.PlayCommand.Execute(null); Assert.True(vm.ExitCommand.CanExecute(null)); Assert.Contains("frame now playing", vm.ExitTestHint);
        time = 150; vm.Tick();
        vm.ExitCommand.Execute(null); Assert.Contains("Exit requested at frame 2", vm.LastTransitionText); Assert.False(vm.ExitCommand.CanExecute(null));
        time = 250; vm.Tick(); Assert.Equal("Frame 2 → frame 4: followed the exit route.", vm.LastTransitionText);
        time = 1000; vm.Tick(); Assert.Equal("Exit finished at frame 4; the animation ended.", vm.LastTransitionText);
        Assert.Contains("via exit routes", vm.BranchTestStatus);

        // Back to sequential: no branching diagnostics remain.
        vm.SequentialPreview = true; await vm.SelectionTask;
        Assert.False(vm.SemanticPreview); Assert.Equal("", vm.BranchTestStatus); Assert.False(vm.HasLastTransition);
    }

    [UiFact] public async Task LinksAndTestsExplainWhyTheyAreUnavailable()
    {
        double time = 0; using var vm = await Open(() => time);
        Assert.Contains("Open Frame Editor", vm.EditMouthOverlaysHint);
        vm.Dispose();
        using var empty = new MainWindowViewModel(milliseconds: () => time);
        Assert.False(empty.CanEditMouthOverlaysFromPlayback); Assert.Equal("Open a character first.", empty.EditMouthOverlaysHint);
        Assert.False(empty.FindMouthFrameCommand.CanExecute(null)); Assert.False(empty.ExitCommand.CanExecute(null));
    }

    [UiFact] public void PlaybackLinksOpenTheRequestedEditorSectionAndFocusIt()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                var window = new MainWindow { Width = 1280, Height = 850, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
                window.Show();
                var vm = (MainWindowViewModel)window.DataContext;
                Wait(vm.OpenProjectAsync(root)); vm.SelectedAnimationIndex = 0; Wait(vm.SelectionTask); Pump();
                var tabs = (TabControl)window.FindName("DetailsTabs");
                var playback = (PlaybackView)window.FindName("PlaybackPane");
                var editor = (FrameEditorView)window.FindName("FrameEditorPane");
                var mouth = (Expander)editor.FindName("MouthOverlaysSection");
                mouth.IsExpanded = false;

                // Lip-sync → Mouth overlays on the frame the preview shows, expanded, with the shape picker focused.
                vm.SelectedFrameIndex = 2; Pump();
                Click((Button)playback.FindName("EditMouthOverlaysButton")); Pump();
                Assert.Same(window.FindName("FrameEditorTab"), tabs.SelectedItem);
                Assert.True(mouth.IsExpanded); Assert.Equal(2, vm.SelectedFrameIndex);
                var shapePicker = (ComboBox)editor.FindName("MouthImagePicker");
                Assert.Same(shapePicker, FocusManager.GetFocusedElement(FocusManager.GetFocusScope(shapePicker)));
                var viewport = (ScrollViewer)editor.FindName("FrameEditorViewport");
                double top = mouth.TranslatePoint(new Point(0, 0), viewport).Y;
                Assert.InRange(top, -1, viewport.ViewportHeight - 20);

                // Branch & exit → Sound & transitions with the exit target focused.
                tabs.SelectedIndex = 0; Pump();
                var controls = (Expander)editor.FindName("FrameControlsExpander"); controls.IsExpanded = false;
                Click((Button)playback.FindName("EditFrameControlsButton")); Pump();
                Assert.Same(window.FindName("FrameEditorTab"), tabs.SelectedItem); Assert.True(controls.IsExpanded);
                var exitPicker = (ComboBox)editor.FindName("ExitTargetPicker");
                Assert.Same(exitPicker, FocusManager.GetFocusedElement(FocusManager.GetFocusScope(exitPicker)));

                // After the animation → Properties › Animation return, focused.
                tabs.SelectedIndex = 0; Pump();
                Click((Button)playback.FindName("EditReturnButton")); Pump();
                Assert.Same(window.FindName("PropertiesTab"), tabs.SelectedItem);
                var properties = (PropertiesView)window.FindName("PropertiesPane");
                Assert.True(((Expander)properties.FindName("AnimationSection")).IsExpanded);
                var returnPicker = (ComboBox)properties.FindName("ReturnModePicker");
                Assert.Same(returnPicker, FocusManager.GetFocusedElement(FocusManager.GetFocusScope(returnPicker)));

                // Timeline thumbnails carry their indicators without extra rows.
                var timeline = (ListBox)window.FindName("SourceTimeline");
                Assert.Equal(104, timeline.Height);
                window.Close(); Pump();
            }
            catch (Exception ex) { error = ex; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "Window test timed out.");
        if (error != null) throw new Xunit.Sdk.XunitException(error.ToString());
    }
    static void Click(Button button) { Assert.True(button.IsEnabled, AutomationName(button) + " should be enabled"); button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
    static string AutomationName(DependencyObject d) => System.Windows.Automation.AutomationProperties.GetName(d);
    static void Pump()
    {
        for (int i = 0; i < 3; i++)
        {
            var frame = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false)); Dispatcher.PushFrame(frame);
        }
    }
    static void Wait(Task task)
    {
        var frame = new DispatcherFrame(); task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default); Dispatcher.PushFrame(frame); task.GetAwaiter().GetResult();
    }
}
