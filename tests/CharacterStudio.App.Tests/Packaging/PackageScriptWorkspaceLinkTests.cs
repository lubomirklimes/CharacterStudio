using System.IO;
using CharacterRuntime.Pack;
using CharacterRuntime.Script;
using CharacterStudio.Core.Packaging;
using Xunit;
using static CharacterStudio.App.Tests.PackageFixtures;

namespace CharacterStudio.App.Tests;

/// <summary>Package scripts in the Script workspace: open, edit and Save (applied to the package), Save As (a standalone copy), closing
/// with the package, unsaved embedded edits before Save/Build, host requirements and package-aware completion.</summary>
public sealed class PackageScriptWorkspaceLinkTests
{
    const string Intro = "Version 1.0\r\n\r\nDim O As Character\r\n\r\nPublic Sub Main()\r\n    Set O = LoadCharacter(\"owl\")\r\n    O.Show\r\n    O.Play \"Wave\"\r\nEnd Sub\r\n";

    static async Task<(PackageScript Script, ScriptDocument Document)> Package(Harness h, Temp temp)
    {
        await h.NewAsync();
        h.Packages.AddLanguage("cs");
        h.Packages.AddCharacter(temp.Write("owl.acs", Acs(OwlGuid)));
        h.Packages.AddCharacter(temp.Write("fox.acs", Acs(FoxGuid)));
        h.Packages.AddResource(temp.Text("greeting.txt", "Hello"));
        h.Packages.AddResource(temp.Text("cs/greeting.txt", "Ahoj"), "cs");
        h.Packages.AddResource(temp.Write("hello-audio.mp3", Mp3(20)));
        h.Packages.AddResource(temp.Write("preview.png", Png()));
        var script = h.Packages.AddScriptBytes(Utf8(Intro), "intro", PackageItemOrigin.Editor, null)!;
        var document = h.Packages.OpenScript(script)!;
        return (script, document);
    }

    [UiFact]
    public async Task OpenEditAndSaveAppliesTheTextToThePackage()
    {
        using var temp = new Temp();
        using var h = new Harness();
        int shown = 0;
        h.Packages.ShowScriptWorkspace = () => shown++;
        var (script, document) = await Package(h, temp);
        Assert.Equal(1, shown);
        Assert.True(document.IsEmbedded);
        Assert.False(document.IsUntitled);
        Assert.Same(document, h.Scripts.ActiveDocument);
        Assert.Contains("intro", document.Title);
        Assert.Equal(Intro, document.Text);
        Assert.Same(document, h.Packages.OpenScript(script));                       // one document per script entry
        Assert.Single(h.Scripts.Documents);
        h.Analyze();
        Assert.All(h.Scripts.Stage.Bindings.Rows, r => Assert.True(r.ProvidedByPackage));

        string edited = Intro.Replace("\"Wave\"", "\"Greet\"", StringComparison.Ordinal);
        document.Text = edited;
        Assert.True(document.IsModified);
        Assert.Equal(Intro, ((PackageScript)h.Packages.Document!.Content.Find(script.Key)!).Text);   // not applied before Save
        int revision = h.Packages.Document.Revision;
        Assert.True(h.Scripts.Save(document), h.Scripts.Status);
        Assert.False(document.IsModified);
        var applied = (PackageScript)h.Packages.Document.Content.Find(script.Key)!;
        Assert.Equal(edited, applied.Text);
        Assert.Equal(PackageItemOrigin.Editor, applied.Origin);
        Assert.Equal(revision + 1, h.Packages.Document.Revision);
        Assert.True(h.Packages.Document.IsModified);
        Assert.EndsWith(" *", h.Packages.Title);
        Assert.Empty(Directory.GetFiles(temp.Root, "*.charscript", SearchOption.AllDirectories));   // an embedded document writes no file

        // New script: added with a template and opened
        h.Packages.NewScriptCommand.Execute(null);
        Assert.Equal(2, h.Packages.Document.Content.Scripts.Count);
        Assert.Equal(2, h.Scripts.Documents.Count);
        Assert.True(h.Scripts.ActiveDocument!.IsEmbedded);
        Assert.Equal(PackageScripts.Template, h.Scripts.ActiveDocument.Text);
    }

    [UiFact]
    public async Task SaveAsOfAnEmbeddedDocumentMakesAStandaloneCopy()
    {
        using var temp = new Temp();
        using var h = new Harness();
        var (script, document) = await Package(h, temp);
        document.Text = Intro + "' standalone\r\n";
        string path = temp.Path("copy.charscript");
        h.Scripts.PickSavePath = _ => path;
        Assert.True(h.Scripts.SaveAs(document), h.Scripts.Status);
        Assert.False(document.IsEmbedded);
        Assert.Null(document.Package);
        Assert.Equal(Path.GetFullPath(path), document.FilePath);
        Assert.Equal(Intro + "' standalone\r\n", File.ReadAllText(path));
        Assert.Equal(Intro, ((PackageScript)h.Packages.Document!.Content.Find(script.Key)!).Text);   // the package keeps its text
        // the standalone document is no longer the package's: opening the script again opens a new embedded document
        var again = h.Packages.OpenScript(script)!;
        Assert.NotSame(document, again);
        Assert.True(again.IsEmbedded);
        // closing the package leaves the standalone copy open
        h.Packages.UnsavedPrompt = _ => Task.FromResult(UnsavedChoice.Discard);
        Assert.True(await h.Packages.CloseAsync());
        Assert.Contains(document, h.Scripts.Documents);
        Assert.DoesNotContain(again, h.Scripts.Documents);
    }

    [UiFact]
    public async Task ClosingThePackageClosesItsDocumentsAfterAskingAboutModifiedOnes()
    {
        using var temp = new Temp();
        using var h = new Harness();
        var (script, document) = await Package(h, temp);
        var asked = new List<ScriptDocument>();
        var choice = UnsavedChoice.Cancel;
        h.Scripts.UnsavedPrompt = d => { asked.Add(d); return Task.FromResult(choice); };
        h.Packages.UnsavedPrompt = _ => Task.FromResult(UnsavedChoice.Discard);
        document.Text = Intro + "' edited\r\n";

        Assert.False(await h.Packages.CloseAsync());                                   // Cancel in the script question
        Assert.Equal([document], asked);
        Assert.True(h.Packages.HasDocument);
        Assert.Contains(document, h.Scripts.Documents);

        choice = UnsavedChoice.Save;                                                    // Save applies the text, then the package closes
        bool closed = false;
        h.Packages.UnsavedPrompt = _ => { closed = true; return Task.FromResult(UnsavedChoice.Discard); };
        Assert.True(await h.Packages.CloseAsync());
        Assert.True(closed);
        Assert.Empty(h.Scripts.Documents);
        Assert.False(h.Packages.HasDocument);
        Assert.False(document.Package!.IsAlive);                                       // the link is closed with the package
    }

    [UiFact]
    public async Task UnsavedEmbeddedEditsAreAskedAboutBeforeSaveAndBuild()
    {
        using var temp = new Temp();
        using var h = new Harness();
        var (script, document) = await Package(h, temp);
        string edited = Intro + "' applied\r\n";
        document.Text = edited;
        h.SavePath = temp.Path("p.charpack");

        h.AskAnswer = false;                                                            // No: the package's own text is saved
        Assert.True(await h.Packages.SaveAsync(false), h.Packages.Status + " / " + h.Packages.BuildLog);
        Assert.Single(h.Asks);
        Assert.Contains("intro", h.Asks[0]);
        Assert.Equal(Intro, PackageFiles.Open(h.SavePath).Content!.Scripts.Single().Text);
        Assert.True(document.IsModified);

        h.AskAnswer = true;                                                             // Yes: applied first, then built
        var built = await h.Packages.BuildAsync(temp.Path("out", "release.charpack"));
        Assert.True(built!.Succeeded, built.Failure);
        Assert.Equal(2, h.Asks.Count);
        Assert.False(document.IsModified);
        Assert.Equal(edited, PackageFiles.Open(temp.Path("out", "release.charpack")).Content!.Scripts.Single().Text);
        Assert.Equal(edited, ((PackageScript)h.Packages.Document!.Content.Find(script.Key)!).Text);

        // nothing modified: no question
        Assert.True(await h.Packages.SaveAsync(false));
        Assert.Equal(2, h.Asks.Count);
    }

    /// <summary>Cancel (null) in the "apply the Script workspace changes before saving/building?" question must cancel the Save or Build.</summary>
    [UiFact]
    public async Task CancelInTheUnsavedEmbeddedEditsQuestionCancelsSaveAndBuild()
    {
        using var temp = new Temp();
        using var h = new Harness();
        var (script, document) = await Package(h, temp);
        document.Text = Intro + "' not applied" + Environment.NewLine;
        h.SavePath = temp.Path("p.charpack");
        h.AskAnswer = null;
        Assert.False(await h.Packages.SaveAsync(false));
        Assert.Single(h.Asks);
        Assert.False(File.Exists(h.SavePath));
        Assert.Null(await h.Packages.BuildAsync(temp.Path("release.charpack")));
        Assert.False(File.Exists(temp.Path("release.charpack")));
        Assert.True(document.IsModified);
        Assert.Equal(Intro, ((PackageScript)h.Packages.Document!.Content.Find(script.Key)!).Text);
    }

    [UiFact]
    public async Task RemovingAScriptClosesItsDocumentAndRenamingRetitlesIt()
    {
        using var temp = new Temp();
        using var h = new Harness();
        var (script, document) = await Package(h, temp);
        h.Packages.Select(script.Key);
        var editor = Assert.IsType<PackageScriptEditor>(h.Packages.Editor);
        Assert.Equal("Main", editor.DeclaredEntries);
        Assert.Contains("character owl", editor.References);
        editor.Id = "welcome";
        editor.Commit();
        Assert.Contains("welcome", document.Title);
        h.Packages.RemoveCommand.Execute(null);
        await Until(() => h.Packages.Document!.Content.Scripts.Count == 0);
        Assert.DoesNotContain(document, h.Scripts.Documents);
        Assert.Null(h.Packages.Document!.Content.Metadata.DefaultScript is { } d && d == "welcome" ? d : null);
    }

    // ───────────────────────── host requirements ─────────────────────────

    const string Guide = "Version 1.0\r\n\r\nDim G As Character\r\n\r\nPublic Sub Main()\r\n    Set G = HostCharacter(\"guide\")\r\n    G.Show\r\n    G.Play \"Wave\"\r\nEnd Sub\r\n";

    [UiFact]
    public async Task HostCharacterRunsOnlyWhenItsRowIsBound()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await h.NewAsync();
        h.Packages.AddCharacter(temp.Write("owl.acs", Acs(OwlGuid)));
        var script = h.Packages.AddScriptBytes(Utf8(Guide), "guided", PackageItemOrigin.Editor, null)!;
        Assert.Contains("HostCharacter guide", h.Packages.HostSummary);
        Assert.Equal(["guide"], PackageScripts.Resolve(script).HostCharacters);
        h.Packages.OpenScript(script);
        h.Scripts.Validate();
        var row = StageTestSupport.Row(h.Scripts.Stage.Bindings, ScriptBindingKind.HostCharacter, "guide");
        Assert.True(row.IsBindable);
        Assert.False(row.ProvidedByPackage);
        Assert.NotEqual(ScriptBindingStatus.Bound, row.Status);

        h.Scripts.RunCommand.Execute(null);                                            // unbound: refused
        Assert.False(h.Scripts.Session.IsActive);
        Assert.False(h.Scripts.RunCommand.CanExecute(null));
        Assert.StartsWith("Not ", h.Scripts.Status);
        Assert.Contains(h.Scripts.Diagnostics, d => d.Message.Contains("guide", StringComparison.Ordinal));

        string acs = temp.Write("guide.acs", Acs(FoxGuid));
        Assert.True(h.Scripts.Stage.Bindings.AddAcsFile(acs, out var error), error);
        row = StageTestSupport.Row(h.Scripts.Stage.Bindings, ScriptBindingKind.HostCharacter, "guide");
        if (row.Status != ScriptBindingStatus.Bound) row.Selected = row.Choices.First(c => c.Kind == ScriptCharacterSourceKind.OpenedAcs);
        Assert.Equal(ScriptBindingStatus.Bound, row.Status);
        h.Analyze();
        h.Run();
        Assert.Contains(h.Scripts.Session.Events.All, e => e.Kind == "script-ended" && e.Text.Contains("completed"));
        Assert.Contains(h.Scripts.Session.Events.All, e => e.Kind == "script-submitted" && e.Text.Contains("Wave"));
        int stageCount = h.Scripts.Stage.Characters.Count;
        h.Frames.Tick(16);
        Assert.True(h.Scripts.Stage.Characters.Count == 0, $"{stageCount} then {h.Scripts.Stage.Characters.Count} stage characters after the run: " + string.Join(", ", h.Scripts.Stage.Characters.Select(c => c.OriginText)));   // the host character is released after the run
    }

    [UiFact]
    public async Task HostCharacterBoundToAnAcsFileOfItsOwnRuns()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await h.NewAsync();
        h.Packages.AddCharacter(temp.Write("owl.acs", Acs(OwlGuid)));
        h.Packages.OpenScript(h.Packages.AddScriptBytes(Utf8(Guide), "guided", PackageItemOrigin.Editor, null));
        h.Scripts.Validate();
        var row = StageTestSupport.Row(h.Scripts.Stage.Bindings, ScriptBindingKind.HostCharacter, "guide");
        Assert.True(h.Scripts.Stage.Bindings.BindFile(row, temp.Write("guide.acs", Acs(FoxGuid)), out var error), error);
        h.Analyze();
        h.Run();
        Assert.Contains(h.Scripts.Session.Events.All, e => e.Kind == "script-ended" && e.Text.Contains("completed"));
    }

    [UiFact]
    public async Task HostObjectScriptsCannotRunNoHostObjectsAreGranted()
    {
        const string text = "Version 1.0\r\n\r\nDim E As Object\r\n\r\nPublic Sub Main()\r\n    Set E = HostObject(\"editor\")\r\nEnd Sub\r\n";
        using var temp = new Temp();
        using var h = new Harness();
        await h.NewAsync();
        h.Packages.AddCharacter(temp.Write("owl.acs", Acs(OwlGuid)));
        var script = h.Packages.AddScriptBytes(Utf8(text), "tool", PackageItemOrigin.Editor, null)!;
        h.Packages.OpenScript(script);
        h.Scripts.Validate();
        var row = h.Scripts.Stage.Bindings.Rows.FirstOrDefault(r => r.Kind == ScriptBindingKind.HostObject);
        h.Scripts.RunCommand.Execute(null);
        h.Scripts.DebugCommand.Execute(null);
        Assert.False(h.Scripts.Session.IsActive);
        string reasons = string.Join(" | ", h.Packages.HostSummary, h.Scripts.Status, h.Scripts.RunBlockedReason, row?.StatusText ?? "",
            string.Join("; ", h.Scripts.Diagnostics.Select(d => d.Code + " " + d.Message)));
        Assert.True(reasons.Contains("host object", StringComparison.OrdinalIgnoreCase) || reasons.Contains("HostObject", StringComparison.Ordinal), reasons);
        Assert.StartsWith("Not ", h.Scripts.Status);
        Assert.False(h.Scripts.RunCommand.CanExecute(null));
    }

    // ───────────────────────── completion ─────────────────────────

    static ScriptCompletionResult Complete(Harness h, string text)
    {
        int caret = text.IndexOf('|', StringComparison.Ordinal);
        string clean = text.Remove(caret, 1);
        var tree = CharacterScript.Parse(clean).Tree;
        return ScriptCompletion.Complete(clean, caret, tree, h.Scripts.Editor.CompletionSource!());
    }

    static string InMain(string line) =>
        "Version 1.0\r\n\r\nDim O As Character\r\nDim F As Character\r\n\r\nPublic Sub Main()\r\n    Set O = LoadCharacter(\"owl\")\r\n    " + line + "\r\nEnd Sub\r\n";

    [UiFact]
    public async Task CompletionInAPackageDocumentOffersPackageIdsAndAnimations()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await Package(h, temp);
        h.Analyze();
        var context = h.Scripts.Editor.CompletionSource!()!;
        Assert.True(context.IsPackage);

        var characters = Complete(h, InMain("Set F = LoadCharacter(\"|\")"));
        Assert.Equal(ScriptCompletionContextKind.CharacterIds, characters.Context);
        Assert.Equal(["fox", "owl"], characters.Items.Select(i => i.Label));

        var texts = Complete(h, InMain("Dim s As String: s = LoadResString(\"|\")"));
        Assert.Equal(ScriptCompletionContextKind.ResourceIds, texts.Context);
        var greeting = Assert.Single(texts.Items);                                      // only text resources
        Assert.Equal("greeting", greeting.Label);
        Assert.Contains("text/plain", greeting.Detail);
        Assert.Contains("neutral", greeting.Detail);
        Assert.Contains("cs", greeting.Detail);

        var all = Complete(h, InMain("Dim r As Resource: Set r = LoadResource(\"g|\")"));
        Assert.Equal(ScriptCompletionContextKind.ResourceIds, all.Context);
        Assert.Equal(["greeting", "hello-audio", "preview"], all.Items.Select(i => i.Label));
        Assert.Contains("audio/mpeg", all.Items.Single(i => i.Label == "hello-audio").Detail);
        Assert.Equal(1, all.ReplaceLength);                                             // the typed part of the id

        var animations = Complete(h, InMain("O.Play \"|\""));
        Assert.Equal(ScriptCompletionContextKind.AnimationNames, animations.Context);
        Assert.Contains("Wave", animations.Items.Select(i => i.Label));
        Assert.Contains("Greet", animations.Items.Select(i => i.Label));

        // a standalone document gets no package ids
        h.Scripts.New(ScriptExamples.Template);
        Assert.False(h.Scripts.ActiveDocument!.IsEmbedded);
        var standalone = h.Scripts.Editor.CompletionSource!();
        Assert.False(standalone?.IsPackage ?? false);
        var none = Complete(h, InMain("Set F = LoadCharacter(\"|\")"));
        Assert.DoesNotContain(none.Items, i => i.Label is "owl" or "fox");
        var noResources = Complete(h, InMain("Dim s As String: s = LoadResString(\"|\")"));
        Assert.DoesNotContain(noResources.Items, i => i.Label == "greeting");
    }
}
