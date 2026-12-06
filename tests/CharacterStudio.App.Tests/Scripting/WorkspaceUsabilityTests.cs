using System.IO;
using System.Windows.Controls;
using System.Windows.Input;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;
using CharacterRuntime.Script;
using Xunit;
using static CharacterStudio.App.Tests.StageTestSupport;

namespace CharacterStudio.App.Tests;

/// <summary>Usability rules of the Script workspace: the entry selector offers only entries that run without arguments, the validation
/// status follows the current diagnostics, Restart repeats the last snapshot or says why it cannot, the Events list separates runs, a
/// standalone script keeps its bindings across package scripts, the empty script is minimal, the persisted font size matches the editor's
/// zoom range, the code's context menu, Run's enablement and its reason agree, and rows announce meaningful names.</summary>
public sealed class ScriptingWorkspaceUsabilityTests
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
        return new ScriptWorkspaceViewModel(settings ?? new ScriptSettingsStore(null), frames, Options());
    }

    // ───────────────────────── V6: empty script ─────────────────────────

    [UiFact]
    public void EmptyScriptIsMinimalValidAndRunnableWithoutCharacters()
    {
        string text = ScriptExamples.Template.Text;
        Assert.StartsWith("Version 1.0", text);
        Assert.DoesNotContain("Character", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Speak", text, StringComparison.Ordinal);
        Assert.Equal("Empty script", ScriptExamples.Template.Title);

        using var workspace = NewWorkspace(out var frames);
        var document = workspace.New(ScriptExamples.Template);
        Assert.True(workspace.Validate()!.IsValid, workspace.Status);
        Assert.Empty(workspace.Diagnostics);
        Assert.Empty(workspace.Stage.Bindings.Rows);                         // nothing to bind
        Assert.Equal(["Main"], workspace.Entries);
        Assert.True(workspace.RunCommand.CanExecute(null), workspace.RunBlockedReason);
        workspace.RunCommand.Execute(null);
        Pump(frames, () => !workspace.Session.IsActive);
        Assert.Equal(ScriptSessionState.Completed, workspace.Session.State);
        Assert.Same(document, workspace.ActiveDocument);
    }

    // ───────────────────────── C-9: font size range ─────────────────────────

    [Fact]
    public void PersistedFontSizeKeepsTheWholeEditorZoomRange()
    {
        Assert.Equal((ScriptEditor.MinimumFontSize, ScriptEditor.MaximumFontSize), (ScriptSettings.MinFontSize, ScriptSettings.MaxFontSize));
        string file = Path.Combine(Path.GetTempPath(), "characterstudio-script-font-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            foreach (double size in new[] { ScriptEditor.MinimumFontSize, ScriptEditor.MaximumFontSize, 7, 40 })
            {
                new ScriptSettingsStore(file).Update(s => s with { FontSize = size });
                Assert.Equal(size, new ScriptSettingsStore(file).Current.FontSize);     // as after a restart of the application
            }
            File.WriteAllText(file, """{"FontSize": 2}""");
            Assert.Equal(ScriptEditor.MinimumFontSize, new ScriptSettingsStore(file).Current.FontSize);
        }
        finally { File.Delete(file); }
    }

    // ───────────────────────── C-2: entries ─────────────────────────

    [UiFact]
    public void EntriesThatNeedArgumentsAreNotOfferedAndOptionalParametersRun()
    {
        const string text = """
            Version 1.0
            Dim Last As Long
            Public Sub Main()
                Last = 1
            End Sub
            Public Sub Greet(ByVal Name As String)
                Last = 2
            End Sub
            Public Sub Repeat(Optional ByVal Times As Long = 3)
                Last = Times
            End Sub
            """;
        using var workspace = NewWorkspace(out var frames);
        workspace.New(new ScriptExample("Entries", "entries.charscript", text));
        Assert.True(workspace.Validate()!.IsValid, workspace.Status);
        Assert.Equal(["Main", "Repeat"], workspace.Entries);
        Assert.Equal(["Greet"], workspace.EntriesNeedingArguments);
        Assert.Contains("Greet", workspace.EntryTip, StringComparison.Ordinal);
        Assert.Contains("cannot pass", workspace.EntryTip, StringComparison.Ordinal);

        workspace.SelectedEntry = "Repeat";                                   // an Optional parameter takes its default
        workspace.RunCommand.Execute(null);
        Assert.True(workspace.Session.IsActive || workspace.Session.State == ScriptSessionState.Completed, workspace.Status);
        Pump(frames, () => !workspace.Session.IsActive);
        Assert.Equal(ScriptSessionState.Completed, workspace.Session.State);
    }

    [UiFact]
    public void AScriptWhoseEntriesAllNeedArgumentsCannotRunAndSaysWhy()
    {
        using var workspace = NewWorkspace(out _);
        workspace.New(new ScriptExample("Args", "args.charscript", "Version 1.0\r\n\r\nPublic Sub Greet(ByVal Name As String)\r\nEnd Sub\r\n"));
        Assert.True(workspace.Validate()!.IsValid, workspace.Status);
        Assert.Empty(workspace.Entries);
        Assert.Null(workspace.SelectedEntry);
        Assert.False(workspace.RunCommand.CanExecute(null));
        Assert.False(workspace.DebugCommand.CanExecute(null));
        Assert.Contains("cannot pass entry arguments (Greet)", workspace.RunBlockedReason, StringComparison.Ordinal);
    }

    // ───────────────────────── V3: validation status ─────────────────────────

    [UiFact]
    public async Task TheValidationStatusFollowsTheDiagnosticsAfterBinding()
    {
        using var folder = new TempFolder();
        using var workspace = NewWorkspace(out _);
        workspace.Analyzer.Debounce = TimeSpan.Zero;
        workspace.New(new ScriptExample("Guide", "guide.charscript", Script));
        workspace.Validate();
        Assert.StartsWith("Not valid: ", workspace.Status);
        Assert.Contains(workspace.Diagnostics, d => d.IsError);

        Assert.True(workspace.Stage.Bindings.AddAcsFile(folder.Acs("baseline.acs"), out var error), error);   // binds "baseline" automatically
        await PackageFixtures.Until(() => !workspace.Diagnostics.Any(d => d.IsError));
        Assert.StartsWith("Valid (", workspace.Status);                       // no stale "Not valid: 1 error"

        // an edit that breaks the script updates the shown result as well
        workspace.ActiveDocument!.Text = workspace.ActiveDocument.Text.Replace("\"Wave\"", "\"Nope\"", StringComparison.Ordinal);
        await PackageFixtures.Until(() => workspace.Status.StartsWith("Not valid: ", StringComparison.Ordinal));

        // another status message is never replaced by an analysis
        workspace.Status = "Saved somewhere";
        workspace.ActiveDocument.Text = Script;
        await PackageFixtures.Until(() => !workspace.Diagnostics.Any(d => d.IsError));
        Assert.Equal("Saved somewhere", workspace.Status);
    }

    // ───────────────────────── App. B §4 #8: Run's enablement and reason ─────────────────────────

    [UiFact]
    public void RunIsDisabledWhenTheBindingsCannotRunAndTheReasonSaysSo()
    {
        using var folder = new TempFolder();
        using var workspace = NewWorkspace(out _);
        Assert.True(workspace.Stage.Bindings.AddAcsFile(folder.Acs("baseline.acs"), out _));
        workspace.New(new ScriptExample("Guide", "guide.charscript", Script));
        Assert.True(workspace.Validate()!.IsValid, workspace.Status);
        Assert.True(workspace.RunCommand.CanExecute(null), workspace.RunBlockedReason);
        Assert.Equal("", workspace.RunBlockedReason);

        // the binding is removed: before the next analysis Run is disabled with the binding problem (never enabled and then refused)
        workspace.Analyzer.Debounce = TimeSpan.FromHours(1);
        workspace.Stage.Bindings.RemoveCharacter(workspace.Stage.Bindings.Characters.Single());
        Assert.False(workspace.RunCommand.CanExecute(null));
        Assert.False(workspace.DebugCommand.CanExecute(null));
        Assert.Contains("LoadCharacter \"baseline\" is not bound", workspace.RunBlockedReason, StringComparison.Ordinal);

        // the analysis reports it as an error of the script
        workspace.Validate();
        Assert.False(workspace.RunCommand.CanExecute(null));
        Assert.Equal("The script has errors (see Diagnostics).", workspace.RunBlockedReason);
    }

    // ───────────────────────── C-3: Restart ─────────────────────────

    [UiFact]
    public void RestartRunsTheSameSnapshotAndSaysSoOrSaysWhyItIsRefused()
    {
        using var folder = new TempFolder();
        using var workspace = NewWorkspace(out var frames);
        Assert.True(workspace.Stage.Bindings.AddAcsFile(folder.Acs("baseline.acs"), out _));
        var document = workspace.New(new ScriptExample("Guide", "guide.charscript", Script.Replace("Guide.Hide", "Sleep 100000", StringComparison.Ordinal)));
        workspace.Validate();
        workspace.RunCommand.Execute(null);
        Assert.True(workspace.Session.IsActive, workspace.Status);
        var snapshot = workspace.Session.Snapshot;

        workspace.Session.RestartCommand.Execute(null);                       // while running: the same snapshot again
        Assert.True(workspace.Session.IsActive);
        Assert.Same(snapshot, workspace.Session.Snapshot);
        Assert.StartsWith("Restarted Main of guide.charscript (same snapshot", workspace.Status);
        Assert.Contains(workspace.Session.Events.All, e => e.IsRunStart && e.Text.Contains("Restart (same snapshot)", StringComparison.Ordinal));

        workspace.Session.Stop();
        Assert.False(workspace.Session.IsActive);
        document.Text += "\r\n' edited\r\n";                                  // the text no longer matches the snapshot
        Assert.True(workspace.Session.RestartCommand.CanExecute(null));
        int instances = workspace.Stage.ScriptHost.Instances.Count;
        workspace.Session.RestartCommand.Execute(null);
        Assert.False(workspace.Session.IsActive);                             // the outdated snapshot is not run
        Assert.Equal(instances, workspace.Stage.ScriptHost.Instances.Count);
        Assert.StartsWith("Restart refused: the script text changed since the last run", workspace.Status);
        Assert.Contains("Run (Ctrl+F5) or Debug (F5)", workspace.Status, StringComparison.Ordinal);
        var refused = workspace.Session.Events.All.Last();
        Assert.Equal(("session-refused", true), (refused.Kind, refused.IsError));
        Assert.StartsWith("Restart refused: ", workspace.Session.LastRefusal);

        workspace.Validate();                                                 // a fresh Run runs the current text
        workspace.RunCommand.Execute(null);
        Assert.True(workspace.Session.IsActive, workspace.Status);
        Assert.Equal(document.Text, workspace.Session.SnapshotText);
        Assert.StartsWith("Running Main of guide.charscript", workspace.Status);
        workspace.Session.Stop();
        frames.Tick(16);
    }

    // ───────────────────────── V2: runs in the Events list ─────────────────────────

    [UiFact]
    public void EachRunStartsWithANumberedRowThatEveryFilterShows()
    {
        using var folder = new TempFolder();
        using var workspace = NewWorkspace(out var frames);
        Assert.True(workspace.Stage.Bindings.AddAcsFile(folder.Acs("baseline.acs"), out _));
        workspace.New(new ScriptExample("Guide", "guide.charscript", Script));
        workspace.Validate();
        var log = workspace.Session.Events;
        for (int run = 1; run <= 3; run++)
        {
            (run == 2 ? workspace.DebugCommand : workspace.RunCommand).Execute(null);
            Pump(frames, () => !workspace.Session.IsActive);
            Assert.Equal(run, log.CurrentRun);
        }
        var starts = log.All.Where(e => e.IsRunStart).ToList();
        Assert.Equal([1, 2, 3], starts.Select(e => e.Run));
        Assert.Equal(["Run 1: Running Main", "Run 2: Debugging Main", "Run 3: Running Main"], starts.Select(e => e.Text[..e.Text.IndexOf(" of ", StringComparison.Ordinal)]));
        Assert.All(starts, e => Assert.Equal("Run " + e.Run, e.Origin));
        Assert.All(log.All, e => Assert.InRange(e.Run, 1, 3));
        Assert.Equal(3, log.All.Count(e => e.Kind == "script-started"));

        // the separators stay when lifecycle rows are hidden; the latest run alone on request; the history is kept
        log.ShowLifecycle = false;
        Assert.Equal(3, log.Items.Count(e => e.IsRunStart));
        Assert.DoesNotContain(log.Items, e => e.Kind == "script-started");
        log.ShowLifecycle = true;
        log.ShowLatestRunOnly = true;
        Assert.All(log.Items, e => Assert.Equal(3, e.Run));
        Assert.Equal($"{log.Items.Count} of {log.Count} events shown", log.Summary);   // the counter says the list is narrowed
        Assert.Equal(starts[2], log.Items[0]);
        workspace.RunCommand.Execute(null);                                   // a new run replaces the list with its own rows
        Assert.All(log.Items, e => Assert.Equal(4, e.Run));
        Pump(frames, () => !workspace.Session.IsActive);
        log.ShowLatestRunOnly = false;
        Assert.Equal(4, log.Items.Count(e => e.IsRunStart));
    }

    [Fact]
    public void RunNumbersAreKeptAcrossClearAndDroppedRows()
    {
        var log = new ScriptEventLog(capacity: 3);
        log.AddNote(0, ScriptEventCategory.Runtime, "before", "before any run");
        Assert.Equal(0, log.All.Single().Run);
        Assert.Equal(1, log.BeginRun());
        log.AddRunStart(1, "session-started", "Run 1");
        for (int k = 0; k < 3; k++) log.AddNote(2 + k, ScriptEventCategory.Debugger, "step", "s" + k);
        Assert.DoesNotContain(log.All, e => e.IsRunStart);                    // the bounded log dropped the oldest rows, separator included
        log.Clear();
        Assert.Equal(2, log.BeginRun());
        Assert.True(log.AddRunStart(9, "session-started", "Run 2").IsRunStart);
        Assert.Equal(2, log.Items.Single().Run);
    }

    [UiFact]
    public void TheEventsListFollowsANewRun()
    {
        var log = new ScriptEventLog();
        var panels = new ScriptDebugPanelsView();
        var window = new System.Windows.Window { Content = panels, Width = 600, Height = 300, Left = -4000, Top = -4000, ShowActivated = false, ShowInTaskbar = false };
        using var host = new DebuggerTestHost();
        using var session = new ScriptDebugSession(host, log);
        panels.DataContext = session;
        try
        {
            window.Show();
            panels.ShowTab("Events");
            for (int k = 0; k < 200; k++) log.AddNote(k, ScriptEventCategory.Debugger, "step", "s" + k);
            window.UpdateLayout(); Flush();                                   // the list followed the new rows
            var grid = (DataGrid)panels.FindName("EventGrid");
            var viewer = Descendant<ScrollViewer>(grid)!;
            viewer.ScrollToTop(); window.UpdateLayout(); Flush();
            Assert.False(panels.FollowsLatestEvents);                         // reading older events
            log.BeginRun();
            log.AddRunStart(300, "session-started", "Run 1: Running Main of x.charscript");
            window.UpdateLayout(); Flush();
            Assert.True(panels.FollowsLatestEvents);                          // a new run brings the newest rows into view
            Assert.True(viewer.VerticalOffset + viewer.ViewportHeight >= viewer.ExtentHeight - 1, $"{viewer.VerticalOffset} + {viewer.ViewportHeight} of {viewer.ExtentHeight}");
        }
        finally { window.Close(); }
    }

    static void Flush() => System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);

    static T? Descendant<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T found) return found;
            if (Descendant<T>(child) is { } deeper) return deeper;
        }
        return null;
    }

    // ───────────────────────── V4: bindings across package scripts ─────────────────────────

    const string PandaScript = "Version 1.0\nDim P As Character\nPublic Sub Main()\n    Set P = LoadCharacter(\"panda\")\n    P.Show\nEnd Sub\n";

    [Fact]
    public void AStandaloneBindingSurvivesAPackageScriptAndACharacterEditorSwitch()
    {
        using var temp = new TempFolder();
        var b = new ScriptCharacterBindings();
        ICharacterSource? editable = null;
        string editableName = "";
        b.SetEditableCharacter(() => editable, () => editableName);
        Assert.True(b.AddAcsFile(temp.Acs("Panda.acs"), out _));
        var facts = Facts(PandaScript);
        b.Update(facts);
        var row = Row(b, ScriptBindingKind.LoadCharacter, "panda");
        var pandaAcs = b.Characters.Single();
        Assert.Same(pandaAcs, row.Selected);                                  // bound to Panda.acs

        // a package script becomes active; meanwhile the Character editor switches to a project named Panda
        b.SetPackage(new ScriptPackageContext("Package", [], [], []));
        b.Update(facts);
        editable = new AcsCharacterSource(AcsDocument.Open(CharacterBytes(), "Panda.acs"));
        editableName = "Panda";
        b.RefreshEditableCharacter();

        // back to the standalone script: "panda" now matches two characters, but the binding the user had is kept
        b.SetPackage(null);
        b.Update(facts);
        row = Row(b, ScriptBindingKind.LoadCharacter, "panda");
        Assert.Same(pandaAcs, row.Selected);
        Assert.Equal(ScriptBindingStatus.Bound, row.Status);
        Assert.Contains(row.Choices, c => c.Kind == ScriptCharacterSourceKind.EditableCharacter);   // the new character is offered
        Assert.False(b.HasProblem, b.Problem);
    }

    [Fact]
    public void ARowsOwnAcsFileSurvivesAPackageScriptAndARemovedCharacterDoesNot()
    {
        using var temp = new TempFolder();
        var b = new ScriptCharacterBindings();
        var facts = Facts(PandaScript);
        b.Update(facts);
        var row = Row(b, ScriptBindingKind.LoadCharacter, "panda");
        Assert.True(b.BindFile(row, temp.Acs("elsewhere.acs"), out var error), error);
        b.SetPackage(new ScriptPackageContext("Package", [], [], []));
        b.Update(facts);
        b.SetPackage(null);
        b.Update(facts);
        row = Row(b, ScriptBindingKind.LoadCharacter, "panda");
        Assert.Equal((ScriptCharacterSourceKind.AcsFile, ScriptBindingStatus.Bound), (row.Selected?.Kind, row.Status));

        // a character removed from the list while a package script was active is not kept as a binding
        Assert.True(b.AddAcsFile(temp.Acs("other.acs"), out _));
        var second = Facts("Version 1.0\nDim O As Character\nPublic Sub Main()\n    Set O = LoadCharacter(\"other\")\nEnd Sub\n");
        b.Update(second);
        Assert.Same(b.Characters.Single(), Row(b, ScriptBindingKind.LoadCharacter, "other").Selected);
        b.SetPackage(new ScriptPackageContext("Package", [], [], []));
        b.RemoveCharacter(b.Characters.Single());
        b.SetPackage(null);
        b.Update(second);
        Assert.Null(Row(b, ScriptBindingKind.LoadCharacter, "other").Selected);
        Assert.Equal(ScriptBindingStatus.Missing, Row(b, ScriptBindingKind.LoadCharacter, "other").Status);
    }

    // ───────────────────────── App. B §4 #7: SaveAs answer ─────────────────────────

    [UiFact]
    public async Task TheSaveAsAnswerSavesUnderANewName()
    {
        using var folder = new TempFolder();
        string original = folder.Write("guide.charscript", System.Text.Encoding.UTF8.GetBytes(Script));
        string copy = Path.Combine(folder.Root, "copy.charscript");
        using var workspace = NewWorkspace(out _);
        var document = workspace.Open(original)!;
        document.Text += "' edited\r\n";
        workspace.UnsavedPrompt = _ => Task.FromResult(UnsavedChoice.SaveAs);
        workspace.PickSavePath = _ => copy;
        Assert.True(await workspace.CloseAsync(document));
        Assert.Equal(Script, File.ReadAllText(original));                     // the original file is untouched
        Assert.EndsWith("' edited\r\n", File.ReadAllText(copy), StringComparison.Ordinal);
    }

    // ───────────────────────── context menu, accessibility, stage header ─────────────────────────

    [UiFact]
    public void TheCodeContextMenuOffersTheEditorCommandsWithTheirShortcuts()
    {
        var editor = new ScriptEditor();
        var document = ScriptDocument.New("menu.charscript", "Version 1.0\r\nPublic Sub Main()\r\n    Dim k As Long\r\nEnd Sub\r\n");
        editor.Document = document;
        var items = editor.CodeContextMenu.Items.OfType<MenuItem>().ToList();
        string Gesture(string header) => items.Single(i => ((string)i.Header).Replace("_", "", StringComparison.Ordinal) == header).InputGestureText;
        Assert.Equal(["Cut", "Copy", "Paste", "Find…", "Replace…", "Go to Line…", "Go to Definition", "Complete Word", "Parameter Info",
            "Toggle Comment", "Comment Selection", "Uncomment Selection", "Toggle Breakpoint", "Zoom In", "Zoom Out"],
            items.Select(i => ((string)i.Header).Replace("_", "", StringComparison.Ordinal)));
        Assert.Same(ApplicationCommands.Copy, items[1].Command);
        Assert.Equal(("Ctrl+F", "Ctrl+H", "Ctrl+G", "F12", "Ctrl+Space", "Ctrl+/", "F9"),
            (Gesture("Find…"), Gesture("Replace…"), Gesture("Go to Line…"), Gesture("Go to Definition"), Gesture("Complete Word"), Gesture("Toggle Comment"), Gesture("Toggle Breakpoint")));

        editor.Editor.TextArea.Caret.Line = 3;
        var toggle = items.Single(i => (string)i.Header == "Toggle Co_mment");
        Assert.True(toggle.Command.CanExecute(null));
        toggle.Command.Execute(null);
        Assert.Contains("    ' Dim k As Long", document.Text, StringComparison.Ordinal);
        int requested = 0;
        editor.BreakpointToggleRequested += (_, line) => requested = line;
        items.Single(i => (string)i.Header == "Toggle _Breakpoint").Command.Execute(null);
        Assert.Equal(3, requested);

        editor.IsReadOnly = true;                                             // a running text cannot be edited from the menu either
        Assert.False(toggle.Command.CanExecute(null));
        Assert.True(items.Single(i => (string)i.Header == "_Find…").Command.CanExecute(null));
    }

    [Fact]
    public void RowsAnnounceTheirRequirementNotTheirTypeName()
    {
        using var temp = new TempFolder();
        var b = new ScriptCharacterBindings();
        Assert.True(b.AddAcsFile(temp.Acs("baseline.acs"), out _));
        b.Update(Facts("Version 1.0\nDim A As Character, Z As Character\nPublic Sub Main()\n    Set A = LoadCharacter(\"baseline\")\n    Set Z = LoadCharacter(\"zed\")\nEnd Sub\n"));
        Assert.Equal("LoadCharacter baseline: Bound to an opened ACS (baseline.acs)", Row(b, ScriptBindingKind.LoadCharacter, "baseline").ToString());
        Assert.Equal("LoadCharacter zed: Missing — choose a character", Row(b, ScriptBindingKind.LoadCharacter, "zed").ToString());

        var diagnostic = CharacterScript.Parse("Version 1.0\nPublic Sub Main(\n").Diagnostics.First(d => d.IsError);
        var row = new ScriptDiagnosticRow(ScriptDocument.New("d.charscript", ""), 0, diagnostic);
        Assert.StartsWith("Error " + diagnostic.Code + " at ", row.ToString());
        Assert.DoesNotContain(nameof(ScriptDiagnosticRow), row.ToString());
    }

    [UiFact]
    public void TheStageHeaderShowsTheRunState()
    {
        using var workspace = NewWorkspace(out _);
        var view = new ScriptWorkspaceView { DataContext = workspace };
        var stage = (ScriptStageView)view.FindName("StagePane");
        Flush();                                                              // the binding attaches with the inherited data context
        Assert.Equal("Ready", stage.RunStateText);
        workspace.New(ScriptExamples.Template);
        workspace.Validate();
        workspace.RunCommand.Execute(null);
        Assert.Equal(workspace.Session.StateText, stage.RunStateText);
        workspace.Session.Stop();
        Assert.Equal("Stopped", stage.RunStateText);
    }
}
