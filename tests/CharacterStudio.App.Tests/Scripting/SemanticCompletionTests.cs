using System.Diagnostics;
using CharacterRuntime.Script;
using Xunit;
using Xunit.Abstractions;

namespace CharacterStudio.App.Tests;

/// <summary>Completion, parameter info and Go to Definition from the SDK semantic model (CharacterScript.md §16.7), with the syntax
/// fallback for text that does not parse.</summary>
public sealed class ScriptingSemanticCompletionTests(ITestOutputHelper output)
{
    static ScriptAnalysisResult Analysis(string text) => EditorTestScripts.Analyze(text);

    static IReadOnlyList<string> Labels(ScriptCompletionResult r) => [.. r.Items.Select(i => i.Label)];

    [Fact]
    public void TheAnalysisCarriesTheSemanticModelAndItsDiagnosticsAreValidations()
    {
        var a = Analysis(EditorTestScripts.Sample);
        Assert.NotNull(a.Semantic);
        Assert.True(a.Semantic!.IsComplete);
        Assert.Equal(CharacterScript.Validate(a.Tree!).Select(d => d.Code), a.Diagnostics.Select(d => d.Code));
        var broken = Analysis(EditorTestScripts.Sample.Replace("    Owl.Show", "    Owl.", StringComparison.Ordinal));
        Assert.False(broken.Semantic!.IsComplete);
    }

    [Fact]
    public void NamesComeFromTheBindersScope()
    {
        var (text, caret) = EditorTestScripts.InMain("lo|");
        var model = Analysis(EditorTestScripts.Sample).Semantic;   // an older snapshot: scopes are found by line
        var r = ScriptCompletion.Complete(text, caret, null, null, model);
        var labels = Labels(r);
        Assert.Contains("local1", labels);
        Assert.Contains("count", labels);
        Assert.Contains("Greeting", labels);
        Assert.Contains("Twice", labels);
        Assert.Contains("Mid$", labels);
        Assert.Contains("If", labels);
        Assert.DoesNotContain("other1", labels);
        Assert.DoesNotContain("Handler", labels);                  // labels are offered after GoTo/Resume only
        Assert.Equal(ScriptCompletionKind.Parameter, r.Items.First(i => i.Label == "count").Kind);
        Assert.Equal("Function Twice(ByVal v As Long) As Long", r.Items.First(i => i.Label == "Twice").Detail);
        Assert.Contains("§11", r.Items.First(i => i.Label == "Mid$").Description);
    }

    [Fact]
    public void RecordMembersThroughArraysAndFunctionResults()
    {
        const string text = """
            Version 1.0
            Type Point
                X As Double
                Y As Double
            End Type
            Type Path
                Points(1 To 4) As Point
            End Type
            Dim Routes(1 To 2) As Path
            Public Sub Main()
                Dim Here As Point
                Routes(1).Points(2).X = 1
                Here = Origin()
            End Sub
            Private Function Origin() As Point
                Origin.X = 0
            End Function
            """;
        var model = Analysis(text).Semantic;
        int At(string marker) => text.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        Assert.Equal(["X", "Y"], Labels(ScriptCompletion.Complete(text, At("Routes(1).Points(2)."), null, null, model)));
        Assert.Equal(["Points"], Labels(ScriptCompletion.Complete(text, At("Routes(1)."), null, null, model)));
        Assert.Equal(["X", "Y"], Labels(ScriptCompletion.Complete(text, At("Origin."), null, null, model)));   // the function result inside the function
        string edited = text.Replace("Routes(1).Points(2).X = 1", "Routes.", StringComparison.Ordinal);       // typed after the analysis
        int caret = edited.IndexOf("Routes.", StringComparison.Ordinal) + "Routes.".Length;
        var unindexed = ScriptCompletion.Complete(edited, caret, null, null, model);
        Assert.Equal(ScriptCompletionContextKind.Members, unindexed.Context);
        Assert.Empty(unindexed.Items);                                                                          // an array is indexed before its members
    }

    [Fact]
    public void ParameterInfoComesFromTheModelWhenTheTextParses()
    {
        string text = EditorTestScripts.Sample;
        var model = Analysis(text).Semantic;
        int caret = text.IndexOf("Twice(count)", StringComparison.Ordinal) + "Twice(".Length;
        var help = ScriptCompletion.SignatureHelp(text, caret, null, null, model)!;
        Assert.Equal("Twice", help.Callee);
        Assert.Equal("Function Twice(ByVal v As Long) As Long", help.Signatures.Single().Label);
        Assert.Equal(["ByVal v As Long"], help.Signatures.Single().Parameters);
        int len = text.IndexOf("Len(Greeting)", StringComparison.Ordinal) + "Len(".Length;
        Assert.Equal("Len", ScriptCompletion.SignatureHelp(text, len, null, null, model)!.Callee);
    }

    [Fact]
    public void SemanticCompletionOfALargeDocumentIsFast()
    {
        string text = EditorTestScripts.Large(3000);
        var watch = Stopwatch.StartNew();
        var analysis = Analysis(text);
        long analyze = watch.ElapsedMilliseconds;
        int caret = text.IndexOf("    Owl.Speak s", StringComparison.Ordinal) + 4;
        ScriptCompletion.Complete(text, caret, analysis.Tree, null, analysis.Semantic);   // warm up
        watch.Restart();
        for (int i = 0; i < 20; i++) ScriptCompletion.Complete(text, caret, analysis.Tree, null, analysis.Semantic);
        double completion = watch.Elapsed.TotalMilliseconds / 20;
        output.WriteLine($"3,000 lines: analysis {analyze} ms (parse, facts, semantic model with validation); completion {completion:0.00} ms");
        Assert.True(analysis.IsValid);
        Assert.True(completion < 50, $"completion took {completion} ms");
    }
}
