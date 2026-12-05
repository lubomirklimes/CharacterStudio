using System.IO;
using System.Windows;
using System.Windows.Controls;
using CharacterRuntime.Script;
using Xunit;

namespace CharacterStudio.App.Tests;

/// <summary>The Script workspace as the application wires it: documents and the unsaved-changes rules, a debug run of the active document
/// on the workspace stage (read-only text, execution marker, completion), closing a document or the workspace during a run, settings, the
/// bundled examples, and the Character | Script switch of the main window.</summary>
public sealed class ScriptingWorkspaceTests
{
    const string Script = """
        Version 1.0
        Dim Guide As Character

        Public Sub Main()
            Set Guide = LoadCharacter("baseline")
            Guide.Show
            Guide.Play "Wave"
            Guide.Hide
        End Sub
        """;

    static ScriptWorkspaceViewModel NewWorkspace(out ManualFrameSource frames, ScriptSettingsStore? settings = null)
    {
        frames = new ManualFrameSource();
        return new ScriptWorkspaceViewModel(settings ?? new ScriptSettingsStore(null), frames, StageTestSupport.Options());
    }

    [UiFact]
    public async Task DocumentsOpenSaveAndCloseOnlyAfterTheUnsavedChangesQuestion()
    {
        using var folder = new StageTestSupport.TempFolder();
        string path = folder.Write("guide.charscript", System.Text.Encoding.UTF8.GetBytes(Script));
        var settings = new ScriptSettingsStore(Path.Combine(folder.Root, "script-workspace.json"));
        using var workspace = NewWorkspace(out _, settings);
        var opened = workspace.Open(path)!;
        Assert.Same(opened, workspace.ActiveDocument);
        Assert.Same(opened, workspace.Open(path));                                   // opening it again activates the open document
        Assert.Equal([Path.GetFullPath(path)], settings.Current.RecentScripts);
        Assert.Contains("Main", workspace.Entries);
        var second = workspace.New(ScriptExamples.Template);
        Assert.Equal(2, workspace.Documents.Count);
        Assert.Same(second, workspace.ActiveDocument);

        workspace.ActiveDocument = opened;
        opened.Text += "' edited\r\n";
        Assert.True(opened.IsModified);
        Assert.EndsWith("*", workspace.Title);
        var answers = new Queue<UnsavedChoice>([UnsavedChoice.Cancel, UnsavedChoice.Discard]);
        workspace.UnsavedPrompt = _ => Task.FromResult(answers.Dequeue());
        Assert.False(await workspace.CloseAsync(opened));                           // Cancel keeps it open, unchanged
        Assert.Contains(opened, workspace.Documents);
        Assert.True(opened.IsModified);
        Assert.True(await workspace.CloseAsync(opened));                            // Discard closes it; the file is untouched
        Assert.DoesNotContain(opened, workspace.Documents);
        Assert.Equal(Script, File.ReadAllText(path));

        workspace.PickSavePath = _ => Path.Combine(folder.Root, "new.charscript");
        second.Text += "' more\r\n";
        Assert.True(workspace.Save(second));                                          // untitled: Save asks for a file
        Assert.False(second.IsModified);
        Assert.True(File.Exists(Path.Combine(folder.Root, "new.charscript")));
        Assert.Equal(Path.Combine(folder.Root, "new.charscript"), settings.Current.RecentScripts[0]);
        Assert.True(await workspace.RequestCloseAsync());
    }

    [UiFact]
    public void DebugRunOfTheActiveDocumentIsReadOnlyMarksTheStatementAndCompletes()
    {
        using var folder = new StageTestSupport.TempFolder();
        using var workspace = NewWorkspace(out var frames);
        Assert.True(workspace.Stage.Bindings.AddAcsFile(folder.Acs("baseline.acs"), out var error), error);
        var document = workspace.New(new ScriptExample("Guide", "guide.charscript", Script));
        Assert.True(workspace.Validate()!.IsValid, string.Join("; ", workspace.Diagnostics.Select(d => d.Code)));
        Assert.True(workspace.RunCommand.CanExecute(null));

        workspace.ToggleBreakpoint(7);                                                  // Guide.Play "Wave"
        workspace.DebugCommand.Execute(null);
        Assert.True(workspace.Session.IsActive);
        Assert.True(workspace.Editor.IsReadOnly);
        Assert.True(workspace.IsReadOnlyBecauseRunning);
        Assert.False(workspace.RunCommand.CanExecute(null));
        StageTestSupport.Pump(frames, () => workspace.Session.IsSuspended);
        Assert.Equal(7, workspace.Session.CurrentLine);
        Assert.Equal(7, workspace.Editor.ExecutionMarker!.Value.StartLine);
        Assert.Contains(workspace.Stage.AgentHost.Agents, a => a.Visibility == CharacterRuntime.Core.AgentVisibility.Visible);           // Show ran before the breakpoint
        double frozen = workspace.Stage.LogicalTimeMs;
        frames.Tick(16, 20);
        Assert.Equal(frozen, workspace.Stage.LogicalTimeMs);                            // suspended: logical time does not move

        workspace.DebugCommand.Execute(null);                                           // F5 continues
        Assert.Null(workspace.Editor.ExecutionMarker);
        StageTestSupport.Pump(frames, () => !workspace.Session.IsActive);
        Assert.Equal(ScriptSessionState.Completed, workspace.Session.State);
        Assert.False(workspace.Editor.IsReadOnly);
        Assert.Empty(workspace.Stage.AgentHost.Agents);                                 // the script-owned character was unloaded
        Assert.Same(document, workspace.ActiveDocument);
    }

    [UiFact]
    public async Task ClosingTheRunningDocumentOrTheWorkspaceStopsTheRunAndReleasesItsCharacters()
    {
        using var folder = new StageTestSupport.TempFolder();
        using var workspace = NewWorkspace(out var frames);
        Assert.True(workspace.Stage.Bindings.AddAcsFile(folder.Acs("baseline.acs"), out _));
        var document = workspace.New(new ScriptExample("Guide", "guide.charscript", Script.Replace("Guide.Hide", "Sleep 100000")));
        workspace.Validate();
        workspace.RunCommand.Execute(null);
        StageTestSupport.Pump(frames, () => workspace.Stage.AgentHost.Agents.Any(a => a.Visibility == CharacterRuntime.Core.AgentVisibility.Visible));
        Assert.True(await workspace.CloseAsync(document));
        Assert.False(workspace.Session.IsActive);
        Assert.Equal(ScriptSessionState.Cancelled, workspace.Session.State);
        Assert.Empty(workspace.Stage.AgentHost.Agents);

        var again = workspace.New(new ScriptExample("Guide", "guide.charscript", Script.Replace("Guide.Hide", "Sleep 100000")));
        workspace.Validate();
        workspace.RunCommand.Execute(null);
        StageTestSupport.Pump(frames, () => workspace.Stage.AgentHost.Agents.Any(a => a.Visibility == CharacterRuntime.Core.AgentVisibility.Visible));
        Assert.True(await workspace.RequestCloseAsync());                               // application closing: nothing unsaved, run stopped
        Assert.False(workspace.Session.IsActive);
        Assert.Empty(workspace.Stage.AgentHost.Agents);
        Assert.Contains(again, workspace.Documents);
    }

    [UiFact]
    public void RepeatedRunsAndDisposalLeaveNoCharactersOrClockSubscriptions()
    {
        using var folder = new StageTestSupport.TempFolder();
        var workspace = NewWorkspace(out var frames);
        Assert.True(workspace.Stage.Bindings.AddAcsFile(folder.Acs("baseline.acs"), out _));
        workspace.New(new ScriptExample("Guide", "guide.charscript", Script));
        workspace.Validate();
        for (int run = 0; run < 5; run++)
        {
            workspace.RunCommand.Execute(null);
            Assert.True(workspace.Session.IsActive, workspace.Status);
            StageTestSupport.Pump(frames, () => !workspace.Session.IsActive);
            Assert.Empty(workspace.Stage.AgentHost.Agents);
            Assert.Empty(workspace.Stage.ScriptHost.Instances);
        }
        workspace.Dispose();
        Assert.False(frames.HasSubscribers);
    }

    [UiFact]
    public void CompletionOffersTheBoundCharactersAnimationsOnly()
    {
        using var folder = new StageTestSupport.TempFolder();
        using var workspace = NewWorkspace(out _);
        Assert.True(workspace.Stage.Bindings.AddAcsFile(folder.Acs("baseline.acs"), out _));
        workspace.New(new ScriptExample("Guide", "guide.charscript", Script));
        var analysis = workspace.Validate()!;
        string text = analysis.Text;
        int offset = text.IndexOf("\"Wave\"", StringComparison.Ordinal) + 1;
        var result = ScriptCompletion.Complete(text, offset, analysis.Tree, workspace.Stage.Bindings.CompletionContext());
        Assert.Contains(result.Items, i => i.Label == "Wave");
        Assert.Contains(result.Items, i => i.Label == "Greet");
        string other = text.Replace("\"baseline\"", "\"stranger\"");                   // same length: the offset stays inside "Wave"
        var unbound = ScriptCompletion.Complete(other, offset, CharacterScript.Parse(other).Tree, workspace.Stage.Bindings.CompletionContext());
        Assert.DoesNotContain(unbound.Items, i => i.Label == "Wave");
    }

    [Fact]
    public void SettingsRoundTripAndOutOfRangeValuesFallBackToDefaults()
    {
        string file = Path.Combine(Path.GetTempPath(), "characterstudio-script-settings-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var store = new ScriptSettingsStore(file);
            store.Update(s => s with { FontSize = 17, TabWidth = 2, Workspace = "Script", LeftPanelWidth = 300 });
            store.Remember(@"C:\scripts\a.charscript"); store.Remember(@"C:\scripts\b.charscript"); store.Remember(@"C:\scripts\A.charscript");
            var read = new ScriptSettingsStore(file).Current;
            Assert.Equal((17d, 2, "Script", 300d), (read.FontSize, read.TabWidth, read.Workspace, read.LeftPanelWidth));
            Assert.Equal([@"C:\scripts\A.charscript", @"C:\scripts\b.charscript"], read.RecentScripts);
            File.WriteAllText(file, """{"FontSize": 900, "TabWidth": 0, "Workspace": "Other", "BottomPanelHeight": -5}""");
            var normalized = new ScriptSettingsStore(file).Current;
            Assert.Equal((ScriptSettings.MaxFontSize, 4, "Character", 90d), (normalized.FontSize, normalized.TabWidth, normalized.Workspace, normalized.BottomPanelHeight));
            File.WriteAllText(file, "{ damaged");
            Assert.Equal(new ScriptSettings().FontSize, new ScriptSettingsStore(file).Current.FontSize);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void BundledExamplesParseAndDeclareMain()
    {
        Assert.True(ScriptExamples.Bundled.Count >= 5);
        foreach (var example in ScriptExamples.Bundled.Append(ScriptExamples.Template))
        {
            var parsed = CharacterScript.Parse(example.Text);
            Assert.True(parsed.Success, example.FileName + ": " + string.Join("; ", parsed.Diagnostics.Select(d => d.ToString())));
            Assert.Contains(CharacterScript.Inspect(parsed.Tree!).Entries, e => e.Name == "Main");
            Assert.Empty(CharacterScript.Inspect(parsed.Tree!).HostObjects);                  // runnable with character bindings alone
        }
    }

    [UiFact]
    public async Task MainWindowSwitchesWorkspacesAndOpensScriptsInTheScriptWorkspace()
    {
        using var folder = new StageTestSupport.TempFolder();
        string path = folder.Write("guide.charscript", System.Text.Encoding.UTF8.GetBytes(Script));
        var window = new MainWindow();
        try
        {
            var grid = (Grid)window.FindName("WorkspaceGrid");
            var host = (ContentControl)window.FindName("ScriptWorkspaceHost");
            var characterCommands = (FrameworkElement)window.FindName("CharacterCommands");
            Assert.Equal(Visibility.Visible, grid.Visibility);
            Assert.Equal(Visibility.Collapsed, host.Visibility);
            Assert.Null(host.Content);                                                       // created when first shown

            await window.OpenPathAsync(path);
            Assert.True(window.IsScriptWorkspace);
            Assert.Equal(Visibility.Collapsed, grid.Visibility);
            Assert.Equal(Visibility.Collapsed, characterCommands.Visibility);
            Assert.IsType<ScriptWorkspaceView>(host.Content);
            Assert.Equal("guide.charscript", window.Scripts.ActiveDocument!.Title);

            ((System.Windows.Controls.Primitives.ToggleButton)window.FindName("CharacterWorkspaceToggle")).IsChecked = true;
            Assert.Equal(Visibility.Visible, grid.Visibility);
            Assert.Equal(Visibility.Visible, characterCommands.Visibility);
            Assert.Equal(Visibility.Collapsed, host.Visibility);
            Assert.Single(window.Scripts.Documents, d => d.Title == "guide.charscript");      // the script stays open
        }
        finally { window.Close(); }
    }
}
