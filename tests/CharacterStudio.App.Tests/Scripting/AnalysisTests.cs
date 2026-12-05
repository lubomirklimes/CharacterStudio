using System.Diagnostics;
using CharacterRuntime.Script;
using Xunit;
using Xunit.Abstractions;

namespace CharacterStudio.App.Tests;

public sealed class ScriptingAnalysisTests(ITestOutputHelper output)
{
    [Fact]
    public void ValidSampleAnalyzesWithTreeFactsAndNoErrors()
    {
        var result = EditorTestScripts.Analyze(EditorTestScripts.Sample);
        Assert.NotNull(result.Tree);
        Assert.NotNull(result.Facts);
        Assert.DoesNotContain(result.Diagnostics, d => d.IsError);
        Assert.True(result.IsValid);
        Assert.Equal(0, result.Version);
        Assert.True(result.Elapsed > TimeSpan.Zero);
    }

    [Fact]
    public void ErrorsMakeTheResultInvalidButKeepTheTree()
    {
        var result = EditorTestScripts.Analyze("Version 1.0\nPublic Sub Main()\n    x = 1\nEnd Sub\n");
        Assert.NotNull(result.Tree);
        Assert.False(result.IsValid);
        Assert.Contains(result.Diagnostics, d => d.Code == "unknown-name");
    }

    [Fact]
    public void UnreadableTextHasNoTree()
    {
        var result = EditorTestScripts.Analyze("Version 9.0\n");
        Assert.Null(result.Tree);
        Assert.False(result.IsValid);
        Assert.NotEmpty(result.Diagnostics);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void DiagnosticSpansMapToTheRightCharactersAfterSurrogatePairs(string newline)
    {
        // supplementary characters (two UTF-16 code units each) in a comment and a string before the error
        string text = string.Join(newline, "Version 1.0", "' smile 😀😀", "Public Sub Main()", "    Dim s As String", "    s = \"😀 ok 😀\" ' 😀", "    s = s & missing", "End Sub", "");
        var result = EditorTestScripts.Analyze(text);
        var d = Assert.Single(result.Diagnostics, d => d.Code == "unknown-name");
        Assert.Equal("missing", text[d.Span.Start..d.Span.End]);
        Assert.Equal(text.IndexOf("missing", StringComparison.Ordinal), d.Span.Start);
        Assert.Equal(6, d.Span.StartLine);
        Assert.Equal(text.IndexOf("missing", StringComparison.Ordinal) - text.LastIndexOf('\n', d.Span.Start) , d.Span.StartColumn);
        // the AvalonEdit location of the offset is the SDK line and column
        var editorDocument = new ICSharpCode.AvalonEdit.Document.TextDocument(text);
        var location = editorDocument.GetLocation(d.Span.Start);
        Assert.Equal(d.Span.StartLine, location.Line);
        Assert.Equal(d.Span.StartColumn, location.Column);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void ParseErrorAfterSurrogatesMapsToTheRightCharacter(string newline)
    {
        string text = string.Join(newline, "Version 1.0", "Public Sub Main()", "    Dim s As String", "    s = \"😀\" & )", "End Sub", "");
        var result = EditorTestScripts.Analyze(text);
        var d = Assert.Single(result.Diagnostics);
        Assert.True(d.IsError);
        Assert.Equal(')', text[d.Span.Start]);
        var location = new ICSharpCode.AvalonEdit.Document.TextDocument(text).GetLocation(d.Span.Start);
        Assert.Equal((d.Span.StartLine, d.Span.StartColumn), (location.Line, location.Column));
    }

    [Fact]
    public void EntriesComeFromTheSdkFacts()
    {
        var result = EditorTestScripts.Analyze(EditorTestScripts.Sample);
        var outline = ScriptOutline.From(result);
        Assert.Equal(result.Facts!.Entries.Select(e => e.Name), outline.Entries);
        Assert.Equal(["Main", "Other"], outline.Entries);
        Assert.Equal(["Main", "Other"], outline.Procedures.Where(p => p.IsEntry).Select(p => p.Name));
        Assert.False(outline.Procedures.Single(p => p.Name == "Twice").IsEntry);
    }

    [UiFact]
    public async Task AnalyzeNowPublishesTheCurrentVersion()
    {
        var doc = ScriptDocument.New("a", EditorTestScripts.Sample);
        using var analyzer = new ScriptAnalyzer(() => null, TimeSpan.FromMilliseconds(5));
        var published = new List<ScriptAnalysisResult>();
        analyzer.Analyzed += (_, r) => published.Add(r);
        analyzer.Schedule(doc);
        var scheduled = analyzer.Pending(doc);
        var now = analyzer.AnalyzeNow(doc);          // cancels the scheduled analysis
        await scheduled;
        Assert.Same(now, Assert.Single(published));
        Assert.Same(now, analyzer.Latest(doc));
        Assert.Equal(doc.Version, now.Version);
    }

    [UiFact]
    public async Task OnlyTheLatestScheduleIsPublished()
    {
        var doc = ScriptDocument.New("a", EditorTestScripts.Sample);
        using var analyzer = new ScriptAnalyzer(() => null, TimeSpan.Zero);
        var published = new List<ScriptAnalysisResult>();
        analyzer.Analyzed += (_, r) => published.Add(r);
        analyzer.Schedule(doc);
        var first = analyzer.Pending(doc);
        doc.Text += "' edit\n";
        analyzer.Schedule(doc);
        var second = analyzer.Pending(doc);
        await Task.WhenAll(first, second);
        var result = Assert.Single(published);
        Assert.Equal(doc.Version, result.Version);
        Assert.Equal(doc.Text, result.Text);
    }

    [UiFact]
    public async Task AnEditAfterScheduleDropsTheOldResult()
    {
        var doc = ScriptDocument.New("a", EditorTestScripts.Sample);
        int environmentCalls = 0;
        using var analyzer = new ScriptAnalyzer(() => { environmentCalls++; return new ScriptEnvironment(); }, TimeSpan.Zero);
        var published = new List<ScriptAnalysisResult>();
        analyzer.Analyzed += (_, r) => published.Add(r);
        analyzer.Schedule(doc);
        Assert.Equal(1, environmentCalls);               // captured on the UI thread at schedule time
        doc.Text += "' edit\n";
        await analyzer.Pending(doc);
        Assert.Empty(published);
        Assert.Null(analyzer.Latest(doc));
    }

    [UiFact]
    public async Task ScheduledAnalysisRunsOffTheUiThread()
    {
        var doc = ScriptDocument.New("a", EditorTestScripts.Large(3000));
        using var analyzer = new ScriptAnalyzer(() => null, TimeSpan.Zero);
        ScriptAnalysisResult? result = null;
        int uiThread = Environment.CurrentManagedThreadId, publishThread = -1;
        analyzer.Analyzed += (_, r) => { result = r; publishThread = Environment.CurrentManagedThreadId; };
        var clock = Stopwatch.StartNew();
        analyzer.Schedule(doc);
        long scheduleMs = clock.ElapsedMilliseconds;
        await analyzer.Pending(doc);
        Assert.NotNull(result);
        Assert.True(result!.IsValid, string.Join("\n", result.Diagnostics.Take(5)));
        Assert.Equal(uiThread, publishThread);
        Assert.True(scheduleMs < 100, $"Schedule blocked the UI thread for {scheduleMs} ms");
        output.WriteLine($"Schedule returned after {scheduleMs} ms; background analysis {result.Elapsed.TotalMilliseconds:F1} ms");
    }

    [Fact]
    public void LargeScriptAnalysisAndCompletionAreFast()
    {
        string text = EditorTestScripts.Large(3000);
        int lines = text.Count(c => c == '\n');
        Assert.InRange(lines, 3000, 3100);
        EditorTestScripts.Analyze(text); // warm up
        var clock = Stopwatch.StartNew();
        var result = EditorTestScripts.Analyze(text);
        double analysisMs = clock.Elapsed.TotalMilliseconds;
        Assert.True(result.IsValid, string.Join("\n", result.Diagnostics.Take(5)));

        // completion in the last procedure: names in scope, members of a record, a character's members, parameter info
        int at = text.LastIndexOf("    Owl.Speak s", StringComparison.Ordinal);
        string edited = text.Insert(at, "    p.\n");
        int caret = at + "    p.".Length;
        ScriptCompletion.Complete(edited, caret, result.Tree, null); // warm up
        clock.Restart();
        const int runs = 20;
        ScriptCompletionResult members = null!;
        for (int i = 0; i < runs; i++) members = ScriptCompletion.Complete(edited, caret, result.Tree, null);
        double memberMs = clock.Elapsed.TotalMilliseconds / runs;
        Assert.Equal(["X", "Y"], members.Items.Select(x => x.Label));

        clock.Restart();
        ScriptCompletionResult names = null!;
        for (int i = 0; i < runs; i++) names = ScriptCompletion.Complete(text, at + 4, result.Tree, null);
        double namesMs = clock.Elapsed.TotalMilliseconds / runs;
        Assert.Contains(names.Items, x => x.Label == "Total");

        var context = EditorTestScripts.Context(EditorTestScripts.Character("owl", ["Wave", "Greet"], ["Idle"]));
        string animation = text.Insert(at, "    Owl.Play \"\n");
        int animationCaret = at + "    Owl.Play \"".Length;
        clock.Restart();
        ScriptCompletionResult animations = null!;
        for (int i = 0; i < runs; i++) animations = ScriptCompletion.Complete(animation, animationCaret, result.Tree, context);
        double animationMs = clock.Elapsed.TotalMilliseconds / runs;
        Assert.Equal(["Greet", "Wave"], animations.Items.Select(x => x.Label));

        output.WriteLine($"{lines} lines: analysis {analysisMs:F1} ms (reported {result.Elapsed.TotalMilliseconds:F1} ms); completion: members {memberMs:F2} ms, names {namesMs:F2} ms, animation names {animationMs:F2} ms");
        Assert.True(analysisMs < 5000, $"analysis took {analysisMs} ms");
        Assert.True(memberMs < 100 && namesMs < 100 && animationMs < 100, $"completion took {memberMs}/{namesMs}/{animationMs} ms");
    }
}
