using System.Collections;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

/// <summary>The coalesced notification cascade must leave exactly the state, notifications and command
/// states of the original (uncoalesced) cascade, with no binding left reading a stale value.</summary>
public sealed class NotificationCoalescingTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-notifications-" + Guid.NewGuid().ToString("N"));
    public NotificationCoalescingTests()
    {
        Directory.CreateDirectory(root);
        ProjectBlob Blob(string path, byte[] bytes) { File.WriteAllBytes(Path.Combine(root, path), bytes); return new() { Path = path, Bytes = bytes.Length, Sha256 = ProjectStore.Hash(bytes) }; }
        static ProjectFrame Frame(ushort ticks, params (string Id, short X)[] layers) => new() { DurationTicks = ticks, ExitFrame = -2, Layers = layers.Select(l => new ProjectLayer { ImageId = l.Id, X = l.X }).ToList() };
        var model = new CharacterProject
        {
            SourceSha256 = new string('0', 64), SourceBytes = 96,
            Metadata = new() { Major = 2, Minor = 1, Width = 4, Height = 2, TransparentIndex = 0, Palette = [0, 0x00ff0000, 0x0000ff00] },
            Animations =
            [
                new() { Name = "Greet", StoredName = "GREET", ReturnType = 2, Frames = [Frame(5, ("a", 0)), Frame(7, ("b", 1), ("a", 0)), new() { DurationTicks = 0, ExitFrame = -1 }, Frame(3, ("b", 2)), Frame(8, ("b", 2))] },
                new() { Name = "Wave", StoredName = "WAVE", ReturnType = 2, Frames = [Frame(4, ("b", 0)), Frame(6, ("a", 2))] },
            ],
            States = [new() { Name = "Showing", Animations = ["Greet"] }, new() { Name = "Hiding", Animations = ["Wave"] }],
        };
        model.Images.Add(new() { Id = "a", Width = 2, Height = 1, Original = Blob("a.bin", [1, 2, 0, 1, 0, 0, 4, 0, 0, 0, 1, 1, 0, 0]), Indices = Blob("a.indices", [1, 1, 0, 0]) });
        model.Images.Add(new() { Id = "b", Width = 2, Height = 1, Original = Blob("b.bin", [1, 2, 0, 1, 0, 0, 4, 0, 0, 0, 2, 0, 0, 0]), Indices = Blob("b.indices", [2, 0, 0, 0]) });
        File.WriteAllBytes(Path.Combine(root, ProjectStore.ManifestName), JsonSerializer.SerializeToUtf8Bytes(model, ProjectStore.Json));
    }
    public void Dispose() => Directory.Delete(root, true);

    static void OnSta(Func<Task> body)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () => { try { await body(); } catch (Exception ex) { error = ex; } finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); } });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); Assert.True(thread.Join(TimeSpan.FromSeconds(120)), "UI thread timed out"); if (error != null) throw new Xunit.Sdk.XunitException(error.ToString());
    }

    /// <summary>Records, for one view model, every notification together with the value bindings read at that moment.</summary>
    sealed class Recorder
    {
        readonly object owner; readonly Dictionary<string, PropertyInfo> properties;
        public readonly Dictionary<string, object?> LastNotified = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> Counts = new(StringComparer.Ordinal);
        public readonly Dictionary<string, bool> LastCommandState = new(StringComparer.Ordinal);
        public int Total;
        readonly List<(RelayCommand Command, EventHandler Handler)> commandHooks = [];
        public Recorder(object owner)
        {
            this.owner = owner;
            properties = owner.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0 && p.CanRead && !typeof(System.Windows.Input.ICommand).IsAssignableFrom(p.PropertyType)).ToDictionary(p => p.Name);
        }
        public void Start()
        {
            ((INotifyPropertyChanged)owner).PropertyChanged += OnChanged;
            foreach (var p in owner.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.PropertyType == typeof(RelayCommand)))
                if (p.GetValue(owner) is RelayCommand c) { string name = p.Name; EventHandler h = (_, _) => LastCommandState[name] = c.CanExecute(null); c.CanExecuteChanged += h; commandHooks.Add((c, h)); }
        }
        public void Stop() { ((INotifyPropertyChanged)owner).PropertyChanged -= OnChanged; foreach (var (c, h) in commandHooks) c.CanExecuteChanged -= h; }
        void OnChanged(object? sender, PropertyChangedEventArgs e)
        {
            Total++; string name = e.PropertyName ?? "*"; Counts[name] = Counts.GetValueOrDefault(name) + 1;
            if (properties.TryGetValue(name, out var p)) LastNotified[name] = Read(p);
        }
        object? Read(PropertyInfo p) { try { return Normalize(p.GetValue(owner)); } catch (TargetInvocationException ex) { return "throws " + ex.InnerException?.GetType().Name; } }
        public Dictionary<string, object?> Snapshot() => properties.Values.Where(p => !Volatile.Contains(p.Name) && !typeof(Task).IsAssignableFrom(p.PropertyType)).ToDictionary(p => p.Name, Read);
        public Dictionary<string, bool> Commands() => owner.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.PropertyType == typeof(RelayCommand))
            .Where(p => p.GetValue(owner) != null).ToDictionary(p => p.Name, p => ((RelayCommand)p.GetValue(owner)!).CanExecute(null));
    }
    interface ICommandLike { }
    // Not comparable across two sessions: wall-clock or instance identity, not state.
    static readonly HashSet<string> Volatile = new(StringComparer.Ordinal) { "Animations", "Properties", "LoadedCharacter", "UnsavedChangesPrompt", "SaveAsPathPrompt", "PlaybackClockMs" };

    static object? Normalize(object? value) => value switch
    {
        null or string or ValueType => value,
        BitmapSource b => new BitmapIdentity(b),
        IEnumerable items => items.Cast<object?>().Select(Normalize).ToArray(),
        // Records compare by value; other objects are session identities (documents, models) and are not state to compare.
        _ when value.GetType().GetProperty("EqualityContract", BindingFlags.NonPublic | BindingFlags.Instance) != null =>
            value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0 && !typeof(System.Windows.Input.ICommand).IsAssignableFrom(p.PropertyType))
                .Select(p => Normalize(p.GetValue(value))).Prepend(value.GetType().Name).ToArray(),
        _ => "<" + value.GetType().Name + ">"
    };
    sealed record BitmapIdentity(BitmapSource Source)
    {
        // Two sessions decode separate bitmaps; compare their pixels, while one session compares instances exactly.
        public bool Equals(BitmapIdentity? other) => other != null && (ReferenceEquals(Source, other.Source) || Pixels(Source).AsSpan().SequenceEqual(Pixels(other.Source)));
        public override int GetHashCode() => Source.PixelWidth;
        static byte[] Pixels(BitmapSource s) { var b = new byte[s.PixelWidth * s.PixelHeight * 4]; new FormatConvertedBitmap(s, PixelFormats.Bgra32, null, 0).CopyPixels(b, s.PixelWidth * 4, 0); return b; }
    }
    static bool Same(object? a, object? b) => a is object?[] x && b is object?[] y ? x.Length == y.Length && x.Zip(y).All(t => Same(t.First, t.Second)) : Equals(a, b);

    sealed record Run(Dictionary<string, object?> Before, Dictionary<string, object?> After, Recorder Recorder, Dictionary<string, bool> CommandsBefore, Dictionary<string, bool> CommandsAfter,
        Dictionary<string, object?> AnimationsAfter, Recorder AnimationsRecorder);

    static async Task<Run> Measure(string project, bool coalesce, Func<CharacterEditorViewModel, CharacterEditorWindow, Task> setup, Func<CharacterEditorViewModel, CharacterEditorWindow, Task> operation)
    {
        var window = new CharacterEditorWindow { Width = 1100, Height = 760 }; var vm = (CharacterEditorViewModel)window.DataContext; vm.CoalesceNotifications = coalesce;
        try
        {
            window.Show(); await vm.OpenProjectAsync(project); await vm.SelectionTask; await vm.DiagnosticsTask;
            await setup(vm, window); await vm.SelectionTask; await vm.EditorTask; await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); await vm.DiagnosticsTask;
            var recorder = new Recorder(vm); var animations = new Recorder(vm.Animations);
            var before = recorder.Snapshot(); var commandsBefore = recorder.Commands();
            recorder.Start(); animations.Start();
            await operation(vm, window); await vm.SelectionTask; await vm.EditorTask;
            recorder.Stop(); animations.Stop();
            var run = new Run(before, recorder.Snapshot(), recorder, commandsBefore, recorder.Commands(), animations.Snapshot(), animations);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); await vm.DiagnosticsTask;
            return run;
        }
        finally { vm.UnsavedChangesPrompt = () => Task.FromResult(UnsavedChoice.Discard); vm.Dispose(); window.Close(); }
    }

    static void AssertEquivalent(string scenario, Run off, Run on)
    {
        // Same final state, property by property and command by command.
        foreach (var (name, value) in off.After) Assert.True(Same(value, on.After[name]), $"{scenario}: final {name} differs: {value} vs {on.After[name]}");
        foreach (var (name, value) in off.AnimationsAfter) Assert.True(Same(value, on.AnimationsAfter[name]), $"{scenario}: final Animations.{name} differs");
        Assert.Equal(off.CommandsAfter, on.CommandsAfter);
        // No stale binding: the value read at the last notification of every name is the final value.
        // (A property the original cascade also leaves stale, e.g. one depending on an unnotified field, is a pre-existing gap.)
        foreach (var (name, value) in on.Recorder.LastNotified)
            if (on.After.TryGetValue(name, out var final) && !Same(value, final))
                Assert.True(off.Recorder.LastNotified.TryGetValue(name, out var original) && !Same(original, off.After[name]), $"{scenario}: {name} last notified as {value}, final {final}");
        foreach (var (name, value) in on.AnimationsRecorder.LastNotified) if (on.AnimationsAfter.TryGetValue(name, out var final)) Assert.True(Same(value, final), $"{scenario}: Animations.{name} stale");
        // Completeness: every property the original cascade notified and whose value changed is still notified.
        foreach (var name in off.Recorder.Counts.Keys)
            if (off.Before.TryGetValue(name, out var b) && !Same(b, off.After[name])) Assert.True(on.Recorder.Counts.ContainsKey(name), $"{scenario}: {name} changed but is no longer notified");
        foreach (var (name, value) in on.AnimationsAfter)
            if (off.AnimationsRecorder.Counts.ContainsKey(name) && !Same(value, off.AnimationsRecorder.LastNotified.GetValueOrDefault(name) ?? value)) Assert.True(on.AnimationsRecorder.Counts.ContainsKey(name), $"{scenario}: Animations.{name} not notified");
        // Commands whose state changed re-queried, and their last re-query saw the final state.
        foreach (var (name, final) in on.CommandsAfter)
            if (on.CommandsBefore.TryGetValue(name, out var initial) && initial != final)
            { Assert.True(on.Recorder.LastCommandState.TryGetValue(name, out var seen), $"{scenario}: {name} changed without CanExecuteChanged"); Assert.Equal(final, seen); }
        Assert.True(on.Recorder.Total <= off.Recorder.Total, $"{scenario}: coalesced {on.Recorder.Total} > original {off.Recorder.Total}");
    }

    static readonly (string Name, Func<CharacterEditorViewModel, CharacterEditorWindow, Task> Setup, Func<CharacterEditorViewModel, CharacterEditorWindow, Task> Operation)[] Scenarios =
    [
        ("timeline click (Frame Editor)", async (vm, w) => { ((TabControl)w.Named("DetailsTabs")).SelectedIndex = 1; await Task.CompletedTask; },
            (vm, w) => { ((ListBox)w.Named("SourceTimeline")).SelectedItem = vm.FrameRows[1]; return Task.CompletedTask; }),
        ("frame index (Playback)", (vm, w) => Task.CompletedTask, (vm, w) => { vm.SelectedFrameIndex = 3; return Task.CompletedTask; }),
        ("multi selection", (vm, w) => Task.CompletedTask, (vm, w) => { vm.SetTimelineSelection([0, 1, 3], 3); return Task.CompletedTask; }),
        ("animation switch", (vm, w) => Task.CompletedTask, async (vm, w) => { vm.SelectedAnimationIndex = 1; await vm.SelectionTask; }),
        ("step", (vm, w) => { vm.StopCommand.Execute(null); return Task.CompletedTask; }, (vm, w) => { vm.StepCommand.Execute(null); return Task.CompletedTask; }),
        ("layer draft", (vm, w) => { vm.SelectedFrameIndex = 1; return Task.CompletedTask; }, (vm, w) => { vm.LayerXText = "3"; return Task.CompletedTask; }),
        ("layer apply", (vm, w) => { vm.SelectedFrameIndex = 1; vm.LayerXText = "3"; return Task.CompletedTask; }, async (vm, w) => { vm.ApplyLayerCommand.Execute(null); await vm.EditorTask; }),
        ("duration apply + undo", (vm, w) => { vm.SelectedFrameIndex = 1; return Task.CompletedTask; },
            async (vm, w) => { vm.DurationTicksText = "9"; vm.ApplyDurationCommand.Execute(null); vm.UndoCommand.Execute(null); await vm.EditorTask; }),
    ];

    [UiFact]
    public void CoalescedCascadeMatchesOriginalStateNotificationsAndCommands()
    {
        OnSta(async () =>
        {
            foreach (var (name, setup, operation) in Scenarios)
            {
                var off = await Measure(root, false, setup, operation); var on = await Measure(root, true, setup, operation);
                AssertEquivalent(name, off, on);
            }
        });
    }

    [VisualFixtureFact]
    public void RealProjectsKeepStateWithFarFewerNotifications()
    {
        OnSta(async () =>
        {
            string fixtures = Environment.GetEnvironmentVariable("AGENTSTUDIO_GATE_K_FIXTURES")!;
            foreach (string project in new[] { "Panda", "Genie" })
            {
                string dir = Path.Combine(fixtures, project);
                Func<CharacterEditorViewModel, CharacterEditorWindow, Task> editor = (vm, w) => { ((TabControl)w.Named("DetailsTabs")).SelectedIndex = 1; return Task.CompletedTask; };
                Func<CharacterEditorViewModel, CharacterEditorWindow, Task> click = (vm, w) => { ((ListBox)w.Named("SourceTimeline")).SelectedItem = vm.FrameRows[^1]; return Task.CompletedTask; };
                var off = await Measure(dir, false, editor, click); var on = await Measure(dir, true, editor, click);
                AssertEquivalent(project + " frame click", off, on);
                Assert.True(on.Recorder.Total * 2 < off.Recorder.Total, $"{project}: {on.Recorder.Total} vs {off.Recorder.Total} notifications");
                Func<CharacterEditorViewModel, CharacterEditorWindow, Task> other = async (vm, w) => { vm.SelectedAnimationIndex = vm.AnimationNames.Length - 1; await vm.SelectionTask; };
                off = await Measure(dir, false, editor, other); on = await Measure(dir, true, editor, other);
                AssertEquivalent(project + " animation switch", off, on);
            }
        });
    }

    [UiFact]
    public void WindowSelectorsStaySynchronizedAcrossClicksSwitchesAndUndo()
    {
        OnSta(async () =>
        {
            var window = new CharacterEditorWindow { Width = 1100, Height = 760 }; var vm = (CharacterEditorViewModel)window.DataContext;
            try
            {
                window.Show(); await vm.OpenProjectAsync(root); await vm.SelectionTask;
                ((TabControl)window.Named("DetailsTabs")).SelectedIndex = 1;
                var timeline = (ListBox)window.Named("SourceTimeline"); var editor = (FrameEditorView)window.Named("FrameEditorPane");
                var layers = (ListBox)editor.FindName("LayerList"); var picker = (ComboBox)editor.FindName("LayerImagePicker"); var image = (Image)window.Named("CharacterImage");
                async Task Settle() { await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); window.UpdateLayout(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); }
                void Synchronized(int frame)
                {
                    Assert.Equal(frame, vm.SelectedFrameIndex);
                    Assert.Equal(vm.TimelineSelection, timeline.SelectedItems.OfType<EditorFrameRow>().Select(r => r.Index).Order().ToArray());
                    Assert.Same(vm.CurrentImage, image.Source); Assert.Same(vm.FrameRows[frame].Thumbnail, vm.CurrentImage);
                    Assert.Same(vm.LayerRows, layers.ItemsSource); Assert.Equal(vm.SelectedLayerIndex, layers.SelectedIndex);
                    Assert.Same(vm.ImageAssetIds, picker.ItemsSource); Assert.Equal(vm.LayerImageId, picker.SelectedItem ?? "");
                    Assert.Equal(vm.FrameRows[frame].Ticks.ToString(), vm.DurationTicksText); Assert.False(vm.HasPendingEdits);
                }
                foreach (int frame in new[] { 1, 3, 0, 4, 2, 1 }) { timeline.SelectedItem = vm.FrameRows[frame]; await Settle(); Synchronized(frame); }
                // Unchanged option collections keep their instances (no picker/button rebuild); a changed frame gets new layer rows.
                var ids = vm.ImageAssetIds; var shapes = vm.MouthShapeOptions; var rows = vm.LayerRows;
                timeline.SelectedItem = vm.FrameRows[3]; await Settle(); Synchronized(3);
                Assert.Same(ids, vm.ImageAssetIds); Assert.Same(shapes, vm.MouthShapeOptions); Assert.NotSame(rows, vm.LayerRows);
                // Frame 4 has the same layers as frame 3: the bound layer rows (and their containers) are kept.
                rows = vm.LayerRows; timeline.SelectedItem = vm.FrameRows[4]; await Settle(); Synchronized(4); Assert.Same(rows, vm.LayerRows);
                // Edit, switch away and back, undo: selectors follow the model.
                timeline.SelectedItem = vm.FrameRows[1]; await Settle(); vm.SelectedLayerIndex = 1; await Settle();
                vm.LayerXText = "3"; vm.ApplyLayerCommand.Execute(null); await vm.EditorTask; await Settle();
                Synchronized(1); Assert.Equal(1, vm.SelectedLayerIndex); Assert.Equal((short)3, vm.LayerRows[1].X);
                vm.SelectedAnimationIndex = 1; await vm.SelectionTask; await Settle(); Synchronized(0); Assert.Equal(2, vm.FrameRows.Length);
                vm.SelectedAnimationIndex = 0; await vm.SelectionTask; await Settle(); Synchronized(0);
                vm.UndoCommand.Execute(null); await vm.EditorTask; await Settle();
                // Undo keeps the current selection (frame 0 here, as before notification coalescing); the edited frame shows the restored offset.
                Synchronized(vm.SelectedFrameIndex); timeline.SelectedItem = vm.FrameRows[1]; await Settle(); Synchronized(1); Assert.Equal((short)0, vm.LayerRows[1].X);
                Assert.True(vm.RedoCommand.CanExecute(null)); Assert.False(vm.UndoCommand.CanExecute(null));
            }
            finally { vm.UnsavedChangesPrompt = () => Task.FromResult(UnsavedChoice.Discard); vm.Dispose(); window.Close(); }
        });
    }

    [UiFact]
    public void FrameSourcesMatchTheReferenceConversionPixelForPixel()
    {
        OnSta(() =>
        {
            var random = new Random(7);
            RgbaBitmap Bitmap(int w, int h) { var p = new byte[w * h * 4]; random.NextBytes(p); for (int i = 3; i < p.Length; i += 16) p[i] = 0; return new(w, h, p); }
            var a = Bitmap(181, 97); var b = Bitmap(64, 64); var c = Bitmap(256, 256);
            var frames = new[] { a, a, b, c, b }; // repeated instances are hold frames
            var sources = CharacterRuntime.Wpf.RgbaFrames.ToBitmapSources(frames);
            Assert.Same(sources[0], sources[1]); Assert.Same(sources[2], sources[4]); Assert.NotSame(sources[2], sources[3]);
            for (int i = 0; i < frames.Length; i++)
            {
                // Reference: the previous per-frame conversion (copy, swap R and B, BitmapSource.Create).
                byte[] expected = frames[i].ToArray(); for (int k = 0; k < expected.Length; k += 4) (expected[k], expected[k + 2]) = (expected[k + 2], expected[k]);
                var s = sources[i]; Assert.True(s.IsFrozen); Assert.Equal(PixelFormats.Bgra32, s.Format); Assert.Equal((frames[i].Width, frames[i].Height), (s.PixelWidth, s.PixelHeight));
                var actual = new byte[expected.Length]; s.CopyPixels(actual, s.PixelWidth * 4, 0); Assert.Equal(expected, actual);
            }
            // The conversion buffer is pooled: the original bitmaps are unchanged.
            Assert.Equal(a.ToArray(), frames[0].ToArray());
            return Task.CompletedTask;
        });
    }

    [UiFact]
    public void ProjectPreviewFramesAreUnchangedByCopyReduction()
    {
        var doc = ProjectDocument.Open(root); var meta = doc.Model.Metadata;
        for (int a = 0; a < doc.Model.Animations.Count; a++)
        {
            var decoded = doc.DecodeAnimation(a); RgbaBitmap? previous = null;
            for (int f = 0; f < decoded.Frames.Count; f++)
            {
                var frame = doc.Model.Animations[a].Frames[f];
                if (frame.Layers.Count == 0 && previous != null) { Assert.Same(previous, decoded.Frames[f]); continue; }
                // Independent reference composition: last layer first, opaque palette pixels, transparent key.
                var expected = new byte[meta.Width * meta.Height * 4];
                foreach (var layer in Enumerable.Reverse(frame.Layers))
                {
                    var image = doc.Model.Images.Single(i => i.Id == layer.ImageId); var indices = doc.ReadBlob(image.Indices); int stride = (image.Width + 3) & ~3;
                    for (int y = 0; y < image.Height; y++) for (int x = 0; x < image.Width; x++)
                    {
                        int tx = x + layer.X, ty = y + layer.Y; if (tx < 0 || ty < 0 || tx >= meta.Width || ty >= meta.Height) continue;
                        byte index = indices[(image.Height - 1 - y) * stride + x]; if (index == meta.TransparentIndex) continue;
                        uint color = meta.Palette[index]; int at = (ty * meta.Width + tx) * 4;
                        expected[at] = (byte)(color >> 16); expected[at + 1] = (byte)(color >> 8); expected[at + 2] = (byte)color; expected[at + 3] = 255;
                    }
                }
                Assert.Equal(expected, decoded.Frames[f].ToArray()); previous = decoded.Frames[f];
                // Bitmaps stay immutable: the exported copy cannot modify them.
                var copy = decoded.Frames[f].ToArray(); copy[0] ^= 0xff; Assert.Equal(expected, decoded.Frames[f].ToArray());
            }
        }
    }

    /// <summary>Root cause of the intermittent "concurrent update … HashSet" failures: without a single-threaded context the view
    /// model's continuations ran on several pool threads at once. UI tests now resume every await on their own dispatcher.</summary>
    [UiFact] public async Task ViewModelWorkResumesOnTheOwningDispatcherThread()
    {
        int owner = Environment.CurrentManagedThreadId; Assert.Equal(ApartmentState.STA, Thread.CurrentThread.GetApartmentState());
        Assert.NotNull(Dispatcher.FromThread(Thread.CurrentThread)); // xUnit wraps the dispatcher context in AsyncTestSyncContext
        using var vm = new CharacterEditorViewModel(); var threads = new HashSet<int>();
        vm.PropertyChanged += (_, _) => { lock (threads) threads.Add(Environment.CurrentManagedThreadId); };
        await vm.OpenProjectAsync(root); await vm.SelectionTask; Assert.Equal(owner, Environment.CurrentManagedThreadId);
        for (int i = 0; i < 20; i++) { vm.SelectedAnimationIndex = i % 2; vm.SelectedFrameIndex = 0; await vm.SelectionTask; }
        Assert.Equal([owner], threads);
    }

    /// <summary>A change raised from another thread while a scope is open fails with a precise message instead of corrupting
    /// the per-instance scope collections and the per-thread command deferral.</summary>
    [Fact] public void NotificationFromAnotherThreadDuringAnOpenScopeIsRejected()
    {
        using var vm = new CharacterEditorViewModel();
        var open = typeof(CharacterEditorViewModel).GetMethod("Notifications", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var scope = (IDisposable)open.Invoke(vm, null)!;
        try
        {
            vm.Loop = !vm.Loop; // first notification inside the scope, owner thread
            Exception? error = null;
            var other = new Thread(() => { try { vm.Loop = !vm.Loop; } catch (Exception ex) { error = ex; } }); other.Start(); other.Join();
            var rejected = Assert.IsType<InvalidOperationException>(error); Assert.Contains("single-threaded", rejected.Message);
        }
        finally { scope.Dispose(); }
        vm.Loop = !vm.Loop; // the scope closed cleanly on its own thread
    }
}
