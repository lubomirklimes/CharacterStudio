using System.IO;
using System.Windows;
using System.Windows.Input;

namespace CharacterStudio.App;

/// <summary>Commands every window understands; the application shell executes them.</summary>
public static class AppCommands
{
    /// <summary>Opens or activates the Start window.</summary>
    public static readonly RoutedUICommand ShowStart = new("Start Window", nameof(ShowStart), typeof(AppCommands));
    /// <summary>Opens any supported document in its editor.</summary>
    public static readonly RoutedUICommand OpenDocument = new("Open…", nameof(OpenDocument), typeof(AppCommands));
    /// <summary>Application settings (protected directories).</summary>
    public static readonly RoutedUICommand Settings = new("Settings…", nameof(Settings), typeof(AppCommands));
    /// <summary>About CharacterStudio.</summary>
    public static readonly RoutedUICommand About = new("About CharacterStudio", nameof(About), typeof(AppCommands));
}

/// <summary>The questions and messages the shell shows. Tests replace them.</summary>
public interface IShellDialogs
{
    /// <summary>The Open dialog for every supported document; null when cancelled.</summary>
    string? PickDocument(Window? owner, string? initialFolder);
    void ShowError(Window? owner, string title, string message);
    void ShowAbout(Window? owner);
    void ShowSettings(Window? owner);
}

/// <summary>
/// The application shell: it owns the application-wide stores and the lifetime of the Start window and the editor windows, routes
/// documents to their editors and connects the editors where a workflow crosses them. It holds no editor state of its own; each window
/// owns its view model, document lifecycle and unsaved-changes questions.
/// <list type="bullet">
/// <item>Character editors: one window per character or project; a document that is already open is activated, never opened twice.</item>
/// <item>Script editor: one window with several script documents (standalone and package scripts).</item>
/// <item>Package editor: one window with one CharacterPack document; its scripts open in the Script editor.</item>
/// </list>
/// The application ends when its last window closes (the shell calls <c>onLastWindowClosed</c>).
/// </summary>
public sealed class AppShell
{
    readonly List<Window> windows = [];
    readonly Dictionary<Window, Action> unregister = [];
    readonly List<CharacterEditorWindow> characterEditors = [];
    readonly Action? onLastWindowClosed;
    CharacterEditorWindow? activeCharacter;
    /// <summary>Startup and document operations in progress: a window they close does not end the application.</summary>
    int operations;

    public AppShell(ScriptSettingsStore scriptSettings, RecentDocumentsStore recent, AppSettingsStore settings, IShellDialogs? dialogs = null, Action? onLastWindowClosed = null)
    {
        ScriptSettings = scriptSettings; Recent = recent; Settings = settings;
        Dialogs = dialogs ?? new ShellDialogs();
        this.onLastWindowClosed = onLastWindowClosed;
    }

    /// <summary>A shell with in-memory stores and silent dialogs (tests and windows created without an application).</summary>
    public static AppShell InMemory(IShellDialogs? dialogs = null) => new(new ScriptSettingsStore(null), new RecentDocumentsStore(null), new AppSettingsStore(null), dialogs ?? new SilentDialogs());

    /// <summary>Shows a window the shell opens (tests place windows off screen before showing them).</summary>
    public Action<Window> Present { get; init; } = window => window.Show();

    public ScriptSettingsStore ScriptSettings { get; }
    public RecentDocumentsStore Recent { get; }
    public AppSettingsStore Settings { get; }
    public IShellDialogs Dialogs { get; }

    public StartWindow? Start { get; private set; }
    public ScriptEditorWindow? ScriptEditor { get; private set; }
    public PackageEditorWindow? PackageEditor { get; private set; }
    public IReadOnlyList<CharacterEditorWindow> CharacterEditors => characterEditors;
    /// <summary>The Character editor the Script and Package editors read from: the most recently activated one that is still open.</summary>
    public CharacterEditorWindow? ActiveCharacterEditor =>
        activeCharacter is { Model.HasDocument: true } ? activeCharacter
        : characterEditors.LastOrDefault(w => w.Model.HasDocument) ?? activeCharacter ?? characterEditors.LastOrDefault(w => w.IsVisible);
    /// <summary>Every open window the shell manages.</summary>
    public IReadOnlyList<Window> Windows => windows;

    // ─────────────────────────── startup ───────────────────────────

    /// <summary>Normal startup: documents named on the command line open in their editors; otherwise the most recent document when
    /// "Open the last project on startup" is on; otherwise, or when nothing could be opened, the Start window.</summary>
    public async Task StartupAsync(IReadOnlyList<string> args)
    {
        using var _ = Operation();
        if (args.Count > 0)
        {
            bool any = false;
            foreach (string path in args) any |= await OpenDocumentAsync(path);
            if (!any) ShowStart();
            return;
        }
        if (Settings.Current.OpenLastOnStartup && Recent.Items.FirstOrDefault() is { } last)
        {
            if (await OpenDocumentAsync(last.Path, quiet: true)) return;
            var start = ShowStart();
            Dialogs.ShowError(start, "Open the last project", $"The last document could not be opened:\n{last.Path}\n\n{LastOpenError}");
            return;
        }
        ShowStart();
    }

    // ─────────────────────────── windows ───────────────────────────

    /// <summary>Shows the Start window, or activates it when it is open.</summary>
    public StartWindow ShowStart()
    {
        if (Start is { } open) { Activate(open); return open; }
        var start = new StartWindow(new StartViewModel(this));
        Start = start;
        Register(start, () => Start = null);
        Present(start);
        return start;
    }

    /// <summary>Opens or activates an editor without a document (Start window cards). The Script editor gets a new script from the template
    /// when it has no document, as the Script editor did.</summary>
    public Window ShowEditor(EditorKind kind)
    {
        switch (kind)
        {
            case EditorKind.Script:
                var script = ShowScriptEditor();
                if (script.Model.Documents.Count == 0) script.Model.New(ScriptExamples.Template);
                return script;
            case EditorKind.Package: return ShowPackageEditor();
            default:
                var character = ActiveCharacterEditor ?? CreateCharacterEditor();
                Activate(character);
                return character;
        }
    }

    /// <summary>A new, registered Character editor (not shown yet).</summary>
    public CharacterEditorWindow CreateCharacterEditor()
    {
        var window = new CharacterEditorWindow(this);
        characterEditors.Add(window);
        window.Activated += (_, _) => SetActiveCharacter(window);
        window.Model.DocumentInstalled += () => { if (ReferenceEquals(window, ActiveCharacterEditor)) EditableCharacterChanged(); };
        window.Model.DocumentLocationUsed += (path, _, name) => Recent.Add(path, name);
        Register(window, () =>
        {
            DeleteTemporaryCopy(window.Model.SourcePath);
            characterEditors.Remove(window);
            if (ReferenceEquals(activeCharacter, window)) activeCharacter = null;
            EditableCharacterChanged();
        });
        return window;
    }

    /// <summary>Shows the Script editor (one window for every script), creating it when needed.</summary>
    public ScriptEditorWindow ShowScriptEditor()
    {
        if (ScriptEditor is { } open) { Activate(open); return open; }
        var model = new ScriptWorkspaceViewModel(ScriptSettings);
        model.Stage.SetEditableCharacter(() => ActiveCharacterEditor?.Model.ScriptCharacterSource, () => ActiveCharacterEditor?.Model.ScriptCharacterName ?? "");
        model.OnEditableCharacterChanged();                                     // a character already open in a Character editor is offered at once
        model.OpenOtherDocument = path => _ = OpenDocumentAsync(path);
        model.DocumentUsed += path => Recent.Add(path);
        var window = new ScriptEditorWindow(model);
        ScriptEditor = window;
        Register(window, () => ScriptEditor = null);
        Present(window);
        return window;
    }

    /// <summary>Shows the Package editor, creating it when needed. Its scripts are edited, run and debugged in the Script editor.</summary>
    public PackageEditorWindow ShowPackageEditor()
    {
        if (PackageEditor is { } open) { Activate(open); return open; }
        var model = new PackageWorkspaceViewModel(ScriptSettings, () => ShowScriptEditor().Model, () => ScriptEditor?.Model)
        {
            ShowScriptWorkspace = () => ShowScriptEditor(),
            OpenInCharacterWorkspace = path => OpenDocumentAsync(path),
            OpenOtherDocument = path => _ = OpenDocumentAsync(path),
            CharacterWorkspaceSnapshot = () => ActiveCharacterEditor is { } editor
                ? (editor.Model.PackageCharacterSnapshot(out var name, out var problem), name, problem)
                : (null, "", "No character is open in a Character editor. Open one, then add it again."),
        };
        model.DocumentUsed += path => Recent.Add(path);
        var window = new PackageEditorWindow(model);
        PackageEditor = window;
        Register(window, () => PackageEditor = null);
        Present(window);
        return window;
    }

    void Register(Window window, Action closed)
    {
        windows.Add(window);
        window.CommandBindings.Add(new CommandBinding(AppCommands.ShowStart, (_, _) => ShowStart()));
        window.CommandBindings.Add(new CommandBinding(AppCommands.OpenDocument, async (_, _) => await PickAndOpenAsync(window)));   // OpenDocumentAsync reports its own failures
        window.CommandBindings.Add(new CommandBinding(AppCommands.Settings, (_, _) => Dialogs.ShowSettings(window)));
        window.CommandBindings.Add(new CommandBinding(AppCommands.About, (_, _) => Dialogs.ShowAbout(window)));
        unregister[window] = () =>
        {
            if (!unregister.Remove(window)) return;
            windows.Remove(window);
            closed();
            EndIfNoWindows();
        };
        window.Closed += (_, _) => Unregister(window);
    }

    void Unregister(Window window) { if (unregister.TryGetValue(window, out var action)) action(); }

    void EndIfNoWindows() { if (windows.Count == 0 && operations == 0) onLastWindowClosed?.Invoke(); }

    /// <summary>Marks a startup or document operation: windows it closes (an editor that could not open its document) do not end the
    /// application before the operation has shown the Start window or another editor.</summary>
    IDisposable Operation() { operations++; return new EndOperation(this); }
    sealed class EndOperation(AppShell shell) : IDisposable
    {
        bool done;
        public void Dispose() { if (done) return; done = true; shell.operations--; shell.EndIfNoWindows(); }
    }

    /// <summary>Closes an editor the shell created for a document it could not open or create (it holds no document, so nothing is
    /// asked), and unregisters it at once.</summary>
    void Discard(Window window)
    {
        switch (window)
        {
            case CharacterEditorWindow c: c.CloseUnprompted(); break;
            case ScriptEditorWindow s: s.CloseUnprompted(); break;
            case PackageEditorWindow p: p.CloseUnprompted(); break;
            default: window.Close(); break;
        }
        Unregister(window);
    }

    void SetActiveCharacter(CharacterEditorWindow window)
    {
        if (ReferenceEquals(activeCharacter, window)) return;
        activeCharacter = window;
        EditableCharacterChanged();
    }

    /// <summary>The Script editor's bindings follow the active Character editor's character.</summary>
    void EditableCharacterChanged() => ScriptEditor?.Model.OnEditableCharacterChanged();

    void Activate(Window window)
    {
        if (!window.IsVisible) Present(window);
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }

    /// <summary>The window that owns the shell's dialogs: the active window, else the Start window, else any.</summary>
    public Window? DialogOwner => windows.FirstOrDefault(w => w.IsActive) ?? Start ?? windows.LastOrDefault(w => w.IsVisible);

    /// <summary>Closes the Start window after it launched an editor (the editor is already shown).</summary>
    public void CloseStart() => Start?.Close();

    // ─────────────────────────── documents ───────────────────────────

    /// <summary>The Open dialog for every supported document, then <see cref="OpenDocumentAsync"/>. A Character editor that asks opens
    /// characters in itself (replacing its document after its own unsaved-changes question).</summary>
    public async Task<bool> PickAndOpenAsync(Window? owner)
    {
        string? folder = owner is CharacterEditorWindow c ? c.Model.ProjectDirectory ?? DialogFolders.Parent(c.Model.SourcePath) : Recent.Items.FirstOrDefault()?.Path is { } p ? Path.GetDirectoryName(p) : null;
        if (Dialogs.PickDocument(owner ?? DialogOwner, folder) is not { } path) return false;
        return await OpenDocumentAsync(path, target: owner as CharacterEditorWindow);
    }

    /// <summary>
    /// Opens a document in its editor: a character or project in a Character editor (the one that already shows it, else
    /// <paramref name="target"/>, else an empty one, else a new one), a script in the Script editor and a package in the Package editor.
    /// True when the editor shows the document afterwards. A newly created editor that could not open it is closed again and the error
    /// is shown (unless <paramref name="quiet"/>); an existing editor keeps its document and reports the problem in its status bar.
    /// Recent documents are recorded by the editors, only after a successful open.
    /// </summary>
    public async Task<bool> OpenDocumentAsync(string path, CharacterEditorWindow? target = null, bool quiet = false)
    {
        LastOpenError = null;
        if (DocumentKinds.Normalize(path) is not { } full || DocumentKinds.Classify(full) is not { } kind)
        {
            Fail(quiet, "Open", $"CharacterStudio cannot open this file:\n{path}\n\nSupported documents are ACS characters (.acs), CharacterStudio projects (agentstudio.project.json), CharacterScript (.charscript) and CharacterPack (.charpack) files.");
            return false;
        }
        using var _ = Operation();
        if (!File.Exists(full))
        {
            Fail(quiet, "Open", $"The file does not exist or cannot be accessed:\n{full}");
            return false;
        }
        try
        {
            return DocumentKinds.EditorFor(kind) switch
            {
                EditorKind.Script => OpenScript(full, quiet),
                EditorKind.Package => await OpenPackageAsync(full, quiet),
                _ => await OpenCharacterAsync(full, target, quiet),
            };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // the application boundary: an unexpected failure is reported, never left to end the application
            Fail(quiet, "Open", $"{Path.GetFileName(full)} could not be opened:\n{ex.Message}");
            return false;
        }
    }

    async Task<bool> OpenCharacterAsync(string path, CharacterEditorWindow? target, bool quiet)
    {
        // the editor that asks reopens its own document (revert to saved, after its unsaved-changes question)
        if (target is not null && Shows(target.Model, path)) { await target.Model.OpenPathAsync(path); return Shows(target.Model, path); }
        if (characterEditors.FirstOrDefault(w => Shows(w.Model, path)) is { } showing) { Activate(showing); RememberAgain(path, showing.Model.ScriptCharacterName); return true; }
        var window = target ?? characterEditors.FirstOrDefault(w => !w.Model.HasDocument && !w.Model.IsFileBusy);
        bool created = window is null;
        window ??= CreateCharacterEditor();
        Activate(window);
        await window.Model.OpenPathAsync(path);
        if (Shows(window.Model, path)) return true;
        if (created)
        {
            string reason = window.Model.ActivityText;
            Discard(window);
            Fail(quiet, "Open character", $"{Path.GetFileName(path)} could not be opened.\n{reason}");
        }
        return false;
    }

    /// <summary>A package character opened as a temporary copy is deleted with the last editor that showed it.</summary>
    void DeleteTemporaryCopy(string? path)
    {
        if (path is null || !DocumentKinds.IsTemporaryCopy(path) || characterEditors.Any(w => DocumentKinds.SamePath(w.Model.SourcePath, path) && w.IsVisible)) return;
        try { if (Path.GetDirectoryName(path) is { } folder) Directory.Delete(folder, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Why the last <see cref="OpenDocumentAsync"/> failed (null after a success).</summary>
    public string? LastOpenError { get; private set; }

    void Fail(bool quiet, string title, string message) { LastOpenError = message; if (!quiet) Dialogs.ShowError(DialogOwner, title, message); }

    /// <summary>The Character editor shows this ACS file or project (manifest path or project folder).</summary>
    public static bool Shows(CharacterEditorViewModel model, string path) =>
        model.HasDocument && (DocumentKinds.SamePath(model.DocumentPath, path) || DocumentKinds.SamePath(model.SourcePath, path)
            || (DocumentKinds.Classify(path) == DocumentKind.Project && DocumentKinds.SamePath(model.ProjectDirectory, Path.GetDirectoryName(path))));

    /// <summary>A document opened again (its editor is activated) becomes the most recent document.</summary>
    void RememberAgain(string path, string name) { if (Recent.Items.FirstOrDefault(r => DocumentKinds.SamePath(r.Path, path)) is { } known) Recent.Add(known.Path, known.Name.Length > 0 ? known.Name : name); else Recent.Add(path, name); }

    bool OpenScript(string path, bool quiet)
    {
        bool created = ScriptEditor is null;
        var window = ShowScriptEditor();
        if (window.Model.Open(path) is not null) return true;
        string reason = window.Model.Status;
        if (created && window.Model.Documents.Count == 0) Discard(window);
        Fail(quiet, "Open script", reason);
        return false;
    }

    async Task<bool> OpenPackageAsync(string path, bool quiet)
    {
        if (PackageEditor is { } open && DocumentKinds.SamePath(open.Model.Document?.FilePath, path)) { Activate(open); RememberAgain(path, ""); return true; }
        bool created = PackageEditor is null;
        var window = ShowPackageEditor();
        if (await window.Model.OpenAsync(path)) return true;
        string reason = window.Model.Status;
        if (created && !window.Model.HasDocument) { Discard(window); Fail(quiet, "Open package", reason); }
        return false;
    }

    /// <summary>The New Character, New Script and New Package actions: the editors' own new-document workflows. True when an editor shows
    /// the new document.</summary>
    public async Task<bool> NewDocumentAsync(EditorKind kind, Window? owner = null)
    {
        using var _ = Operation();
        switch (kind)
        {
            case EditorKind.Script:
                ShowScriptEditor().Model.New(ScriptExamples.Template);
                return true;
            case EditorKind.Package:
                return await ShowPackageEditor().Model.NewAsync();
            default:
                // the wizard is owned by the asking window; the editor appears only when a character was created
                var window = characterEditors.FirstOrDefault(w => !w.Model.HasDocument && !w.Model.IsFileBusy);
                bool created = window is null;
                window ??= CreateCharacterEditor();
                if (await window.CreateNewCharacterAsync(owner ?? DialogOwner)) return true;
                if (created) Discard(window);
                return false;
        }
    }
}
