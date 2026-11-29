using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media.Imaging;
using CharacterStudio.App;
using CharacterStudio.Tests.Baseline;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests.Baseline;

/// <summary>
/// AR-F0 regression baseline of what the Playback tab presents, captured before the architecture refactoring: sequential preview,
/// branch/exit diagnostic (semantic preview), request playback (queue, interrupt, states, sound cues), lip-sync preview, for the
/// compiled ACS and for the same character opened as an editable project. The known divergences between the modes (hold frames
/// blank in request mode, previous image in the previews; first-branch-weight-0 eligibility) are part of this evidence.
/// </summary>
public sealed class PreviewBaselineTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-preview-baseline-" + Guid.NewGuid().ToString("N"));
    public PreviewBaselineTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    static string Folder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    sealed class Sink(StringBuilder log, Func<double> clock) : IAudioSink
    {
        public void Play(WaveAudio clip, double offsetMs) => log.AppendLine($"    sink play {clip.CodecName} {clip.DurationMs:0.###}ms offset={offsetMs:0.###} at={clock():0.###}");
        public void Stop() => log.AppendLine($"    sink stop at={clock():0.###}");
        public void Dispose() { }
    }

    static string Image(BitmapSource? image)
    {
        if (image == null) return "null";
        int stride = image.PixelWidth * 4; var pixels = new byte[stride * image.PixelHeight]; image.CopyPixels(pixels, stride, 0);
        return $"{image.PixelWidth}x{image.PixelHeight}:{Convert.ToHexString(SHA256.HashData(pixels))[..16]}";
    }

    static void Observe(StringBuilder o, MainWindowViewModel vm, double time, ref string last)
    {
        string now = $"img={Image(vm.CurrentImage)} pos={vm.Position} | {vm.Status}";
        if (now != last) o.AppendLine($"    {time:0} {now}");
        last = now;
    }

    static async Task Settle(MainWindowViewModel vm)
    { Task current; do { current = vm.RequestTask; await current; } while (!ReferenceEquals(current, vm.RequestTask)); await vm.MouthTask; await vm.PreviewAudioTask; }

    async Task Scenario(StringBuilder o, Func<double, Task<MainWindowViewModel>> open)
    {
        // Sequential and branch/exit previews of every animation.
        foreach (bool semantic in new[] { false, true })
        {
            using var vm = await open(0); vm.SemanticPreview = semantic; await vm.SelectionTask;
            for (int a = 0; a < vm.AnimationNames.Length; a++)
            {
                currentTime = 0; vm.SelectedAnimationIndex = a; await vm.SelectionTask;
                o.AppendLine($"  {(semantic ? "branch" : "sequential")} {vm.AnimationNames[a]} canPreview={vm.CanPreview} features={vm.Features.Split('\n')[0]}");
                string last = ""; Observe(o, vm, currentTime, ref last);
                if (!vm.CanPreview) continue;
                vm.PlayCommand.Execute(null);
                for (currentTime = 0; currentTime <= 800; currentTime += 5)
                {
                    if (semantic && currentTime == 45 && vm.ExitCommand.CanExecute(null)) { vm.ExitCommand.Execute(null); o.AppendLine($"    {currentTime} exit {vm.LastTransitionText}"); }
                    vm.Tick(); Observe(o, vm, currentTime, ref last);
                }
            }
        }
        // Request playback, states and sound cues.
        var log = new StringBuilder();
        {
            using var vm = await open(0);
            var names = vm.AnimationNames;
            int Index(string name) => Array.IndexOf(names, name);
            string last = "";
            async Task Request(string name, bool interrupt)
            {
                vm.RequestAnimationIndex = Index(name); (interrupt ? vm.InterruptCommand : vm.RequestCommand).Execute(null); await Settle(vm);
                o.AppendLine($"    {currentTime} {(interrupt ? "interrupt" : "request")} {name}: {vm.RequestStatusText} | {vm.RequestErrorText}");
            }
            async Task Run(double until) { for (; currentTime <= until; currentTime += 5) { vm.Tick(); await Settle(vm); Observe(o, vm, currentTime, ref last); } }
            o.AppendLine("  requests");
            vm.SoundEnabled = true; await Settle(vm);
            await Request("Layers", false); await Request("Branchy", false); await Request("NamedReturn", false); await Run(900);
            await Request("Sounds", false); await Run(1500);
            await Request("Branchy", false); currentTime += 20; await Run(currentTime); await Request("Rest", true); await Run(2200);
            await Request("ExitMinus2", false); await Request("Hold", false); await Run(2800);
            o.AppendLine($"    live={string.Join(" / ", vm.LiveQueueRows)}");
            foreach (string state in vm.StateNames)
            {
                vm.SelectedStateIndex = Array.IndexOf(vm.StateNames, state);
                o.AppendLine($"    state {state}: {vm.SelectedStateMappingText} canPlay={vm.StateCommand.CanExecute(null)}");
                if (vm.StateCommand.CanExecute(null)) { vm.StateCommand.Execute(null); await Settle(vm); o.AppendLine($"    {currentTime} {vm.StateStatusText} | {vm.RequestErrorText}"); await Run(currentTime + 300); }
            }
            vm.StopCommand.Execute(null); Observe(o, vm, currentTime, ref last);
            o.AppendLine("    history " + string.Join(" / ", vm.RequestHistory.Select(h => $"{h.Time} {h.Text}")));
            o.AppendLine("    audio " + vm.AudioStatusText);
        }
        // Lip-sync preview on every frame of Rest.
        {
            using var vm = await open(0);
            vm.SelectedAnimationIndex = Array.IndexOf(vm.AnimationNames, "Rest"); await vm.SelectionTask;
            o.AppendLine("  mouth");
            for (int f = 0; f < vm.FrameRows.Length; f++)
            {
                vm.SelectedFrameIndex = f; await vm.SelectionTask; vm.Tick();
                o.AppendLine($"    frame {f} reason={vm.MouthFrameReason} poses={string.Join(",", vm.MouthPoses.Select(p => $"{p.Shape}:{(p.Available ? "y" : "n")}"))}");
                foreach (var pose in vm.MouthPoses.Where(p => p.Available).ToArray())
                {
                    vm.SelectedMouthShape = pose.Shape; vm.MouthCommand.Execute(null); await Settle(vm); vm.Tick();
                    o.AppendLine($"      {pose.Shape} img={Image(vm.CurrentImage)} {vm.MouthStatusText}");
                }
                vm.ClearMouthCommand.Execute(null); o.AppendLine($"      cleared img={Image(vm.CurrentImage)}");
            }
        }
        o.Append(log);
    }

    async Task<string> Generate(Func<IRandomSource>? random = null)
    {
        string acs = Path.Combine(root, "Baseline.acs"), project = Path.Combine(root, "project");
        File.WriteAllBytes(acs, SyntheticAcs.Character());
        ProjectStore.Decompile(acs, project);
        var o = new StringBuilder();
        o.AppendLine("# compiled ACS");
        await Scenario(o, async start => { currentTime = start; var vm = new MainWindowViewModel(milliseconds: () => CurrentTime(), audioSink: new Sink(o, () => CurrentTime())) { RandomSource = random }; await vm.OpenAsync(acs); await vm.SelectionTask; return vm; });
        o.AppendLine("# editable project");
        await Scenario(o, async start => { currentTime = start; var vm = new MainWindowViewModel(milliseconds: () => CurrentTime(), audioSink: new Sink(o, () => CurrentTime())) { RandomSource = random }; await vm.OpenProjectAsync(project); await vm.SelectionTask; return vm; });
        return o.ToString().ReplaceLineEndings("\n");
        double CurrentTime() => currentTime;
    }

    // The scenario advances this clock; the view models read it through their injected time source.
    double currentTime;

    /// <summary>The committed report since phase 6A: identical to the pre-refactoring report except for the seeded traces (request
    /// playback and the branch/exit diagnostic), which follow the specified generator <see cref="AgentRandom"/> (docs/architecture/Phase6AVerification.md).</summary>
    [UiFact]
    public async Task PlaybackTabMatchesCommittedBaseline() => Compare("preview-baseline.txt", await Generate());

    /// <summary>The pre-refactoring report (unchanged since it was captured) is still reproduced byte for byte with the pre-6A random source
    /// injected: the generator is the only cause of the phase-6A differences, and the scheduler extension changed nothing else here.</summary>
    [UiFact]
    public async Task PlaybackTabMatchesPreRefactoringBaselineWithTheFormerRandomSource()
        => Compare("preview-baseline-system-random.txt", await Generate(() => new LegacySystemRandom(0)));

    static void Compare(string file, string actual)
    {
        string expectedPath = Path.Combine(Folder(), file), actualPath = Path.Combine(Path.GetTempPath(), Path.GetFileNameWithoutExtension(file) + ".actual.txt");
        if (!File.Exists(expectedPath)) { File.WriteAllText(actualPath, actual); Assert.Fail($"Missing committed baseline {expectedPath} (actual written to {actualPath})."); }
        string expected = File.ReadAllText(expectedPath).ReplaceLineEndings("\n");
        if (expected == actual) return;
        File.WriteAllText(actualPath, actual);
        var e = expected.Split('\n'); var a = actual.Split('\n');
        int line = Enumerable.Range(0, Math.Min(e.Length, a.Length)).FirstOrDefault(i => e[i] != a[i], Math.Min(e.Length, a.Length));
        Assert.Fail($"Preview baseline differs at line {line + 1} (actual written to {actualPath}).\nexpected: {e.ElementAtOrDefault(line)}\nactual:   {a.ElementAtOrDefault(line)}");
    }
}
