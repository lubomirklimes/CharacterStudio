using System.IO;
using CharacterStudio.Core.Packaging;
using Xunit;
using static CharacterStudio.App.Tests.PackageFixtures;

namespace CharacterStudio.App.Tests;

/// <summary>Documents open in their dedicated editor windows (formerly the Character / Script / Package workspace switch of one window).</summary>
public sealed class EditorRoutingTests
{
    [UiFact]
    public async Task OpeningACharpackShowsThePackageEditorAndItsScriptOpensInTheScriptEditor()
    {
        using var kit = new ShellTestKit(persistent: true);
        var content = PackageContent.New("org.example.window", "Window") with
        {
            Characters = [new PackageCharacter { Id = "owl", Bytes = Acs(OwlGuid) }],
            Scripts = [new PackageScript { Id = "intro", Bytes = Utf8(ShellTestKit.Script) }],
        };
        string path = kit.Write("window.charpack", CharacterPackBuilder.Build(content).Bytes);
        var shell = kit.Shell;

        Assert.True(await shell.OpenDocumentAsync(path));
        var packages = Assert.IsType<PackageEditorWindow>(shell.PackageEditor);
        Assert.IsType<PackageWorkspaceView>(packages.Workspace);
        Assert.Contains("window.charpack", packages.Title);
        Assert.Equal(Path.GetFullPath(path), packages.Model.Document!.FilePath);
        Assert.Null(shell.ScriptEditor);                                              // opening a package neither runs nor opens a script
        Assert.Empty(shell.CharacterEditors);
        Assert.Contains(Path.GetFullPath(path), shell.ScriptSettings.Current.RecentPackages);
        Assert.Equal(Path.GetFullPath(path), shell.Recent.Items[0].Path);
        Assert.Equal(DocumentKind.Package, shell.Recent.Items[0].Kind);

        // opening the package again activates the same editor
        Assert.True(await shell.OpenDocumentAsync(path.ToUpperInvariant()));
        Assert.Same(packages, shell.PackageEditor);

        // a package script opens in the Script editor (created on demand)
        packages.Model.OpenScript(packages.Model.Document.Content.Scripts.Single());
        var scripts = Assert.IsType<ScriptEditorWindow>(shell.ScriptEditor);
        Assert.True(scripts.Model.ActiveDocument!.IsEmbedded);
        Assert.False(scripts.Model.Session.IsActive);
    }

    [UiFact]
    public async Task ScriptsOpenInTheScriptEditorWhichKeepsSeveralDocuments()
    {
        using var kit = new ShellTestKit();
        string first = kit.Write("guide.charscript", ShellTestKit.Script), second = kit.Write("other.charscript", ShellTestKit.Script);
        var shell = kit.Shell;
        Assert.True(await shell.OpenDocumentAsync(first));
        var editor = Assert.IsType<ScriptEditorWindow>(shell.ScriptEditor);
        Assert.IsType<ScriptWorkspaceView>(editor.Workspace);
        Assert.Equal("guide.charscript", editor.Model.ActiveDocument!.Title);
        Assert.Empty(shell.CharacterEditors);
        Assert.Null(shell.PackageEditor);

        Assert.True(await shell.OpenDocumentAsync(second));
        Assert.Same(editor, shell.ScriptEditor);
        Assert.Equal(["guide.charscript", "other.charscript"], editor.Model.Documents.Select(d => d.Title));
        Assert.True(await shell.OpenDocumentAsync(first));                              // already open: activated, not duplicated
        Assert.Equal(2, editor.Model.Documents.Count);
        Assert.Equal("guide.charscript", editor.Model.ActiveDocument!.Title);
        Assert.Equal([Path.GetFullPath(first), Path.GetFullPath(second)], shell.Recent.Items.Select(r => r.Path).Order());
    }

    [UiFact]
    public async Task AnotherKindOfDocumentChosenInAnEditorsOpenDialogOpensInItsOwnEditor()
    {
        using var kit = new ShellTestKit();
        var shell = kit.Shell;
        string package = kit.Write("demo.charpack", CharacterPackBuilder.Build(PackageContent.New("org.example.route", "Route") with { Characters = [new PackageCharacter { Id = "owl", Bytes = Acs(OwlGuid) }] }).Bytes);
        string script = kit.Write("intro.charscript", ShellTestKit.Script);
        var scripts = shell.ShowScriptEditor();
        scripts.Model.PickOpenPath = () => package;
        scripts.Model.OpenCommand.Execute(null);
        await Until(() => shell.PackageEditor?.Model.HasDocument == true);
        Assert.Empty(scripts.Model.Documents);                                                          // never opened as a script
        var packages = shell.PackageEditor!;
        packages.Model.PickOpenPath = () => script;
        packages.Model.OpenCommand.Execute(null);
        await Until(() => scripts.Model.Documents.Count == 1);
        Assert.Equal("intro.charscript", scripts.Model.ActiveDocument!.Title);
        Assert.Equal(Path.GetFullPath(package), packages.Model.Document!.FilePath);                   // the package stays open
    }
}
