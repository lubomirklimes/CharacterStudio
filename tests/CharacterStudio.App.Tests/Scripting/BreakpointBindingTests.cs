using CharacterRuntime.Script;
using Xunit;
using static CharacterStudio.App.Tests.DebuggerTestSource;

namespace CharacterStudio.App.Tests;

public sealed class ScriptingBreakpointBindingTests
{
    const string Source = """
        Version 1.0
        ' a comment line
        Dim G As Long
        Const K As Long = 3

        Public Sub Main()
            Dim a As Long
            Static s As Long
            Const L As Long = 2
            a = 1 : G = 2
            If a = 1 Then
                G = 3
            ElseIf a = 2 Then
                G = 4
            Else
                G = 5
            End If
            Select Case a
                Case 1
                    G = 6
                Case Else
                    G = 7
            End Select
            For a = 1 To 2
                G = G + a
            Next
            If a = 1 Then G = 8
        End Sub
        """;

    static ScriptSourceMap Map(string text) => new(CharacterScript.Parse(text).Tree!);

    static string TextOf(ScriptSourceMap map, int id) { var span = map.SpanOf(id); return map.Text[span.Start..span.End]; }

    [Fact]
    public void LinesWithoutAnExecutableStatementAreUnbound()
    {
        var map = Map(Source);
        foreach (string snippet in new[] { "' a comment", "Dim G As Long", "Const K", "Public Sub Main", "Dim a As Long", "Static s", "Const L", "End If", "End Select", "Next", "End Sub" })
            Assert.Null(map.BindLine(Line(Source, snippet)));
        Assert.Null(map.BindLine(5));          // blank line
        Assert.Null(map.BindLine(1));          // Version line
        Assert.Null(map.BindLine(999));
    }

    [Fact]
    public void StatementsAndClausesBindToTheFirstStatementStartingOnTheLine()
    {
        var map = Map(Source);
        // a multi-statement line binds to its first statement
        int multi = map.BindLine(Line(Source, "a = 1 : G = 2"))!.Value;
        Assert.Equal("a = 1", TextOf(map, multi));
        Assert.True(map.IsExecutable(multi));
        // block headers and clauses
        Assert.StartsWith("If a = 1 Then\n", TextOf(map, map.BindLine(Line(Source, "If a = 1 Then"))!.Value).Replace("\r", ""));
        Assert.StartsWith("ElseIf a = 2", TextOf(map, map.BindLine(Line(Source, "ElseIf"))!.Value));
        Assert.StartsWith("Else", TextOf(map, map.BindLine(Line(Source, "    Else", 2))!.Value));
        Assert.StartsWith("Select Case a", TextOf(map, map.BindLine(Line(Source, "Select Case"))!.Value));
        Assert.StartsWith("Case 1", TextOf(map, map.BindLine(Line(Source, "Case 1"))!.Value));
        Assert.StartsWith("Case Else", TextOf(map, map.BindLine(Line(Source, "Case Else"))!.Value));
        Assert.StartsWith("For a = 1 To 2", TextOf(map, map.BindLine(Line(Source, "For a = 1"))!.Value));
        Assert.Equal("If a = 1 Then G = 8", TextOf(map, map.BindLine(Line(Source, "G = 8"))!.Value));
        // Dim/Static/Const inside procedures have ids but are not executable
        int dim = Enumerable.Range(0, map.StatementCount).Single(id => TextOf(map, id) == "Dim a As Long");
        Assert.False(map.IsExecutable(dim));
        Assert.Equal("Main", map.ProcedureOf(multi));
        // the header span of a block is its first line
        int block = map.BindLine(Line(Source, "If a = 1 Then"))!.Value;
        Assert.Equal("If a = 1 Then", map.Text[map.HeaderSpanOf(block).Start..map.HeaderSpanOf(block).End]);
    }

    [Fact]
    public void BreakpointSetBindsTogglesAndReportsMarkers()
    {
        var map = Map(Source);
        var set = new ScriptBreakpointSet();
        int changes = 0;
        set.Changed += (_, _) => changes++;
        var bound = set.Toggle(Line(Source, "a = 1 : G = 2"))!;
        var unbound = set.Toggle(Line(Source, "Dim a As Long"))!;
        Assert.False(bound.IsBound);                     // no map yet
        set.Rebind(map);
        Assert.True(bound.IsBound);
        Assert.Equal(map.BindLine(bound.Line), bound.StatementId);
        Assert.False(unbound.IsBound);
        Assert.Equal("Not bound: no executable statement on this line", unbound.Status);
        Assert.Equal($"Line {bound.Line} (Main)", bound.Location);
        Assert.Equal([bound.StatementId!.Value], set.BoundEnabledStatements());
        Assert.Equal([unbound, bound], set.Items);       // ordered by line

        bound.IsEnabled = false;
        Assert.Empty(set.BoundEnabledStatements());
        var markers = set.Markers();
        Assert.Equal([ScriptBreakpointGlyph.Unbound, ScriptBreakpointGlyph.Disabled], markers.Select(m => m.Glyph));
        bound.IsEnabled = true;
        Assert.Equal(ScriptBreakpointGlyph.Bound, set.Markers()[1].Glyph);

        Assert.Null(set.Toggle(bound.Line));             // toggling again removes it
        Assert.Single(set.Items);
        set.Rebind(null);                                // invalid source: everything unbound
        Assert.All(set.Items, b => Assert.False(b.IsBound));
        set.Clear();
        Assert.Empty(set.Items);
        Assert.True(changes >= 6);
    }

    [Fact]
    public void LineChangesMoveBreakpointsAndRebindingFollowsTheNewText()
    {
        var set = new ScriptBreakpointSet();
        set.Rebind(Map(Source));
        int first = Line(Source, "a = 1 : G = 2");
        int second = Line(Source, "G = 6");
        set.Add(first); set.Add(second); set.Add(Line(Source, "Dim a As Long"));

        // two lines inserted after the Main line
        string inserted = Source.Replace("Public Sub Main()\n", "Public Sub Main()\n    ' note\n\n");
        set.ApplyTextChange(Line(Source, "Public Sub Main"), 2);
        Assert.True(set.IsStale);
        Assert.Empty(set.BoundEnabledStatements());     // ids of the old snapshot are never used
        Assert.Equal([Line(Source, "Dim a As Long") + 2, first + 2, second + 2], set.Items.Select(b => b.Line));
        var map2 = Map(inserted);
        set.Rebind(map2);
        Assert.False(set.IsStale);
        Assert.Equal([null, map2.BindLine(first + 2), map2.BindLine(second + 2)], set.Items.Select(b => b.StatementId));
        Assert.Equal("a = 1", map2.Text[map2.SpanOf(set.Items[1].StatementId!.Value).Start..map2.SpanOf(set.Items[1].StatementId!.Value).End]);

        // deleting the lines that hold a breakpoint removes it; lines below move up
        set.ApplyTextChange(first + 1, -2);              // removes lines first+2 and first+3
        Assert.Equal([Line(Source, "Dim a As Long") + 2, second], set.Items.Select(b => b.Line));
        set.ApplyTextChange(1, 0);
        Assert.Equal(2, set.Items.Count);
    }
}
