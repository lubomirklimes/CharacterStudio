using System.Collections.ObjectModel;
using System.IO;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Script;

namespace CharacterStudio.App;

/// <summary>What a script requires from its host (CharacterScript.md §8.1, §10.2, §10.3).</summary>
public enum ScriptBindingKind { LoadCharacter, HostCharacter, Resource, HostObject }

/// <summary>Bound: the row is satisfied. Missing: nothing (usable) is chosen. Invalid: the chosen character cannot be read.
/// Unsupported: resources and host objects, which the Script editor does not provide.</summary>
public enum ScriptBindingStatus { Bound, Missing, Invalid, Unsupported }

/// <summary>Where a character choice comes from.</summary>
public enum ScriptCharacterSourceKind
{
    /// <summary>The character opened in the Character editor (project or ACS), frozen when a run starts.</summary>
    EditableCharacter,
    /// <summary>An ACS added to the Script editor's character list.</summary>
    OpenedAcs,
    /// <summary>An ACS file chosen for one binding row.</summary>
    AcsFile,
    /// <summary>The "Choose ACS file…" entry of a row (asks the view for a file).</summary>
    ChooseFile,
}

/// <summary>A character a binding row may name. ACS choices hold their read-only source (loaded once); the editable character is read
/// through the workspace's accessor at validation and run time.</summary>
public sealed class ScriptCharacterChoice
{
    internal ScriptCharacterChoice(ScriptCharacterSourceKind kind, string displayName, string? path, ICharacterSource? source, string? error)
    { Kind = kind; DisplayName = displayName; Path = path; AcsSource = source; Error = error; }

    public ScriptCharacterSourceKind Kind { get; }
    public string DisplayName { get; internal set; }
    /// <summary>The ACS file's full path (ACS choices), or null.</summary>
    public string? Path { get; }
    /// <summary>Why the ACS cannot be read, or null.</summary>
    public string? Error { get; }
    /// <summary>The loaded read-only ACS source (ACS choices that loaded), or null.</summary>
    public ICharacterSource? AcsSource { get; }
    public string SourceType => SourceTypeText(Kind);
    internal static string SourceTypeText(ScriptCharacterSourceKind kind) => kind switch
    {
        ScriptCharacterSourceKind.EditableCharacter => "Editable character",
        ScriptCharacterSourceKind.OpenedAcs => "Opened ACS",
        ScriptCharacterSourceKind.AcsFile => "ACS file",
        _ => "",
    };
    public override string ToString() => DisplayName;
}

/// <summary>One requirement of the analyzed script and what satisfies it.</summary>
public sealed class ScriptBindingRow : ScriptObservable
{
    readonly ScriptCharacterBindings owner;
    ScriptCharacterChoice? selected;
    ScriptBindingStatus status;
    string statusText = "", sourceType = "";
    bool updating;

    internal ScriptBindingRow(ScriptCharacterBindings owner, ScriptBindingKind kind, string identifier, string? detail)
    {
        this.owner = owner; Kind = kind; Identifier = identifier; Detail = detail;
    }

    /// <summary>The required identifier: the LoadCharacter id, HostCharacter name, resource id or HostObject name (exact spelling).</summary>
    public string Identifier { get; }
    public ScriptBindingKind Kind { get; }
    public string KindText => Kind switch
    {
        ScriptBindingKind.LoadCharacter => "LoadCharacter",
        ScriptBindingKind.HostCharacter => "HostCharacter",
        ScriptBindingKind.Resource => "Resource",
        _ => "HostObject",
    };
    /// <summary>The interface a HostObject row declares, or null.</summary>
    public string? Detail { get; }
    /// <summary>Character rows can be bound; resource and host object rows cannot, nor rows the script's package provides.</summary>
    public bool IsBindable => !ProvidedByPackage && Kind is ScriptBindingKind.LoadCharacter or ScriptBindingKind.HostCharacter;
    /// <summary>The script is a package script and the package resolves this row (its <c>LoadCharacter</c> ids and resources, CP §6.3).</summary>
    public bool ProvidedByPackage { get; internal init; }
    /// <summary>The choices of this row: the editable character, the opened ACS files, this row's own ACS file, "Choose ACS file…".</summary>
    public ObservableCollection<ScriptCharacterChoice> Choices { get; } = [];

    /// <summary>The bound character. Choosing "Choose ACS file…" asks the view for a file (the selection stays as it was).</summary>
    public ScriptCharacterChoice? Selected
    {
        get => selected;
        set
        {
            if (updating || !IsBindable) return;
            if (value is { Kind: ScriptCharacterSourceKind.ChooseFile })
            {
                Changed();   // the list shows the previous selection again
                owner.RequestFile(this);
                return;
            }
            if (ReferenceEquals(selected, value)) return;
            selected = value; Changed();
            owner.OnRowChanged(this);
        }
    }
    internal void Preset(ScriptCharacterChoice? choice) { selected = choice; Changed(nameof(Selected)); }
    internal ScriptCharacterChoice? FileChoice { get; set; }

    internal void ReplaceChoices(IEnumerable<ScriptCharacterChoice> choices)
    {
        updating = true;
        try
        {
            var list = choices.ToList();
            if (Choices.SequenceEqual(list)) return;
            // Edit the list in place instead of clearing it: a cleared list made the row's drop-down drop its selected item, and the
            // drop-down then stayed empty while the row was still bound (opening another ACS or an editable character).
            for (int i = Choices.Count - 1; i >= 0; i--) if (!list.Contains(Choices[i])) Choices.RemoveAt(i);
            for (int i = 0; i < list.Count; i++)
            {
                int at = Choices.IndexOf(list[i]);
                if (at == i) continue;
                if (at < 0) Choices.Insert(i, list[i]); else Choices.Move(at, i);
            }
        }
        finally { updating = false; }
        Changed(nameof(Selected));
    }

    public ScriptBindingStatus Status { get => status; private set => Set(ref status, value); }
    /// <summary>"Bound", "Missing — …", "Invalid — reason", or why the row is not supported.</summary>
    public string StatusText { get => statusText; private set => Set(ref statusText, value); }
    /// <summary>The bound character's source type (Editable character / Opened ACS / ACS file), or empty.</summary>
    public string SourceType { get => sourceType; private set => Set(ref sourceType, value); }

    /// <summary>One natural line for the view: "Bound to the editable character", "Provided by the package", or the status text.</summary>
    public string Summary => Status != ScriptBindingStatus.Bound ? StatusText
        : ProvidedByPackage && SourceType == "Package" ? "Provided by the package"
        : selected?.Kind switch
        {
            ScriptCharacterSourceKind.EditableCharacter => "Bound to the editable character",
            ScriptCharacterSourceKind.OpenedAcs => "Bound to an opened ACS",
            ScriptCharacterSourceKind.AcsFile => "Bound to an ACS file",
            _ => StatusText,
        };

    internal void Evaluate(Func<ICharacterSource?> editable, ScriptPackageContext? package)
    {
        EvaluateCore(editable, package);
        Changed(nameof(Summary)); Changed(nameof(AccessibleName));
    }

    /// <summary>What a screen reader announces for the row: "LoadCharacter panda: Bound to an opened ACS (Panda.acs)".</summary>
    public string AccessibleName => $"{KindText} {Identifier}: {Summary}" + (Status == ScriptBindingStatus.Bound && selected is { } s && SourceType != "Package" ? $" ({s.DisplayName})" : "");
    public override string ToString() => AccessibleName;

    void EvaluateCore(Func<ICharacterSource?> editable, ScriptPackageContext? package)
    {
        if (ProvidedByPackage && package is not null)
        {
            bool present = Kind == ScriptBindingKind.LoadCharacter ? package.HasCharacter(Identifier) : package.HasResource(Identifier);
            (Status, StatusText, SourceType) = present
                ? (ScriptBindingStatus.Bound, "In the package", "Package")
                : (ScriptBindingStatus.Missing, Kind == ScriptBindingKind.LoadCharacter ? "Missing — the package has no character with this id" : "Missing — the package has no resource with this id", "Package");
            return;
        }
        switch (Kind)
        {
            case ScriptBindingKind.Resource:
                (Status, StatusText, SourceType) = (ScriptBindingStatus.Unsupported, "Not available — needs a package host", ""); return;
            case ScriptBindingKind.HostObject:
                (Status, StatusText, SourceType) = (ScriptBindingStatus.Unsupported, "Not provided by CharacterStudio", ""); return;
        }
        SourceType = selected?.SourceType ?? "";
        if (selected is null) { (Status, StatusText) = (ScriptBindingStatus.Missing, "Missing — choose a character"); return; }
        if (selected.Kind == ScriptCharacterSourceKind.EditableCharacter)
        {
            ICharacterSource? current;
            try { current = editable(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { (Status, StatusText) = (ScriptBindingStatus.Invalid, "Invalid — " + ex.Message); return; }
            if (current is null) { (Status, StatusText) = (ScriptBindingStatus.Missing, "Missing — no character is open in a Character editor"); return; }
            (Status, StatusText) = (ScriptBindingStatus.Bound, "Bound");
            return;
        }
        if (selected.Error is { } error) { (Status, StatusText) = (ScriptBindingStatus.Invalid, "Invalid — " + error); return; }
        (Status, StatusText) = (ScriptBindingStatus.Bound, "Bound");
    }
}

/// <summary>
/// The binding rows of the analyzed script and the Script editor's character list. Every required <c>LoadCharacter</c> id and
/// <c>HostCharacter</c> name (<see cref="ScriptFacts.CharacterIds"/>, <see cref="ScriptFacts.HostCharacters"/>) gets a row bound to the
/// editable character, an opened ACS or an ACS file chosen for that row; resources and host objects get rows that block a run. Script
/// strings are never treated as file paths: ids resolve only through these rows (CharacterScript.md §8.1 "ids are opaque").
/// </summary>
/// <remarks>Auto-binding: a new row is bound to the one choice whose character name or display name equals the id (ignoring case), when
/// exactly one does. Choices are kept across re-analysis by (kind, identifier).</remarks>
public sealed class ScriptCharacterBindings : ScriptObservable
{
    /// <summary>The rows (with their choices) of standalone scripts and of package scripts, kept apart: switching to a package script
    /// and back keeps the standalone script's manual bindings.</summary>
    readonly Dictionary<(ScriptBindingKind, string), ScriptBindingRow> standaloneRows = [], packageRows = [];
    Dictionary<(ScriptBindingKind, string), ScriptBindingRow> rowsByKey;
    readonly ScriptCharacterChoice chooseFile = new(ScriptCharacterSourceKind.ChooseFile, "Choose ACS file…", null, null, null);
    Func<ICharacterSource?> editable = () => null;
    Func<string> editableName = () => "";
    ScriptCharacterChoice? editableChoice;
    ScriptCharacterChoice? selectedCharacter;
    string message = "", problem = "";
    string? signature;
    bool analyzed;
    ScriptPackageContext? package;

    public ScriptCharacterBindings()
    {
        rowsByKey = standaloneRows;
        RemoveCharacterCommand = new(() => RemoveCharacter(SelectedCharacter), () => SelectedCharacter != null);
    }

    /// <summary>The rows of the latest analyzed script, in the order: LoadCharacter ids, HostCharacter names, resources, host objects.</summary>
    public ObservableCollection<ScriptBindingRow> Rows { get; } = [];
    /// <summary>The Script editor's character list (opened ACS files, read-only).</summary>
    public ObservableCollection<ScriptCharacterChoice> Characters { get; } = [];
    public ScriptCharacterChoice? SelectedCharacter
    {
        get => selectedCharacter;
        set { if (Set(ref selectedCharacter, value)) RemoveCharacterCommand.Refresh(); }
    }
    public RelayCommand RemoveCharacterCommand { get; }
    /// <summary>The latest list operation's message (an ACS that could not be read), or empty.</summary>
    public string Message { get => message; private set => Set(ref message, value); }
    /// <summary>Why the current rows cannot run (empty when they can): missing or invalid bindings, resources, host objects.</summary>
    public string Problem { get => problem; private set => Set(ref problem, value); }
    public bool HasProblem => problem.Length > 0;

    /// <summary>A row's "Choose ACS file…" entry was picked: the view shows a file dialog and calls <see cref="BindFile"/>.</summary>
    public event EventHandler<ScriptBindingRow>? ChooseFileRequested;
    /// <summary>A binding changed (choice, character list, editable character): the validation environment changed.</summary>
    public event EventHandler? BindingsChanged;

    // ─────────────────────────────── package ───────────────────────────────

    /// <summary>The package of the active script, or null for a standalone script. With a package, <c>LoadCharacter</c> ids and
    /// resources are the package's (CP §6.3, §12.2): their rows are not bound by the user; <c>HostCharacter</c> rows stay bindable and host
    /// objects stay unavailable.</summary>
    public ScriptPackageContext? Package => package;

    /// <summary>Switches between a package context and the standalone workspace (the rows are rebuilt by the next analysis), or refreshes
    /// the package context (same rows, new evaluation). The choices of each mode are kept for when the workspace returns to it: a
    /// standalone script's manual binding survives working on a package script (an automatic re-binding could be ambiguous by then, for
    /// example when the Character editor opened a character of the same name meanwhile).</summary>
    public void SetPackage(ScriptPackageContext? context)
    {
        bool modeChanged = (package is null) != (context is null);
        package = context;
        if (modeChanged)
        {
            rowsByKey = context is null ? standaloneRows : packageRows;
            Rows.Clear(); analyzed = false; signature = null;
            Changed(nameof(Package));
            Reevaluate(force: true);
            return;
        }
        Changed(nameof(Package));
        Reevaluate(force: true);
    }

    // ─────────────────────────────── character list ───────────────────────────────

    /// <summary>The character opened in the Character editor (null accessor result: none) and its display name. Call
    /// <see cref="RefreshEditableCharacter"/> when another character is opened or closed.</summary>
    public void SetEditableCharacter(Func<ICharacterSource?> current, Func<string> displayName)
    {
        editable = current ?? throw new ArgumentNullException(nameof(current));
        editableName = displayName ?? throw new ArgumentNullException(nameof(displayName));
        RefreshEditableCharacter();
    }

    /// <summary>Re-reads whether an editable character is open and its name; rows bound to it keep their choice.</summary>
    public void RefreshEditableCharacter()
    {
        var current = SafeEditable();
        string name = current is null ? "" : SafeName();
        if (current is null)
        {
            if (editableChoice is null) { Reevaluate(force: true); return; }
            var gone = editableChoice; editableChoice = null;
            foreach (var row in Rows.Where(r => ReferenceEquals(r.Selected, gone))) row.Preset(null);
        }
        else if (editableChoice is null) editableChoice = new(ScriptCharacterSourceKind.EditableCharacter, Label(name), null, null, null);
        else editableChoice.DisplayName = Label(name);
        RefreshChoices(autoBind: true, force: true);
        static string Label(string name) => name.Length > 0 ? name + " (editable)" : "Editable character";
    }

    /// <summary>Adds an ACS file (2.x or 1.5) to the character list, loaded once and read-only. False with the reason when it cannot be
    /// read (the list is unchanged).</summary>
    public bool AddAcsFile(string path, out string? error)
    {
        var choice = LoadAcs(ScriptCharacterSourceKind.OpenedAcs, path);
        if (choice.Error is { } e) { error = Message = $"Cannot open {System.IO.Path.GetFileName(path)}: {e}"; return false; }
        error = null; Message = "";
        Characters.Add(choice); SelectedCharacter = choice;
        RefreshChoices(autoBind: true, force: true);
        return true;
    }

    /// <summary>Removes an ACS from the character list; rows bound to it become Missing.</summary>
    public void RemoveCharacter(ScriptCharacterChoice? choice)
    {
        if (choice is null || !Characters.Remove(choice)) return;
        foreach (var row in Rows.Where(r => ReferenceEquals(r.Selected, choice))) row.Preset(null);
        if (ReferenceEquals(SelectedCharacter, choice)) SelectedCharacter = Characters.FirstOrDefault();
        RefreshChoices(autoBind: false, force: true);
    }

    /// <summary>Binds <paramref name="row"/> to an ACS file of its own (loaded once, read-only). An unreadable file binds as Invalid.</summary>
    public bool BindFile(ScriptBindingRow row, string path, out string? error)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.IsBindable || !Rows.Contains(row)) { error = "This requirement cannot be bound to a character."; return false; }
        var choice = LoadAcs(ScriptCharacterSourceKind.AcsFile, path);
        row.FileChoice = choice;
        row.ReplaceChoices(ChoicesFor(row));
        row.Preset(choice);
        OnRowChanged(row);
        error = choice.Error;
        return error is null;
    }

    internal void RequestFile(ScriptBindingRow row) => ChooseFileRequested?.Invoke(this, row);

    static ScriptCharacterChoice LoadAcs(ScriptCharacterSourceKind kind, string path)
    {
        string full;
        try { full = System.IO.Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return new(kind, path, path, null, ex.Message); }
        string display = System.IO.Path.GetFileName(full);
        try
        {
            var source = CharacterFile.Open(full);
            string? name = source.Character.Names.FirstOrDefault()?.Name;
            if (!string.IsNullOrWhiteSpace(name) && !string.Equals(name, System.IO.Path.GetFileNameWithoutExtension(full), StringComparison.OrdinalIgnoreCase))
                display = $"{name} ({display})";
            return new(kind, display, full, source, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AcsFormatException or InvalidDataException or ArgumentException or NotSupportedException)
        { return new(kind, display, full, null, ex.Message); }
    }

    // ─────────────────────────────── rows ───────────────────────────────

    /// <summary>Rebuilds the rows from the facts of an analysis (null: the script could not be read; the rows stay as they were).</summary>
    public void Update(ScriptFacts? facts)
    {
        if (facts is null) return;
        var keys = new List<(ScriptBindingKind Kind, string Id, string? Detail)>();
        foreach (var id in facts.CharacterIds) keys.Add((ScriptBindingKind.LoadCharacter, id, null));
        foreach (var name in facts.HostCharacters) keys.Add((ScriptBindingKind.HostCharacter, name, null));
        foreach (var id in facts.ResourceIds.Concat(facts.ResStringIds).Distinct(StringComparer.Ordinal)) keys.Add((ScriptBindingKind.Resource, id, null));
        foreach (var o in facts.HostObjects) keys.Add((ScriptBindingKind.HostObject, o.Name, o.Interface));
        var distinct = keys.DistinctBy(k => (k.Kind, k.Id)).ToList();
        bool same = analyzed && distinct.Count == Rows.Count && distinct.Select(k => (k.Kind, k.Id)).SequenceEqual(Rows.Select(r => (r.Kind, r.Identifier)))
            && distinct.Zip(Rows).All(p => p.First.Detail == p.Second.Detail);
        analyzed = true;
        if (same) { Reevaluate(); return; }
        var rows = new List<ScriptBindingRow>();
        foreach (var (kind, id, detail) in distinct)
        {
            bool provided = package is not null && kind is ScriptBindingKind.LoadCharacter or ScriptBindingKind.Resource;
            if (!rowsByKey.TryGetValue((kind, id), out var row) || row.Detail != detail || row.ProvidedByPackage != provided)
            {
                row = new ScriptBindingRow(this, kind, id, detail) { ProvidedByPackage = provided };
                rowsByKey[(kind, id)] = row;
                if (row.IsBindable) { row.ReplaceChoices(ChoicesFor(row)); row.Preset(AutoBind(row)); }
            }
            rows.Add(row);
        }
        Rows.Clear();
        foreach (var r in rows) Rows.Add(r);
        RefreshChoices(autoBind: true);
    }

    internal void OnRowChanged(ScriptBindingRow row) => Reevaluate(force: true);

    IEnumerable<ScriptCharacterChoice> SharedChoices()
    {
        if (editableChoice is not null) yield return editableChoice;
        foreach (var c in Characters) yield return c;
    }
    IEnumerable<ScriptCharacterChoice> ChoicesFor(ScriptBindingRow row)
    {
        foreach (var c in SharedChoices()) yield return c;
        if (row.FileChoice is { } f) yield return f;
        yield return chooseFile;
    }

    ScriptCharacterChoice? AutoBind(ScriptBindingRow row)
    {
        var matches = SharedChoices().Where(c => Matches(c, row.Identifier)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }
    bool Matches(ScriptCharacterChoice c, string id)
    {
        var names = new List<string>();
        if (c.Kind == ScriptCharacterSourceKind.EditableCharacter)
        {
            names.Add(SafeName());
            names.Add(System.IO.Path.GetFileNameWithoutExtension(SafeName()));               // "owl" for an opened owl.acs, as for an ACS file choice
            try { if (editable()?.Character.Names.FirstOrDefault()?.Name is { } n) names.Add(n); } catch (Exception ex) when (ex is not OutOfMemoryException) { }
        }
        else
        {
            if (c.Path is { } p) names.Add(System.IO.Path.GetFileNameWithoutExtension(p));
            if (c.AcsSource?.Character.Names.FirstOrDefault()?.Name is { } n) names.Add(n);
        }
        return names.Any(n => n.Length > 0 && string.Equals(n.Trim(), id, StringComparison.OrdinalIgnoreCase));
    }

    void RefreshChoices(bool autoBind, bool force = false)
    {
        foreach (var row in Rows.Where(r => r.IsBindable))
        {
            var keep = row.Selected;
            row.ReplaceChoices(ChoicesFor(row));
            if (keep is not null && !row.Choices.Contains(keep)) row.Preset(null);
            else if (keep is null && autoBind) row.Preset(AutoBind(row));
        }
        Reevaluate(force);
    }

    /// <summary>Re-evaluates every row; raises <see cref="BindingsChanged"/> when the rows' state changed or <paramref name="force"/> (an
    /// explicit change: a choice, the character list, the editable character), never merely because the rows were read again.</summary>
    void Reevaluate(bool force = false)
    {
        foreach (var row in Rows) row.Evaluate(SafeEditable, package);
        Problem = Describe(Rows);
        Changed(nameof(HasProblem));
        string state = string.Join("\n", Rows.Select(r =>
            $"{r.Kind}|{r.Identifier}|{r.Status}|{r.StatusText}|{(r.Selected is { } c ? System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(c) : 0)}"));
        if (!force && state == signature) return;
        signature = state;
        BindingsChanged?.Invoke(this, EventArgs.Empty);
    }

    static string Describe(IEnumerable<ScriptBindingRow> rows)
    {
        var reasons = new List<string>();
        foreach (var row in rows)
        {
            switch (row.Status)
            {
                case ScriptBindingStatus.Bound: break;
                case ScriptBindingStatus.Missing when row.ProvidedByPackage: reasons.Add($"{row.KindText} \"{row.Identifier}\" is not in the package"); break;
                case ScriptBindingStatus.Missing: reasons.Add($"{row.KindText} \"{row.Identifier}\" is not bound"); break;
                case ScriptBindingStatus.Invalid: reasons.Add($"{row.KindText} \"{row.Identifier}\": {row.StatusText}"); break;
                default:
                    reasons.Add(row.Kind == ScriptBindingKind.Resource
                        ? $"resource \"{row.Identifier}\" is not available (resources need a package host)"
                        : $"host object \"{row.Identifier}\"{(row.Detail is { } d ? $" ({d})" : "")} is not provided by CharacterStudio");
                    break;
            }
        }
        return reasons.Count == 0 ? "" : "Cannot run: " + string.Join("; ", reasons) + ".";
    }

    ICharacterSource? SafeEditable()
    {
        try { return editable(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }
    string SafeName()
    {
        try { return editableName() ?? ""; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return ""; }
    }

    // ─────────────────────────────── environment and run bindings ───────────────────────────────

    /// <summary>The character description validation and <c>createInstance</c> use: animation names (as the runtime lists them), state
    /// names and the animations the source cannot provide.</summary>
    public static ScriptCharacterDescription Describe(string id, ICharacterSource source)
    {
        var c = source.Character;
        return new(id, [.. c.Animations.Select(a => a.Name)], [.. c.States.Keys]) { UnavailableAnimations = [.. source.UnavailableAnimations.Keys] };
    }

    /// <summary>The source a bound row names now (the live editable character, not a snapshot), or null.</summary>
    ICharacterSource? Current(ScriptBindingRow row) => row.Status != ScriptBindingStatus.Bound ? null
        : row.Selected?.Kind == ScriptCharacterSourceKind.EditableCharacter ? SafeEditable() : row.Selected?.AcsSource;

    /// <summary>
    /// The validation environment matching <see cref="CreateBindings"/>: the bound LoadCharacter ids with their animations and states
    /// (an invalid binding is described as <c>IsInvalid</c>, a missing one is absent, so validation reports it), the bound HostCharacter
    /// names, no resources and no host objects (the Script editor provides neither). Before the first analysis nothing is checked.
    /// <paramref name="facts"/>, when given, updates the rows first.
    /// </summary>
    public ScriptEnvironment Environment(ScriptFacts? facts)
    {
        Update(facts);
        if (package is { } p)
            return new ScriptEnvironment
            {
                // CP §12.1: the package's characters and the resources visible to this variant; host characters as bound here
                Characters = p.Characters, Resources = p.Resources,
                HostCharacters = [.. Rows.Where(r => r.Kind == ScriptBindingKind.HostCharacter && r.Status == ScriptBindingStatus.Bound).Select(r => r.Identifier)],
                HostObjects = [],
            };
        if (!analyzed) return new ScriptEnvironment();
        var characters = new List<ScriptCharacterDescription>();
        foreach (var row in Rows.Where(r => r.Kind == ScriptBindingKind.LoadCharacter))
        {
            if (row.Status == ScriptBindingStatus.Invalid) { characters.Add(new(row.Identifier, [], []) { IsInvalid = true }); continue; }
            if (Current(row) is not { } source) continue;
            try { characters.Add(Describe(row.Identifier, source)); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { characters.Add(new(row.Identifier, [], []) { IsInvalid = true }); }
        }
        return new ScriptEnvironment
        {
            Characters = characters,
            HostCharacters = [.. Rows.Where(r => r.Kind == ScriptBindingKind.HostCharacter && r.Status == ScriptBindingStatus.Bound).Select(r => r.Identifier)],
            Resources = [],
            HostObjects = [],
        };
    }

    /// <summary>What code completion may offer: the bound characters by LoadCharacter id, and by HostCharacter name where no LoadCharacter
    /// id has the same spelling; no host interfaces.</summary>
    public ScriptCompletionContext CompletionContext()
    {
        var list = new List<ScriptCharacterDescription>();
        if (package is { } p) list.AddRange(p.Characters);
        foreach (var row in Rows.Where(r => r.IsBindable).OrderBy(r => r.Kind))
        {
            if (list.Exists(d => d.Id == row.Identifier) || Current(row) is not { } source) continue;
            try { list.Add(Describe(row.Identifier, source)); } catch (Exception ex) when (ex is not OutOfMemoryException) { }
        }
        if (package is { } pk)
            return new ScriptCompletionContext(list, [], [.. pk.Resources.GroupBy(r => r.Id, StringComparer.Ordinal)
                .Select(g => new ScriptCompletionResource(g.Key, g.First().Type, [.. g.Select(r => r.Language ?? "neutral")]))], pk.Languages, IsPackage: true);
        return new ScriptCompletionContext(list, []);
    }

    /// <summary>
    /// The bindings of one run from the current rows (updated from <paramref name="facts"/>): the resolver maps each LoadCharacter id to a
    /// frozen source (one <see cref="EditableCharacterSnapshot"/> of the editable character per run; an ACS is immutable and used as
    /// loaded), the character descriptions of every bound id, and for each HostCharacter row an agent made by
    /// <paramref name="hostAgent"/> from the frozen source. Null with the reason when a requirement is missing or invalid, or the script
    /// needs resources or host objects.
    /// </summary>
    public ScriptBindings? CreateBindings(ScriptFacts facts, Func<string, ICharacterSource, CharacterAgent>? hostAgent, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(facts);
        Update(facts);
        Reevaluate();
        if (Problem.Length > 0) { problem = Problem; return null; }
        EditableCharacterSnapshot? snapshot = null;
        var frozen = new Dictionary<string, ICharacterSource>(StringComparer.Ordinal);
        var descriptions = new List<ScriptCharacterDescription>();
        var hostSources = new List<(string Name, ICharacterSource Source)>();
        try
        {
            foreach (var row in Rows.Where(r => r.IsBindable))
            {
                ICharacterSource source;
                if (row.Selected!.Kind == ScriptCharacterSourceKind.EditableCharacter)
                {
                    if (snapshot is null)
                    {
                        var current = SafeEditable();
                        if (current is null) { problem = $"Cannot run: {row.KindText} \"{row.Identifier}\": no character is open in a Character editor."; return null; }
                        snapshot = new EditableCharacterSnapshot(current);
                    }
                    source = snapshot;
                }
                else source = row.Selected.AcsSource!;
                if (row.Kind == ScriptBindingKind.LoadCharacter) { frozen[row.Identifier] = source; descriptions.Add(Describe(row.Identifier, source)); }
                else hostSources.Add((row.Identifier, source));
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            problem = "Cannot run: the editable character could not be captured: " + ex.Message; return null;
        }
        if (hostSources.Count > 0 && hostAgent is null) { problem = "Cannot run: host characters need a stage."; return null; }
        var bindings = new ScriptBindings
        {
            Resolver = new ScriptResolver { Characters = id => frozen.GetValueOrDefault(id) },
            CharacterDescriptions = descriptions,
        };
        foreach (var (name, source) in hostSources)
        {
            try { bindings.Characters[name] = hostAgent!(name, source); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                problem = $"Cannot run: HostCharacter \"{name}\" could not be created: {ex.Message}"; return null;
            }
        }
        problem = null;
        return bindings;
    }

}
