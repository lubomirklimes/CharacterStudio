using System.ComponentModel;
using CharacterStudio.Core.Packaging;
using Xunit;
using static CharacterStudio.App.Tests.PackageFixtures;

namespace CharacterStudio.App.Tests;

/// <summary>The selected item's read-only details (declared entries, language variants, path) follow changes of the package made
/// elsewhere (the Script editor's Save) or by the item editor itself (a rename), without re-selecting the item; the editor and its drafts
/// are kept, and open linked script documents stay consistent.</summary>
public sealed class PackageDetailRefreshTests
{
    const string Main = "Version 1.0\r\n\r\nPublic Sub Main()\r\nEnd Sub\r\n";
    const string WithFarewell = Main + "\r\nPublic Sub Farewell()\r\nEnd Sub\r\n";

    static List<string> Track(INotifyPropertyChanged source)
    {
        var raised = new List<string>();
        source.PropertyChanged += (_, e) => raised.Add(e.PropertyName ?? "");
        return raised;
    }

    [UiFact]
    public async Task ScriptTextAppliedFromTheScriptEditorUpdatesTheSelectedScriptsEntries()
    {
        using var h = new Harness();
        await h.NewAsync();
        var script = h.Packages.AddScriptBytes(Utf8(Main), "intro", PackageItemOrigin.Editor, null)!;
        h.Packages.Select(script.Key);
        var editor = Assert.IsType<PackageScriptEditor>(h.Packages.Editor);
        Assert.Equal("Main", editor.DeclaredEntries);
        var raised = Track(editor);

        var document = h.Packages.OpenScript(script)!;
        document.Text = WithFarewell;
        int revision = h.Packages.Document!.Revision;
        Assert.True(h.Scripts.Save(document), h.Scripts.Status);                         // Ctrl+S applies the text into the package
        Assert.Equal(revision + 1, h.Packages.Document.Revision);

        Assert.Same(editor, h.Packages.Editor);                                           // no re-selection, no new editor
        Assert.Equal("Main, Farewell", editor.DeclaredEntries);
        Assert.Contains(nameof(PackageScriptEditor.DeclaredEntries), raised);

        // saving the same text again changes nothing (no revision)
        raised.Clear();
        Assert.True(h.Scripts.Save(document), h.Scripts.Status);
        Assert.Equal(revision + 1, h.Packages.Document.Revision);
        Assert.DoesNotContain(nameof(PackageScriptEditor.DeclaredEntries), raised);
    }

    [UiFact]
    public async Task RenamingOneOfTwoResourceVariantsUpdatesTheSelectedVariantsLine()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await h.NewAsync();
        h.Packages.AddLanguage("cs");
        var neutral = h.Packages.AddResource(temp.Text("greeting.txt", "Hello"))!;
        var czech = h.Packages.AddResource(temp.Text("cs/greeting.txt", "Ahoj"), "cs")!;
        h.Packages.Select(czech.Key);
        var editor = Assert.IsType<PackageResourceEditor>(h.Packages.Editor);
        Assert.Equal("neutral, cs", editor.Variants);
        var raised = Track(editor);

        // a cancelled rename changes nothing: no revision, the line stays
        int revision = h.Packages.Document!.Revision;
        h.AskAnswer = null;
        editor.Id = "farewell";
        editor.Commit();
        Assert.Equal(revision, h.Packages.Document.Revision);
        Assert.Equal("neutral, cs", editor.Variants);

        // only this variant: it becomes the single variant of the new id
        h.AskAnswer = false;
        editor.Id = "farewell";
        editor.Commit();
        Assert.Equal(revision + 1, h.Packages.Document.Revision);
        Assert.Equal("farewell", h.Packages.Document.Content.Find(czech.Key)!.Id);
        Assert.Equal("greeting", h.Packages.Document.Content.Find(neutral.Key)!.Id);
        Assert.Same(editor, h.Packages.Editor);
        Assert.Equal(czech.Key, h.Packages.SelectedItem!.Key);                            // selection kept
        Assert.Equal("cs", editor.Variants);
        Assert.Contains(nameof(PackageResourceEditor.Variants), raised);

        // the language change of the other variant shows on its own line at once
        h.Packages.AddLanguage("de");
        h.Packages.Select(neutral.Key);
        var neutralEditor = Assert.IsType<PackageResourceEditor>(h.Packages.Editor);
        Assert.Equal("neutral", neutralEditor.Variants);
        neutralEditor.Language = "de";
        Assert.Equal("de", neutralEditor.Variants);
    }

    [UiFact]
    public async Task ARenameCommittedWithEnterAsksOnceWhenTheQuestionTakesTheFocus()
    {
        // Enter committed the new id; the rename question (a message box) took the focus from the field, the focus loss committed the
        // same draft again and asked a second time; Cancel on that second question reverted the rename just made.
        using var temp = new Temp();
        using var h = new Harness();
        await h.NewAsync();
        h.Packages.AddLanguage("cs");
        var neutral = h.Packages.AddResource(temp.Text("greeting.txt", "Hello"))!;
        h.Packages.AddResource(temp.Text("cs/greeting.txt", "Ahoj"), "cs");
        h.Packages.Select(neutral.Key);
        var editor = Assert.IsType<PackageResourceEditor>(h.Packages.Editor);
        int asked = 0;
        h.Packages.Ask = (_, _) => { asked++; editor.CommitOnce(); return asked == 1 ? false : null; };   // the focus loss while asking
        editor.Id = "farewell";
        editor.CommitOnce();
        Assert.Equal(1, asked);
        Assert.Equal("farewell", h.Packages.Document!.Content.Find(neutral.Key)!.Id);
    }

    [UiFact]
    public async Task RenamingAScriptKeepsItsOpenDocumentLinkedAndTheDetailsCurrent()
    {
        using var h = new Harness();
        await h.NewAsync();
        var script = h.Packages.AddScriptBytes(Utf8(Main), "intro", PackageItemOrigin.Editor, null)!;
        var document = h.Packages.OpenScript(script)!;
        h.Packages.Select(script.Key);
        var editor = Assert.IsType<PackageScriptEditor>(h.Packages.Editor);
        var raised = Track(editor);

        editor.Id = "welcome";
        editor.Commit();
        Assert.Equal("welcome", h.Packages.Document!.Content.Find(script.Key)!.Id);
        Assert.Same(editor, h.Packages.Editor);
        Assert.Equal(script.Key, h.Packages.SelectedItem!.Key);
        Assert.StartsWith("welcome", document.Title);                                      // the open document follows the rename
        Assert.Equal("welcome", Assert.IsType<PackageScriptLink>(document.Package).ItemTitle);
        Assert.Contains(nameof(PackageItemEditor.Path), raised);                           // the archive path is derived from the new id

        // the renamed entry still receives the document's Save, and the selected item's entries follow
        document.Text = WithFarewell;
        Assert.True(h.Scripts.Save(document), h.Scripts.Status);
        Assert.Same(document, h.Packages.OpenScript((PackageScript)h.Packages.Document.Content.Find(script.Key)!));
        Assert.Equal(WithFarewell, ((PackageScript)h.Packages.Document.Content.Find(script.Key)!).Text);
        Assert.Same(editor, h.Packages.Editor);
        Assert.Equal("welcome", editor.Id);
        Assert.Equal("Main, Farewell", editor.DeclaredEntries);
    }
}
