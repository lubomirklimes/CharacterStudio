using Xunit;
using static CharacterStudio.App.Tests.DebuggerTestSource;

namespace CharacterStudio.App.Tests;

/// <summary>Errors (handled and unhandled), RaiseEvent, character event handlers and Parallel branches in a debug session.</summary>
public sealed class ScriptingDebuggerEventsTests
{
    [Fact]
    public void AHandledErrorIsLoggedAndTheRunCompletes()
    {
        const string text = """
            Version 1.0
            Event Report(ByVal Number As Long)
            Public Sub Main()
                Dim z As Long
                Dim q As Long
                On Error Resume Next
                q = 1 \ z
                RaiseEvent Report(Err.Number)
            End Sub
            """;
        using var host = new DebuggerTestHost();
        using var session = new ScriptDebugSession(host);
        Start(session, Valid(text, host), debug: false);
        host.Frame();
        Assert.Equal(ScriptSessionState.Completed, session.State);
        var error = Assert.Single(session.Events.All, e => e.Kind == "script-error");
        Assert.Equal(ScriptEventCategory.Error, error.Category);
        Assert.False(error.IsError);                     // handled
        Assert.StartsWith("#1 Main handled error 11: ", error.Text);
        Assert.Equal(Line(text, "q = 1 \\ z"), error.Line);
        Assert.Contains(session.Events.All, e => e.Kind == "script-raised" && e.Text.EndsWith("RaiseEvent Report(11)", StringComparison.Ordinal));
    }

    [Fact]
    public void AnUnhandledErrorFailsTheRunWithTheErrorAndLine()
    {
        const string text = """
            Version 1.0
            Public Sub Main()
                Helper 0
            End Sub
            Sub Helper(ByVal d As Long)
                Dim x As Long
                x = 10 \ d
            End Sub
            """;
        using var host = new DebuggerTestHost();
        using var session = new ScriptDebugSession(host);
        Start(session, Valid(text, host));
        host.Frame();
        Assert.Equal(ScriptSessionState.Failed, session.State);
        int line = Line(text, "x = 10 \\ d");
        Assert.Matches($@"^Failed: error 11: .+ \(line {line}\)$", session.StateText);
        Assert.Equal(11, session.Error!.Number);
        Assert.Equal(["Helper", "Main"], session.Error.CallStack.Select(f => f.Procedure));
        var error = Assert.Single(session.Events.All, e => e.Kind == "script-error");
        Assert.True(error.IsError);
        Assert.Contains("unhandled error 11", error.Text);
        Assert.Contains(session.Events.All, e => e.Kind == "script-ended" && e.IsError && e.Text.Contains("failed"));
        Assert.False(session.IsActive);
        Assert.Empty(host.ScriptHost.Instances);
    }

    [Fact]
    public void ABreakpointInAParallelBranchShowsTheBranchAndFreezesTime()
    {
        const string text = """
            Version 1.0
            Dim A As String
            Dim B As String
            Public Sub Main()
                Parallel
                Branch
                    Sleep 20
                    A = "a"
                Branch
                    Sleep 40
                    Note "b"
                End Parallel
                A = A & B & "!"
            End Sub
            Sub Note(ByVal s As String)
                B = s
            End Sub
            """;
        using var host = new DebuggerTestHost();
        using var session = new ScriptDebugSession(host);
        var set = new ScriptBreakpointSet();
        set.Add(Line(text, "B = s"));
        Start(session, Valid(text, host), set);
        host.Frame(100);
        Assert.Equal(ScriptSessionState.Suspended, session.State);
        Assert.Equal(40, host.LogicalTimeMs);
        Assert.Equal(["Note, line 16 [Branch 2]", "Main, line 11 [Branch 2]"], session.CallStack.Select(f => f.Display));
        Assert.EndsWith("(breakpoint) [Branch 2]", session.StateText);
        Assert.Equal(["A = \"a\" (String)", "B = \"\" (String)"], session.Globals.Select(n => n.ToString()));
        Assert.Equal("\"b\"", session.Locals.Single(n => n.Name == "s").Value);
        host.Frame(1000);
        Assert.Equal(40, host.LogicalTimeMs);            // frozen while suspended
        session.StepOver();
        host.Frame();
        // the branch finished: stepping continues in the enclosing branch as a step over the Parallel (SDK RetargetStep)
        Assert.Equal(ScriptSessionState.Suspended, session.State);
        Assert.Equal(Line(text, "A = A & B"), session.CurrentLine);
        Assert.Null(session.CallStack[0].Branch);
        session.Continue();
        host.Frame();
        Assert.Equal(ScriptSessionState.Completed, session.State);
    }

    [Fact]
    public void CharacterEventHandlersRunAfterTheEntryAndCanBeDebugged()
    {
        const string text = """
            Version 1.0
            Dim WithEvents Pal As Character
            Dim Clicks As Long
            Public Sub Main()
                Set Pal = HostCharacter("Pal")
            End Sub
            Private Sub Pal_Click()
                Clicks = Clicks + 1
            End Sub
            """;
        using var host = new DebuggerTestHost();
        var agent = host.AddHostCharacter("Pal");
        using var session = new ScriptDebugSession(host);
        var set = new ScriptBreakpointSet();
        set.Add(Line(text, "Clicks = Clicks + 1"));
        Start(session, Valid(text, host), set);
        host.Frame();
        // the entry completed; the instance stays alive for its handler
        Assert.Equal(ScriptSessionState.Completed, session.State);
        Assert.True(session.IsListening);
        Assert.True(session.IsActive);
        Assert.Contains("handling events", session.StateText);

        host.ScriptHost.Instances.Single().ReportClick(agent);
        host.Frame();
        Assert.Equal(ScriptSessionState.Suspended, session.State);
        Assert.Equal("Pal_Click, line 8", session.CallStack.Single().Display);
        Assert.Contains(session.Events.All, e => e.Kind == "script-event-queued" && e.Text.StartsWith("Pal.Click", StringComparison.Ordinal));
        Assert.Contains(session.Events.All, e => e.Kind == "script-event-taken" && e.Text.Contains("taken by handler"));
        session.Continue();
        host.Frame();
        Assert.Equal(ScriptSessionState.Completed, session.State);
        session.Stop();
        Assert.Equal(ScriptSessionState.Cancelled, session.State);
        Assert.Contains(agent, host.Agents.Agents);      // host-bound characters stay
        Assert.Equal(2, session.Events.All.Count(e => e.Kind == "script-started"));
    }

    [Fact]
    public void RequestsAndRuntimeEventsAreLogged()
    {
        const string text = """
            Version 1.0
            Public Sub Main()
                Dim c As Character
                Set c = HostCharacter("Pal")
                c.Play "Wave"
            End Sub
            """;
        using var host = new DebuggerTestHost();
        host.AddHostCharacter("Pal");
        using var session = new ScriptDebugSession(host);
        Start(session, Valid(text, host), debug: false);
        for (int k = 0; k < 20 && session.IsActive; k++) host.Frame(100);
        Assert.Equal(ScriptSessionState.Completed, session.State);
        Assert.Contains(session.Events.All, e => e.Kind == "script-submitted" && e.Category == ScriptEventCategory.Request && e.Text.Contains("Wave"));
        Assert.Contains(session.Events.All, e => e.Kind == "script-request-ended" && e.Text.Contains("completed"));
        Assert.Contains(session.Events.All, e => e.IsRuntime && e.Category == ScriptEventCategory.Runtime && e.Text.StartsWith("Pal: ", StringComparison.Ordinal));
        Assert.DoesNotContain(session.Events.All, e => e.Kind == "FrameChanged");
    }
}
