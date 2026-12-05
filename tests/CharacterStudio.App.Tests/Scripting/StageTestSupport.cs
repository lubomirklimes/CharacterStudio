using System.IO;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Script;
using CharacterRuntime.Script.Syntax;
using CharacterStudio.App.Tests.Runtime;
using Xunit;

namespace CharacterStudio.App.Tests;

/// <summary>Helpers of the script stage, binding and scheduling tests: a silent audio sink, the fake speech provider, temporary ACS files
/// of the synthetic runtime character (every byte made by SyntheticAcs), and deterministic frame pumping.</summary>
static class StageTestSupport
{
    public sealed class SilentSink : IAudioSink
    {
        public static int Created;
        public SilentSink() => Interlocked.Increment(ref Created);
        public void Play(WaveAudio clip, double offsetMs) { }
        public void Stop() { }
        public void Dispose() { }
    }

    public static ScriptStageOptions Options(int? budget = null) => new()
    {
        Audio = () => new SilentSink(), Speech = new FakeSpeechProvider(), Idle = false,
        AdvanceBudget = budget ?? ScriptStage.DefaultAdvanceBudget,
    };

    public static ScriptStage NewStage(out ManualFrameSource frames, int? budget = null)
    {
        frames = new ManualFrameSource();
        return new ScriptStage(frames, Options(budget));
    }

    /// <summary>The synthetic runtime character (states SHOWING, HIDING, SPEAKING, MOVING*, animations Greet, Wave, Talk, …; name "Baseline").</summary>
    public static byte[] CharacterBytes() => RuntimeCharacter.Bytes();

    public static ScriptSyntaxTree Parse(string text)
    {
        var parsed = CharacterScript.Parse(text);
        Assert.True(parsed.Tree is not null, string.Join("\n", parsed.Diagnostics.Select(d => $"{d.Code} {d.Message}")));
        return parsed.Tree!;
    }
    public static ScriptFacts Facts(string text) => CharacterScript.Inspect(Parse(text));

    /// <summary>Creates bindings, an instance and runs <paramref name="entry"/>; asserts that each step succeeds.</summary>
    public static (ScriptHostInstance Instance, ScriptHostExecution Execution) Start(ScriptStage stage, string text, string entry = "Main")
    {
        var tree = Parse(text);
        var bindings = stage.CreateBindings(CharacterScript.Inspect(tree), out var problem);
        Assert.True(bindings is not null, problem);
        var created = stage.ScriptHost.CreateInstance(tree, bindings);
        Assert.True(created.Succeeded, string.Join("; ", created.Refusals.Concat(created.Diagnostics.Select(d => $"{d.Code} {d.Message}"))));
        var started = created.Instance!.Run(entry);
        Assert.True(started.Succeeded, string.Join("; ", started.Refusals));
        return (created.Instance, started.Execution!);
    }

    /// <summary>Ticks frames of <paramref name="ms"/> until <paramref name="done"/> (bounded); returns the frames ticked.</summary>
    public static int Pump(ManualFrameSource frames, Func<bool> done, double ms = 16, int max = 5000)
    {
        int n = 0;
        while (!done() && n < max) { frames.Tick(ms); n++; }
        Assert.True(done(), $"condition not reached after {n} frames");
        return n;
    }

    public sealed class TempFolder : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "characterstudio-script-stage-" + Guid.NewGuid().ToString("N"));
        public TempFolder() => Directory.CreateDirectory(Root);
        public string Write(string name, byte[] bytes) { string p = Path.Combine(Root, name); File.WriteAllBytes(p, bytes); return p; }
        public string Acs(string name) => Write(name, CharacterBytes());
        public void Dispose() { try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    public static ScriptBindingRow Row(ScriptCharacterBindings b, ScriptBindingKind kind, string id) => b.Rows.Single(r => r.Kind == kind && r.Identifier == id);
}
