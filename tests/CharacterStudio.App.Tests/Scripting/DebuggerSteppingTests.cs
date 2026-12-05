using Xunit;
using static CharacterStudio.App.Tests.DebuggerTestSource;

namespace CharacterStudio.App.Tests;

/// <summary>Step Into / Over / Out through nested procedures and a recursive Function, verified against the SDK's actual stops
/// (CharacterScript.md §16.2: a completed step suspends again; clauses such as <c>Else</c> are statements of their own).</summary>
public sealed class ScriptingDebuggerSteppingTests
{
    // line numbers of Text (1-based)
    const int TotalZero = 5, CallOuter = 6, CallFact = 7, AddR = 8, CallInner = 11, OuterAdd = 12, InnerAdd = 15,
        If = 18, FactOne = 19, Else = 20, Recurse = 21;

    const string Text = """
        Version 1.0
        Dim Total As Long
        Public Sub Main()
            Dim r As Long
            Total = 0
            Outer 2
            r = Fact(3)
            Total = Total + r
        End Sub
        Sub Outer(ByVal n As Long)
            Inner n
            Total = Total + n
        End Sub
        Sub Inner(ByVal n As Long)
            Total = Total + n * 10
        End Sub
        Function Fact(ByVal n As Long) As Long
            If n <= 1 Then
                Fact = 1
            Else
                Fact = n * Fact(n - 1)
            End If
        End Function
        """;

    sealed class Rig : IDisposable
    {
        public readonly DebuggerTestHost Host = new();
        public readonly ScriptDebugSession Session;
        public readonly ScriptBreakpointSet Breakpoints = new();

        public Rig(params int[] lines)
        {
            Session = new ScriptDebugSession(Host);
            foreach (int line in lines) Breakpoints.Add(line);
            Start(Session, Valid(Text, Host), Breakpoints);
            Host.Frame();
            Assert.True(Session.IsSuspended);
        }

        /// <summary>Performs a step and the frame that completes it; returns the line it stopped at (0 when the run ended).</summary>
        public int Step(Action<ScriptDebugSession> step)
        {
            Assert.True(Session.IsSuspended);
            step(Session);
            Assert.False(Session.IsSuspended);
            Host.Frame();
            return Session.IsSuspended ? Session.CurrentLine!.Value : 0;
        }

        public List<int> StepAll(Action<ScriptDebugSession> step)
        {
            var lines = new List<int>();
            int line;
            do lines.Add(line = Step(step)); while (line != 0);
            return lines;
        }

        public string Frames => string.Join(" | ", Session.CallStack.Select(f => f.Display));
        public string Local(string name) => Session.Locals.Single(n => n.Name == name).Value;
        public void Dispose() { Session.Dispose(); Host.Dispose(); }
    }

    [Fact]
    public void StepIntoStopsAtEveryExecutedStatementAndClauseInsideCalls()
    {
        using var rig = new Rig(TotalZero);
        Assert.Equal(TotalZero, rig.Session.CurrentLine);
        Assert.Equal(
            [CallOuter, CallInner, InnerAdd, OuterAdd, CallFact, If, Else, Recurse, If, Else, Recurse, If, FactOne, AddR, 0],
            rig.StepAll(s => s.StepInto()));
        Assert.Equal(ScriptSessionState.Completed, rig.Session.State);
    }

    [Fact]
    public void StepOverRunsCallsToCompletion()
    {
        using var rig = new Rig(TotalZero);
        Assert.Equal([CallOuter, CallFact, AddR, 0], rig.StepAll(s => s.StepOver()));
    }

    [Fact]
    public void StepOutRunsToTheCaller()
    {
        using var rig = new Rig(InnerAdd);
        Assert.Equal("Inner, line 15 | Outer, line 11 | Main, line 6", rig.Frames);
        Assert.Equal(OuterAdd, rig.Step(s => s.StepOut()));
        Assert.Equal("Outer, line 12 | Main, line 6", rig.Frames);
        Assert.Equal(CallFact, rig.Step(s => s.StepOut()));
        Assert.Equal(0, rig.Step(s => s.StepOut()));     // out of the entry: the run completes
    }

    [Fact]
    public void SteppingThroughTheRecursiveFunction()
    {
        using var rig = new Rig(If);
        Assert.Equal("Fact, line 18 | Main, line 7", rig.Frames);
        Assert.Equal("3", rig.Local("n"));
        Assert.Equal(Else, rig.Step(s => s.StepOver()));
        Assert.Equal(Recurse, rig.Step(s => s.StepOver()));
        rig.Breakpoints.Clear();                         // only stepping from here (live update)
        Assert.Equal(If, rig.Step(s => s.StepInto()));   // into Fact(2)
        Assert.Equal("Fact, line 18 | Fact, line 21 | Main, line 7", rig.Frames);
        Assert.Equal("2", rig.Local("n"));
        Assert.Equal(Else, rig.Step(s => s.StepOver()));
        Assert.Equal(Recurse, rig.Step(s => s.StepOver()));
        Assert.Equal(If, rig.Step(s => s.StepInto()));   // into Fact(1)
        Assert.Equal(FactOne, rig.Step(s => s.StepInto()));
        Assert.Equal("Fact, line 19 | Fact, line 21 | Fact, line 21 | Main, line 7", rig.Frames);
        // Step Out of the innermost call: the callers have no statement left after the call, so it stops in Main
        Assert.Equal(AddR, rig.Step(s => s.StepOut()));
        Assert.Equal("r = 6", "r = " + rig.Local("r"));
    }

    [Fact]
    public void StepOverInsideARecursionSkipsTheNestedCalls()
    {
        using var rig = new Rig(Recurse);
        Assert.Equal("3", rig.Local("n"));
        rig.Breakpoints.Clear();
        Assert.Equal(AddR, rig.Step(s => s.StepOver()));
    }

    [Fact]
    public void SelectingACallerFrameShowsItsVariablesAndRequestsNavigation()
    {
        using var rig = new Rig(FactOne);
        var requests = new List<ScriptNavigationRequest>();
        rig.Session.NavigationRequested += (_, r) => requests.Add(r);
        Assert.Equal(4, rig.Session.CallStack.Count);
        Assert.True(rig.Session.CallStack[0].IsTop);
        Assert.Equal("1", rig.Local("n"));
        Assert.Equal("0", rig.Local("Fact"));          // the function result variable
        rig.Session.SelectedFrame = rig.Session.CallStack[2];
        Assert.Equal("3", rig.Local("n"));
        var request = Assert.Single(requests);
        Assert.Equal(ScriptNavigationKind.CallerFrame, request.Kind);
        Assert.Equal(Recurse, request.Line);
        Assert.Equal(rig.Session.Document, request.Document);
        Assert.Equal(rig.Session.SnapshotVersion, request.SnapshotVersion);
        Assert.Equal("Fact = n * Fact(n - 1)", Text[request.Span!.Value.Start..request.Span.Value.End]);
        rig.Session.SelectedFrame = rig.Session.CallStack[3];
        Assert.Equal("0", rig.Local("r"));
        Assert.Equal("Total = 22 (Long)", rig.Session.Globals.Single().ToString());
    }
}
