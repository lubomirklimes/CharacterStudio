using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Script;
using CharacterStudio.Core;
using CharacterStudio.Tests.Baseline;
using Xunit;
using static CharacterStudio.App.Tests.StageTestSupport;

namespace CharacterStudio.App.Tests;

/// <summary>Binding rows of the Script workspace: requirements from the script facts, auto-binding, kept choices, missing and invalid
/// bindings, external ACS files, the validation environment and the frozen editable-character snapshot.</summary>
public sealed class ScriptingBindingTests
{
    const string Requirements = """
        Version 1.0
        Dim A As Character
        Dim B As Character
        Dim G As Character
        Dim Editor As CodeEditor
        Public Sub Main()
            Set A = LoadCharacter("alpha")
            Set B = LoadCharacter("beta")
            Set G = HostCharacter("guide")
            Set Editor = HostObject("editor")
            Dim s As String
            s = LoadResString("greeting")
            A.Speak s, Audio:=LoadResource("intro-audio")
        End Sub
        """;

    [Fact]
    public void RowsCoverEveryRequirementOfTheFacts()
    {
        var b = new ScriptCharacterBindings();
        b.Update(Facts(Requirements));
        Assert.Equal(
            [(ScriptBindingKind.LoadCharacter, "alpha"), (ScriptBindingKind.LoadCharacter, "beta"), (ScriptBindingKind.HostCharacter, "guide"),
             (ScriptBindingKind.Resource, "intro-audio"), (ScriptBindingKind.Resource, "greeting"), (ScriptBindingKind.HostObject, "editor")],
            b.Rows.Select(r => (r.Kind, r.Identifier)).OrderBy(r => r.Kind).ThenBy(r => r.Identifier == "greeting" ? 1 : 0));
        Assert.All(b.Rows.Where(r => r.IsBindable), r => Assert.Equal(ScriptBindingStatus.Missing, r.Status));
        Assert.Equal("Not available — needs a package host", Row(b, ScriptBindingKind.Resource, "greeting").StatusText);
        Assert.Equal("Not provided by CharacterStudio", Row(b, ScriptBindingKind.HostObject, "editor").StatusText);
        Assert.Equal("CodeEditor", Row(b, ScriptBindingKind.HostObject, "editor").Detail);
        Assert.Equal(ScriptBindingStatus.Unsupported, Row(b, ScriptBindingKind.HostObject, "editor").Status);
        // Each row offers "Choose ACS file…" even without characters.
        Assert.Equal(["Choose ACS file…"], Row(b, ScriptBindingKind.LoadCharacter, "alpha").Choices.Select(c => c.DisplayName));
        Assert.True(b.HasProblem);
        foreach (string part in new[] { "LoadCharacter \"alpha\" is not bound", "HostCharacter \"guide\" is not bound", "resource \"greeting\"", "host object \"editor\" (CodeEditor)" })
            Assert.Contains(part, b.Problem);
    }

    [Fact]
    public void MissingBindingRefusesTheRunWithTheReason()
    {
        var b = new ScriptCharacterBindings();
        var facts = Facts("Version 1.0\nDim A As Character\nPublic Sub Main()\n    Set A = LoadCharacter(\"alpha\")\n    A.Show\nEnd Sub\n");
        Assert.Null(b.CreateBindings(facts, null, out var problem));
        Assert.Equal("Cannot run: LoadCharacter \"alpha\" is not bound.", problem);
    }

    [Fact]
    public void ResourcesAndHostObjectsBlockTheRunEvenWhenCharactersAreBound()
    {
        using var temp = new TempFolder();
        var b = new ScriptCharacterBindings();
        Assert.True(b.AddAcsFile(temp.Acs("alpha.acs"), out _));
        Assert.True(b.AddAcsFile(temp.Acs("beta.acs"), out _));
        Assert.True(b.AddAcsFile(temp.Acs("guide.acs"), out _));
        Assert.Null(b.CreateBindings(Facts(Requirements), (_, s) => throw new InvalidOperationException("not reached"), out var problem));
        Assert.DoesNotContain("not bound", problem);
        Assert.Contains("resource \"intro-audio\" is not available (resources need a package host)", problem);
        Assert.Contains("host object \"editor\" (CodeEditor) is not provided by CharacterStudio", problem);
    }

    [Fact]
    public void AutoBindsOnlyWhenExactlyOneCandidateMatchesIgnoringCase()
    {
        using var temp = new TempFolder();
        var b = new ScriptCharacterBindings();
        var project = new AcsCharacterSource(AcsDocument.Open(CharacterBytes(), "Gamma.acs"));
        b.SetEditableCharacter(() => project, () => "Gamma");
        Assert.True(b.AddAcsFile(temp.Acs("Alpha.acs"), out _));
        Assert.True(b.AddAcsFile(temp.Acs("Other.acs"), out _));      // both ACS files are named "Baseline" inside
        b.Update(Facts("""
            Version 1.0
            Dim A As Character, B As Character, C As Character, D As Character
            Public Sub Main()
                Set A = LoadCharacter("ALPHA")
                Set B = LoadCharacter("gamma")
                Set C = HostCharacter("Baseline")
                Set D = LoadCharacter("nobody")
            End Sub
            """));
        var alpha = Row(b, ScriptBindingKind.LoadCharacter, "ALPHA");
        Assert.Equal(("Alpha.acs", ScriptBindingStatus.Bound, "Opened ACS"), (alpha.Selected?.DisplayName.Split(' ').Last().Trim('(', ')'), alpha.Status, alpha.SourceType));
        var gamma = Row(b, ScriptBindingKind.LoadCharacter, "gamma");
        Assert.Equal((ScriptCharacterSourceKind.EditableCharacter, "Editable character"), (gamma.Selected?.Kind, gamma.SourceType));
        Assert.Equal("Gamma (editable)", gamma.Selected!.DisplayName);
        // "Baseline" is the character name of the editable character and both ACS files: ambiguous, not bound.
        Assert.Null(Row(b, ScriptBindingKind.HostCharacter, "Baseline").Selected);
        Assert.Equal(ScriptBindingStatus.Missing, Row(b, ScriptBindingKind.LoadCharacter, "nobody").Status);
        // Choices: editable first, then the opened ACS list, then "Choose ACS file…".
        Assert.Equal(["Gamma (editable)", "Baseline (Alpha.acs)", "Baseline (Other.acs)", "Choose ACS file…"], alpha.Choices.Select(c => c.DisplayName));
    }

    [Fact]
    public void ChoicesAreKeptAcrossReanalysisByKindAndIdentifier()
    {
        using var temp = new TempFolder();
        var b = new ScriptCharacterBindings();
        Assert.True(b.AddAcsFile(temp.Acs("one.acs"), out _));
        Assert.True(b.AddAcsFile(temp.Acs("two.acs"), out _));
        b.Update(Facts("Version 1.0\nDim X As Character\nPublic Sub Main()\n    Set X = LoadCharacter(\"x\")\nEnd Sub\n"));
        var row = Row(b, ScriptBindingKind.LoadCharacter, "x");
        row.Selected = b.Characters[1];
        int changes = 0; b.BindingsChanged += (_, _) => changes++;
        b.Update(Facts("Version 1.0\nDim X As Character, Y As Character\nPublic Sub Main()\n    Set Y = HostCharacter(\"x\")\n    Set X = LoadCharacter(\"x\")\nEnd Sub\n"));
        Assert.Same(row, Row(b, ScriptBindingKind.LoadCharacter, "x"));
        Assert.Same(b.Characters[1], row.Selected);
        Assert.Null(Row(b, ScriptBindingKind.HostCharacter, "x").Selected);   // same id, other kind: its own row
        Assert.Equal(1, changes);
        // Reading the environment again without changes raises nothing (no re-validation loop).
        b.Environment(Facts("Version 1.0\nDim X As Character, Y As Character\nPublic Sub Main()\n    Set Y = HostCharacter(\"x\")\n    Set X = LoadCharacter(\"x\")\nEnd Sub\n"));
        Assert.Equal(1, changes);
        // Removing the bound character makes the row Missing.
        b.RemoveCharacter(b.Characters[1]);
        Assert.Null(row.Selected);
        Assert.Equal(ScriptBindingStatus.Missing, row.Status);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void ExternalAcsFileBindsOneRowAndAnUnreadableFileIsInvalid()
    {
        using var temp = new TempFolder();
        var b = new ScriptCharacterBindings();
        var facts = Facts("Version 1.0\nDim A As Character, B As Character\nPublic Sub Main()\n    Set A = LoadCharacter(\"a\")\n    Set B = LoadCharacter(\"b\")\n    A.Play \"Greet\"\nEnd Sub\n");
        b.Update(facts);
        var a = Row(b, ScriptBindingKind.LoadCharacter, "a"); var rowB = Row(b, ScriptBindingKind.LoadCharacter, "b");
        ScriptBindingRow? requested = null; b.ChooseFileRequested += (_, r) => requested = r;
        a.Selected = a.Choices.Single(c => c.Kind == ScriptCharacterSourceKind.ChooseFile);
        Assert.Same(a, requested);
        Assert.Null(a.Selected);                                    // picking "Choose ACS file…" does not bind by itself
        Assert.True(b.BindFile(a, temp.Write("external.acs", SyntheticAcs.Character()), out var error), error);
        Assert.Equal((ScriptBindingStatus.Bound, "ACS file"), (a.Status, a.SourceType));
        Assert.Contains(a.Selected!, a.Choices);
        Assert.DoesNotContain(a.Selected!, rowB.Choices);           // a row's own file is not offered to other rows
        Assert.False(b.BindFile(rowB, temp.Write("broken.acs", [1, 2, 3, 4, 5]), out error));
        Assert.NotNull(error);
        Assert.Equal(ScriptBindingStatus.Invalid, rowB.Status);
        Assert.StartsWith("Invalid — ", rowB.StatusText);
        Assert.Null(b.CreateBindings(facts, null, out var problem));
        Assert.Contains("LoadCharacter \"b\": Invalid — ", problem);
        // The environment describes the invalid character as invalid and the bound one with its names.
        var env = b.Environment(null);
        Assert.Contains(env.Characters!, d => d.Id == "b" && d.IsInvalid);
        Assert.Contains(env.Characters!, d => d.Id == "a" && d.Animations.Contains("Layers"));
        // Adding an unreadable file to the list is refused with a message.
        Assert.False(b.AddAcsFile(temp.Write("bad.acs", [9, 9, 9]), out var addError));
        Assert.Contains("Cannot open bad.acs", addError);
        Assert.Empty(b.Characters);
    }

    [Fact]
    public void EnvironmentReportsUnknownAnimationsAndHostCharactersAndMatchesCreateBindings()
    {
        using var temp = new TempFolder();
        var b = new ScriptCharacterBindings();
        Assert.True(b.AddAcsFile(temp.Acs("robot.acs"), out _));
        Assert.True(b.AddAcsFile(temp.Acs("guide.acs"), out _));
        // Before the first analysis nothing is checked.
        Assert.Null(b.Environment(null).Characters);
        string text = "Version 1.0\nDim R As Character, G As Character\nPublic Sub Main()\n    Set R = LoadCharacter(\"robot\")\n    Set G = HostCharacter(\"guide\")\n    R.Play \"Greet\"\n    R.Play \"Nope\"\n    G.Play \"Wave\"\nEnd Sub\n";
        var tree = Parse(text);
        var env = b.Environment(CharacterScript.Inspect(tree));
        Assert.Equal(["guide"], env.HostCharacters);
        var description = Assert.Single(env.Characters!);
        Assert.Equal("robot", description.Id);
        Assert.Contains("Greet", description.Animations);
        Assert.Contains("SHOWING", description.States);
        var diagnostics = CharacterScript.Validate(tree, env);
        var error = Assert.Single(diagnostics, d => d.IsError);
        Assert.Contains("Nope", text.Substring(error.Span.Start, error.Span.Length) + error.Message);
        // The completion context lists the LoadCharacter id and the HostCharacter name.
        Assert.Equal(["robot", "guide"], b.CompletionContext().Characters.Select(c => c.Id));
        // Unbinding the host character: validation reports it.
        Row(b, ScriptBindingKind.HostCharacter, "guide").Selected = null;
        Assert.Empty(b.Environment(null).HostCharacters!);
        Assert.Contains(CharacterScript.Validate(tree, b.Environment(null)), d => d.IsError && text.Substring(d.Span.Start, d.Span.Length).Contains("guide"));
    }

    [Fact]
    public void EditableProjectSnapshotIsFrozenForTheRunAndTheNextRunSeesTheEdit()
    {
        using var temp = new TempFolder();
        var project = ProjectDocument.CreateAuthored(8, 6, [0x000000, 0xFF0000, 0x00FF00], 0);
        var source = new ProjectCharacterSource(project, temp.Root);
        var b = new ScriptCharacterBindings();
        b.SetEditableCharacter(() => source, () => "Authored");
        var facts = Facts("Version 1.0\nDim A As Character\nPublic Sub Main()\n    Set A = LoadCharacter(\"authored\")\nEnd Sub\n");
        var first = b.CreateBindings(facts, null, out var problem);
        Assert.True(first is not null, problem);
        var frozen = Assert.IsType<EditableCharacterSnapshot>(first!.Resolver!.Characters!("authored"));
        Assert.Null(first.Resolver.Characters("other"));            // ids resolve only through the rows
        Assert.Equal(["Greet"], frozen.Character.Animations.Select(a => a.Name));
        Assert.Equal(["Greet"], Assert.Single(first.CharacterDescriptions!).Animations);
        var revision = frozen.Content;

        // The editor edits the project and publishes a new revision.
        var wave = new ProjectAnimation { Name = "Wave", StoredName = "Wave", ReturnType = 2 };
        wave.Frames.Add(new() { DurationTicks = 10, ExitFrame = -2 });
        project.Model.Animations.Add(wave);
        source.RefreshCharacter();

        Assert.Equal(["Greet"], frozen.Character.Animations.Select(a => a.Name));
        Assert.Same(revision, frozen.Content);
        Assert.NotSame(revision, source.Content);
        var second = b.CreateBindings(facts, null, out _)!;
        Assert.Equal(["Greet", "Wave"], second.Resolver!.Characters!("authored")!.Character.Animations.Select(a => a.Name));
        Assert.Equal(["Greet", "Wave"], Assert.Single(second.CharacterDescriptions!).Animations);
        // The editor's project is never modified by the bindings.
        Assert.Equal(2, project.Model.Animations.Count);
    }

    [Fact]
    public void ClosingTheEditableCharacterMakesItsRowsMissing()
    {
        ICharacterSource? current = new AcsCharacterSource(AcsDocument.Open(CharacterBytes(), "Hero.acs"));
        var b = new ScriptCharacterBindings();
        b.SetEditableCharacter(() => current, () => "Hero");
        b.Update(Facts("Version 1.0\nDim A As Character\nPublic Sub Main()\n    Set A = LoadCharacter(\"hero\")\nEnd Sub\n"));
        var row = Row(b, ScriptBindingKind.LoadCharacter, "hero");
        Assert.Equal(ScriptBindingStatus.Bound, row.Status);
        current = null;
        b.RefreshEditableCharacter();
        Assert.Equal(ScriptBindingStatus.Missing, row.Status);
        Assert.DoesNotContain(row.Choices, c => c.Kind == ScriptCharacterSourceKind.EditableCharacter);
    }
}
