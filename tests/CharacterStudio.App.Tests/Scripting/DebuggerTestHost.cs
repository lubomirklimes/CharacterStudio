using CharacterRuntime.Core;
using CharacterRuntime.Script;
using Xunit;

namespace CharacterStudio.App.Tests;

/// <summary>A deterministic run host for the debugger tests: one manual clock, agent host and script host; the clock moves only in
/// <see cref="Advance"/>, which raises <see cref="Advanced"/> like the workspace's stage does after every frame.</summary>
sealed class DebuggerTestHost : IScriptRunHost, IDisposable
{
    public readonly ManualClock Clock = new();
    public readonly AgentHost Agents;
    public readonly Dictionary<string, CharacterAgent> HostCharacters = new(StringComparer.Ordinal);

    public DebuggerTestHost()
    {
        Agents = new AgentHost(Clock);
        ScriptHost = new ScriptHost(Agents, Clock);
    }

    public ScriptHost ScriptHost { get; }
    public event EventHandler<ScriptAdvanceResult>? Advanced;
    public int AdvancedSubscribers => Advanced?.GetInvocationList().Length ?? 0;
    public double LogicalTimeMs => ScriptHost.ProcessedTime;

    public ScriptBindings? CreateBindings(ScriptFacts facts, out string? problem)
    {
        var bindings = new ScriptBindings();
        foreach (var name in facts.HostCharacters)
        {
            if (!HostCharacters.TryGetValue(name, out var agent)) { problem = $"Host character \"{name}\" is not bound."; return null; }
            bindings.Characters[name] = agent;
        }
        problem = null;
        return bindings;
    }

    public ScriptEnvironment Environment(ScriptFacts? facts) => new() { HostCharacters = [.. HostCharacters.Keys] };

    /// <summary>Advances the script host to <paramref name="target"/> (never before T) and raises <see cref="Advanced"/>.</summary>
    public ScriptAdvanceResult Advance(double target)
    {
        var result = ScriptHost.Advance(Math.Max(target, ScriptHost.ProcessedTime));
        Advanced?.Invoke(this, result);
        return result;
    }

    /// <summary>One frame of <paramref name="ms"/> logical milliseconds after T.</summary>
    public ScriptAdvanceResult Frame(double ms = 0) => Advance(ScriptHost.ProcessedTime + ms);

    /// <summary>A host-bound character (the runtime-services synthetic character, idle off).</summary>
    public CharacterAgent AddHostCharacter(string name)
    {
        var agent = Agents.Load(Runtime.RuntimeCharacter.Bytes(), name + ".acs", new AgentOptions { Name = name, Idle = new AgentOptions().Idle with { Enabled = false } });
        HostCharacters[name] = agent;
        return agent;
    }

    public void Dispose() { ScriptHost.Dispose(); Agents.Dispose(); }
}

static class DebuggerTestSource
{
    /// <summary>A SDK analysis of <paramref name="text"/> as the workspace's analyzer publishes it (parse, inspect, validate against the
    /// environment).</summary>
    public static ScriptAnalysisResult Analyze(string text, IScriptRunHost? host = null, ScriptDocument? document = null)
    {
        document ??= ScriptDocument.New("Test.charscript", text);
        if (document.Text != text) document.Text = text;
        var parsed = CharacterScript.Parse(text);
        var tree = parsed.Tree;
        var facts = tree is null ? null : CharacterScript.Inspect(tree);
        var diagnostics = tree is null ? parsed.Diagnostics : CharacterScript.Validate(tree, host?.Environment(facts));
        bool valid = tree is not null && !diagnostics.Any(d => d.IsError);
        return new ScriptAnalysisResult(document, document.Version, text, tree, diagnostics, facts, valid, TimeSpan.Zero);
    }

    public static ScriptAnalysisResult Valid(string text, IScriptRunHost? host = null, ScriptDocument? document = null)
    {
        var r = Analyze(text, host, document);
        Assert.True(r.IsValid, string.Join("; ", r.Diagnostics.Select(d => d.ToString())));
        return r;
    }

    /// <summary>The 1-based line of the first line containing <paramref name="snippet"/>.</summary>
    public static int Line(string text, string snippet, int occurrence = 1)
    {
        var lines = text.Split('\n');
        int seen = 0;
        for (int i = 0; i < lines.Length; i++)
            if (lines[i].Contains(snippet, StringComparison.Ordinal) && ++seen == occurrence) return i + 1;
        throw new ArgumentException($"'{snippet}' not found.", nameof(snippet));
    }

    /// <summary>Starts a session and asserts it started.</summary>
    public static void Start(ScriptDebugSession session, ScriptAnalysisResult snapshot, ScriptBreakpointSet? breakpoints = null, bool debug = true, string entry = "Main")
    {
        Assert.True(session.Start(snapshot, entry, breakpoints, debug, out var refusal), refusal);
    }
}
