using System.IO;
using CharacterRuntime.Core;
using CharacterStudio.App.Tests.Runtime;
using CharacterStudio.App;
using CharacterStudio.Core;
using Xunit;

namespace CharacterStudio.App.Tests;

/// <summary>RT-11: Playback › Character runtime drives the shared runtime agent (the same scheduler as animation requests).</summary>
public sealed class RuntimeIntegrationTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-runtime-app-" + Guid.NewGuid().ToString("N"));
    public RuntimeIntegrationTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    [UiFact]
    public async Task CharacterRuntimeSectionUsesTheSharedAgentWithoutEditingMetadata()
    {
        string path = Path.Combine(root, "Runtime.acs"); File.WriteAllBytes(path, RuntimeCharacter.Bytes());
        string before = ProjectStore.Hash(File.ReadAllBytes(path));
        double time = 0;
        using var vm = new MainWindowViewModel(milliseconds: () => time) { SpeechProviderOverride = new FakeSpeechProvider { ProduceAudio = true } };
        await vm.OpenPathAsync(path);
        void Run(double ms) { for (double end = time + ms; time < end;) { time += 20; vm.Tick(); } }

        // Voices: no audio (default for a character without TTS in its Style), automatic, then the installed (fake) voices.
        Assert.Equal(["No audio (balloon and mouth only)", "Automatic voice (character language)", "Fake English (en-US)", "Fake Czech (cs-CZ)"], vm.RuntimeVoices.Select(v => v.Name));
        Assert.Equal(0, vm.SelectedRuntimeVoiceIndex); Assert.False(vm.RuntimeBalloonEnabled);
        vm.SelectedRuntimeVoiceIndex = 3; vm.RuntimeBalloonEnabled = true;

        // Speak: the shared agent speaks (Speaking state, lip-sync, balloon); the balloon preview follows the runtime's logical balloon.
        vm.RuntimeSpeechText = "Ahoj světe, jak se máš?";
        vm.RuntimeSpeakCommand.Execute(null); await vm.RequestTask;
        var runtime = vm.RuntimeAgent!;
        Assert.Equal(PreviewMode.AgentPlayback, vm.ActivePreviewMode);
        Run(300);
        Assert.True(vm.RuntimeBalloonVisible); Assert.NotEmpty(vm.RuntimeBalloonText);
        Assert.NotNull(runtime.SpeechState); Assert.True(runtime.SpeechState!.HasAudio);
        Assert.Contains("Fake Czech", runtime.VoiceDecision.Reason);
        Assert.NotNull(vm.CurrentImage);
        // Browsing animations does not end the runtime session (DI-SELECTION-RESET).
        vm.SelectedAnimationIndex = 2; await vm.SelectionTask;
        Run(2000);
        Assert.Contains(vm.RuntimeEvents, e => e.Contains("speech") && e.Contains("lip-sync ProviderVisemes"));
        Assert.Contains(vm.RuntimeEvents, e => e.Contains("mouth"));
        Assert.Contains(vm.RequestHistory, h => h.Text.Contains("Speak: Ahoj"));

        // Hide: the preview shows nothing; Show brings the character back.
        vm.RuntimeHideCommand.Execute(null); await vm.RequestTask; Run(600);
        Assert.Equal(AgentVisibility.Hidden, runtime.Visibility); Assert.Null(vm.CurrentImage); Assert.False(vm.RuntimeBalloonVisible);
        vm.RuntimeShowCommand.Execute(null); await vm.RequestTask; Run(600);
        Assert.Equal(AgentVisibility.Visible, runtime.Visibility); Assert.NotNull(vm.CurrentImage);

        // Gesture and move through the same queue.
        vm.RuntimeGestureLeftCommand.Execute(null); await vm.RequestTask; Run(400);
        Assert.Contains(vm.RuntimeEvents, e => e.Contains("PointRight"));
        vm.RuntimeMoveRightCommand.Execute(null); await vm.RequestTask; Run(1500);
        Assert.Equal(new AgentPoint(24, 0), runtime.Position);
        Assert.Contains(vm.RuntimeEvents, e => e.Contains("WalkLeft"));

        // Think and idle.
        vm.RuntimeThinkCommand.Execute(null); await vm.RequestTask; Run(200);
        Assert.True(vm.RuntimeBalloonThought);
        vm.RuntimeIdleEnabled = true; await vm.RequestTask; Run(10_000);
        Assert.Contains(vm.RuntimeEvents, e => e.Contains("Idle IDLINGLEVEL1"));

        // Stop ends the session; nothing was written to the character.
        vm.StopCommand.Execute(null);
        Assert.Null(vm.RuntimeAgent); Assert.False(vm.RuntimeBalloonVisible);
        Assert.Equal(before, ProjectStore.Hash(File.ReadAllBytes(path)));
        Assert.False(vm.IsProject);
    }

    [UiFact]
    public async Task ChoosingAModernVoiceNeverChangesProjectTtsMetadata()
    {
        string acs = Path.Combine(root, "Runtime.acs"), project = Path.Combine(root, "project");
        File.WriteAllBytes(acs, RuntimeCharacter.Bytes()); ProjectStore.Decompile(acs, project);
        string manifest = File.ReadAllText(Directory.GetFiles(project, "*.json", SearchOption.TopDirectoryOnly).First());
        double time = 0;
        using var vm = new MainWindowViewModel(milliseconds: () => time) { SpeechProviderOverride = new FakeSpeechProvider() };
        await vm.OpenProjectAsync(project);
        vm.SelectedRuntimeVoiceIndex = 2; vm.RuntimeSpeechText = "Hello";
        vm.RuntimeSpeakCommand.Execute(null); await vm.RequestTask;
        for (int i = 0; i < 100; i++) { time += 20; vm.Tick(); }
        Assert.False(vm.IsDirty); // a session voice is not an edit
        Assert.Equal(manifest, File.ReadAllText(Directory.GetFiles(project, "*.json", SearchOption.TopDirectoryOnly).First()));
    }

    sealed class RecordingSink(List<string> log) : CharacterRuntime.Core.IAudioSink
    {
        public void Play(CharacterRuntime.Acs.WaveAudio clip, double offsetMs) => log.Add($"play {clip.DurationMs:0} @{offsetMs:0}");
        public void Stop() => log.Add("stop");
        public void Dispose() => log.Add("dispose");
    }

    /// <summary>AP-FIX-0 regression: Speak in the Character runtime section must send the synthesized audio to a speech output. Before the
    /// fix the editor's runtime had no speech output at all, so speech was silent while words, mouths and the balloon still worked.</summary>
    [UiFact]
    public async Task SpeakSendsSynthesizedAudioToTheSpeechOutput()
    {
        string path = Path.Combine(root, "Runtime.acs"); File.WriteAllBytes(path, RuntimeCharacter.Bytes());
        double time = 0; var log = new List<string>();
        using var vm = new MainWindowViewModel(milliseconds: () => time) { SpeechProviderOverride = new FakeSpeechProvider { ProduceAudio = true }, SpeechAudioSinkOverride = () => new RecordingSink(log) };
        await vm.OpenPathAsync(path);
        vm.SelectedRuntimeVoiceIndex = 2; vm.RuntimeSpeechText = "Hello there";
        vm.RuntimeSpeakCommand.Execute(null); await vm.RequestTask;
        for (int i = 0; i < 10; i++) { time += 20; vm.Tick(); }
        Assert.True(vm.RuntimeAgent!.HasSpeechOutput);
        Assert.Contains(log, l => l.StartsWith("play 660"));            // 11 characters × 60 ms of fake speech audio
        Assert.StartsWith("Speech audio sent to the output", vm.RuntimeAgent.SpeechAudioStatus);
        // Interrupting stops the speech voice; a second Speak plays again; Stop releases the output.
        vm.RuntimeStopSpeechCommand.Execute(null); Assert.Equal("stop", log[^1]);
        vm.RuntimeSpeakCommand.Execute(null); await vm.RequestTask; for (int i = 0; i < 5; i++) { time += 20; vm.Tick(); }
        Assert.Equal(2, log.Count(l => l.StartsWith("play")));
        vm.StopCommand.Execute(null); Assert.Contains("dispose", log);
    }

    /// <summary>The production configuration (no test override) has a speech output: the defect was a missing output, not a missing voice.</summary>
    [UiFact]
    public async Task TheEditorRuntimeAlwaysHasASpeechOutput()
    {
        string path = Path.Combine(root, "Runtime.acs"); File.WriteAllBytes(path, RuntimeCharacter.Bytes());
        double time = 0;
        using var vm = new MainWindowViewModel(milliseconds: () => time) { SpeechProviderOverride = new FakeSpeechProvider() };
        await vm.OpenPathAsync(path);
        vm.RuntimeShowCommand.Execute(null); await vm.RequestTask;
        Assert.True(vm.RuntimeAgent!.HasSpeechOutput);
    }
}
