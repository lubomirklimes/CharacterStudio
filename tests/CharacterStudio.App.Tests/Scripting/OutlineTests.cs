using CharacterRuntime.Script;
using Xunit;

namespace CharacterStudio.App.Tests;

public sealed class ScriptingOutlineTests
{
    static readonly string Text = EditorTestScripts.Sample;
    static readonly ScriptOutline Outline = ScriptOutline.From(EditorTestScripts.Analyze(Text));

    /// <summary>The offset of the <paramref name="index"/>-th occurrence of <paramref name="word"/> (inside it).</summary>
    static int At(string word, int index = 0, int into = 1)
    {
        int at = -1;
        for (int i = 0; i <= index; i++) at = Text.IndexOf(word, at + 1, StringComparison.Ordinal);
        Assert.True(at >= 0, word);
        return at + Math.Min(into, word.Length);
    }

    [Fact]
    public void OutlineListsProceduresTypesEventsAndModuleVariables()
    {
        Assert.Equal(["Main", "Twice", "Other"], Outline.Procedures.Select(p => p.Name));
        Assert.Equal(["Sub", "Function", "Sub"], Outline.Procedures.Select(p => p.Kind));
        Assert.Equal([true, false, true], Outline.Procedures.Select(p => p.IsPublic));
        Assert.Equal("Long", Outline.Procedures[1].TypeName);
        Assert.Equal(["Point"], Outline.Types.Select(t => t.Name));
        Assert.Equal(["Done"], Outline.Events.Select(t => t.Name));
        Assert.Equal(["Owl", "Fox", "Bat", "Pos", "Greeting"], Outline.Variables.Select(v => v.Name));
        Assert.Equal("Constant", Outline.Variables[^1].Kind);
        var main = Outline.Procedures[0];
        Assert.Equal("Main", Text[main.NameSpan.Start..main.NameSpan.End]);
        Assert.StartsWith("Public Sub Main", Text[main.Span.Start..]);
        Assert.EndsWith("End Sub", Text[main.Span.Start..main.Span.End]);
    }

    [Fact]
    public void ProcedureAtOffset()
    {
        Assert.Equal("Main", Outline.ProcedureAt(At("local1 = Len"))?.Name);
        Assert.Equal("Twice", Outline.ProcedureAt(At("v * 2"))?.Name);
        Assert.Null(Outline.ProcedureAt(At("Dim Owl")));
    }

    [Theory]
    [InlineData("Owl.Show", 0, ScriptSymbolKind.Variable, "Dim Owl")]
    [InlineData("count)", 0, ScriptSymbolKind.Parameter, "Optional ByVal count")]
    [InlineData("local1 = Len", 0, ScriptSymbolKind.Variable, "Dim local1")]
    [InlineData("Twice(count)", 0, ScriptSymbolKind.Procedure, "Private Function Twice")]
    [InlineData("Greeting)", 0, ScriptSymbolKind.Constant, "Const Greeting")]
    [InlineData("Point\n", 1, ScriptSymbolKind.Type, "Type Point")]
    [InlineData("Handler\n", 0, ScriptSymbolKind.Label, "Handler:")]
    [InlineData("Done(local1)", 0, ScriptSymbolKind.Event, "Event Done")]
    [InlineData("v * 2", 0, ScriptSymbolKind.Parameter, "ByVal v")]
    public void GoToDefinitionResolvesDeclarations(string word, int occurrence, ScriptSymbolKind kind, string declaration)
    {
        var symbol = Outline.DefinitionAt(At(word, occurrence));
        Assert.NotNull(symbol);
        Assert.Equal(kind, symbol!.Kind);
        Assert.StartsWith(declaration.Split(' ')[^1].TrimEnd(':'), Text[symbol.NameSpan.Start..]);
        int lineStart = Text.LastIndexOf('\n', symbol.NameSpan.Start) + 1;
        Assert.Contains(declaration, Text[lineStart..Text.IndexOf('\n', symbol.NameSpan.Start)]);
    }

    [Fact]
    public void GoToDefinitionResolvesRecordFields()
    {
        var symbol = Outline.DefinitionAt(At("Pos.X") + 3);
        Assert.Equal(ScriptSymbolKind.Field, symbol?.Kind);
        Assert.Equal("X", symbol!.Name);
        Assert.Equal("Double", symbol.TypeName);
    }

    [Theory]
    [InlineData("Len(")]             // built-in
    [InlineData("Show")]             // member of a character
    [InlineData("LoadCharacter")]    // built-in object function
    [InlineData("\"owl\"")]          // literal
    [InlineData("If local1")]        // keyword
    public void UnresolvableNamesHaveNoDefinition(string word) =>
        Assert.Null(Outline.DefinitionAt(At(word)));

    [Fact]
    public void ALocalDeclarationShadowsTheModuleOne()
    {
        string text = "Version 1.0\nDim n As Long\nPublic Sub Main()\n    Dim n As String\n    n = \"x\"\nEnd Sub\nPublic Sub Other()\n    n = 1\nEnd Sub\n";
        var outline = ScriptOutline.From(EditorTestScripts.Analyze(text));
        var local = outline.DefinitionAt(text.IndexOf("n = \"x\"", StringComparison.Ordinal));
        Assert.Equal("String", local?.TypeName);
        var module = outline.DefinitionAt(text.IndexOf("n = 1", StringComparison.Ordinal));
        Assert.Equal("Long", module?.TypeName);
    }

    [Fact]
    public void EmptyOutlineForAnUnreadableScript()
    {
        var outline = ScriptOutline.From(EditorTestScripts.Analyze("Version 9.0\n"));
        Assert.Empty(outline.Items);
        Assert.Null(outline.DefinitionAt(3));
    }
}
