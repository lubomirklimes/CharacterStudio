using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using CharacterRuntime.Core;
using CharacterRuntime.Script;
using CharacterRuntime.Script.Syntax;

namespace CharacterStudio.App;

/// <summary>A row of the Diagnostics list: one SDK diagnostic of one analysis (of the document version it describes).</summary>
public sealed record ScriptDiagnosticRow(ScriptDocument Document, int Version, ScriptDiagnostic Diagnostic)
{
    public bool IsError => Diagnostic.IsError;
    public string Severity => Diagnostic.IsError ? "Error" : "Warning";
    public string Code => Diagnostic.Code;
    public string Message => Diagnostic.Message;
    public int Line => Diagnostic.Span.StartLine;
    public int Column => Diagnostic.Span.StartColumn;
    public string Location => $"{Line}:{Column}";
    /// <summary>"Error unknown-animation at 5:3: …" (what a screen reader announces for the row).</summary>
    public override string ToString() => $"{Severity} {Code} at {Location}: {Message}";
}

/// <summary>
/// The Script editor's model: open <c>.charscript</c> documents (each with its source-level breakpoints), the SDK analysis of the active one
/// (diagnostics, entries, outline, bindings), the one script stage (logical clock, characters, bindings) and the one debug session. The
/// session runs the immutable snapshot of a valid analysis; while it is active the document it runs is read-only, so the execution marker
/// and breakpoints always map to the text being executed. Every state word comes from the SDK through the session.
/// </summary>
public sealed class ScriptWorkspaceViewModel : ScriptObservable, IDisposable
{
    readonly ScriptSettingsStore settings;
    readonly Dictionary<ScriptDocument, ScriptBreakpointSet> breakpoints = [];
    readonly IDisposable? frames;
    ScriptDocument? active;
    ScriptOutlineItem? selectedProcedure;
    ScriptDiagnosticRow? selectedDiagnostic;
    string? selectedEntry;
    /// <summary>The activity text of the current run ("Running Main of …"), cleared when the run ends.</summary>
    string? runStatus;
    string status = "";
    bool disposed, syncingProcedure;
    IScriptPackageLink? observedLink;

    public ScriptWorkspaceViewModel(ScriptSettingsStore settings, IScriptFrameSource? frameSource = null, ScriptStageOptions? stageOptions = null)
    {
        this.settings = settings;
        if (frameSource is null) { var rendering = new CompositionTargetFrameSource(); frames = rendering; frameSource = rendering; }
        Stage = new ScriptStage(frameSource, stageOptions);
        Session = new ScriptDebugSession(Stage);
        Analyzer = new ScriptAnalyzer(() => Stage.Environment(Latest(active)?.Facts), TimeSpan.FromMilliseconds(350));
        Editor = new ScriptEditor { CompletionSource = () => Stage.Bindings.CompletionContext() };
        Editor.FontSize = settings.Current.FontSize;
        Editor.TabWidth = settings.Current.TabWidth;

        Analyzer.Analyzed += OnAnalyzed;
        Stage.Bindings.BindingsChanged += (_, _) => { if (active is { } d) Analyzer.Schedule(d); RefreshCommands(); };
        Stage.PropertyChanged += OnStageChanged;
        Session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not (nameof(ScriptDebugSession.IsActive) or nameof(ScriptDebugSession.State))) return;
            RefreshExecution();
            // "Running Main of …" describes the run only while it runs: the run state chip reports how it ended
            if (runStatus is not null && Session.State is not (ScriptSessionState.Starting or ScriptSessionState.Running or ScriptSessionState.Suspended))
            {
                if (Status == runStatus) Status = "";
                runStatus = null;
            }
        };
        Session.RestartAttempted += (_, refusal) => OnRestartAttempted(refusal);
        Session.Suspended += (_, _) => ShowExecutionPoint(reveal: true);
        Session.Resumed += (_, _) => Editor.SetExecutionMarker(null, true);
        Session.Ended += (_, _) => { Editor.SetExecutionMarker(null, true); RefreshExecution(); };
        Session.NavigationRequested += (_, r) => Navigate(r);
        Editor.BreakpointToggleRequested += (_, line) => ToggleBreakpoint(line);
        Editor.LinesChanged += (_, e) => { if (active is { } d && !IsRunning(d)) BreakpointsOf(d).ApplyTextChange(e.Line, e.Delta); };
        Editor.FontSizeChanged += (_, size) => settings.Update(s => s with { FontSize = size });
        Editor.StatusMessage += (_, text) => Status = text;
        Editor.CaretMoved += (_, _) => { SyncProcedure(); Changed(nameof(CaretText)); };

        NewCommand = new(() => New(ScriptExamples.Template));
        NewFromExampleCommand = new(e => New(e), e => e is not null);
        OpenCommand = new(() =>
        {
            if (PickOpenPath?.Invoke() is not { } path) return;
            // another kind of document chosen in this editor's Open dialog opens in its own editor
            if (DocumentKinds.Classify(path) is { } kind && kind != DocumentKind.Script && OpenOtherDocument is { } other) other(path);
            else Open(path);
        });
        OpenRecentCommand = new(p => Open(p), p => !string.IsNullOrEmpty(p));
        SaveCommand = new(() => _ = Save(active), () => active is not null);
        SaveAsCommand = new(() => _ = SaveAs(active), () => active is not null);
        CloseCommand = new(() => _ = CloseAsync(active), () => active is not null);
        CloseDocumentCommand = new(d => _ = CloseAsync(d), d => d is not null);
        ValidateCommand = new(() => Validate(), () => active is not null);
        RunCommand = new(() => Start(debug: false), CanStart);
        DebugCommand = new(() => { if (Session.IsSuspended) Session.Continue(); else Start(debug: true); }, () => Session.IsSuspended || CanStart());
        ToggleBreakpointCommand = new(() => ToggleBreakpoint(Editor.CaretLine), () => active is not null);
        Documents.CollectionChanged += (_, _) => { Changed(nameof(HasDocuments)); RefreshCommands(); };
        Session.Breakpoints = null;
    }

    public ScriptStage Stage { get; }
    public ScriptDebugSession Session { get; }
    public ScriptAnalyzer Analyzer { get; }
    public ScriptEditor Editor { get; }
    public ScriptSettings Settings => settings.Current;
    public ObservableCollection<ScriptDocument> Documents { get; } = [];
    public bool HasDocuments => Documents.Count > 0;
    public IReadOnlyList<ScriptExample> Examples => ScriptExamples.Bundled;
    public IReadOnlyList<string> RecentScripts => settings.Current.RecentScripts;
    public ObservableCollection<ScriptDiagnosticRow> Diagnostics { get; } = [];
    public ObservableCollection<string> Entries { get; } = [];
    public ObservableCollection<ScriptOutlineItem> Procedures { get; } = [];
    public string DiagnosticsSummary { get { int e = Diagnostics.Count(d => d.IsError); int w = Diagnostics.Count - e; return $"{e} error{(e == 1 ? "" : "s")}, {w} warning{(w == 1 ? "" : "s")}"; } }

    /// <summary>The Script editor's status line (file operations, refusals, editor messages).</summary>
    public string Status { get => status; set => Set(ref status, value ?? ""); }

    // ─────────────────────────── host callbacks (dialogs) ───────────────────────────
    /// <summary>Open dialog: the chosen path or null.</summary>
    public Func<string?>? PickOpenPath { get; set; }
    /// <summary>Opens a document that is not a script (a character, project or package) in its own editor.</summary>
    public Action<string>? OpenOtherDocument { get; set; }
    /// <summary>Save dialog for a document: the chosen path or null.</summary>
    public Func<ScriptDocument, string?>? PickSavePath { get; set; }
    /// <summary>A script file was opened or saved under a new name successfully (the application's recent documents).</summary>
    public event Action<string>? DocumentUsed;
    /// <summary>Unsaved-changes question for a document: Save, Discard or Cancel.</summary>
    public Func<ScriptDocument, Task<UnsavedChoice>>? UnsavedPrompt { get; set; }

    // ─────────────────────────── commands ───────────────────────────
    public RelayCommand NewCommand { get; }
    public RelayCommand<ScriptExample> NewFromExampleCommand { get; }
    public RelayCommand OpenCommand { get; }
    public RelayCommand<string> OpenRecentCommand { get; }
    public RelayCommand SaveCommand { get; }
    public RelayCommand SaveAsCommand { get; }
    public RelayCommand CloseCommand { get; }
    public RelayCommand<ScriptDocument> CloseDocumentCommand { get; }
    public RelayCommand ValidateCommand { get; }
    public RelayCommand RunCommand { get; }
    /// <summary>F5: Start debugging, or Continue while suspended.</summary>
    public RelayCommand DebugCommand { get; }
    public RelayCommand ToggleBreakpointCommand { get; }

    // ─────────────────────────── documents ───────────────────────────

    public ScriptDocument? ActiveDocument
    {
        get => active;
        set
        {
            if (ReferenceEquals(active, value)) return;
            if (active is not null) active.PropertyChanged -= OnDocumentChanged;
            if (observedLink is not null) { observedLink.ContextChanged -= OnPackageContextChanged; observedLink = null; }
            active = value;
            if (active is not null) active.PropertyChanged += OnDocumentChanged;
            if (active?.Package is { IsAlive: true } link) { observedLink = link; link.ContextChanged += OnPackageContextChanged; }
            // a package script is validated and completed against its package (CP §12.1); a standalone script against the bindings
            Stage.Bindings.SetPackage(observedLink?.Context());
            Editor.Document = active;
            Changed(); Changed(nameof(Title)); Changed(nameof(CaretText));
            if (!Session.IsActive) Session.Breakpoints = active is null ? null : BreakpointsOf(active);
            ShowLatest();
            RefreshValidationStatus();   // a shown validation result describes the document shown
            RefreshExecution();
            if (active is not null && Latest(active) is null) Analyzer.Schedule(active);
        }
    }

    /// <summary>The caret position in the active document for the status bar ("Ln 12, Col 5"), or empty.</summary>
    public string CaretText => active is null ? "" : $"Ln {Editor.CaretLine}, Col {Editor.CaretColumn}";

    /// <summary>The active document's name with a modified mark.</summary>
    public string Title => active is null ? "" : active.Title + (active.IsModified ? " *" : "");

    public ScriptDocument New(ScriptExample example)
    {
        string title = example.FileName;
        if (Documents.Any(d => d.Title.Equals(title, StringComparison.OrdinalIgnoreCase)))
        {
            string stem = Path.GetFileNameWithoutExtension(title);
            for (int n = 2; ; n++) { title = $"{stem}-{n}{ScriptDocument.Extension}"; if (!Documents.Any(d => d.Title.Equals(title, StringComparison.OrdinalIgnoreCase))) break; }
        }
        return Add(ScriptDocument.New(title, example.Text));
    }

    /// <summary>Opens a <c>.charscript</c> file (or activates it when it is already open).</summary>
    public ScriptDocument? Open(string path)
    {
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { Status = "Cannot open " + path + ": " + ex.Message; return null; }
        if (Documents.FirstOrDefault(d => string.Equals(d.FilePath, full, StringComparison.OrdinalIgnoreCase)) is { } open) { ActiveDocument = open; return open; }
        try
        {
            var document = Add(ScriptDocument.Open(full));
            settings.Remember(full); Changed(nameof(RecentScripts)); DocumentUsed?.Invoke(full);
            Status = "Opened " + full;
            return document;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { Status = $"Cannot open {Path.GetFileName(full)}: {ex.Message}"; return null; }
    }

    ScriptDocument Add(ScriptDocument document)
    {
        Documents.Add(document);
        ActiveDocument = document;
        Validate();
        return document;
    }

    public bool Save(ScriptDocument? document)
    {
        if (document is null) return false;
        if (document.IsUntitled) return SaveAs(document);
        return Write(document, () => document.Save());
    }

    public bool SaveAs(ScriptDocument? document)
    {
        if (document is null || PickSavePath?.Invoke(document) is not { } path) return false;
        if (!Write(document, () => document.SaveAs(path))) return false;
        settings.Remember(path); Changed(nameof(RecentScripts)); DocumentUsed?.Invoke(document.FilePath ?? path);
        return true;
    }

    bool Write(ScriptDocument document, Action write)
    {
        try
        {
            write();
            Status = document.Package is { } link ? $"Applied {link.ItemTitle} to the package {link.PackageTitle}. Save the package in the Package editor to keep it."
                : "Saved " + document.FilePath;
            Changed(nameof(Title)); return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or NotSupportedException)
        { Status = $"Cannot save {document.Title}: {ex.Message}"; return false; }
    }

    /// <summary>Closes a document after the unsaved-changes question; a run of that document is stopped first.</summary>
    public async Task<bool> CloseAsync(ScriptDocument? document)
    {
        if (document is null || !Documents.Contains(document)) return false;
        if (!await ConfirmAsync(document)) return false;
        if (ReferenceEquals(Session.Document, document) && Session.IsActive) Session.Stop();
        int index = Documents.IndexOf(document);
        Documents.Remove(document);
        breakpoints.Remove(document);
        Analyzer.Forget(document);
        if (ReferenceEquals(active, document)) ActiveDocument = Documents.Count == 0 ? null : Documents[Math.Min(index, Documents.Count - 1)];
        return true;
    }

    /// <summary>Asks about every modified document (application or workspace closing); false when the user cancels. Stops a run.</summary>
    public async Task<bool> RequestCloseAsync()
    {
        foreach (var document in Documents.Where(d => d.IsModified).ToArray())
        {
            ActiveDocument = document;
            if (!await ConfirmAsync(document)) return false;
        }
        if (Session.IsActive) Session.Stop();
        return true;
    }

    async Task<bool> ConfirmAsync(ScriptDocument document)
    {
        if (!document.IsModified || UnsavedPrompt is null) return true;
        return await UnsavedPrompt(document) switch
        {
            UnsavedChoice.Save => Save(document),
            UnsavedChoice.SaveAs => SaveAs(document),
            UnsavedChoice.Discard => true,
            _ => false,
        };
    }

    void OnDocumentChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ScriptDocument.Text) && sender is ScriptDocument d) { Analyzer.Schedule(d); RefreshCommands(); }
        if (e.PropertyName is nameof(ScriptDocument.IsModified) or nameof(ScriptDocument.Title)) Changed(nameof(Title));
    }

    // ─────────────────────────── package scripts ───────────────────────────

    /// <summary>Opens a script entry of the package in the editor (or activates its open document). Save applies the edited text to the
    /// package; the package is saved in the Package editor.</summary>
    public ScriptDocument OpenPackageScript(IScriptPackageLink link, string text)
    {
        ArgumentNullException.ThrowIfNull(link);
        if (Documents.FirstOrDefault(d => ReferenceEquals(d.Package, link)) is { } open) { ActiveDocument = open; return open; }
        var document = Add(ScriptDocument.Embedded(link, text));
        Status = $"Opened {link.ItemTitle} of {link.PackageTitle}: Save (Ctrl+S) applies the text to the package.";
        return document;
    }

    /// <summary>The open documents of a package's script entries.</summary>
    public IEnumerable<ScriptDocument> PackageDocuments(Func<IScriptPackageLink, bool> belongs) => Documents.Where(d => d.Package is { } l && belongs(l));

    /// <summary>
    /// Closes the documents of package script entries (the package is closing or an entry was removed): each modified one is asked about
    /// first (Save applies it to the package). A run of one of them is stopped. False when the user cancels.
    /// </summary>
    public async Task<bool> ClosePackageDocumentsAsync(Func<IScriptPackageLink, bool> belongs, bool ask = true)
    {
        foreach (var document in PackageDocuments(belongs).ToArray())
        {
            if (ask && document.IsModified) { ActiveDocument = document; if (!await ConfirmAsync(document)) return false; }
            if (ReferenceEquals(Session.Document, document) && Session.IsActive) Session.Stop();
            int index = Documents.IndexOf(document);
            Documents.Remove(document);
            breakpoints.Remove(document);
            Analyzer.Forget(document);
            if (ReferenceEquals(active, document)) ActiveDocument = Documents.Count == 0 ? null : Documents[Math.Min(index, Documents.Count - 1)];
        }
        return true;
    }

    /// <summary>The package's characters, resources or titles changed: titles follow, the active package script is validated again.</summary>
    void OnPackageContextChanged(object? sender, EventArgs e)
    {
        if (disposed) return;
        foreach (var d in Documents.Where(d => ReferenceEquals(d.Package, sender))) d.RefreshEmbeddedTitle();
        Changed(nameof(Title));
        if (observedLink is { } link && ReferenceEquals(link, sender))
        {
            Stage.Bindings.SetPackage(link.IsAlive ? link.Context() : null);
            if (active is not null) Analyzer.Schedule(active);
        }
    }

    // ─────────────────────────── analysis ───────────────────────────

    ScriptAnalysisResult? Latest(ScriptDocument? document) => document is null ? null : Analyzer.Latest(document);

    /// <summary>Validate: an immediate SDK analysis of the active document against the current bindings.</summary>
    public ScriptAnalysisResult? Validate()
    {
        if (active is null) return null;
        var result = Analyzer.AnalyzeNow(active);
        Status = validationStatus = ValidationText(result);
        return result;
    }

    /// <summary>The status text of the latest Validate while it is still shown: a later analysis of the active document (the text or the
    /// bindings changed) replaces it with the current result, so the status line always agrees with the Diagnostics list.</summary>
    string? validationStatus;

    static string ValidationText(ScriptAnalysisResult r) =>
        r.IsValid ? $"Valid ({r.Diagnostics.Count} warning{(r.Diagnostics.Count == 1 ? "" : "s")})" : DiagnosticsSummaryOf(r);

    /// <summary>Keeps a shown validation result current: the active document's latest analysis of its current text replaces it; without
    /// one it is cleared.</summary>
    void RefreshValidationStatus()
    {
        if (validationStatus is null || Status != validationStatus) { validationStatus = null; return; }
        Status = validationStatus = Latest(active) is { } r && r.Version == active!.Version ? ValidationText(r) : "";
        if (Status.Length == 0) validationStatus = null;
    }

    static string DiagnosticsSummaryOf(ScriptAnalysisResult r)
    {
        int errors = r.Diagnostics.Count(d => d.IsError);
        return r.Tree is null && errors == 0 ? "The text cannot be read as a script." : $"Not valid: {errors} error{(errors == 1 ? "" : "s")}";
    }

    void OnAnalyzed(object? sender, ScriptAnalysisResult result)
    {
        if (disposed) return;
        Editor.ShowAnalysis(result);
        if (!IsRunning(result.Document) && result.Tree is { } tree && result.Document.Version == result.Version)
            BreakpointsOf(result.Document).Rebind(new ScriptSourceMap(tree));
        if (ReferenceEquals(result.Document, active))
        {
            Stage.Bindings.Update(result.Facts);
            ShowLatest();
            if (result.Version == result.Document.Version) RefreshValidationStatus();
        }
        RefreshMarkers();
        RefreshCommands();
    }

    /// <summary>Diagnostics, entries and outline of the active document's latest analysis.</summary>
    void ShowLatest()
    {
        var result = Latest(active);
        Diagnostics.Clear();
        if (result is not null) foreach (var d in result.Diagnostics) Diagnostics.Add(new(result.Document, result.Version, d));
        Changed(nameof(DiagnosticsSummary));
        string? keep = selectedEntry;
        Entries.Clear();
        // only entries that run without arguments: CharacterStudio runs an entry with no arguments (CharacterScript.md §10.1), so a
        // Public Sub with a required parameter would always be refused (argument-missing)
        var needArguments = new List<string>();
        foreach (var e in result?.Facts?.Entries ?? [])
        {
            if (IsRunnableWithoutArguments(e)) Entries.Add(e.Name);
            else needArguments.Add(e.Name);
        }
        if (!EntriesNeedingArguments.SequenceEqual(needArguments)) { EntriesNeedingArguments = needArguments; Changed(nameof(EntriesNeedingArguments)); Changed(nameof(EntryTip)); }
        SelectedEntry = Entries.FirstOrDefault(e => e == keep) ?? Entries.FirstOrDefault(e => e.Equals("Main", StringComparison.OrdinalIgnoreCase)) ?? Entries.FirstOrDefault();
        Procedures.Clear();
        if (result is not null) foreach (var p in ScriptOutline.From(result).Procedures) Procedures.Add(p);
        SyncProcedure();
        RefreshMarkers();
    }

    public ScriptDiagnosticRow? SelectedDiagnostic
    {
        get => selectedDiagnostic;
        set { if (Set(ref selectedDiagnostic, value) && value is not null) Reveal(value); }
    }

    /// <summary>Shows a diagnostic's source position (the span when the text is the one it describes, else its line).</summary>
    public void Reveal(ScriptDiagnosticRow row)
    {
        ActiveDocument = row.Document;
        if (row.Version == row.Document.Version) Editor.Reveal(row.Diagnostic.Span, select: true);
        else { Editor.GoToLine(row.Line); Status = "The text changed since this diagnostic was reported; validating again."; Analyzer.Schedule(row.Document); }
        Editor.Editor.Focus();
    }

    public string? SelectedEntry { get => selectedEntry; set { if (Set(ref selectedEntry, value)) RefreshCommands(); } }

    /// <summary>The Public Subs of the latest analysis that are not offered as entries: they have a required parameter, and CharacterStudio
    /// cannot pass entry arguments.</summary>
    public IReadOnlyList<string> EntriesNeedingArguments { get; private set; } = [];

    /// <summary>The entry selector's tool tip: what it chooses, and which Public Subs are left out because they need arguments.</summary>
    public string EntryTip => EntriesNeedingArguments.Count == 0
        ? "Entry procedure (a Public Sub without required parameters) that Run and Debug start"
        : "Entry procedure (a Public Sub without required parameters) that Run and Debug start. Not listed because they need arguments, which CharacterStudio cannot pass: "
          + string.Join(", ", EntriesNeedingArguments);

    /// <summary>An entry runs without arguments when none of its parameters is required (an Optional parameter takes its default).</summary>
    public static bool IsRunnableWithoutArguments(ScriptEntryFact entry) => entry.Parameters.All(p => p.IsOptional);

    /// <summary>The selected procedure (the explorer's Procedures list): follows the caret; choosing one shows it in the code (the view
    /// returns the focus to the code when the choice is confirmed).</summary>
    public ScriptOutlineItem? SelectedProcedure
    {
        get => selectedProcedure;
        set
        {
            if (!Set(ref selectedProcedure, value) || value is null || syncingProcedure) return;
            if (Latest(active) is { } r && r.Version == active!.Version) Editor.Reveal(value.NameSpan, select: false);
        }
    }

    /// <summary>Called when the caret moves: selects the procedure that contains it.</summary>
    public void SyncProcedure()
    {
        if (Latest(active) is not { } r || r.Version != active!.Version) return;
        syncingProcedure = true;
        try { SelectedProcedure = ScriptOutline.From(r).ProcedureAt(Editor.CaretOffset) is { } p ? Procedures.FirstOrDefault(x => x.Name == p.Name && x.Span == p.Span) : null; }
        finally { syncingProcedure = false; }
    }

    // ─────────────────────────── breakpoints ───────────────────────────

    public ScriptBreakpointSet BreakpointsOf(ScriptDocument document)
    {
        if (!breakpoints.TryGetValue(document, out var set))
        {
            breakpoints[document] = set = new ScriptBreakpointSet(document);
            set.Changed += (_, _) =>
            {
                if (IsRunning(document)) Session.UpdateBreakpoints(set);
                if (ReferenceEquals(document, active)) RefreshMarkers();
            };
        }
        return set;
    }

    public void ToggleBreakpoint(int line)
    {
        if (active is null || line < 1) return;
        var set = BreakpointsOf(active);
        var added = set.Toggle(line);
        if (added is { IsBound: false } && set.Map is not null) Status = $"Line {line} has no executable statement: the breakpoint is not bound.";
    }

    void RefreshMarkers() { if (active is not null) Editor.SetBreakpointMarkers(BreakpointsOf(active).Markers()); }

    // ─────────────────────────── execution ───────────────────────────

    bool IsRunning(ScriptDocument document) => Session.IsActive && ReferenceEquals(Session.Document, document);

    /// <summary>A run can start: no active run, a selected entry, the latest analysis of the current text is valid and the bindings can
    /// run (the same conditions as <see cref="RunBlockedReason"/>, so an enabled Run is never refused for a reason shown beforehand).</summary>
    bool CanStart() => !Session.IsActive && active is not null && SelectedEntry is not null && Latest(active) is { IsValid: true } r && r.Version == active.Version
        && !Stage.Bindings.HasProblem;

    /// <summary>Why Run is unavailable (tool tip), or empty.</summary>
    public string RunBlockedReason => Session.IsActive ? "A run is active: Stop it first."
        : active is null ? "Open or create a script."
        : Latest(active) is not { } r || r.Version != active.Version ? "Validating…"
        : !r.IsValid ? "The script has errors (see Diagnostics)."
        : SelectedEntry is null ? (EntriesNeedingArguments.Count > 0
            ? "No Public Sub of the script runs without arguments, and CharacterStudio cannot pass entry arguments (" + string.Join(", ", EntriesNeedingArguments) + ")."
            : "The script has no Public Sub entry.")
        : Stage.Bindings.HasProblem ? Stage.Bindings.Problem ?? "" : "";

    void Start(bool debug)
    {
        if (active is null || SelectedEntry is not { } entry) return;
        var snapshot = Latest(active) is { } r && r.Version == active.Version ? r : Analyzer.AnalyzeNow(active);
        if (!snapshot.IsValid) { Status = "Not run: the script has errors (see Diagnostics)."; return; }
        var set = BreakpointsOf(active);
        Session.Breakpoints = set;
        ScriptPackageRun? package = null;
        if (active.Package is { } link)
        {
            // a package script runs from an immutable snapshot of the package with exactly the analyzed text
            if (!link.IsAlive) { Status = "Not run: the script is no longer part of the open package."; return; }
            package = link.CreateRun(snapshot.Text, out var problem);
            if (package is null) { Status = "Not run: " + problem; return; }
        }
        if (!Session.Start(snapshot, entry, set, debug, out var refusal, package)) { Status = "Not run: " + refusal; return; }
        Status = runStatus = (debug ? "Debugging " : "Running ") + entry + " of " + active.Title + (package is not null ? " (package snapshot: later package edits apply to the next Run or Debug, not to Restart)" : "");
        if (Session.State is not (ScriptSessionState.Starting or ScriptSessionState.Running or ScriptSessionState.Suspended)) { Status = ""; runStatus = null; }   // it already ended
        RefreshExecution();
    }

    /// <summary>Restart (the session's command) ran or was refused: the status line says which snapshot runs, or why nothing runs.</summary>
    void OnRestartAttempted(string? refusal)
    {
        if (disposed) return;
        if (refusal is not null) { runStatus = null; Status = "Restart refused: " + refusal; return; }
        if (Session.State is not (ScriptSessionState.Starting or ScriptSessionState.Running or ScriptSessionState.Suspended)) return;   // it already ended
        Status = runStatus = "Restarted " + Session.Entry + " of " + Session.Document?.Title
            + (Session.PackageRun is not null
                ? " (same snapshot: the text and package of the last Run or Debug; package edits since then need a fresh Run or Debug)"
                : " (same snapshot as the last Run or Debug)");
        RefreshExecution();
    }

    /// <summary>Editor read-only state, the execution marker and command enablement from the session.</summary>
    void RefreshExecution()
    {
        Editor.IsReadOnly = active is not null && IsRunning(active);
        if (!Session.IsSuspended) Editor.SetExecutionMarker(null, true); else ShowExecutionPoint(reveal: false);
        Changed(nameof(IsReadOnlyBecauseRunning)); Changed(nameof(RunBlockedReason));
        RefreshCommands();
    }

    /// <summary>True while the active document is the text of the active run (it cannot be edited until the run ends).</summary>
    public bool IsReadOnlyBecauseRunning => active is not null && IsRunning(active);

    /// <summary>Marks the current statement when the editor shows the suspended document; never switches documents by itself.</summary>
    void ShowExecutionPoint(bool reveal)
    {
        if (!Session.IsSuspended || !ReferenceEquals(Session.Document, active) || active!.Version != Session.SnapshotVersion)
        {
            if (Session.IsSuspended && reveal && !ReferenceEquals(Session.Document, active)) Status = $"Paused in {Session.Document?.Title} — select it to see the statement.";
            return;
        }
        var frame = Session.SelectedFrame ?? Session.CallStack.FirstOrDefault();
        if (frame?.Span is not { } span) return;
        Editor.SetExecutionMarker(span, frame.IsTop);
        if (reveal) Editor.Reveal(span, select: false);
    }

    /// <summary>A request of the debugger panels (stack frame, breakpoint, event): switches to the document the user chose.</summary>
    void Navigate(ScriptNavigationRequest request)
    {
        if (request.Document is not { } document || !Documents.Contains(document)) return;
        if (request.Kind == ScriptNavigationKind.ExecutionPoint && !ReferenceEquals(document, active)) return;
        ActiveDocument = document;
        if (request.Span is { } span && request.SnapshotVersion == document.Version) Editor.Reveal(span, select: request.Kind is ScriptNavigationKind.Event);
        else Editor.GoToLine(request.Line);
        if (request.Kind is ScriptNavigationKind.ExecutionPoint or ScriptNavigationKind.CallerFrame) ShowExecutionPoint(reveal: false);
    }

    void OnStageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ScriptStage.Problem) && Stage.Problem is { } problem)
            Session.Events.AddRuntimeProblem(Stage.LogicalTimeMs, "stage", problem);
        if (e.PropertyName == nameof(ScriptStage.IsIdle)) RefreshCommands();
    }

    /// <summary>The Character editor opened, closed or edited its character: the binding rows follow (a running snapshot does not).</summary>
    public void OnEditableCharacterChanged() => Stage.Bindings.RefreshEditableCharacter();

    void RefreshCommands()
    {
        SaveCommand.Refresh(); SaveAsCommand.Refresh(); CloseCommand.Refresh(); ValidateCommand.Refresh();
        RunCommand.Refresh(); DebugCommand.Refresh(); ToggleBreakpointCommand.Refresh();
        Changed(nameof(RunBlockedReason));
    }

    public void SavePanelSizes(double left, double stage, double bottom, int bottomTab)
        => settings.Update(s => s with { LeftPanelWidth = left, StagePanelWidth = stage, BottomPanelHeight = bottom, BottomPanelTab = bottomTab });

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Analyzer.Analyzed -= OnAnalyzed;
        if (observedLink is not null) observedLink.ContextChanged -= OnPackageContextChanged;
        Session.Dispose();
        Analyzer.Dispose();
        Stage.Dispose();
        frames?.Dispose();
    }
}
