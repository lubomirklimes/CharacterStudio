using CharacterRuntime.Script;
using Xunit;
using static CharacterStudio.App.Tests.DebuggerTestSource;

namespace CharacterStudio.App.Tests;

public sealed class ScriptingInspectionValueTests
{
    const string Text = """
        Version 1.0
        Type Point
            X As Long
            Y As Long
        End Type
        Type Shape
            Name As String
            Origin As Point
        End Type
        Dim S As Shape
        Dim Big(4999) As Long
        Dim Grid(1 To 2, 1 To 3) As Integer
        Dim Small(1 To 5) As Double
        Dim Flag As Boolean
        Dim Ratio As Single
        Dim Who As Character
        Public Sub Main()
            Dim k As Long
            S.Name = "box"
            S.Origin.X = 3
            S.Origin.Y = -4
            For k = 0 To 4999
                Big(k) = k * 2
            Next
            Grid(2, 3) = 7
            Small(2) = 0.1
            Flag = True
            Ratio = 1.5
            k = 99
        End Sub
        """;

    static (DebuggerTestHost, ScriptDebugSession) Suspended()
    {
        var host = new DebuggerTestHost();
        var session = new ScriptDebugSession(host);
        var set = new ScriptBreakpointSet();
        set.Add(Line(Text, "k = 99"));
        Start(session, Valid(Text, host), set);
        host.Frame();
        Assert.True(session.IsSuspended);
        return (host, session);
    }

    static ScriptVariableNode Global(ScriptDebugSession s, string name) => s.Globals.Single(n => n.Name == name);

    [Fact]
    public void ScalarsObjectsAndRecordsAreShownInTheLanguageNotation()
    {
        var (host, session) = Suspended();
        using var _ = host; using var __ = session;
        Assert.Equal("True", Global(session, "Flag").Value);
        Assert.Equal("1.5", Global(session, "Ratio").Value);
        Assert.Equal("Single", Global(session, "Ratio").Type);
        Assert.Equal("Nothing", Global(session, "Who").Value);
        Assert.Equal("Character", Global(session, "Who").Type);

        var shape = Global(session, "S");
        Assert.Equal(ScriptVariableKind.Record, shape.Kind);
        Assert.Equal("{Shape}", shape.Value);
        Assert.True(shape.HasChildren);
        Assert.Equal(ScriptVariableKind.Placeholder, Assert.Single(shape.Children).Kind);   // lazy until expanded
        shape.IsExpanded = true;
        Assert.Equal(["Name = \"box\" (String)", "Origin = {Point} (Point)"], shape.Children.Select(c => c.ToString()));
        var origin = shape.Children[1];
        origin.IsExpanded = true;
        Assert.Equal(["X = 3 (Long)", "Y = -4 (Long)"], origin.Children.Select(c => c.ToString()));
        Assert.Equal("S.Origin.Y", origin.Children[1].Path);
        Assert.Equal("Field", origin.Children[1].Scope);
    }

    [Fact]
    public void ArraysShowTheirSizeAndBoundsAndArePagedLazily()
    {
        var (host, session) = Suspended();
        using var _ = host; using var __ = session;
        var big = Global(session, "Big");
        Assert.Equal(ScriptVariableKind.Array, big.Kind);
        Assert.Equal(5000, big.ChildCount);                                          // the SDK's array metadata: the total, not a page
        Assert.Equal("5,000 elements (0 To 4999)", big.Value);
        Assert.Equal("Module", big.Scope);
        Assert.Equal(ScriptVariableKind.Placeholder, Assert.Single(big.Children).Kind);   // nothing read until expanded
        big.IsExpanded = true;
        Assert.Equal(101, big.Children.Count);
        Assert.Equal("(0) = 0 (Long)", big.Children[0].ToString());
        Assert.Equal("(99) = 198 (Long)", big.Children[99].ToString());
        Assert.Equal("Big(99)", big.Children[99].Path);
        Assert.Equal("Element", big.Children[99].Scope);
        var more = big.Children[^1];
        Assert.True(more.IsMore);
        Assert.Equal("Show 101–200 of 5,000", more.Value);
        more.IsSelected = true;                       // selecting the "more" row loads the next page
        Assert.Equal(201, big.Children.Count);
        for (int k = 0; k < 8; k++) big.LoadMore();
        Assert.Equal(1001, big.Children.Count);
        Assert.True(big.Children[^1].IsMore);
        Assert.Equal("(999) = 1998 (Long)", big.Children[^2].ToString());
        for (int k = 0; k < 40; k++) big.LoadMore();
        Assert.Equal(5000, big.Children.Count);
        Assert.Equal("(4999) = 9998 (Long)", big.Children[^1].ToString());

        var small = Global(session, "Small");
        Assert.Equal("5 elements (1 To 5)", small.Value);
        small.IsExpanded = true;
        Assert.Equal("(2) = 0.1 (Double)", small.Children[1].ToString());
        var grid = Global(session, "Grid");
        grid.IsExpanded = true;
        Assert.Equal(6, grid.Children.Count);
        Assert.Equal("(2, 3) = 7 (Integer)", grid.Children[^1].ToString());
    }

    [Fact]
    public void WatchesResolveNamesPathsAndIndicesWithoutEvaluating()
    {
        var (host, session) = Suspended();
        using var _ = host; using var __ = session;
        var k = session.AddWatch("k")!;
        var field = session.AddWatch("s.origin.y")!;     // names ignore case, as in the language
        var element = session.AddWatch("Big(10)")!;
        var cell = session.AddWatch("Grid(2,3)")!;
        var record = session.AddWatch("S")!;
        var expression = session.AddWatch("k + 1")!;
        var call = session.AddWatch("Fact(3)")!;
        var far = session.AddWatch("Big(4000)")!;        // read on demand from the SDK
        var beyond = session.AddWatch("Big(5000)")!;     // outside the bounds
        Assert.Equal("5000", k.Value);                   // after the loop; k = 99 has not run yet
        Assert.Equal("Long", k.Type);
        Assert.Equal("-4", field.Value);
        Assert.Equal("20", element.Value);
        Assert.Equal("7", cell.Value);
        Assert.Equal("{Shape}", record.Value);
        Assert.Equal("8000", far.Value);
        record.IsExpanded = true;
        Assert.Equal(2, record.Children.Count);
        foreach (var w in new[] { expression, call, beyond }) { Assert.False(w.IsAvailable); Assert.Equal(ScriptWatchItem.NotAvailable, w.Value); }

        k.Expression = "Flag";                           // editing re-resolves
        Assert.Equal("True", k.Value);
        session.RemoveWatch(call);
        Assert.Equal(8, session.Watches.Count);
        session.Continue();                              // not suspended: no values
        Assert.All(session.Watches, w => Assert.Equal("", w.Value));
    }

    [Fact]
    public void ValueFormattingIsInvariant()
    {
        var culture = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("cs-CZ");
            Assert.Equal("0.25", ScriptVariableNode.Format(ScriptValue.FromDouble(0.25)));
            Assert.Equal("-1234567", ScriptVariableNode.Format(ScriptValue.FromLong(-1234567)));
            Assert.Equal("\"line\\nnext \"\"q\"\"\"", ScriptVariableNode.Format(ScriptValue.FromString("line\nnext \"q\"")));
            Assert.Equal("False", ScriptVariableNode.Format(ScriptValue.FromBoolean(false)));
        }
        finally { Thread.CurrentThread.CurrentCulture = culture; }
        Assert.True(ScriptWatchPath.TryParse("A.B ( 1 , -2 ).C", out var name, out var selectors));
        Assert.Equal("A", name);
        Assert.Equal(["B", "(1, -2)", "C"], selectors);
        Assert.False(ScriptWatchPath.TryParse("A + 1", out _, out _));
        Assert.False(ScriptWatchPath.TryParse("\"text\"", out _, out _));
    }
}
