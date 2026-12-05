using CharacterRuntime.Script;
using CharacterRuntime.Script.Syntax;
using Xunit;

namespace CharacterStudio.App.Tests;

public sealed class ScriptingCompletionTests
{
    // the tree of the sample before the edit: completion works with the latest (possibly older) analysis
    static readonly ScriptSyntaxTree Tree = CharacterScript.Parse(EditorTestScripts.Sample).Tree!;
    static readonly ScriptCompletionContext Characters = EditorTestScripts.Context(
        EditorTestScripts.Character("owl", ["Wave", "Greet", "Say \"Hi\""], ["Idle", "Hiding"]) with { UnavailableAnimations = ["Greet2"] },
        EditorTestScripts.Character("fox", ["Jump"], ["Moving"]),
        EditorTestScripts.Character("bat", ["Fly"], []));

    static ScriptCompletionResult Complete(string line, ScriptCompletionContext? context = null)
    {
        var (text, caret) = EditorTestScripts.InMain(line);
        return ScriptCompletion.Complete(text, caret, Tree, context ?? Characters);
    }

    static IReadOnlyList<string> Labels(ScriptCompletionResult r) => [.. r.Items.Select(i => i.Label)];

    [Fact]
    public void NamesInScopeKeywordsAndBuiltins()
    {
        var r = Complete("lo|");
        Assert.Equal(ScriptCompletionContextKind.Names, r.Context);
        Assert.Equal(2, r.ReplaceLength);
        var labels = Labels(r);
        Assert.Contains("local1", labels);   // local
        Assert.Contains("count", labels);    // parameter
        Assert.Contains("Owl", labels);      // module variable
        Assert.Contains("Greeting", labels); // module constant
        Assert.Contains("Twice", labels);    // procedure
        Assert.Contains("Len", labels);      // built-in (§11)
        Assert.Contains("Mid$", labels);
        Assert.Contains("If", labels);       // keyword (SDK token kinds)
        Assert.DoesNotContain("other1", labels); // local of another procedure
        Assert.DoesNotContain("Variant", labels); // reserved without meaning (§4.3)
        Assert.Equal(ScriptCompletionKind.Variable, r.Items.First(i => i.Label == "local1").Kind);
        Assert.Equal(ScriptCompletionKind.Parameter, r.Items.First(i => i.Label == "count").Kind);
    }

    [Fact]
    public void NoTreeStillOffersKeywordsAndBuiltins()
    {
        var r = ScriptCompletion.Complete("Version 1.0\nPublic Sub Main()\n    \n", 33, null, null);
        Assert.Contains("Dim", Labels(r));
        Assert.Contains("UCase$", Labels(r));
    }

    [Fact]
    public void NothingInsideCommentsOrNumbers()
    {
        Assert.Empty(Complete("' Owl.|").Items);
        Assert.Empty(Complete("Rem Owl.|").Items);
        Assert.Empty(Complete("local1 = 1.|").Items);
    }

    [Fact]
    public void RecordFieldsAfterAVariableOfADeclaredType()
    {
        var r = Complete("Pos.|");
        Assert.Equal(ScriptCompletionContextKind.Members, r.Context);
        Assert.Equal(["X", "Y"], Labels(r));
        Assert.All(r.Items, i => Assert.Equal(ScriptCompletionKind.Field, i.Kind));
    }

    [Fact]
    public void CharacterMembersAfterAVariableDeclaredAsCharacter()
    {
        var labels = Labels(Complete("Owl.Pl|"));
        Assert.Contains("Play", labels);
        Assert.Contains("PlayState", labels);
        Assert.Contains("Speak", labels);
        Assert.Contains("Left", labels);
        Assert.DoesNotContain("Click", labels); // events are not members to call
        Assert.Equal(23, labels.Count);         // §8.3: 12 methods + 11 properties
        Assert.Equal(2, Complete("Owl.Pl|").ReplaceLength);
    }

    [Fact]
    public void MembersOfTheWithTargetAndOfErr()
    {
        var (text, caret) = EditorTestScripts.Caret(EditorTestScripts.Sample.Replace("        .Play \"Greet\"", "        .|"));
        Assert.Contains("Speak", Labels(ScriptCompletion.Complete(text, caret, Tree, null)));
        Assert.Equal(["Number", "Description", "Source", "Raise", "Clear"], Labels(Complete("Err.|")));
    }

    [Fact]
    public void NoMembersForUnknownTargets()
    {
        Assert.Empty(Complete("local1.|").Items);  // Long
        Assert.Empty(Complete("nothere.|").Items); // undeclared
    }

    [Fact]
    public void AnimationNamesOnlyForACharacterSetFromLoadCharacter()
    {
        var r = Complete("Owl.Play \"|");
        Assert.Equal(ScriptCompletionContextKind.AnimationNames, r.Context);
        Assert.Equal(["Greet", "Say \"Hi\"", "Wave"], Labels(r));
        Assert.Equal("Say \"\"Hi\"\"", r.Items.Single(i => i.Label.StartsWith("Say", StringComparison.Ordinal)).Text);
        Assert.All(r.Items, i => Assert.Equal(ScriptCompletionKind.Animation, i.Kind));

        var typed = Complete("Owl.Play \"Wa|");
        Assert.Equal(2, typed.ReplaceLength);
        Assert.Equal(["Greet", "Say \"Hi\"", "Wave"], Labels(Complete("Owl.Play(\"|")));
        Assert.Equal(["Greet", "Say \"Hi\"", "Wave"], Labels(Complete("Owl.Play Animation:=\"|")));
    }

    [Fact]
    public void StateNamesForPlayState()
    {
        var r = Complete("Owl.PlayState \"|");
        Assert.Equal(ScriptCompletionContextKind.StateNames, r.Context);
        Assert.Equal(["Hiding", "Idle"], Labels(r));
    }

    [Fact]
    public void HostCharacterNamesResolveThroughTheContext() =>
        Assert.Equal(["Jump"], Labels(Complete("Fox.Play \"|")));

    [Fact]
    public void AnimationNamesInsideWithBlocks()
    {
        var (text, caret) = EditorTestScripts.Caret(EditorTestScripts.Sample.Replace(".Play \"Greet\"", ".Play \"|"));
        Assert.Equal(["Greet", "Say \"Hi\"", "Wave"], Labels(ScriptCompletion.Complete(text, caret, Tree, Characters)));
    }

    [Fact]
    public void NoNamesWhenTheCharacterCannotBeResolved()
    {
        Assert.Empty(Complete("Bat.Play \"|").Items);                                 // never Set (although "bat" is described)
        Assert.Empty(Complete("Owl.Play \"|", EditorTestScripts.Context()).Items);    // id not in the context
        Assert.Empty(Complete("Owl.Speak \"|").Items);                                // not an animation argument
        Assert.Empty(ScriptCompletion.Complete(EditorTestScripts.InMain("Owl.Play \"|").Text, EditorTestScripts.InMain("Owl.Play \"|").Caret, Tree, null).Items);
        // a variable Set from two different ids is ambiguous
        string ambiguous = EditorTestScripts.Sample.Replace("    Owl.Show\n", "    Set Owl = LoadCharacter(\"fox2\")\n    Owl.Show\n");
        var ambiguousTree = CharacterScript.Parse(ambiguous).Tree;
        Assert.NotNull(ambiguousTree);
        var (text, caret) = EditorTestScripts.Caret(ambiguous.Replace("    Exit Sub\n", "    Owl.Play \"|\n    Exit Sub\n"));
        Assert.Empty(ScriptCompletion.Complete(text, caret, ambiguousTree, Characters).Items);
        Assert.NotEmpty(ScriptCompletion.Complete(text, caret, Tree, Characters).Items); // with one id the same position offers names
        // a parameter's character comes from the caller
        string parameter = "Version 1.0\nPublic Sub Main()\nEnd Sub\nPrivate Sub Act(ByVal c As Character)\n    c.Play \"|\nEnd Sub\n";
        var (pText, pCaret) = EditorTestScripts.Caret(parameter);
        var pTree = CharacterScript.Parse(parameter.Replace("    c.Play \"|\n", "    c.Show\n")).Tree;
        Assert.NotNull(pTree);
        Assert.Empty(ScriptCompletion.Complete(pText, pCaret, pTree, Characters).Items);
    }

    [Fact]
    public void TypesAfterAs()
    {
        var r = Complete("Dim z As |");
        Assert.Equal(ScriptCompletionContextKind.TypeNames, r.Context);
        var labels = Labels(r);
        Assert.Contains("Long", labels);
        Assert.Contains("Character", labels);
        Assert.Contains("Point", labels);
        Assert.DoesNotContain("If", labels);
    }

    [Fact]
    public void LabelsAndEvents()
    {
        Assert.Contains("Handler", Labels(Complete("On Error GoTo |")));
        Assert.Equal(["Done"], Labels(Complete("RaiseEvent |")));
    }

    [Fact]
    public void SignatureHelpForBuiltinsProceduresAndMembers()
    {
        var mid = SignatureAt("local1 = Len(Mid$(Greeting, |");
        Assert.Equal("Mid$", mid?.Callee);
        Assert.Equal(1, mid!.ArgumentIndex);
        Assert.Equal("Mid$(s As String, start As Long, [length As Long]) As String", mid.Signatures.Single().Label);

        var twice = SignatureAt("local1 = Twice(|");
        Assert.Equal("Function Twice(ByVal v As Long) As Long", twice?.Signatures.Single().Label);
        Assert.Equal(0, twice!.ArgumentIndex);

        var moveTo = SignatureAt("Owl.MoveTo 10, |");
        Assert.Equal("MoveTo", moveTo?.Callee);
        Assert.Equal(1, moveTo!.ArgumentIndex);
        Assert.Equal("MoveTo(X As Double, Y As Double, [Speed As Double])", moveTo.Signatures.Single().Label);

        Assert.Equal(2, SignatureAt("local1 = InStr(|")?.Signatures.Count); // with and without start
        Assert.Null(SignatureAt("Dim q |"));
        Assert.Null(SignatureAt("local1 = nothere(|"));
        Assert.Null(SignatureAt("' Twice(|"));
    }

    static ScriptSignatureHelp? SignatureAt(string line)
    {
        var (text, caret) = EditorTestScripts.InMain(line);
        return ScriptCompletion.SignatureHelp(text, caret, Tree, Characters);
    }

    [Fact]
    public void InterfaceMembersFromTheContext()
    {
        var description = ScriptInterfaceDescription.Create("CodeEditor",
            [new ScriptInterfaceMember("HighlightLine", ScriptInterfaceMemberKind.Sub, [new ScriptInterfaceParameter("Line", ScriptScalarType.Long)]),
             new ScriptInterfaceMember("LineCount", ScriptInterfaceMemberKind.Function, [], ScriptScalarType.Long)], [], out var problems);
        Assert.Empty(problems);
        string script = "Version 1.0\nDim Editor As CodeEditor\nPublic Sub Main()\n    Set Editor = HostObject(\"editor\")\n    Editor.|\nEnd Sub\n";
        var (text, caret) = EditorTestScripts.Caret(script);
        var tree = CharacterScript.Parse(script.Replace("    Editor.|\n", "")).Tree;
        var context = new ScriptCompletionContext([], [description!]);
        Assert.Equal(["HighlightLine", "LineCount"], ScriptCompletion.Complete(text, caret, tree, context).Items.Select(i => i.Label));
        Assert.Empty(ScriptCompletion.Complete(text, caret, tree, EditorTestScripts.Context()).Items);
    }
}
