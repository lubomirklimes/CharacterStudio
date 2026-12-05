using System.Windows;
using System.Windows.Controls.Primitives;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Script;
using CharacterStudio.Core;
using Xunit;
using static CharacterStudio.App.Tests.StageTestSupport;

namespace CharacterStudio.App.Tests;

/// <summary>The script stage: script-owned and host-provided characters, script-controlled requests end to end, run cleanup, disposal
/// and the stage and bindings views.</summary>
public sealed class ScriptingStageTests
{
    const string ShowMovePlaySpeakHide = """
        Version 1.0
        Dim A As Character
        Public Sub Main()
            Set A = LoadCharacter("alpha")
            A.Left = 10
            A.Top = 20
            A.Show
            A.MoveTo 100, 20
            A.Play "Greet"
            A.Speak "Hi there"
            Sleep 300
            A.Hide
        End Sub
        """;

    static ScriptStage StageWith(out ManualFrameSource frames, TempFolder temp, params string[] acs)
    {
        var stage = NewStage(out frames);
        foreach (var name in acs) Assert.True(stage.Bindings.AddAcsFile(temp.Acs(name + ".acs"), out var e), e);
        return stage;
    }

    /// <summary>Runs the script, sampling (T, visibility, position) of the script character after every frame.</summary>
    static (List<(double T, AgentVisibility V, AgentPoint P)> Samples, ScriptHostExecution Execution, int Advanced) RunSampled(TempFolder temp)
    {
        using var stage = StageWith(out var frames, temp, "alpha");
        int advanced = 0; stage.Advanced += (_, _) => advanced++;
        var (instance, execution) = Start(stage, ShowMovePlaySpeakHide);
        var samples = new List<(double, AgentVisibility, AgentPoint)>();
        Pump(frames, () =>
        {
            if (stage.Characters.FirstOrDefault() is { } c) samples.Add((stage.LogicalTimeMs, c.Agent.Visibility, c.Agent.Position));
            return execution.State != ScriptExecutionState.Running;
        });
        Assert.Equal(ScriptExecutionState.Completed, execution.State);
        var character = Assert.Single(stage.Characters);
        Assert.Equal((ScriptStageCharacterOrigin.Script, "alpha", "LoadCharacter(\"alpha\")"), (character.Origin, character.Id, character.OriginText));
        Assert.False(character.IsVisible);
        Assert.Equal((100.0, 20.0), (character.X, character.Y));
        instance.Dispose();
        frames.Tick(16);
        Assert.Empty(stage.Characters);
        Assert.Empty(stage.Stage.Views);
        return (samples, execution, advanced);
    }

    [UiFact]
    public void ScriptShowsMovesPlaysSpeaksAndHidesItsCharacterDeterministically()
    {
        using var temp = new TempFolder();
        var (samples, _, advanced) = RunSampled(temp);
        Assert.True(advanced > 10);
        Assert.Equal(new AgentPoint(10, 20), samples[0].P);            // placed before Show (the first frame already runs Show)
        Assert.Contains(samples, s => s.V == AgentVisibility.Visible && s.P.X is > 10 and < 100);   // walking
        int arrived = samples.FindIndex(s => s.V == AgentVisibility.Visible && s.P == new AgentPoint(100, 20));
        Assert.True(arrived > 0);
        Assert.Equal(AgentVisibility.Hidden, samples[^1].V);
        Assert.True(samples.Zip(samples.Skip(1)).All(p => p.Second.T >= p.First.T), "logical time is monotonic");
        // The same frames give the same trace (deterministic clock, seeds and fake speech).
        var again = RunSampled(temp).Samples;
        Assert.Equal(samples, again);
    }

    [UiFact]
    public void TwoScriptCharactersAndOneHostCharacterShareTheStage()
    {
        using var temp = new TempFolder();
        using var stage = StageWith(out var frames, temp, "alpha", "beta", "guide");
        var (instance, execution) = Start(stage, """
            Version 1.0
            Dim A As Character, B As Character, G As Character
            Public Sub Main()
                Set A = LoadCharacter("alpha")
                Set B = LoadCharacter("beta")
                Set G = HostCharacter("guide")
                A.Left = 0: B.Left = 50: G.Left = 100
                A.Show: B.Show: G.Show
                G.Play "Wave"
            End Sub
            """);
        Pump(frames, () => execution.State != ScriptExecutionState.Running);
        Assert.Equal(ScriptExecutionState.Completed, execution.State);
        Assert.Equal([("alpha", ScriptStageCharacterOrigin.Script, 0.0), ("beta", ScriptStageCharacterOrigin.Script, 50.0), ("guide", ScriptStageCharacterOrigin.Host, 100.0)],
            stage.Characters.Select(c => (c.Id, c.Origin, c.X)).OrderBy(c => c.Id));
        Assert.All(stage.Characters, c => Assert.True(c.IsVisible));
        Assert.Equal(3, stage.AgentHost.Agents.Count);
        Assert.Equal(3, stage.Stage.Views.Count);
        var host = Assert.Single(stage.RunCharacters);
        Assert.Equal("guide", host.Name);
        // The host character outlives the instance's script characters until the run ends.
        instance.Dispose();
        frames.Tick(16);
        Assert.Empty(stage.Characters);
        Assert.Empty(stage.AgentHost.Agents);
        Assert.Empty(stage.RunCharacters);
    }

    [UiFact]
    public void RepeatedRunsReleaseHostAndScriptCharacters()
    {
        using var temp = new TempFolder();
        using var stage = StageWith(out var frames, temp, "alpha", "guide");
        const string text = "Version 1.0\nDim A As Character, G As Character\nPublic Sub Main()\n    Set A = LoadCharacter(\"alpha\")\n    Set G = HostCharacter(\"guide\")\n    A.Show\n    G.Show\nEnd Sub\n";
        for (int run = 0; run < 3; run++)
        {
            var (instance, execution) = Start(stage, text);
            Pump(frames, () => execution.State != ScriptExecutionState.Running);
            Assert.Equal(2, stage.AgentHost.Agents.Count);
            Assert.False(stage.IsIdle);
            instance.Dispose();
            frames.Tick(16);
            Assert.True(stage.IsIdle);
            Assert.Empty(stage.AgentHost.Agents);
            Assert.Empty(stage.Stage.Views);
            Assert.Empty(stage.Characters);
        }
        // A refused instance leaves no host character behind either.
        var bindings = stage.CreateBindings(Facts(text), out _)!;
        Assert.Single(stage.RunCharacters);
        stage.ResetForRun();
        Assert.Empty(stage.AgentHost.Agents);
        Assert.NotNull(bindings);
    }

    [UiFact]
    public void HostCharacterOfARunIsAFrozenSnapshotOfTheEditableProject()
    {
        using var temp = new TempFolder();
        var project = ProjectDocument.CreateAuthored(8, 6, [0x000000, 0xFF0000, 0x00FF00], 0);
        var source = new ProjectCharacterSource(project, temp.Root);
        using var stage = NewStage(out var frames);
        stage.SetEditableCharacter(() => source, "Authored");
        var (instance, execution) = Start(stage, "Version 1.0\nDim G As Character\nPublic Sub Main()\n    Set G = HostCharacter(\"authored\")\n    G.Show\n    Sleep 1000\nEnd Sub\n");
        frames.Tick(16, 5);
        var agent = Assert.Single(stage.RunCharacters);
        Assert.IsType<EditableCharacterSnapshot>(agent.Source);
        var wave = new ProjectAnimation { Name = "Wave", StoredName = "Wave", ReturnType = 2 };
        wave.Frames.Add(new() { DurationTicks = 10, ExitFrame = -2 });
        project.Model.Animations.Add(wave);
        source.RefreshCharacter();
        frames.Tick(16, 5);
        Assert.Equal(["Greet"], agent.Animations);                 // the running agent keeps its revision
        Assert.Equal(ScriptExecutionState.Running, execution.State);
        instance.Dispose(); frames.Tick(16);
        var next = Start(stage, "Version 1.0\nDim G As Character\nPublic Sub Main()\n    Set G = HostCharacter(\"authored\")\n    G.Play \"Wave\"\nEnd Sub\n");
        Assert.Equal(["Greet", "Wave"], Assert.Single(stage.RunCharacters).Animations);
        next.Instance.Dispose();
    }

    [UiFact]
    public void DisposeEndsInstancesUnloadsCharactersAndStopsListeningToFrames()
    {
        using var temp = new TempFolder();
        var stage = StageWith(out var frames, temp, "alpha", "guide");
        var (instance, execution) = Start(stage, "Version 1.0\nDim A As Character, G As Character\nPublic Sub Main()\n    Set A = LoadCharacter(\"alpha\")\n    Set G = HostCharacter(\"guide\")\n    A.Show\n    Sleep 100000\nEnd Sub\n");
        frames.Tick(16, 20);
        Assert.Equal(2, stage.AgentHost.Agents.Count);
        var agents = stage.AgentHost.Agents;
        int advanced = 0; stage.Advanced += (_, _) => advanced++;
        stage.Dispose();
        Assert.True(instance.IsDisposed);
        Assert.Equal(ScriptExecutionState.Cancelled, execution.State);  // disposal cancels running executions (§9.7)
        Assert.Empty(stage.AgentHost.Agents);
        Assert.Empty(stage.Characters);
        Assert.Empty(stage.Stage.Views);
        Assert.Throws<ObjectDisposedException>(() => stage.ScriptHost.CreateInstance(Parse("Version 1.0\nPublic Sub Main()\nEnd Sub\n")));
        double t = stage.LogicalTimeMs;
        frames.Tick(16, 10);
        Assert.Equal(0, advanced);
        Assert.Equal(t, stage.LogicalTimeMs);
        Assert.All(agents, a => Assert.Throws<ObjectDisposedException>(() => a.Show()));
        stage.Dispose();                                              // twice is harmless
    }

    [UiFact]
    public void StageViewHostsTheAgentStageWithZoomAndReportsClicksOnlyWithAnInstance()
    {
        using var temp = new TempFolder();
        using var stage = StageWith(out var frames, temp, "alpha");
        var view = new ScriptStageView { Stage = stage, RunStateText = "Running" };
        Assert.Same(stage.Stage, view.StageHost.Content);
        view.Zoom = 500; Assert.Equal(200, view.Zoom);
        view.Zoom = 10; Assert.Equal(50, view.Zoom);
        Assert.Equal(0.5, view.ZoomTransform.ScaleX);
        view.ResetView(); Assert.Equal(100, view.Zoom);
        Assert.False(view.ReportClick(new Point(5, 5), 1));          // nothing there, no instance
        // A second view takes the stage over.
        var other = new ScriptStageView { Stage = stage };
        Assert.Null(view.StageHost.Content);
        Assert.Same(stage.Stage, other.StageHost.Content);
        frames.Tick(16);
    }

    [UiFact]
    public void BindingsViewAddsAcsFilesAndAnswersChooseFileRequests()
    {
        using var temp = new TempFolder();
        var bindings = new ScriptCharacterBindings();
        string alpha = temp.Acs("alpha.acs"), other = temp.Acs("other.acs");
        var picks = new Queue<string?>([alpha, other]);
        var view = new ScriptBindingsView { Bindings = bindings, PickFile = _ => picks.Dequeue() };
        view.AddAcsButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Single(bindings.Characters);
        bindings.Update(Facts("Version 1.0\nDim A As Character, B As Character\nPublic Sub Main()\n    Set A = LoadCharacter(\"alpha\")\n    Set B = LoadCharacter(\"b\")\nEnd Sub\n"));
        Assert.Equal(ScriptBindingStatus.Bound, Row(bindings, ScriptBindingKind.LoadCharacter, "alpha").Status);
        var b = Row(bindings, ScriptBindingKind.LoadCharacter, "b");
        b.Selected = b.Choices.Last();                                 // "Choose ACS file…"
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        Assert.Equal((ScriptBindingStatus.Bound, "ACS file"), (b.Status, b.SourceType));
        Assert.Equal(other, b.Selected!.Path);
    }
}
