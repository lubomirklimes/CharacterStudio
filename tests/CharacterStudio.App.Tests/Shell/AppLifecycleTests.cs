using System.IO;
using System.Windows;
using Xunit;
using static CharacterStudio.App.Tests.PackageFixtures;

namespace CharacterStudio.App.Tests;

/// <summary>Startup, the Start window, returning to it, unsaved-change questions and application shutdown.</summary>
public sealed class AppLifecycleTests
{
    [UiFact]
    public async Task NormalStartupShowsOnlyTheStartWindow()
    {
        using var kit = new ShellTestKit();
        await kit.Shell.StartupAsync([]);
        var start = Assert.IsType<StartWindow>(Assert.Single(kit.Shell.Windows));
        Assert.Same(start, kit.Shell.Start);
        Assert.True(start.IsVisible);
        Assert.False(kit.Shell.Settings.Current.OpenLastOnStartup);                                     // off by default
    }

    [UiFact]
    public async Task OpenLastOnStartupReopensTheMostRecentDocumentOnlyWhenEnabled()
    {
        using var kit = new ShellTestKit(persistent: true);
        string script = kit.Write("last.charscript", ShellTestKit.Script);
        kit.Shell.Recent.Add(script);

        var disabled = kit.Create();
        await disabled.StartupAsync([]);
        Assert.IsType<StartWindow>(Assert.Single(disabled.Windows));
        Close(disabled);

        kit.Shell.Settings.Update(s => s with { OpenLastOnStartup = true });
        var enabled = kit.Create();
        Assert.True(enabled.Settings.Current.OpenLastOnStartup);                                         // persisted
        await enabled.StartupAsync([]);
        var editor = Assert.IsType<ScriptEditorWindow>(Assert.Single(enabled.Windows));
        Assert.Equal("last.charscript", editor.Model.ActiveDocument!.Title);
        Assert.Null(enabled.Start);
        Close(enabled);

        File.Delete(script);
        var missing = kit.Create();
        await missing.StartupAsync([]);
        Assert.IsType<StartWindow>(Assert.Single(missing.Windows));                                      // falls back to the Start window
        Assert.Contains(kit.Dialogs.Errors, e => e.Message.Contains("last.charscript") && e.Message.Contains("does not exist"));
        Close(missing);
    }

    [UiFact]
    public async Task CommandLineDocumentsOpenInTheirEditorsAndInvalidOnesFallBackToTheStartWindow()
    {
        using var kit = new ShellTestKit();
        string script = kit.Write("a.charscript", ShellTestKit.Script), acs = kit.Write("owl.acs", Acs(OwlGuid));
        await kit.Shell.StartupAsync([script, acs]);
        Assert.Null(kit.Shell.Start);
        Assert.NotNull(kit.Shell.ScriptEditor);
        var character = Assert.Single(kit.Shell.CharacterEditors);
        Assert.True(AppShell.Shows(character.Model, acs));

        var other = new ShellTestKit();
        try
        {
            await other.Shell.StartupAsync([other.Path("missing.acs"), other.Write("notes.txt", "x")]);
            Assert.IsType<StartWindow>(Assert.Single(other.Shell.Windows));
            Assert.Equal(2, other.Dialogs.Errors.Count);
            Assert.Empty(other.Shell.Recent.Items);                                                       // failed opens are not recent documents
        }
        finally { other.Dispose(); }
    }

    [UiFact]
    public async Task AFailedOpenAddsNothingToTheRecentListAndClosesTheEditorItCreated()
    {
        using var kit = new ShellTestKit();
        string broken = kit.Write("broken.acs", "not an ACS"), brokenPack = kit.Write("broken.charpack", "not a package");
        Assert.False(await kit.Shell.OpenDocumentAsync(broken));
        Assert.False(await kit.Shell.OpenDocumentAsync(brokenPack));
        Assert.Empty(kit.Shell.Windows);
        Assert.Empty(kit.Shell.Recent.Items);
        Assert.Equal(2, kit.Dialogs.Errors.Count);
        Assert.Equal(2, kit.LastWindowClosed);                                                            // outside startup, no window is left after each
    }

    [UiFact]
    public async Task TheStartWindowClosesAfterOpeningAnEditorAndEditorsReturnToIt()
    {
        using var kit = new ShellTestKit();
        var shell = kit.Shell;
        var start = shell.ShowStart();
        start.Model.OpenEditorCommand.Execute(EditorKind.Package);
        await start.Model.Pending;
        var package = Assert.IsType<PackageEditorWindow>(shell.PackageEditor);
        await PackageFixtures.Until(() => shell.Start is null);
        Assert.Equal(0, kit.LastWindowClosed);                                                            // the editor keeps the application running

        AppCommands.ShowStart.Execute(null, package);                                                     // Home button of an editor
        var again = Assert.IsType<StartWindow>(shell.Start);
        Assert.NotSame(start, again);
        Assert.Contains(package, shell.Windows);                                                          // the editor stays open

        again.Close();                                                                                    // closing Start while an editor is open
        Assert.Null(shell.Start);
        Assert.Equal(0, kit.LastWindowClosed);
        package.Close();
        await PackageFixtures.Until(() => shell.Windows.Count == 0);
        Assert.Equal(1, kit.LastWindowClosed);                                                            // the last window ends the application
    }

    [UiFact]
    public async Task EachEditorCardOpensItsDedicatedWindow()
    {
        using var kit = new ShellTestKit();
        var shell = kit.Shell;
        Assert.IsType<CharacterEditorWindow>(shell.ShowEditor(EditorKind.Character));
        var script = Assert.IsType<ScriptEditorWindow>(shell.ShowEditor(EditorKind.Script));
        Assert.Single(script.Model.Documents);                                                            // a new script from the template
        Assert.IsType<PackageEditorWindow>(shell.ShowEditor(EditorKind.Package));
        Assert.Same(shell.CharacterEditors.Single(), shell.ShowEditor(EditorKind.Character));            // activated, not duplicated
        Assert.Same(script, shell.ShowEditor(EditorKind.Script));
        Assert.Single(script.Model.Documents);
        Assert.Equal(3, shell.Windows.Count);
        await Task.CompletedTask;
    }

    [UiFact]
    public async Task NewAndOpenQuickActionsRouteToTheRightEditor()
    {
        using var kit = new ShellTestKit();
        var shell = kit.Shell;
        Assert.True(await shell.NewDocumentAsync(EditorKind.Script));
        Assert.True(await shell.NewDocumentAsync(EditorKind.Script));
        Assert.Equal(2, shell.ScriptEditor!.Model.Documents.Count);
        Assert.True(await shell.NewDocumentAsync(EditorKind.Package));
        Assert.True(shell.PackageEditor!.Model.HasDocument);
        Assert.Empty(shell.CharacterEditors);

        string acs = kit.Write("owl.acs", Acs(OwlGuid));
        kit.Dialogs.NextDocument = acs;
        Assert.True(await shell.PickAndOpenAsync(shell.Start));
        Assert.True(AppShell.Shows(Assert.Single(shell.CharacterEditors).Model, acs));
        Assert.False(await shell.PickAndOpenAsync(null));                                                 // cancelled
    }

    [UiFact]
    public async Task UnsavedChangesAreAskedAboutAndCancelKeepsTheEditorOpen()
    {
        using var kit = new ShellTestKit();
        var shell = kit.Shell;
        var editor = shell.ShowScriptEditor();
        var document = editor.Model.New(ScriptExamples.Template);
        document.Text += "\r\n' edited";
        int asked = 0;
        editor.Model.UnsavedPrompt = _ => { asked++; return Task.FromResult(UnsavedChoice.Cancel); };
        editor.Close();
        await PackageFixtures.Until(() => asked == 1);
        await Task.Delay(50);
        Assert.Contains(editor, shell.Windows);
        Assert.True(editor.IsVisible);
        Assert.Contains(document, editor.Model.Documents);

        editor.Model.UnsavedPrompt = _ => { asked++; return Task.FromResult(UnsavedChoice.Discard); };
        editor.Close();
        await PackageFixtures.Until(() => !shell.Windows.Contains(editor));
        Assert.Equal(2, asked);
        Assert.Null(shell.ScriptEditor);
    }

    [UiFact]
    public async Task AStartupDocumentThatCannotBeOpenedFallsBackToTheStartWindowWithoutEndingTheApplication()
    {
        using var kit = new ShellTestKit();
        string broken = kit.Write("broken.acs", "not an ACS"), script = kit.Write("ok.charscript", ShellTestKit.Script);
        await kit.Shell.StartupAsync([broken]);
        Assert.IsType<StartWindow>(Assert.Single(kit.Shell.Windows));
        Assert.Equal(0, kit.LastWindowClosed);
        Assert.Contains(kit.Dialogs.Errors, e => e.Message.Contains("broken.acs"));
        Close(kit.Shell);

        var second = kit.Create(persistent: false);
        await second.StartupAsync([broken, script]);                                                      // the valid document still opens
        Assert.IsType<ScriptEditorWindow>(Assert.Single(second.Windows));
        Assert.Equal(1, kit.LastWindowClosed);                                                            // only the first shell's Close above
        Close(second);
    }

    [UiFact]
    public async Task OpenLastWithADamagedDocumentShowsTheStartWindowAndTheReason()
    {
        using var kit = new ShellTestKit(persistent: true);
        string broken = kit.Write("damaged.charpack", "not a package");
        kit.Shell.Recent.Add(broken);
        kit.Shell.Settings.Update(s => s with { OpenLastOnStartup = true });
        var shell = kit.Create();
        await shell.StartupAsync([]);
        Assert.IsType<StartWindow>(Assert.Single(shell.Windows));
        Assert.Equal(0, kit.LastWindowClosed);
        var error = Assert.Single(kit.Dialogs.Errors);
        Assert.Contains("damaged.charpack", error.Message);
        Assert.Contains(shell.LastOpenError!, error.Message);
        Close(shell);
    }

    static void Close(AppShell shell) { foreach (var w in shell.Windows.ToArray()) w.Close(); }
}
