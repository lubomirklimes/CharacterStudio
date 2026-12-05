using System.IO;
using CharacterStudio.Core.Packaging;
using Xunit;
using static CharacterStudio.App.Tests.PackageFixtures;

namespace CharacterStudio.App.Tests;

/// <summary>Workflows that cross the dedicated editor windows: package scripts in the Script editor, package characters in a Character
/// editor, snapshots of the active Character editor, and the lifetime of linked documents when an owning editor closes.</summary>
public sealed class CrossEditorTests
{
    static async Task<(ShellTestKit Kit, PackageEditorWindow Package, string Path)> OpenPackage()
    {
        var kit = new ShellTestKit();
        var content = PackageContent.New("org.example.cross", "Cross") with
        {
            Characters = [new PackageCharacter { Id = "owl", Bytes = Acs(OwlGuid) }],
            Scripts = [new PackageScript { Id = "intro", Bytes = Utf8("Version 1.0\r\n\r\nPublic Sub Main()\r\n    Dim n As Integer\r\n    n = 1\r\nEnd Sub\r\n") }],
        };
        string path = kit.Write("cross.charpack", CharacterPackBuilder.Build(content).Bytes);
        Assert.True(await kit.Shell.OpenDocumentAsync(path));
        return (kit, kit.Shell.PackageEditor!, path);
    }

    [UiFact]
    public async Task SavingALinkedScriptInTheScriptEditorUpdatesItsOwningPackage()
    {
        var (kit, package, _) = await OpenPackage();
        using var _k = kit;
        var document = package.Model.OpenScript(package.Model.Document!.Content.Scripts.Single())!;
        var scripts = kit.Shell.ScriptEditor!;
        Assert.Same(document, scripts.Model.ActiveDocument);
        document.Text = document.Text.Replace("n = 1", "n = 2");
        Assert.True(scripts.Model.Save(document));
        Assert.True(package.Model.Document.IsModified);
        Assert.Contains("n = 2", package.Model.Document.Content.Scripts.Single().Text);
        Assert.Contains("Package editor", scripts.Model.Status);
    }

    [UiFact]
    public async Task ClosingThePackageEditorClosesItsScriptsInTheScriptEditor()
    {
        var (kit, package, _) = await OpenPackage();
        using var _k = kit;
        var scripts = kit.Shell.ScriptEditor ?? kit.Shell.ShowScriptEditor();
        var standalone = scripts.Model.New(ScriptExamples.Template);
        package.Model.OpenScript(package.Model.Document!.Content.Scripts.Single());
        Assert.Equal(2, scripts.Model.Documents.Count);
        package.Close();
        await Until(() => kit.Shell.PackageEditor is null);
        Assert.Equal([standalone], scripts.Model.Documents);                                               // the package's script left with it
        Assert.Contains(scripts, kit.Shell.Windows);
    }

    [UiFact]
    public async Task ClosingTheScriptEditorLeavesThePackageAndAScriptOpensInANewOne()
    {
        var (kit, package, _) = await OpenPackage();
        using var _k = kit;
        package.Model.OpenScript(package.Model.Document!.Content.Scripts.Single());
        var first = kit.Shell.ScriptEditor!;
        first.Close();
        await Until(() => kit.Shell.ScriptEditor is null);
        Assert.True(package.Model.HasDocument);
        Assert.True(package.Model.CloseCommand.CanExecute(null));
        Assert.True(package.Model.AddCharacterFileCommand.CanExecute(null));
        Assert.Null(kit.Shell.ScriptEditor);                                                              // asking about open package scripts creates no editor
        package.Model.OpenScript(package.Model.Document.Content.Scripts.Single());
        Assert.NotSame(first, kit.Shell.ScriptEditor);
        Assert.True(kit.Shell.ScriptEditor!.Model.ActiveDocument!.IsEmbedded);
    }

    [UiFact]
    public async Task APackageScriptIsDebuggedInTheDedicatedScriptEditor()
    {
        var (kit, package, _) = await OpenPackage();
        using var _k = kit;
        package.Model.OpenScript(package.Model.Document!.Content.Scripts.Single());
        var scripts = kit.Shell.ScriptEditor!.Model;
        var analysis = scripts.Validate();
        Assert.True(analysis is { IsValid: true }, string.Join("; ", analysis?.Diagnostics.Select(d => d.Code + " " + d.Message) ?? []));
        scripts.DebugCommand.Execute(null);
        Assert.True(scripts.Session.IsActive, scripts.Status);
        Assert.NotNull(scripts.Session.PackageRun);                                                       // the immutable package snapshot
        scripts.Session.Stop();
        Assert.False(scripts.Session.IsActive);
    }

    [UiFact]
    public async Task APackageCharacterOpensInACharacterEditorAsATemporaryCopy()
    {
        var (kit, package, _) = await OpenPackage();
        using var _k = kit;
        var character = package.Model.Document!.Content.Characters.Single();
        package.Model.Select(character.Key);
        package.Model.OpenCharacterCommand.Execute(null);
        await package.Model.OpenCharacterTask;
        var editor = Assert.Single(kit.Shell.CharacterEditors);
        Assert.True(editor.Model.HasDocument);
        Assert.Contains("Opened a temporary copy", package.Model.Status);
        package.Model.OpenCharacterCommand.Execute(null);                                               // again: the same editor, no duplicate
        await package.Model.OpenCharacterTask;
        Assert.Same(editor, Assert.Single(kit.Shell.CharacterEditors));
        Assert.StartsWith(Path.Combine(Path.GetTempPath(), "CharacterStudio"), editor.Model.SourcePath!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(kit.Shell.Recent.Items, r => r.Kind == DocumentKind.Character);                // temporary copies are not recent documents
        Assert.False(package.Model.Document.IsModified);                                                   // the package is not changed by opening it
        string copy = editor.Model.SourcePath!;
        editor.Close();
        await Until(() => kit.Shell.CharacterEditors.Count == 0);
        Assert.False(File.Exists(copy));                                                                  // the temporary copy leaves with its editor
    }

    [UiFact]
    public async Task ClosingTheScriptEditorAsksAboutAModifiedPackageScriptAndSaveAppliesItToThePackage()
    {
        var (kit, package, _) = await OpenPackage();
        using var _k = kit;
        var document = package.Model.OpenScript(package.Model.Document!.Content.Scripts.Single())!;
        var scripts = kit.Shell.ScriptEditor!;
        document.Text = document.Text.Replace("n = 1", "n = 3");
        int asked = 0;
        scripts.Model.UnsavedPrompt = _ => { asked++; return Task.FromResult(asked == 1 ? UnsavedChoice.Cancel : UnsavedChoice.Save); };
        scripts.Close();
        await Until(() => asked == 1);
        await Task.Delay(50);
        Assert.Contains(scripts, kit.Shell.Windows);                                                      // Cancel keeps both editors open
        Assert.DoesNotContain("n = 3", package.Model.Document.Content.Scripts.Single().Text);
        scripts.Close();
        await Until(() => kit.Shell.ScriptEditor is null);
        Assert.Contains("n = 3", package.Model.Document.Content.Scripts.Single().Text);                   // Save applied the text to the package
        Assert.True(package.Model.Document.IsModified);
        Assert.Contains(package, kit.Shell.Windows);
    }

    [UiFact]
    public async Task ACharacterSnapshotOfTheActiveCharacterEditorIsAddedToThePackage()
    {
        var (kit, package, _) = await OpenPackage();
        using var _k = kit;
        package.Model.AddCharacterFromWorkspaceCommand.Execute(null);
        Assert.Contains("No character is open in a Character editor", package.Model.Status);
        Assert.Single(package.Model.Document!.Content.Characters);

        string acs = kit.Write("fox.acs", Acs(FoxGuid));
        Assert.True(await kit.Shell.OpenDocumentAsync(acs));
        package.Model.AddCharacterFromWorkspaceCommand.Execute(null);
        Assert.Equal(2, package.Model.Document.Content.Characters.Count);
        Assert.Equal(PackageItemOrigin.CharacterWorkspace, package.Model.Document.Content.Characters[^1].Origin);
    }

    [UiFact]
    public async Task EachCharacterDocumentHasOneEditorAndEditorsDoNotShareState()
    {
        using var kit = new ShellTestKit();
        string owl = kit.Write("owl.acs", Acs(OwlGuid)), fox = kit.Write("fox.acs", Acs(FoxGuid));
        Assert.True(await kit.Shell.OpenDocumentAsync(owl));
        Assert.True(await kit.Shell.OpenDocumentAsync(fox));
        Assert.Equal(2, kit.Shell.CharacterEditors.Count);
        Assert.True(await kit.Shell.OpenDocumentAsync(owl.ToUpperInvariant()));                          // already open: activated
        Assert.Equal(2, kit.Shell.CharacterEditors.Count);
        var (a, b) = (kit.Shell.CharacterEditors[0].Model, kit.Shell.CharacterEditors[1].Model);
        Assert.NotSame(a, b);
        Assert.True(AppShell.Shows(a, owl) && AppShell.Shows(b, fox));
        a.Zoom = 4; b.Zoom = 1;
        Assert.Equal((4, 1), (a.Zoom, b.Zoom));
        Assert.Equal([owl, fox], kit.Shell.Recent.Items.Select(r => r.Path));                         // reopening made owl the most recent

        // the Script editor reads the active Character editor; closing it moves to the other one
        var scripts = kit.Shell.ShowScriptEditor();
        kit.Shell.CharacterEditors[1].Close();
        await Until(() => kit.Shell.CharacterEditors.Count == 1);
        Assert.Same(kit.Shell.CharacterEditors[0], kit.Shell.ActiveCharacterEditor);
        Assert.Equal("owl.acs", kit.Shell.ActiveCharacterEditor!.Model.ScriptCharacterName);
        Assert.Contains(scripts, kit.Shell.Windows);
    }

    [UiFact]
    public async Task TheScriptEditorOffersTheCharacterOfTheActiveCharacterEditor()
    {
        using var kit = new ShellTestKit();
        string owl = kit.Write("owl.acs", Acs(OwlGuid));
        Assert.True(await kit.Shell.OpenDocumentAsync(owl));
        string script = kit.Write("owl.charscript", "Version 1.0\r\n\r\nDim Owl As Character\r\n\r\nPublic Sub Main()\r\n    Set Owl = LoadCharacter(\"owl\")\r\n    Owl.Show\r\nEnd Sub\r\n");
        Assert.True(await kit.Shell.OpenDocumentAsync(script));
        var scripts = kit.Shell.ScriptEditor!.Model;
        scripts.Validate();
        var row = Assert.Single(scripts.Stage.Bindings.Rows, r => r.Identifier == "owl");
        Assert.Contains(row.Choices, c => c.Kind == ScriptCharacterSourceKind.EditableCharacter);
        Assert.Equal(ScriptCharacterSourceKind.EditableCharacter, row.Selected?.Kind);                     // bound automatically by name
        Assert.True(scripts.RunCommand.CanExecute(null), scripts.RunBlockedReason);
    }
}
