using Xunit;
using static CharacterStudio.App.Tests.DebuggerTestSource;

namespace CharacterStudio.App.Tests;

/// <summary>The debugger integration of the SDK's execution contexts, suspension reasons, pending pauses and variable categories
/// (CharacterScript.md §16.6).</summary>
public sealed class ScriptingDebuggerContextsTests
{
    const string Parallel = """
        Version 1.0
        Event Out(ByVal S As String)
        Public Sub Main()
            Dim Total As Long
            Total = 7
            Parallel
            Branch
                Sleep 100
                RaiseEvent Out("one")
            Branch
                Helper 5
            End Parallel
        End Sub
        Sub Helper(ByVal N As Long)
            Static Calls As Long
            Calls = Calls + 1
            RaiseEvent Out("two")
            RaiseEvent Out("three")
        End Sub
        """;

    [Fact]
    public void ParallelContextsCanBeInspectedWithoutMovingTheSuspension()
    {
        using var host = new DebuggerTestHost();
        using var session = new ScriptDebugSession(host);
        var set = new ScriptBreakpointSet();
        set.Add(Line(Parallel, "RaiseEvent Out(\"two\")"));
        Start(session, Valid(Parallel, host), set);
        host.Frame();
        Assert.True(session.IsSuspended);
        Assert.True(session.ShowsContexts);
        Assert.Equal(3, session.Contexts.Count);
        Assert.Contains("waiting for its branches", session.Contexts[0].Display);
        Assert.Contains("sleeping until 0.1 s", session.Contexts[1].Display);
        var suspended = session.Contexts[2];
        Assert.True(suspended.IsSuspension);
        Assert.Equal("Branch 2", suspended.Branch);
        Assert.Same(suspended, session.SelectedContext);
        Assert.Contains("[Branch 2]", session.StateText);
        Assert.Equal(["Helper", "Main"], session.CallStack.Select(f => f.Procedure));
        Assert.Equal(["N = 5 (Long)", "Calls = 1 (Long)"], session.Locals.Select(l => l.ToString()));
        Assert.Equal(["Parameter (ByVal)", "Static"], session.Locals.Select(l => l.Scope));

        // inspecting the other branch changes only what is shown
        session.SelectedContext = session.Contexts[1];
        Assert.Equal(["Main"], session.CallStack.Select(f => f.Procedure));
        Assert.Equal(Line(Parallel, "Sleep 100"), session.CallStack[0].Line);
        Assert.Equal("Total = 7 (Long)", session.Locals.Single().ToString());
        Assert.True(session.IsSuspended);
        host.Frame(50);
        Assert.Equal(0, host.LogicalTimeMs);                      // still suspended: logical time does not move

        // stepping continues in the suspended context
        session.StepOver();
        host.Frame();
        Assert.True(session.IsSuspended);
        Assert.Equal(Line(Parallel, "RaiseEvent Out(\"three\")"), session.CurrentLine);
        Assert.True(session.SelectedContext!.IsSuspension);
        Assert.Contains("(step)", session.StateText);
        session.Stop();
    }

    [Fact]
    public void OrdinaryDebuggingShowsNoContextSelector()
    {
        const string text = "Version 1.0\nPublic Sub Main()\n    Dim X As Long\n    X = 1\n    X = 2\nEnd Sub\n";
        using var host = new DebuggerTestHost();
        using var session = new ScriptDebugSession(host);
        var set = new ScriptBreakpointSet();
        set.Add(Line(text, "X = 2"));
        Start(session, Valid(text, host), set);
        host.Frame();
        Assert.True(session.IsSuspended);
        Assert.False(session.ShowsContexts);
        Assert.Contains("(breakpoint)", session.StateText);
        Assert.DoesNotContain("[", session.StateText);
        session.Stop();
    }

    [Fact]
    public void APendingPauseCanBeWithdrawn()
    {
        const string text = "Version 1.0\nPublic Sub Main()\n    Sleep 100\n    Sleep 100\nEnd Sub\n";
        using var host = new DebuggerTestHost();
        using var session = new ScriptDebugSession(host);
        Start(session, Valid(text, host));
        host.Frame(10);
        session.PauseCommand.Execute(null);
        Assert.True(session.IsPauseRequested);
        session.PauseCommand.Execute(null);                       // the same button withdraws it
        Assert.False(session.IsPauseRequested);
        Assert.True(session.PauseCommand.CanExecute(null));
        Assert.False(session.CancelPauseCommand.CanExecute(null));
        Assert.Contains(session.Events.Items, e => e.Text == "Pause request withdrawn");
        host.Frame(300);
        Assert.False(session.IsSuspended);
        Assert.Equal(ScriptSessionState.Completed, session.State);
    }
}
