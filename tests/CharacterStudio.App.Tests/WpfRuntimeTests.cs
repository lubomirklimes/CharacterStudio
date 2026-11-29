using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CharacterRuntime.Core;
using CharacterStudio.App.Tests.Runtime;
using CharacterRuntime.Wpf;
using Xunit;

namespace CharacterStudio.App.Tests;

/// <summary>Skips when the machine has no enabled SAPI 5 voice (the provider is then unavailable, not verified).</summary>
public sealed class WindowsSpeechFactAttribute : FactAttribute
{
    public WindowsSpeechFactAttribute()
    {
        try { if (new SystemSpeechProvider().GetVoices().Count == 0) Skip = "No enabled SAPI 5 voice on this machine."; }
        catch (Exception ex) { Skip = "SAPI 5 unavailable: " + ex.Message; }
    }
}

/// <summary>RT-6/RT-10: the Windows speech provider on the actual machine and the reusable WPF presentation.</summary>
public sealed class WpfRuntimeTests
{
    [WindowsSpeechFact]
    public async Task SystemSpeechSynthesizesAudioWithWordAndVisemeTiming()
    {
        var provider = new SystemSpeechProvider();
        var voices = provider.GetVoices();
        Assert.All(voices, v => Assert.Equal("SAPI 5", v.Provider));
        var voice = voices.FirstOrDefault(v => v.Language == "en-US") ?? voices[0];
        var speech = await provider.SynthesizeAsync(new("Hello world, this is CharacterRuntime.", voice), CancellationToken.None);
        Assert.NotNull(speech.Audio); Assert.True(speech.DurationMs > 500);
        Assert.Equal(CharacterRuntime.Acs.WavePlayableFormat.PcmWave, speech.Audio!.PlayableFormat);
        Assert.True(speech.Words.Count >= 5); Assert.True(speech.Visemes.Count > 5); Assert.True(speech.Phonemes.Count > 5);
        Assert.True(speech.Words.Select(w => w.OffsetMs).SequenceEqual(speech.Words.Select(w => w.OffsetMs).Order()));
        Assert.Equal(voice, speech.Voice);
        // Lip-sync from provider visemes, and cancellation before synthesis.
        Assert.Equal(LipSyncSource.ProviderVisemes, LipSync.Build(speech, "Hello world, this is CharacterRuntime.", false).Source);
        using var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.SynthesizeAsync(new("Never", voice), cts.Token));
    }

    [UiFact]
    public void StagePresentsSeveralAgentsWithPositionScaleVisibilityAndBalloons()
    {
        var clock = new ManualClock();
        using var host = new AgentHost(clock);
        var stage = new AgentStage(host) { Width = 400, Height = 300 };
        var window = new Window { Content = stage, Width = 420, Height = 340, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -2000, Top = -2000 };
        window.Show();
        try
        {
            var a = host.Create(RuntimeCharacter.Source(), new() { InitialVisibility = AgentVisibility.Visible, InitialPosition = new(10, 200), Idle = new(false), Speech = new FakeSpeechProvider() });
            var b = host.Create(RuntimeCharacter.Source(), new() { InitialVisibility = AgentVisibility.Hidden, InitialPosition = new(300, 100), Scale = 2, Idle = new(false) });
            var va = stage.Add(a); var vb = stage.Add(b);
            a.BalloonEnabled = true; a.SpeechEnabled = true;
            a.Play("Greet"); b.Show(); a.Speak("Ahoj světe");
            for (int i = 0; i < 20; i++) { clock.Advance(20); stage.Tick(); }
            Assert.NotNull(va.Image.Source); Assert.Equal(Visibility.Visible, va.Image.Visibility);
            Assert.Equal((10.0, 200.0, 24.0, 20.0), (Canvas.GetLeft(va.Image), Canvas.GetTop(va.Image), va.Image.Width, va.Image.Height));
            Assert.Equal((300.0, 48.0, 40.0), (Canvas.GetLeft(vb.Image), vb.Image.Width, vb.Image.Height)); // scale 2
            Assert.Equal(Visibility.Visible, vb.Image.Visibility);
            Assert.Equal(Visibility.Visible, va.Balloon.Visibility); // speech balloon above the character
            Assert.True(Canvas.GetTop(va.Balloon) < 200);
            var dpi = VisualTreeHelper.GetDpi(stage); Assert.True(dpi.PixelsPerDip >= 1);
            b.Hide(fast: true); clock.Advance(20); stage.Tick();
            Assert.Equal(Visibility.Hidden, vb.Image.Visibility);
            // Removing one agent releases its presentation cache and leaves the other running.
            Assert.True(stage.Remove(b));
            Assert.Equal(0, vb.Statistics.Frames.Bytes);
            Assert.Single(host.Agents); Assert.Single(stage.Views);
            a.Play("Wave"); for (int i = 0; i < 20; i++) { clock.Advance(20); stage.Tick(); }
            Assert.NotNull(va.Image.Source);
        }
        finally { window.Close(); stage.Dispose(); }
        Assert.Empty(stage.Views);
    }
}
