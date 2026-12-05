using System.Windows;
using System.Windows.Input;
using CharacterRuntime.Script.Syntax;
using Xunit;
using Xunit.Abstractions;

namespace CharacterStudio.App.Tests;

public sealed class ScriptingEditorControlTests(ITestOutputHelper output)
{
    static ScriptEditor Layout(ScriptEditor editor)
    {
        editor.Measure(new Size(900, 700));
        editor.Arrange(new Rect(0, 0, 900, 700));
        editor.UpdateLayout();
        return editor;
    }

    [UiFact]
    public void DocumentTextIsSynchronizedBothWays()
    {
        var doc = ScriptDocument.New("a", EditorTestScripts.Sample);
        var editor = new ScriptEditor { Document = doc };
        Assert.Equal(doc.Text, editor.Editor.Text);
        Assert.False(editor.IsReadOnly);

        editor.Editor.Document.Insert(0, "' top\n");
        Assert.StartsWith("' top\n", doc.Text);
        Assert.True(doc.IsModified);

        doc.Text = "Version 1.0\n";
        Assert.Equal("Version 1.0\n", editor.Editor.Text);

        editor.Document = null;
        Assert.True(editor.Editor.IsReadOnly);
        Assert.Equal("", editor.Editor.Text);
    }

    [UiFact]
    public void UndoHistorySurvivesSwitchingDocuments()
    {
        var a = ScriptDocument.New("a", "Version 1.0\n");
        var b = ScriptDocument.New("b", "Version 1.0\n' b\n");
        var editor = new ScriptEditor { Document = a };
        editor.Editor.Document.Insert(editor.Editor.Document.TextLength, "' edit\n");
        editor.Document = b;
        Assert.Equal(b.Text, editor.Editor.Text);
        Assert.False(editor.Editor.CanUndo);
        editor.Document = a;
        Assert.True(editor.Editor.CanUndo);
        editor.Editor.Undo();
        Assert.Equal("Version 1.0\n", a.Text);
        Assert.False(a.IsModified);
    }

    [UiTheory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void ShowAnalysisAddsMarkersAtTheSdkPositions(string newline)
    {
        string text = string.Join(newline, "Version 1.0", "' 😀", "Public Sub Main()", "    Dim s As String", "    s = \"😀\" & missing", "    s = s & missing2", "End Sub", "");
        var doc = ScriptDocument.New("a", text);
        var editor = new ScriptEditor { Document = doc };
        var result = EditorTestScripts.Analyze(text);
        var analysis = result with { Document = doc, Version = doc.Version };
        editor.ShowAnalysis(analysis);
        Assert.Same(analysis, editor.Analysis);
        Assert.Equal(analysis.Diagnostics.Count, editor.DiagnosticMarkers.Count);
        foreach (var marker in editor.DiagnosticMarkers)
        {
            var d = marker.Diagnostic;
            Assert.Equal(d.Span.Start, marker.StartOffset);
            var location = editor.Editor.Document.GetLocation(marker.StartOffset);
            Assert.Equal((d.Span.StartLine, d.Span.StartColumn), (location.Line, location.Column));
        }
        int missing = text.IndexOf("missing", StringComparison.Ordinal);
        Assert.Contains(editor.DiagnosticsAt(missing + 3), d => d.Code == "unknown-name");
        Assert.Empty(editor.DiagnosticsAt(text.IndexOf("Dim", StringComparison.Ordinal)));

        // markers follow edits; an outdated result is ignored
        editor.Editor.Document.Insert(0, "' new line" + newline);
        Assert.Equal(missing + 10 + newline.Length, editor.DiagnosticMarkers.First(m => m.Diagnostic.Code == "unknown-name").StartOffset);
        editor.ShowAnalysis(EditorTestScripts.Analyze("Version 1.0\n") with { Document = doc, Version = doc.Version - 1 });
        Assert.Equal(analysis.Diagnostics.Count, editor.DiagnosticMarkers.Count);
    }

    [UiFact]
    public void HighlightingUsesSdkTokensAndFallsBackOnEditedLines()
    {
        string text = EditorTestScripts.Sample;
        var doc = ScriptDocument.New("a", text);
        var editor = new ScriptEditor { Document = doc };
        // before any analysis: lexical
        Assert.Equal(ScriptHighlightKind.Keyword, editor.HighlightKindAt(text.IndexOf("Public", StringComparison.Ordinal)));
        editor.ShowAnalysis(EditorTestScripts.Analyze(text) with { Document = doc, Version = doc.Version });
        int At(string s, int into = 1) => doc.Text.IndexOf(s, StringComparison.Ordinal) + into;
        Assert.Equal(ScriptHighlightKind.Keyword, editor.HighlightKindAt(At("Public Sub")));
        Assert.Equal(ScriptHighlightKind.Comment, editor.HighlightKindAt(At("' Sample")));
        Assert.Equal(ScriptHighlightKind.String, editor.HighlightKindAt(At("\"Wave\"")));
        Assert.Equal(ScriptHighlightKind.Procedure, editor.HighlightKindAt(At("Main(")));
        Assert.Equal(ScriptHighlightKind.CharacterMember, editor.HighlightKindAt(At("Owl.Play") + 4));
        Assert.Equal(ScriptHighlightKind.CharacterMember, editor.HighlightKindAt(At(".Play \"Greet\"") + 1)); // With Owl
        Assert.Equal(ScriptHighlightKind.Member, editor.HighlightKindAt(At("Pos.X") + 3));
        Assert.Equal(ScriptHighlightKind.Number, editor.HighlightKindAt(At("v * 2") + 3));
        Assert.Equal(ScriptHighlightKind.TypeName, editor.HighlightKindAt(At("As Character") + 3));

        // edit a line: that line is classified lexically until the next analysis
        int line = At("    local1 = Len", 0);
        editor.Editor.Document.Insert(line, "    ' note" + Environment.NewLine);
        Assert.Equal(ScriptHighlightKind.Comment, editor.HighlightKindAt(line + 5));
        Assert.Equal(ScriptHighlightKind.Keyword, editor.HighlightKindAt(At("Public Sub")));
    }

    [UiFact]
    public void ToggleCommentUsesTheApostropheFormAndOneUndoStep()
    {
        string text = "Version 1.0\nPublic Sub Main()\n    Dim a As Long\n\n        a = 1\nEnd Sub\n";
        var doc = ScriptDocument.New("a", text);
        var editor = new ScriptEditor { Document = doc };
        int start = text.IndexOf("    Dim", StringComparison.Ordinal), end = text.IndexOf("End Sub", StringComparison.Ordinal);
        editor.Editor.Select(start, end - start);
        editor.ToggleComment();
        Assert.Equal("Version 1.0\nPublic Sub Main()\n    ' Dim a As Long\n\n    '     a = 1\nEnd Sub\n", doc.Text);
        editor.ToggleComment();
        Assert.Equal(text, doc.Text);
        editor.CommentSelection();
        editor.Editor.Undo();
        Assert.Equal(text, doc.Text);

        // a caret without a selection comments its line; uncomment removes one mark
        editor.Editor.TextArea.ClearSelection();
        editor.Editor.CaretOffset = text.IndexOf("Public", StringComparison.Ordinal);
        editor.CommentSelection();
        editor.CommentSelection();
        Assert.Contains("' ' Public Sub Main()", doc.Text);
        editor.UncommentSelection();
        Assert.Contains("\n' Public Sub Main()", doc.Text);
        editor.IsReadOnly = true;
        editor.UncommentSelection();
        Assert.Contains("\n' Public Sub Main()", doc.Text);
    }

    [UiFact]
    public void ZoomRaisesFontSizeChanged()
    {
        var doc = ScriptDocument.New("a", "Version 1.0\n' x\n");
        var editor = new ScriptEditor { Document = doc };
        double? zoomed = null;
        editor.FontSizeChanged += (_, size) => zoomed = size;
        double before = editor.FontSize;
        editor.Zoom(+2);
        Assert.Equal(before + 2, editor.FontSize);
        Assert.Equal(before + 2, zoomed);
        editor.Zoom(-100);
        Assert.Equal(ScriptEditor.MinimumFontSize, editor.FontSize);
    }

    [UiFact]
    public void BreakpointToggleRequestsAndMarkers()
    {
        var doc = ScriptDocument.New("a", EditorTestScripts.Sample);
        var editor = Layout(new ScriptEditor { Document = doc });
        var lines = new List<int>();
        editor.BreakpointToggleRequested += (_, line) => lines.Add(line);
        editor.Editor.CaretOffset = doc.Text.IndexOf("Owl.Show", StringComparison.Ordinal);
        editor.ToggleBreakpointAtCaret();
        Assert.Equal([editor.CaretLine], lines);

        // a click in the gutter (the first margin, left of the line numbers) requests a toggle of the line under the mouse
        var margin = editor.Editor.TextArea.LeftMargins[0];
        Assert.IsNotType<ICSharpCode.AvalonEdit.Editing.LineNumberMargin>(margin);
        margin.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
        Assert.Equal(2, lines.Count);
        Assert.InRange(lines[1], 1, editor.Editor.Document.LineCount);

        editor.SetBreakpointMarkers([new(3, ScriptBreakpointGlyph.Bound, "Breakpoint"), new(5, ScriptBreakpointGlyph.Unbound, "No statement")]);
        Assert.Equal(ScriptBreakpointGlyph.Unbound, editor.BreakpointMarkers[5].Glyph);
        editor.Document = ScriptDocument.New("b", "Version 1.0\n");
        Assert.Empty(editor.BreakpointMarkers);  // markers belong to a document
        editor.Document = doc;
        Assert.Equal(2, editor.BreakpointMarkers.Count);
    }

    [UiFact]
    public void LinesChangedReportsInsertedAndRemovedLines()
    {
        var doc = ScriptDocument.New("a", "Version 1.0\nA\nB\nC\nD\n");
        var editor = new ScriptEditor { Document = doc };
        var changes = new List<(int, int)>();
        editor.LinesChanged += (_, e) => changes.Add((e.Line, e.Delta));
        var text = editor.Editor.Document;
        text.Insert(text.GetLineByNumber(3).Offset, "new\n");          // a whole line before line 3: lines ≥ 3 move
        text.Insert(text.GetLineByNumber(2).EndOffset, "\nafter");     // a line break at the end of line 2: lines > 2 move
        text.Remove(text.GetLineByNumber(3).Offset, text.GetLineByNumber(3).TotalLength); // remove line 3 entirely
        text.Insert(0, "' x");                                          // no line change
        Assert.Equal([(2, 1), (2, 1), (2, -1)], changes);
    }

    [UiFact]
    public void FoldingsComeFromTheTree()
    {
        var doc = ScriptDocument.New("a", EditorTestScripts.Sample);
        var editor = new ScriptEditor { Document = doc };
        Assert.Empty(editor.Foldings);
        editor.ShowAnalysis(EditorTestScripts.Analyze(doc.Text) with { Document = doc, Version = doc.Version });
        var foldings = editor.Foldings;
        // Type, Sub Main, If, With, Function Twice, Sub Other
        Assert.Equal(6, foldings.Count);
        int mainHeader = doc.Text.IndexOf("Public Sub Main", StringComparison.Ordinal);
        var main = Assert.Single(foldings, f => f.StartOffset == editor.Editor.Document.GetLineByOffset(mainHeader).EndOffset);
        Assert.EndsWith("End Sub", doc.Text[..main.EndOffset]);
        Assert.Contains("Dim local1", doc.Text[main.StartOffset..main.EndOffset]);
    }

    [UiFact]
    public void RevealGoToLineAndDefinition()
    {
        var doc = ScriptDocument.New("a", EditorTestScripts.Sample);
        var editor = Layout(new ScriptEditor { Document = doc });
        int twice = doc.Text.IndexOf("Twice(count)", StringComparison.Ordinal);
        editor.Reveal(new SourceSpan(twice, twice + 5, 0, 0, 0, 0), select: true);
        Assert.Equal(twice, editor.CaretOffset);
        Assert.Equal("Twice", editor.Editor.SelectedText);

        editor.GoToLine(3);
        Assert.Equal(3, editor.CaretLine);
        editor.GoToLine(10_000);
        Assert.Equal(editor.Editor.Document.LineCount, editor.CaretLine);

        var messages = new List<string>();
        editor.StatusMessage += (_, m) => messages.Add(m);
        editor.Editor.CaretOffset = twice + 1;
        Assert.False(editor.GoToDefinition()); // no analysis yet
        editor.ShowAnalysis(EditorTestScripts.Analyze(doc.Text) with { Document = doc, Version = doc.Version });
        Assert.True(editor.GoToDefinition());
        Assert.Equal("Twice", editor.Editor.SelectedText);
        Assert.Contains("Function Twice", editor.Editor.Document.GetText(editor.Editor.Document.GetLineByOffset(editor.CaretOffset)));
        Assert.NotEmpty(messages);
    }

    [UiFact]
    public void ExecutionMarkerAndReadOnly()
    {
        var doc = ScriptDocument.New("a", EditorTestScripts.Sample);
        var editor = Layout(new ScriptEditor { Document = doc });
        int show = doc.Text.IndexOf("Owl.Show", StringComparison.Ordinal);
        editor.SetExecutionMarker(new SourceSpan(show, show + 8, 0, 0, 0, 0), isTopFrame: true);
        Assert.Equal(show, editor.ExecutionMarker?.Start);

        // every renderer draws: highlighting, squiggles, execution background, gutter glyphs, bracket match
        editor.ShowAnalysis(EditorTestScripts.Analyze(doc.Text) with { Document = doc, Version = doc.Version });
        editor.SetBreakpointMarkers([new(20, ScriptBreakpointGlyph.Bound, "b"), new(21, ScriptBreakpointGlyph.Disabled, "d"), new(22, ScriptBreakpointGlyph.Unbound, "u")]);
        editor.Editor.CaretOffset = doc.Text.IndexOf("Len(", StringComparison.Ordinal) + 3;
        Layout(editor);
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(900, 700, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(editor);

        editor.IsReadOnly = true;
        Assert.True(editor.Editor.IsReadOnly);
        Assert.Equal(0, editor.ReplaceAll("Owl", "Cat"));
        editor.IsReadOnly = false;
        editor.SetExecutionMarker(null, isTopFrame: true);
        Assert.Null(editor.ExecutionMarker);
    }

    [UiFact]
    public void FindAndReplace()
    {
        var doc = ScriptDocument.New("a", "Version 1.0\nDim owl As Long\nDim Owl2 As Long\n' owl\n");
        var editor = new ScriptEditor { Document = doc };
        Assert.True(editor.FindNext("owl", matchCase: true));
        Assert.Equal(doc.Text.IndexOf("owl", StringComparison.Ordinal), editor.Editor.SelectionStart);
        Assert.Equal(2, editor.ReplaceAll("owl", "cat", matchCase: false, wholeWord: true));
        Assert.Equal("Version 1.0\nDim cat As Long\nDim Owl2 As Long\n' cat\n", doc.Text);
        editor.Editor.Undo();
        Assert.Equal("Version 1.0\nDim owl As Long\nDim Owl2 As Long\n' owl\n", doc.Text);
        editor.Editor.Select(doc.Text.IndexOf("owl", StringComparison.Ordinal), 3);
        Assert.True(editor.ReplaceNext("owl", "bat", matchCase: true));
        Assert.StartsWith("Version 1.0\nDim bat As Long", doc.Text);
        editor.ShowReplace();
        Assert.True(editor.IsReplaceOpen);
    }

    [UiFact]
    public void CompletionAndParameterInfoFromTheEditor()
    {
        var context = EditorTestScripts.Context(EditorTestScripts.Character("owl", ["Wave"], ["Idle"]));
        var (text, caret) = EditorTestScripts.InMain("Owl.Play \"|");
        var doc = ScriptDocument.New("a", EditorTestScripts.Sample);
        var editor = new ScriptEditor { Document = doc, CompletionSource = () => context };
        editor.ShowAnalysis(EditorTestScripts.Analyze(doc.Text) with { Document = doc, Version = doc.Version });
        doc.Text = text;                                 // typed after the analysis: completion uses the latest tree
        editor.Editor.CaretOffset = caret;
        var result = editor.ShowCompletion();
        Assert.Equal(["Wave"], result.Items.Select(i => i.Label));
        var (paramText, paramCaret) = EditorTestScripts.InMain("Owl.MoveTo 1, |");
        doc.Text = paramText;
        editor.Editor.CaretOffset = paramCaret;
        Assert.Equal(1, editor.ShowParameterInfo()?.ArgumentIndex);
    }

    [UiFact]
    public void AutoIndentAfterBlockOpeners()
    {
        Assert.True(ScriptIndentationStrategy.OpensBlock("If a > 1 Then"));
        Assert.True(ScriptIndentationStrategy.OpensBlock("Public Sub Main()"));
        Assert.True(ScriptIndentationStrategy.OpensBlock("Select Case x ' comment"));
        Assert.False(ScriptIndentationStrategy.OpensBlock("If a > 1 Then b = 2"));
        Assert.False(ScriptIndentationStrategy.OpensBlock("End Sub"));
        Assert.False(ScriptIndentationStrategy.OpensBlock("' For"));
        Assert.False(ScriptIndentationStrategy.OpensBlock("Dim Type As Long"));

        var doc = ScriptDocument.New("a", "Version 1.0\n    If a Then\n");
        var editor = new ScriptEditor { Document = doc, TabWidth = 2 };
        var text = editor.Editor.Document;
        text.Insert(text.TextLength, "x\n");
        editor.Editor.TextArea.IndentationStrategy.IndentLine(text, text.GetLineByNumber(3));
        Assert.Equal("      x", text.GetText(text.GetLineByNumber(3)));
    }

    [UiFact]
    public void ShowingTheAnalysisOfALargeScriptIsFast()
    {
        var doc = ScriptDocument.New("large", EditorTestScripts.Large(3000));
        var editor = Layout(new ScriptEditor { Document = doc });
        var result = EditorTestScripts.Analyze(doc.Text) with { Document = doc, Version = doc.Version };
        editor.ShowAnalysis(result); // warm up
        var clock = System.Diagnostics.Stopwatch.StartNew();
        editor.ShowAnalysis(result);
        double ms = clock.Elapsed.TotalMilliseconds;
        output.WriteLine($"ShowAnalysis of {editor.Editor.Document.LineCount} lines: {ms:F1} ms; {editor.Foldings.Count} foldings");
        Assert.True(ms < 1000, $"ShowAnalysis took {ms} ms");
        Assert.True(editor.Foldings.Count > 400); // every procedure, For and If block
    }

    [UiFact]
    public void FoldingsFollowEditsAcrossDocumentSwitches()
    {
        var doc = ScriptDocument.New("a", EditorTestScripts.Sample);
        var editor = new ScriptEditor { Document = doc };
        editor.ShowAnalysis(EditorTestScripts.Analyze(doc.Text) with { Document = doc, Version = doc.Version });
        var before = editor.Foldings.Select(f => (f.StartOffset, f.EndOffset)).ToList();
        editor.Foldings[1].IsFolded = true;
        editor.Editor.Document.Insert(0, "' x\n");
        editor.Document = ScriptDocument.New("b", "Version 1.0\n");
        editor.Document = doc;
        Assert.Equal(before.Select(f => (f.StartOffset + 4, f.EndOffset + 4)), editor.Foldings.Select(f => (f.StartOffset, f.EndOffset)));
        Assert.True(editor.Foldings[1].IsFolded);
    }
}
