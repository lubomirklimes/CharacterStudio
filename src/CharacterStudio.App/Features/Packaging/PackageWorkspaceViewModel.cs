using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Threading;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Pack;
using CharacterRuntime.Script;
using CharacterRuntime.Wpf;
using CharacterStudio.Core.Packaging;

namespace CharacterStudio.App;

/// <summary>What the centre panel of the Package editor shows.</summary>
public enum PackageCentreKind { Empty, Metadata, Character, Script, Resource, Localization, Group }

/// <summary>
/// The Package editor: one CharacterPack document (new or opened from a <c>.charpack</c>), its contents tree, the editors of the
/// selected item, validation with the SDK (structure automatically after each edit; content and deep on request; results of an older
/// revision are marked outdated), Build CharacterPack, the localization table and the link of the package's scripts to the Script
/// workspace (editing, running and debugging them there). Package construction and validation live in CharacterStudio.Core.Packaging;
/// this class only arranges them for the window.
/// </summary>
public sealed class PackageWorkspaceViewModel : ScriptObservable, IDisposable
{
    readonly ScriptSettingsStore settings;
    readonly Func<ScriptWorkspaceViewModel> scripts;
    /// <summary>The Script editor when it exists (null: no Script editor is open, so no package script is open in it).</summary>
    readonly Func<ScriptWorkspaceViewModel?> openScripts;
    readonly Dispatcher dispatcher;
    readonly DispatcherTimer validationTimer;
    readonly Dictionary<Guid, PackageScriptLink> links = [];
    readonly Dictionary<Guid, (ReadOnlyMemory<byte> Bytes, PackageCharacterInfo? Info, string? Problem)> characterInfo = [];
    PackageDocument? document;
    PackageTreeNode? selectedNode;
    object? editor;
    PackageCentreKind centre;
    string status = "", buildLog = "", previewLanguage = "", validationSummary = "";
    bool busy, disposed;
    int validationGeneration;
    PackageValidation? lastValidation;
    int lastValidationRevision = -1;
    WindowsAudioSink? audio;

    /// <param name="scripts">The Script editor, created and shown when a package script is opened or navigated to.</param>
    /// <param name="openScripts">The Script editor only when it already exists (default: <paramref name="scripts"/>); questions about open
    /// package scripts never create one.</param>
    public PackageWorkspaceViewModel(ScriptSettingsStore settings, Func<ScriptWorkspaceViewModel> scripts, Func<ScriptWorkspaceViewModel?>? openScripts = null)
    {
        this.settings = settings; this.scripts = scripts; this.openScripts = openScripts ?? scripts;
        dispatcher = Dispatcher.CurrentDispatcher;
        validationTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(450), DispatcherPriority.Background, (_, _) => { validationTimer!.Stop(); _ = ValidateAsync(PackValidationLevel.Structure, automatic: true); }, dispatcher);
        validationTimer.Stop();

        NewCommand = new(() => _ = NewAsync(), () => !busy);
        OpenCommand = new(() =>
        {
            if (PickOpenPath?.Invoke() is not { } p) return;
            // another kind of document chosen in this editor's Open dialog opens in its own editor
            if (DocumentKinds.Classify(p) is { } kind && kind != DocumentKind.Package && OpenOtherDocument is { } other) other(p);
            else _ = OpenAsync(p);
        }, () => !busy);
        OpenRecentCommand = new(p => _ = OpenAsync(p!), p => !busy && !string.IsNullOrEmpty(p));
        SaveCommand = new(() => _ = SaveAsync(saveAs: false), () => CanWrite);
        SaveAsCommand = new(() => _ = SaveAsync(saveAs: true), () => CanWrite);
        CloseCommand = new(() => _ = CloseAsync(), () => document is not null && !busy);
        ValidateStructureCommand = new(() => _ = ValidateAsync(PackValidationLevel.Structure), () => document is not null && !busy);
        ValidateContentCommand = new(() => _ = ValidateAsync(PackValidationLevel.Content), () => document is not null && !busy);
        ValidateDeepCommand = new(() => _ = ValidateAsync(PackValidationLevel.Deep), () => document is not null && !busy);
        BuildCommand = new(() => _ = BuildAsync(), () => document is not null && !busy);
        AddCharacterFileCommand = new(AddCharacterFiles, CanEdit);
        AddCharacterFromWorkspaceCommand = new(AddCharacterFromWorkspace, CanEdit);
        AddScriptFileCommand = new(AddScriptFiles, CanEdit);
        NewScriptCommand = new(NewScript, CanEdit);
        AddScriptFromWorkspaceCommand = new(AddScriptFromWorkspace, () => CanEdit() && this.openScripts() is { ActiveDocument: { IsEmbedded: false } });
        AddResourceFileCommand = new(AddResourceFiles, CanEdit);
        NewTextResourceCommand = new(NewTextResource, CanEdit);
        RemoveCommand = new(() => _ = RemoveSelectedAsync(), () => CanEdit() && SelectedItem is not null);
        ReplaceCommand = new(ReplaceSelected, () => CanEdit() && SelectedItem is not null);
        OpenScriptCommand = new(() => OpenScript(SelectedItem as PackageScript), () => SelectedItem is PackageScript);
        OpenCharacterCommand = new(() => OpenCharacterInWorkspace(SelectedItem as PackageCharacter), () => SelectedItem is PackageCharacter);
        AddVariantCommand = new(() => AddVariant(SelectedItem), () => CanEdit() && SelectedItem is PackageResource or PackageScript);
        AddLanguageCommand = new(l => AddLanguage(l), l => CanEdit() && !string.IsNullOrWhiteSpace(l));
        RemoveLanguageCommand = new(l => RemoveLanguage(l), l => CanEdit() && !string.IsNullOrWhiteSpace(l));
        MoveLanguageUpCommand = new(l => MoveLanguage(l, -1), l => CanEdit() && !string.IsNullOrWhiteSpace(l));
        PlayAudioCommand = new(PlayAudio, () => SelectedItem is PackageResource r && PackageAssets.IsAudio(r.Type));
        StopAudioCommand = new(() => audio?.Stop());
        UseAcsGuidCommand = new(() => (editor as PackageCharacterEditor)?.UseAcsGuid(), () => CanEdit() && editor is PackageCharacterEditor { Info: not null });
        UseEstimatedDurationCommand = new(() => (editor as PackageResourceEditor)?.UseEstimatedDuration(), () => CanEdit() && editor is PackageResourceEditor { IsMpeg: true });
        SyncDeclarationsCommand = new(SyncDeclarations, () => CanEdit() && SelectedItem is PackageScript);
    }

    // ─────────────────────────── host callbacks (dialogs) ───────────────────────────
    public Func<string?>? PickOpenPath { get; set; }
    /// <summary>Save dialog: (title, suggested file name, initial folder) → path or null.</summary>
    public Func<string, string, string?, string?>? PickSavePath { get; set; }
    /// <summary>Open dialog for files to add: (title, filter, multiple) → paths (empty when cancelled).</summary>
    public Func<string, string, bool, string[]>? PickFiles { get; set; }
    /// <summary>Unsaved-changes question for the package (its title).</summary>
    public Func<string, Task<UnsavedChoice>>? UnsavedPrompt { get; set; }
    /// <summary>A yes/no question (message, title) → true for yes.</summary>
    public Func<string, string, bool>? Confirm { get; set; }
    /// <summary>A yes/no/cancel question (message, title) → true, false or null.</summary>
    public Func<string, string, bool?>? Ask { get; set; }
    /// <summary>A package file was opened or saved successfully (the application's recent documents).</summary>
    public event Action<string>? DocumentUsed;
    /// <summary>Shows the Script editor (after a package script was opened there).</summary>
    public Action? ShowScriptWorkspace { get; set; }
    /// <summary>Opens a document that is not a package (a character, project or script) in its own editor.</summary>
    public Action<string>? OpenOtherDocument { get; set; }
    /// <summary>Opens an ACS file in a Character editor.</summary>
    public Func<string, Task<bool>>? OpenInCharacterWorkspace { get; set; }
    /// <summary>The character of the active Character editor as ACS bytes (an editable project compiled to a snapshot).</summary>
    public Func<(byte[]? Bytes, string Name, string? Problem)>? CharacterWorkspaceSnapshot { get; set; }

    // ─────────────────────────── commands ───────────────────────────
    public RelayCommand NewCommand { get; }
    public RelayCommand OpenCommand { get; }
    public RelayCommand<string> OpenRecentCommand { get; }
    public RelayCommand SaveCommand { get; }
    public RelayCommand SaveAsCommand { get; }
    public RelayCommand CloseCommand { get; }
    public RelayCommand ValidateStructureCommand { get; }
    public RelayCommand ValidateContentCommand { get; }
    public RelayCommand ValidateDeepCommand { get; }
    public RelayCommand BuildCommand { get; }
    public RelayCommand AddCharacterFileCommand { get; }
    public RelayCommand AddCharacterFromWorkspaceCommand { get; }
    public RelayCommand AddScriptFileCommand { get; }
    public RelayCommand NewScriptCommand { get; }
    public RelayCommand AddScriptFromWorkspaceCommand { get; }
    public RelayCommand AddResourceFileCommand { get; }
    public RelayCommand NewTextResourceCommand { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand ReplaceCommand { get; }
    public RelayCommand OpenScriptCommand { get; }
    public RelayCommand OpenCharacterCommand { get; }
    public RelayCommand AddVariantCommand { get; }
    public RelayCommand<string> AddLanguageCommand { get; }
    public RelayCommand<string> RemoveLanguageCommand { get; }
    public RelayCommand<string> MoveLanguageUpCommand { get; }
    public RelayCommand PlayAudioCommand { get; }
    public RelayCommand StopAudioCommand { get; }
    public RelayCommand UseAcsGuidCommand { get; }
    public RelayCommand UseEstimatedDurationCommand { get; }
    public RelayCommand SyncDeclarationsCommand { get; }

    // ─────────────────────────── state ───────────────────────────
    public PackageDocument? Document => document;
    public bool HasDocument => document is not null;
    public string Title => document is null ? "" : document.Title + (document.IsModified ? " *" : "") + (document.IsReadOnly ? " (read-only)" : "");
    public string Status { get => status; set => Set(ref status, value ?? ""); }
    public bool IsBusy { get => busy; private set { if (Set(ref busy, value)) RefreshCommands(); } }
    public string BuildLog { get => buildLog; private set => Set(ref buildLog, value); }
    public IReadOnlyList<string> RecentPackages => settings.Current.RecentPackages;
    public ScriptSettings Settings => settings.Current;
    public ObservableCollection<PackageTreeNode> Tree { get; } = [];
    public ObservableCollection<PackageDiagnosticRow> Diagnostics { get; } = [];
    public string ValidationSummary { get => validationSummary; private set => Set(ref validationSummary, value); }
    public PackageCentreKind Centre { get => centre; private set => Set(ref centre, value); }
    /// <summary>The editor of the selection: <see cref="PackageMetadataEditor"/> or a <see cref="PackageItemEditor"/>.</summary>
    public object? Editor { get => editor; private set { if (Set(ref editor, value)) RefreshCommands(); } }
    public PackageItem? SelectedItem => selectedNode?.Item is { } key ? document?.Content.Find(key) : null;
    public PackageCharacterInfo? SelectedCharacterInfo => SelectedItem is PackageCharacter c ? Describe(c).Info : null;
    public ReadOnlyMemory<byte> SelectedBytes => SelectedItem?.Bytes ?? ReadOnlyMemory<byte>.Empty;
    /// <summary>"1 character · 2 scripts · 0 resources", or empty without a package.</summary>
    public string ContentsSummary => document is null ? ""
        : $"{Count(document.Content.Characters.Count, "character")} · {Count(document.Content.Scripts.Count, "script")} · {Count(document.Content.Resources.Count, "resource")}";

    /// <summary>"1 character", "2 characters", "0 errors": a count with its noun in the right number.</summary>
    internal static string Count(int count, string noun) => count.ToString(CultureInfo.InvariantCulture) + " " + noun + (count == 1 ? "" : "s");

    /// <summary>The package languages and every script's host requirements (CP §5.2, §5.4), with what CharacterStudio can provide.</summary>
    public string HostSummary
    {
        get
        {
            if (document is null) return "";
            var c = document.Content;
            var lines = new List<string> { "Languages: " + (c.Metadata.Languages is { } l ? string.Join(", ", l) : "not declared (und)") };
            foreach (var s in c.Scripts.Select(PackageScripts.Resolve))
            {
                var parts = s.HostCharacters.Select(h => $"HostCharacter {h} (bind it in the Script editor)")
                    .Concat(s.HostObjects.Select(h => $"HostObject {h.Name} ({h.Interface}) — not provided by CharacterStudio: the script cannot run here"));
                if (parts.Any()) lines.Add($"{s.Id}{(s.Language is { } lang ? $" ({lang})" : "")}: {string.Join("; ", parts)}");
            }
            if (lines.Count == 1) lines.Add("No script needs host characters or host objects.");
            return string.Join(Environment.NewLine, lines);
        }
    }
    public ObservableCollection<PackageLocalizationRow> Localization { get; } = [];
    public ObservableCollection<string> LocalizationColumns { get; } = [];
    public string LocalizationSummary { get; private set; } = "";

    public PackageTreeNode? SelectedNode
    {
        get => selectedNode;
        set
        {
            (editor as PackageEditorBase)?.Commit();
            if (!Set(ref selectedNode, value)) return;
            ShowSelection();
        }
    }

    /// <summary>The language a package run and the localization preview prefer (the host's preference, CP §9).</summary>
    public string PreviewLanguage { get => previewLanguage; set { if (Set(ref previewLanguage, value ?? "")) RefreshLocalization(); } }
    public IReadOnlyList<string> PackageLanguages => document?.Content.Metadata.EffectiveLanguages ?? [];
    /// <summary>The preferred languages of a run of a language-neutral script: only the preview language when one is chosen (otherwise the
    /// package's languages, the SDK default). The SDK then falls back by CP §9 step 2 (the language-neutral variant) and step 3 (the variant
    /// in the first package language), exactly as the Localization table's column for that language shows; appending the other package
    /// languages would let their variants win over the language-neutral one.</summary>
    public IReadOnlyList<string> PreviewLanguages(PackageContent content)
        => previewLanguage.Length > 0 ? [previewLanguage] : content.Metadata.EffectiveLanguages;

    bool CanEdit() => document is { IsReadOnly: false } && !busy;
    bool CanWrite => document is { IsReadOnly: false } && !busy;

    // ─────────────────────────── documents ───────────────────────────

    public async Task<bool> NewAsync()
    {
        if (!await CloseAsync()) return false;
        Install(PackageDocument.New(PackageContent.New()));
        Status = "New package: add characters, scripts and resources, then Save or Build.";
        return true;
    }

    public async Task<bool> OpenAsync(string path)
    {
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { Status = "Cannot open " + path + ": " + ex.Message; return false; }
        if (document?.FilePath is { } current && string.Equals(current, full, StringComparison.OrdinalIgnoreCase)) return true;
        if (!await CloseAsync()) return false;
        IsBusy = true;
        PackageOpenResult opened;
        try { opened = await Task.Run(() => PackageFiles.Open(full)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { Status = $"Cannot open {Path.GetFileName(full)}: {ex.Message}"; return false; }
        finally { IsBusy = false; }
        if (!opened.Succeeded)
        {
            Status = $"Cannot open {Path.GetFileName(full)}: {opened.Error}";
            Diagnostics.Clear();
            if (opened.Error is { } e) Diagnostics.Add(new(new PackageDiagnostic(PackageDiagnosticSource.Structure, e.Severity, e.Code, e.Message, e.Path), false));
            return false;
        }
        Install(PackageDocument.Opened(opened.Content!, full, opened.ReadOnlyReason, opened.Notes));
        settings.RememberPackage(full); Changed(nameof(RecentPackages)); DocumentUsed?.Invoke(full);
        var notes = opened.Warnings.Select(w => "Warning: " + w).Concat(opened.Notes).ToArray();
        BuildLog = $"Opened {full}" + (notes.Length > 0 ? Environment.NewLine + string.Join(Environment.NewLine, notes) : "");
        Status = opened.ReadOnlyReason ?? $"Opened {Path.GetFileName(full)}: {Count(opened.Content!.Characters.Count, "character")}, {Count(opened.Content.Scripts.Count, "script")}, {Count(opened.Content.Resources.Count, "resource")}. Nothing runs until you choose a script.";
        return true;
    }

    void Install(PackageDocument next)
    {
        document = next;
        document.ContentChanged += OnContentChanged;
        document.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(PackageDocument.IsModified) or nameof(PackageDocument.Title)) { Changed(nameof(Title)); RefreshLinks(); } };
        characterInfo.Clear();
        lastValidation = null; lastValidationRevision = -1;
        previewLanguage = next.Content.Metadata.EffectiveLanguages[0]; Changed(nameof(PreviewLanguage));
        Diagnostics.Clear(); ValidationSummary = "";
        RebuildTree(select: PackageNodeKind.Package);
        Changed(nameof(Document)); Changed(nameof(HasDocument)); Changed(nameof(Title)); Changed(nameof(PackageLanguages)); Changed(nameof(HostSummary)); Changed(nameof(ContentsSummary)); Changed(nameof(ContentsSummary));
        RefreshCommands();
        validationTimer.Stop(); validationTimer.Start();
    }

    /// <summary>Closes the package after the questions about its scripts open in the Script editor and its unsaved changes; a run of one
    /// of its scripts is stopped. False when the user cancels.</summary>
    public async Task<bool> CloseAsync()
    {
        if (document is null) return true;
        (editor as PackageEditorBase)?.Commit();
        if (openScripts() is { } open && !await open.ClosePackageDocumentsAsync(l => l is PackageScriptLink p && links.ContainsValue(p))) return false;
        if (document.IsModified && !document.IsReadOnly && UnsavedPrompt is not null)
        {
            switch (await UnsavedPrompt(document.Title))
            {
                case UnsavedChoice.Save or UnsavedChoice.SaveAs: if (!await SaveAsync(saveAs: false)) return false; break;
                case UnsavedChoice.Discard: break;
                default: return false;
            }
        }
        foreach (var link in links.Values) link.Close();
        links.Clear();
        audio?.Stop();
        document.ContentChanged -= OnContentChanged;
        document = null;
        validationTimer.Stop(); validationGeneration++;
        selectedNode = null; Editor = null; Centre = PackageCentreKind.Empty;
        Tree.Clear(); Diagnostics.Clear(); Localization.Clear(); ValidationSummary = ""; BuildLog = "";
        Changed(nameof(Document)); Changed(nameof(HasDocument)); Changed(nameof(Title)); Changed(nameof(SelectedNode)); Changed(nameof(PackageLanguages)); Changed(nameof(HostSummary)); Changed(nameof(ContentsSummary));
        RefreshCommands();
        return true;
    }

    /// <summary>Application or workspace closing: the questions of <see cref="CloseAsync"/>.</summary>
    public Task<bool> RequestCloseAsync() => CloseAsync();

    /// <summary>
    /// Applies modified package scripts open in the Script editor first (asked), then writes the package document: the archive is built
    /// with <see cref="PackageFiles.Save"/> into a temporary file, must open with the SDK, and replaces the file atomically.
    /// </summary>
    public async Task<bool> SaveAsync(bool saveAs)
    {
        if (document is null || document.IsReadOnly) return false;
        (editor as PackageEditorBase)?.Commit();
        if (!ApplyOpenScripts("saving")) return false;
        string? path = document.FilePath;
        if (saveAs || path is null)
        {
            path = PickSavePath?.Invoke("Save package", SuggestedFileName(), document.FilePath is { } f ? Path.GetDirectoryName(f) : null);
            if (path is null) return false;
        }
        var content = document.Content;
        int revision = document.Revision;
        var sources = document.SourceFiles.ToArray();
        IsBusy = true; Status = "Saving " + Path.GetFileName(path) + "…";
        PackageWriteResult result;
        try { result = await Task.Run(() => PackageFiles.Save(content, path, sources)); }
        finally { IsBusy = false; }
        ShowWrite(result, "Saved");
        if (!result.Succeeded) return false;
        if (document.Revision == revision) document.MarkSaved(result.Path!);
        settings.RememberPackage(result.Path!); Changed(nameof(RecentPackages)); DocumentUsed?.Invoke(result.Path!);
        RefreshLinks();
        return true;
    }

    /// <summary>
    /// Build CharacterPack: an explicit output file; the archive is built into a temporary file next to it, validated by the SDK at the
    /// structure, content and deep levels, and only a package without errors replaces the output. The package document itself is not changed.
    /// </summary>
    public async Task<PackageWriteResult?> BuildAsync(string? output = null)
    {
        if (document is null) return null;
        (editor as PackageEditorBase)?.Commit();
        if (!ApplyOpenScripts("building")) return null;
        output ??= PickSavePath?.Invoke("Build CharacterPack", SuggestedFileName(release: true), document.FilePath is { } f ? Path.GetDirectoryName(f) : null);
        if (output is null) return null;
        if (document.FilePath is { } own && string.Equals(Path.GetFullPath(output), own, StringComparison.OrdinalIgnoreCase) && document.IsModified)
        {
            if (Confirm?.Invoke("The output is the package file itself, which has unsaved changes. Building writes the current state to it. Continue?", "Build CharacterPack") != true) return null;
        }
        var content = document.Content;
        var sources = document.SourceFiles.ToArray();
        IsBusy = true; Status = "Building " + Path.GetFileName(output) + " (validating structure, content and deep)…";
        BuildLog = $"Building {output}…";
        PackageWriteResult result;
        try { result = await Task.Run(() => PackageFiles.Build(content, output, sources)); }
        finally { IsBusy = false; }
        ShowWrite(result, "Built");
        return result;
    }

    void ShowWrite(PackageWriteResult result, string verb)
    {
        var lines = new List<string>();
        if (result.Succeeded)
        {
            lines.Add($"{verb} {result.Path}");
            lines.Add($"Size {PackageAssets.FormatSize(result.Size)} ({result.Size:N0} bytes) · {Count(result.Characters, "character")}, {Count(result.Scripts, "script")}, {Count(result.Resources, "resource")}");
            lines.Add($"Validation: {result.Report?.Result.ToString() ?? "-"} · digest {result.Digest}");
            Status = $"{verb} {Path.GetFileName(result.Path)} ({PackageAssets.FormatSize(result.Size)}, {result.Report?.Result})";
        }
        else
        {
            lines.Add($"Not {verb.ToLowerInvariant()}: {result.Failure}");
            if (result.Path is { } p && File.Exists(p)) lines.Add("The existing file was not changed.");
            Status = $"Not {verb.ToLowerInvariant()}: {result.Failure}";
        }
        lines.AddRange(result.Diagnostics.Select(d => $"  {(d.IsError ? "error" : "warning")} {d.Code} [{d.Source}] {(d.ItemId is { } i ? d.ItemKind + " " + i + ": " : "")}{d.Message}"));
        BuildLog = string.Join(Environment.NewLine, lines);
        if (result.Report is not null || result.Diagnostics.Count > 0)
            ShowDiagnostics(result.Diagnostics, result.Report is null ? null : PackValidationLevel.Deep, stale: false);
    }

    string SuggestedFileName(bool release = false)
    {
        var m = document!.Content.Metadata;
        string stem = document.FilePath is { } f && !release ? Path.GetFileNameWithoutExtension(f) : m.Id.Split('.').Last() + (release ? "-" + m.Version : "");
        return stem + PackageFiles.Extension;
    }

    /// <summary>Modified package scripts open in the Script editor: apply them (yes), keep the package's text (no) or cancel.</summary>
    bool ApplyOpenScripts(string purpose)
    {
        var modified = (openScripts()?.PackageDocuments(l => l is PackageScriptLink p && links.ContainsValue(p) && p.IsAlive) ?? []).Where(d => d.IsModified).ToArray();
        if (modified.Length == 0) return true;
        var answer = Ask?.Invoke($"{string.Join(", ", modified.Select(d => d.Package!.ItemTitle))} {(modified.Length == 1 ? "has" : "have")} changes in the Script editor that are not applied to the package.\n\nApply them before {purpose}? (No uses the package's current text.)", "Package scripts");
        if (answer is null && Ask is not null) return false;   // Cancel
        if (answer != false) foreach (var d in modified) { try { d.ApplyToPackage(); } catch (InvalidOperationException ex) { Status = ex.Message; return false; } }
        return true;
    }

    // ─────────────────────────── editing ───────────────────────────

    /// <summary>One edit of the package: replaces the authoring state; validation results become outdated.</summary>
    public void Edit(Func<PackageContent, PackageContent> change, string description)
    {
        if (document is null || document.IsReadOnly) return;
        var next = change(document.Content);
        if (ReferenceEquals(next, document.Content)) return;
        document.Update(next);
        Status = description;
    }

    void OnContentChanged(object? sender, EventArgs e)
    {
        if (document is null) return;
        RefreshTree();
        foreach (var link in links.Values) link.RaiseChanged();
        Changed(nameof(Title)); Changed(nameof(PackageLanguages)); Changed(nameof(HostSummary));
        // results of an older revision stay visible but are marked outdated; structure is validated again shortly
        if (lastValidation is not null && lastValidationRevision != document.Revision) ShowDiagnostics(lastValidation.Diagnostics, lastValidation.Level, stale: true);
        if (Centre == PackageCentreKind.Localization) RefreshLocalization();
        validationTimer.Stop(); validationTimer.Start();
        RefreshCommands();
    }

    /// <summary>A rename of a character id: scripts that load it are listed and the author confirms (script text is never rewritten).</summary>
    internal bool ConfirmCharacterRename(PackageCharacter character, string newId)
    {
        if (document is null) return false;
        var users = PackageScripts.ReferencingCharacter(document.Content, character.Id);
        if (users.Count == 0) return true;
        return Confirm?.Invoke($"{string.Join(", ", users.Select(s => s.Id).Distinct())} load{(users.Count == 1 ? "s" : "")} the character with LoadCharacter(\"{character.Id}\"). Scripts are not changed: after the rename they no longer find it until you edit them.\n\nRename \"{character.Id}\" to \"{newId}\"?", "Rename character") ?? false;
    }

    internal bool ConfirmResourceRename(PackageResource resource, string newId)
    {
        if (document is null) return false;
        var users = PackageScripts.ReferencingResource(document.Content, resource.Id);
        bool otherVariants = document.Content.Resources.Count(r => r.Id == resource.Id) > 1;
        if (users.Count == 0 && !otherVariants) return true;
        string message = (users.Count > 0 ? $"{string.Join(", ", users.Select(s => s.Id).Distinct())} use{(users.Count == 1 ? "s" : "")} the resource \"{resource.Id}\" and {(users.Count == 1 ? "is" : "are")} not changed. " : "")
            + (otherVariants ? "Only this language variant is renamed; the other variants keep the id. " : "") + $"\n\nRename to \"{newId}\"?";
        return Confirm?.Invoke(message, "Rename resource") ?? false;
    }

    /// <summary>Package members that name a renamed character follow it (<c>defaultCharacter</c>); scripts are not changed.</summary>
    internal PackageContent RenameReferences(PackageContent content, PackageCharacter before, PackageCharacter after)
        => before.Id != after.Id && content.Metadata.DefaultCharacter == before.Id ? content with { Metadata = content.Metadata with { DefaultCharacter = after.Id } } : content;

    // ─────────────────────────── characters ───────────────────────────

    void AddCharacterFiles()
    {
        foreach (string path in PickFiles?.Invoke("Add characters", "Microsoft Agent characters (*.acs)|*.acs|All files (*.*)|*.*", true) ?? [])
            AddCharacter(path);
    }

    /// <summary>Adds an ACS file (read once; the file is never written). False with the reason in <see cref="Status"/>.</summary>
    public PackageCharacter? AddCharacter(string path)
    {
        if (!CanEdit()) return null;
        byte[] bytes;
        try { bytes = File.ReadAllBytes(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { Status = $"Cannot read {Path.GetFileName(path)}: {ex.Message}"; return null; }
        return AddCharacterBytes(bytes, Path.GetFileNameWithoutExtension(path), PackageItemOrigin.File, Path.GetFullPath(path));
    }

    void AddCharacterFromWorkspace()
    {
        if (CharacterWorkspaceSnapshot?.Invoke() is not { } snapshot) return;
        if (snapshot.Bytes is null) { Status = "Not added: " + snapshot.Problem; return; }
        AddCharacterBytes(snapshot.Bytes, snapshot.Name, PackageItemOrigin.CharacterWorkspace, null);
    }

    /// <summary>Adds character bytes (an ACS file, or the Character editor's snapshot): id from the name, display name and GUID from
    /// the ACS (CP §5.3).</summary>
    public PackageCharacter? AddCharacterBytes(byte[] bytes, string name, PackageItemOrigin origin, string? sourcePath)
    {
        if (document is null) return null;
        var info = PackageAssets.TryDescribeCharacter(bytes, name, out var problem);
        if (info is null) { Status = $"Not added: {name} is not a character the runtime can read ({problem})."; return null; }
        string id = UniqueId(Sanitize(info.Name.Length > 0 && SanitizeOrNull(name) is null ? info.Name : name, "character"), document.Content.Characters.Select(c => c.Id));
        var item = new PackageCharacter
        {
            Id = id, Bytes = bytes, Origin = origin, SourcePath = sourcePath, Guid = info.Guid,
            Name = info.Name.Length > 0 ? PackageText.Plain(info.Name) : null,
        };
        characterInfo[item.Key] = (item.Bytes, info, null);
        Edit(c => c.With(item) is var n && n.Metadata.DefaultCharacter is null ? n with { Metadata = n.Metadata with { DefaultCharacter = id } } : c.With(item), $"Added character {id} ({info.Name})");
        Select(item.Key);
        return item;
    }

    /// <summary>The last open of a package character in a Character editor (tests wait for it).</summary>
    public Task OpenCharacterTask { get; private set; } = Task.CompletedTask;

    void OpenCharacterInWorkspace(PackageCharacter? character)
    {
        if (character is null || OpenInCharacterWorkspace is null) return;
        OpenCharacterTask = OpenCharacterAsync(character, OpenInCharacterWorkspace);
    }

    async Task OpenCharacterAsync(PackageCharacter character, Func<string, Task<bool>> open)
    {
        // The Character editor opens files: the package's exact bytes as a temporary copy (edits there never change the package). The
        // copy is named by its content, so opening the same character again activates the editor that already shows it; the shell
        // deletes the copy when that editor closes.
        string path;
        try
        {
            string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(character.Bytes.Span))[..16].ToLowerInvariant();
            string folder = Path.Combine(Path.GetTempPath(), "CharacterStudio", "package-characters", hash);
            Directory.CreateDirectory(folder);
            path = Path.Combine(folder, character.Id + ".acs");
            if (!File.Exists(path)) File.WriteAllBytes(path, character.Bytes.ToArray());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status = $"Cannot open {character.Id} in the Character editor: {ex.Message}"; return; }
        Status = await open(path)
            ? $"Opened a temporary copy of {character.Id} in the Character editor; to change the package, replace the character with the edited result."
            : $"{character.Id} could not be opened in the Character editor.";
    }

    internal (PackageCharacterInfo? Info, string? Problem) Describe(PackageCharacter c)
    {
        if (characterInfo.TryGetValue(c.Key, out var cached) && cached.Bytes.Equals(c.Bytes)) return (cached.Info, cached.Problem);
        var info = PackageAssets.TryDescribeCharacter(c.Bytes, c.Id, out var problem);
        characterInfo[c.Key] = (c.Bytes, info, problem);
        return (info, problem);
    }

    /// <summary>The package's characters as the validation environment describes them (CP §12.1).</summary>
    internal IReadOnlyList<ScriptCharacterDescription> DescribeCharacters(PackageContent content)
        => [.. content.Characters.Select(c => Describe(c) is { Info: { } i }
            ? ScriptCharacterBindings.Describe(c.Id, i.Source)
            : new ScriptCharacterDescription(c.Id, [], []) { IsInvalid = true })];

    // ─────────────────────────── scripts ───────────────────────────

    void AddScriptFiles()
    {
        foreach (string path in PickFiles?.Invoke("Add scripts", ScriptDocument.FileFilter, true) ?? [])
        {
            byte[] bytes;
            try { bytes = File.ReadAllBytes(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status = $"Cannot read {Path.GetFileName(path)}: {ex.Message}"; continue; }
            AddScriptBytes(bytes, Path.GetFileNameWithoutExtension(path), PackageItemOrigin.File, Path.GetFullPath(path));
        }
    }

    void NewScript()
    {
        var item = AddScriptBytes(PackageScripts.EncodeText(PackageScripts.Template), "script", PackageItemOrigin.Editor, null);
        if (item is not null) OpenScript(item);
    }

    void AddScriptFromWorkspace()
    {
        if (openScripts()?.ActiveDocument is not { IsEmbedded: false } d) return;
        AddScriptBytes(PackageScripts.EncodeText(d.Text, d.HasByteOrderMark), Path.GetFileNameWithoutExtension(d.Title), d.FilePath is null ? PackageItemOrigin.Editor : PackageItemOrigin.File, d.FilePath);
        Status += " (a copy of the Script editor text; the file is not linked)";
    }

    public PackageScript? AddScriptBytes(byte[] bytes, string name, PackageItemOrigin origin, string? sourcePath)
    {
        if (document is null || !CanEdit()) return null;
        string id = UniqueId(Sanitize(name, "script"), document.Content.Scripts.Where(s => s.Language is null).Select(s => s.Id));
        var item = new PackageScript { Id = id, Bytes = bytes, Origin = origin, SourcePath = sourcePath, DeriveDeclarations = true };
        Edit(c =>
        {
            var n = c.With(item);
            if (n.Metadata.DefaultScript is null) n = n with { Metadata = n.Metadata with { DefaultScript = id } };
            if (n.Metadata.RequiredScriptVersion is null) n = n with { Metadata = n.Metadata with { RequiredScriptVersion = PackageScripts.SupportedVersionText } };
            return n;
        }, $"Added script {id}" + (PackageScripts.Declarations(bytes) is { } d ? $" (entries: {string.Join(", ", d.Entries)})" : " (it has syntax errors)"));
        Select(item.Key);
        return item;
    }

    /// <summary>Opens a package script in the Script editor (one document per script entry); Save there applies it to the package.</summary>
    public ScriptDocument? OpenScript(PackageScript? script)
    {
        if (script is null || document is null) return null;
        if (!links.TryGetValue(script.Key, out var link)) links[script.Key] = link = new PackageScriptLink(this, script.Key);
        var opened = scripts().OpenPackageScript(link, script.Text);
        ShowScriptWorkspace?.Invoke();
        return opened;
    }

    void SyncDeclarations()
    {
        if (SelectedItem is not PackageScript s) return;
        if (PackageScripts.Declarations(s.Bytes.Span) is not { } d) { Status = "The script has syntax errors: its entries cannot be read."; return; }
        Edit(c => c.With(s with { DeriveDeclarations = true, Entries = d.Entries, HostCharacters = d.HostCharacters, HostObjects = d.HostObjects }), $"Script {s.Id}: entries and host requirements follow the script text");
        ShowSelection();
    }

    void RefreshLinks() { foreach (var link in links.Values) link.RaiseChanged(); }

    // ─────────────────────────── resources ───────────────────────────

    void AddResourceFiles()
    {
        foreach (string path in PickFiles?.Invoke("Add resources", "Package resources|*.png;*.jpg;*.jpeg;*.wav;*.mp3;*.txt;*.md;*.json|All files (*.*)|*.*", true) ?? [])
            AddResource(path);
    }

    /// <summary>Adds a resource file of a CP §8 media type (the bytes as they are; nothing is transcoded).</summary>
    public PackageResource? AddResource(string path, string? language = null)
    {
        if (document is null || !CanEdit()) return null;
        if (PackageAssets.MediaTypeFor(path) is not { } type) { Status = $"Not added: {Path.GetFileName(path)} is not one of the media types a package can hold (PNG, JPEG, WAV, MP3, text, Markdown, JSON)."; return null; }
        byte[] bytes;
        try { bytes = File.ReadAllBytes(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status = $"Cannot read {Path.GetFileName(path)}: {ex.Message}"; return null; }
        var info = PackageAssets.DescribeResource(type, bytes);
        string id = UniqueId(Sanitize(Path.GetFileNameWithoutExtension(path), "resource"), document.Content.Resources.Where(r => r.Language == language).Select(r => r.Id));
        var item = new PackageResource
        {
            Id = id, Type = type, Language = language, Bytes = bytes, Origin = PackageItemOrigin.File, SourcePath = Path.GetFullPath(path),
            DurationMs = type == "audio/mpeg" ? PackageAssets.SuggestMp3Duration(bytes) : null,
        };
        Edit(c => c.With(item), $"Added resource {id} ({type}{(info.Problem is { } p ? "; " + p : "")}{(item.DurationMs is int d ? $"; durationMs {d} from the MP3 frames — check it" : "")})");
        Select(item.Key);
        return item;
    }

    void NewTextResource()
    {
        if (document is null) return;
        string id = UniqueId("text", document.Content.Resources.Where(r => r.Language is null).Select(r => r.Id));
        var item = new PackageResource { Id = id, Type = "text/plain", Bytes = PackageAssets.EncodeText(""), Origin = PackageItemOrigin.Editor };
        Edit(c => c.With(item), $"Added text resource {id}");
        Select(item.Key);
    }

    /// <summary>A variant of the selected resource or script in another package language (a copy to translate).</summary>
    void AddVariant(PackageItem? item)
    {
        if (document is null || item is null) return;
        var languages = document.Content.Metadata.EffectiveLanguages.Where(l => !LanguageMatches(l, "und")).ToArray();
        var taken = item switch
        {
            PackageResource r => document.Content.Resources.Where(x => x.Id == r.Id).Select(x => x.Language),
            PackageScript s => document.Content.Scripts.Where(x => x.Id == s.Id).Select(x => x.Language),
            _ => [],
        };
        string? language = languages.FirstOrDefault(l => !taken.Any(t => t is not null && LanguageMatches(t, l)));
        if (language is null) { Status = "Every package language already has a variant; add a language first (Localization)."; return; }
        PackageItem variant = item switch
        {
            PackageResource r => r with { Key = Guid.NewGuid(), Language = language, Path = null, Origin = PackageItemOrigin.Editor, SourcePath = null },
            PackageScript s => s with { Key = Guid.NewGuid(), Language = language, Path = null, Origin = PackageItemOrigin.Editor, SourcePath = null },
            _ => throw new InvalidOperationException(),
        };
        Edit(c => c.With(variant), $"Added the {language} variant of {item.Kind} {item.Id} (a copy to translate)");
        Select(variant.Key);
    }

    /// <summary>Creates the variant of a resource or script id for a language from its localization cell (a copy of the effective variant).</summary>
    public void AddVariant(PackageLocalizationRow row, string language)
    {
        if (document is null || !CanEdit()) return;
        PackageItem? source = row.IsScript
            ? document.Content.Scripts.FirstOrDefault(s => s.Id == row.Id && s.Language is null) ?? document.Content.Scripts.FirstOrDefault(s => s.Id == row.Id)
            : document.Content.Resources.FirstOrDefault(r => r.Id == row.Id && r.Language is null) ?? document.Content.Resources.FirstOrDefault(r => r.Id == row.Id);
        if (source is null) return;
        string? lang = language.Length == 0 ? null : language;
        PackageItem variant = source switch
        {
            PackageResource r => r with { Key = Guid.NewGuid(), Language = lang, Path = null, Origin = PackageItemOrigin.Editor, SourcePath = null },
            PackageScript s => s with { Key = Guid.NewGuid(), Language = lang, Path = null, Origin = PackageItemOrigin.Editor, SourcePath = null },
            _ => throw new InvalidOperationException(),
        };
        Edit(c => c.With(variant), $"Added the {(lang ?? "language-neutral")} variant of {source.Kind} {source.Id}");
        Select(variant.Key);
    }

    static bool LanguageMatches(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // ─────────────────────────── languages ───────────────────────────

    public void AddLanguage(string? tag)
    {
        if (document is null || string.IsNullOrWhiteSpace(tag)) return;
        tag = tag.Trim();
        if (!PackageValidation.HasLanguageTagShape(tag) || LanguageMatches(tag, "und")) { Status = $"\"{tag}\" is not a language tag (for example en, cs, de-CH)."; return; }
        var current = document.Content.Metadata.Languages ?? [];
        if (current.Any(l => LanguageMatches(l, tag))) { Status = $"The package already lists {tag}."; return; }
        // a package without a languages member defaults to ["und"]: the first added language replaces that default
        Edit(c => c with { Metadata = c.Metadata with { Languages = [.. current, tag] } }, $"Added language {tag}");
        if (PreviewLanguage.Length == 0 || LanguageMatches(PreviewLanguage, "und")) PreviewLanguage = tag;
    }

    public void RemoveLanguage(string? tag)
    {
        if (document is null || tag is null) return;
        var c0 = document.Content;
        int used = c0.Scripts.Count(s => s.Language is { } l && LanguageMatches(l, tag)) + c0.Resources.Count(r => r.Language is { } l && LanguageMatches(l, tag));
        if (used > 0 && Confirm?.Invoke($"{Count(used, "variant")} {(used == 1 ? "is" : "are")} in {tag}. Remove the language and {(used == 1 ? "that variant" : "those variants")}?", "Remove language") != true) return;
        Edit(c => c with
        {
            Metadata = c.Metadata with { Languages = c.Metadata.Languages?.Where(l => !LanguageMatches(l, tag)).ToArray() is { Length: > 0 } rest ? rest : null },
            Scripts = [.. c.Scripts.Where(s => s.Language is not { } l || !LanguageMatches(l, tag))],
            Resources = [.. c.Resources.Where(r => r.Language is not { } l || !LanguageMatches(l, tag))],
        }, $"Removed language {tag}" + (used > 0 ? $" and {Count(used, "variant")}" : ""));
        if (LanguageMatches(PreviewLanguage, tag)) PreviewLanguage = PackageLanguages.FirstOrDefault() ?? "";
    }

    void MoveLanguage(string? tag, int delta)
    {
        if (document?.Content.Metadata.Languages is not { } list || tag is null) return;
        int i = list.ToList().FindIndex(l => LanguageMatches(l, tag));
        if (i < 0 || i + delta < 0 || i + delta >= list.Count) return;
        var copy = list.ToList(); (copy[i], copy[i + delta]) = (copy[i + delta], copy[i]);
        Edit(c => c with { Metadata = c.Metadata with { Languages = copy } }, $"{tag} is now {(i + delta == 0 ? "the first (default) language" : "earlier in the preference order")}");
    }

    // ─────────────────────────── remove and replace ───────────────────────────

    async Task RemoveSelectedAsync()
    {
        if (document is null || SelectedItem is not { } item) return;
        var content = document.Content;
        var notes = new List<string>();
        if (item is PackageCharacter c && PackageScripts.ReferencingCharacter(content, c.Id) is { Count: > 0 } users)
            notes.Add($"{string.Join(", ", users.Select(s => s.Id).Distinct())} load{(users.Count == 1 ? "s" : "")} it with LoadCharacter(\"{c.Id}\") and will no longer find it (scripts are not changed).");
        if (item is PackageResource r && content.Resources.Count(x => x.Id == r.Id) == 1 && PackageScripts.ReferencingResource(content, r.Id) is { Count: > 0 } rusers)
            notes.Add($"{string.Join(", ", rusers.Select(s => s.Id).Distinct())} use{(rusers.Count == 1 ? "s" : "")} it and will no longer find it (scripts are not changed).");
        var m = content.Metadata;
        string[] members = [.. new[] { ("defaultCharacter", m.DefaultCharacter, item is PackageCharacter), ("defaultScript", m.DefaultScript, item is PackageScript),
            ("preview", m.Preview, item is PackageResource), ("icon", m.Icon, item is PackageResource), ("licenseText", m.LicenseText, item is PackageResource) }
            .Where(x => x.Item3 && x.Item2 == item.Id && OnlyVariant(content, item)).Select(x => x.Item1)];
        if (members.Length > 0) notes.Add($"The package member{(members.Length == 1 ? "" : "s")} {string.Join(", ", members)} name{(members.Length == 1 ? "s" : "")} it and will be cleared.");
        if (notes.Count > 0 && Confirm?.Invoke($"Remove {item.Kind} \"{item.Id}\"?\n\n{string.Join("\n", notes)}", "Remove") != true) return;
        if (item is PackageScript && links.TryGetValue(item.Key, out var link))
        {
            if (openScripts() is { } open && !await open.ClosePackageDocumentsAsync(l => ReferenceEquals(l, link))) return;
            link.Close(); links.Remove(item.Key);
        }
        Edit(c0 =>
        {
            var n = c0.Without(item.Key);
            var md = n.Metadata;
            foreach (string member in members)
                md = member switch
                {
                    "defaultCharacter" => md with { DefaultCharacter = null }, "defaultScript" => md with { DefaultScript = null },
                    "preview" => md with { Preview = null }, "icon" => md with { Icon = null }, _ => md with { LicenseText = null },
                };
            return n with { Metadata = md };
        }, $"Removed {item.Kind} {item.Id}");
        RebuildTree(select: item switch { PackageCharacter => PackageNodeKind.Characters, PackageScript => PackageNodeKind.Scripts, _ => PackageNodeKind.Resources });
    }

    static bool OnlyVariant(PackageContent content, PackageItem item) => item switch
    {
        PackageScript s => content.Scripts.Count(x => x.Id == s.Id) == 1,
        PackageResource r => content.Resources.Count(x => x.Id == r.Id) == 1,
        _ => true,
    };

    void ReplaceSelected()
    {
        if (SelectedItem is not { } item) return;
        string filter = item switch
        {
            PackageCharacter => "Microsoft Agent characters (*.acs)|*.acs",
            PackageScript => ScriptDocument.FileFilter,
            PackageResource r => $"{r.Type}|{string.Join(";", Extensions(r.Type))}|All files (*.*)|*.*",
            _ => "All files (*.*)|*.*",
        };
        if (PickFiles?.Invoke($"Replace {item.Kind} {item.Id}", filter, false) is not [var path]) return;
        Replace(item, path);
    }

    static string[] Extensions(string type) => type switch
    {
        "image/png" => ["*.png"], "image/jpeg" => ["*.jpg", "*.jpeg"], "audio/wav" => ["*.wav"], "audio/mpeg" => ["*.mp3"],
        "text/markdown" => ["*.md"], "application/json" => ["*.json"], _ => ["*.txt"],
    };

    /// <summary>Replaces an item's bytes from a file (id, language and metadata stay; a character's declared GUID follows the new ACS when
    /// it was the old ACS's GUID).</summary>
    public bool Replace(PackageItem item, string path)
    {
        if (document is null || !CanEdit()) return false;
        byte[] bytes;
        try { bytes = File.ReadAllBytes(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Status = $"Cannot read {Path.GetFileName(path)}: {ex.Message}"; return false; }
        string full = Path.GetFullPath(path);
        switch (item)
        {
            case PackageCharacter c:
                var info = PackageAssets.TryDescribeCharacter(bytes, c.Id, out var problem);
                if (info is null) { Status = $"Not replaced: {Path.GetFileName(path)} is not a character the runtime can read ({problem})."; return false; }
                string? oldGuid = Describe(c).Info?.Guid;
                var nc = c with { Bytes = bytes, Origin = PackageItemOrigin.File, SourcePath = full, Guid = c.Guid is null ? null : c.Guid == oldGuid ? info.Guid : c.Guid };
                Edit(x => x.With(nc), $"Replaced character {c.Id} with {Path.GetFileName(path)}" + (c.Guid is not null && c.Guid != nc.Guid ? " (the declared GUID follows the new ACS)" : ""));
                break;
            case PackageScript s:
                Edit(x => x.With(s with { Bytes = bytes, Origin = PackageItemOrigin.File, SourcePath = full }), $"Replaced script {s.Id} with {Path.GetFileName(path)}");
                foreach (var d in (openScripts()?.PackageDocuments(l => l is PackageScriptLink pl && pl.Key == s.Key) ?? [])) d.Text = PackageScripts.DecodeText(bytes);
                break;
            case PackageResource r:
                if (PackageAssets.MediaTypeFor(path) is { } type && type != r.Type)
                { Status = $"Not replaced: {Path.GetFileName(path)} is {type}, the resource is {r.Type} (all variants of an id have one type). Add it as a new resource instead."; return false; }
                Edit(x => x.With(r with { Bytes = bytes, Origin = PackageItemOrigin.File, SourcePath = full }), $"Replaced resource {r.Id} with {Path.GetFileName(path)}");
                break;
        }
        ShowSelection();
        return true;
    }

    // ─────────────────────────── audio ───────────────────────────

    void PlayAudio()
    {
        if (SelectedItem is not PackageResource r) return;
        audio ??= new WindowsAudioSink(s => dispatcher.BeginInvoke(() => Status = s));
        try
        {
            if (r.Type == "audio/wav") audio.Play(WaveAudio.Read(r.Bytes.Span), 0);
            else if (r.DurationMs is int ms) audio.PlayEncoded(new EncodedAudio(r.Bytes.Span, EncodedAudio.Mpeg, Math.Clamp(ms, 1, EncodedAudio.MaxDurationMs)), 0, p => dispatcher.BeginInvoke(() => Status = "Audio: " + p));
            else Status = "Set durationMs first (the declared duration is what the runtime plays).";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Status = "Cannot play the audio: " + ex.Message; }
    }

    // ─────────────────────────── validation ───────────────────────────

    /// <summary>Validates the current revision with the SDK on a worker thread. A result of an older revision is never shown as current.</summary>
    public async Task<PackageValidation?> ValidateAsync(PackValidationLevel level, bool automatic = false)
    {
        if (document is null || disposed) return null;
        if (!automatic) (editor as PackageEditorBase)?.Commit();
        var content = document.Content;
        int revision = document.Revision, generation = ++validationGeneration;
        // an automatic structure check never replaces the result of a deeper check of the same revision
        if (automatic && lastValidation is not null && lastValidationRevision == revision) return lastValidation;
        if (!automatic) Status = $"Validating ({level})…";
        PackageValidation result;
        try { result = await Task.Run(() => PackageFiles.Validate(content, level)); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { Status = "Validation failed: " + ex.Message; return null; }
        if (disposed || document is null || generation != validationGeneration || document.Revision != revision) return result;   // superseded or outdated
        lastValidation = result; lastValidationRevision = revision;
        ShowDiagnostics(result.Diagnostics, level, stale: false);
        string verdict = result.Result is { } r ? r switch { PackValidationResult.Valid => "valid", PackValidationResult.ValidUnchecked => "valid, partly unchecked", _ => "not valid" } : "not checked (authoring errors)";
        ValidationSummary = $"{level}: {verdict} · {Count(result.Errors, "error")}, {Count(result.Warnings, "warning")}" + (result.TotalDiagnostics > result.Diagnostics.Count ? $" (showing {result.Diagnostics.Count} of {result.TotalDiagnostics})" : "");
        if (!automatic) Status = ValidationSummary;
        return result;
    }

    void ShowDiagnostics(IReadOnlyList<PackageDiagnostic> diagnostics, PackValidationLevel? level, bool stale)
    {
        Diagnostics.Clear();
        foreach (var d in diagnostics) Diagnostics.Add(new PackageDiagnosticRow(d, stale));
        if (stale) ValidationSummary = "Outdated: the package changed since it was validated";
        else if (level is null) ValidationSummary = $"{Count(diagnostics.Count(d => d.IsError), "error")}, {Count(diagnostics.Count(d => !d.IsError), "warning")}";
        // badges on the tree
        var worst = diagnostics.Where(d => d.Item is not null).GroupBy(d => d.Item!.Value).ToDictionary(g => g.Key, g => g.Any(d => d.IsError) ? PackSeverity.Error : PackSeverity.Warning);
        foreach (var node in AllNodes())
            node.Badge = stale ? null : node.Item is { } key ? worst.TryGetValue(key, out var s) ? s : null
                : node.Kind == PackageNodeKind.Package && diagnostics.Any(d => d.Item is null) ? (diagnostics.Any(d => d.Item is null && d.IsError) ? PackSeverity.Error : PackSeverity.Warning) : null;
    }

    /// <summary>Selecting a diagnostic: the item it concerns is selected; a script diagnostic with a position opens the script at it.</summary>
    public void Navigate(PackageDiagnosticRow? row)
    {
        if (row is null || document is null) return;
        if (row.Diagnostic.Item is not { } key) { Select(null); return; }
        Select(key);
        if (row.Diagnostic.HasSourcePosition && document.Content.Find(key) is PackageScript s && OpenScript(s) is { } d)
            scripts().Editor.GoToLine(row.Diagnostic.Line);
    }

    // ─────────────────────────── tree and selection ───────────────────────────

    IEnumerable<PackageTreeNode> AllNodes() => Tree.SelectMany(n => n.Children.SelectMany(c => c.Children.Prepend(c)).Prepend(n));

    void RebuildTree(PackageNodeKind? select = null)
    {
        Guid? keep = selectedNode?.Item;
        var kindKeep = selectedNode?.Kind;
        Tree.Clear();
        if (document is null) return;
        var root = new PackageTreeNode(PackageNodeKind.Package, "");
        root.Children.Add(new PackageTreeNode(PackageNodeKind.Characters, "Characters"));
        root.Children.Add(new PackageTreeNode(PackageNodeKind.Scripts, "Scripts"));
        root.Children.Add(new PackageTreeNode(PackageNodeKind.Resources, "Resources"));
        root.Children.Add(new PackageTreeNode(PackageNodeKind.Localization, "Localization"));
        Tree.Add(root);
        RefreshTree();
        var target = keep is { } k ? AllNodes().FirstOrDefault(n => n.Item == k) : null;
        target ??= AllNodes().FirstOrDefault(n => n.Kind == (select ?? kindKeep ?? PackageNodeKind.Package));
        selectedNode = null;
        if (target is not null) { target.IsSelected = true; SelectedNode = target; }
    }

    /// <summary>Updates node titles and the item nodes from the content (selection and expansion are kept).</summary>
    void RefreshTree()
    {
        if (document is null || Tree.FirstOrDefault() is not { } root) return;
        var c = document.Content;
        root.Title = $"{c.Metadata.Name.Display} {c.Metadata.Version}";
        root.Detail = $"{c.Metadata.Id} {c.Metadata.Version} · {document.FilePath ?? "not saved yet"}";
        Sync(root.Children[0], c.Characters, i => i.Id, i => PackageAssets.FormatSize(i.Bytes.Length), PackageNodeKind.Character);
        Sync(root.Children[1], c.Scripts, i => i.Id + (i.Language is { } l ? $" ({l})" : ""), i => (i.Language ?? "language-neutral"), PackageNodeKind.Script);
        Sync(root.Children[2], c.Resources.OrderBy(r => r.Id, StringComparer.Ordinal).ThenBy(r => r.Language ?? "", StringComparer.Ordinal).ToArray(),
            i => i.Id + (i.Language is { } l ? $" ({l})" : ""), i => $"{i.Type}, {PackageAssets.FormatSize(i.Bytes.Length)}", PackageNodeKind.Resource);
        root.Children[0].Title = $"Characters ({c.Characters.Count})";
        root.Children[1].Title = $"Scripts ({c.Scripts.Count})";
        root.Children[2].Title = $"Resources ({c.Resources.Count})";
        root.Children[3].Title = $"Localization ({string.Join(", ", c.Metadata.EffectiveLanguages)})";
        if (selectedNode is { Item: { } key } && c.Find(key) is null) SelectedNode = root;
        // the open editor follows external changes of its item (replace, variant, rename elsewhere) but not its own edits
        if (editor is PackageItemEditor ed && c.Find(ed.Key) is { } item && item.Id != ed.Id && !ReferenceEquals(item, null) && FocusIsOutside?.Invoke() != false) ShowSelection();
    }

    /// <summary>True when the keyboard focus is not in the properties panel (the view sets it).</summary>
    public Func<bool>? FocusIsOutside { get; set; }

    static void Sync<T>(PackageTreeNode group, IReadOnlyList<T> items, Func<T, string> title, Func<T, string> detail, PackageNodeKind kind) where T : PackageItem
    {
        for (int i = group.Children.Count - 1; i >= 0; i--)
            if (!items.Any(x => x.Key == group.Children[i].Item)) group.Children.RemoveAt(i);
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var node = group.Children.FirstOrDefault(n => n.Item == item.Key);
            if (node is null) { node = new PackageTreeNode(kind, title(item), item.Key, detail(item)); group.Children.Insert(Math.Min(i, group.Children.Count), node); }
            else
            {
                node.Title = title(item); node.Detail = detail(item);
                int at = group.Children.IndexOf(node);
                if (at != i && i < group.Children.Count) group.Children.Move(at, i);
            }
        }
    }

    /// <summary>Selects an item's node (null: the package node).</summary>
    public void Select(Guid? key)
    {
        var target = key is { } k ? AllNodes().FirstOrDefault(n => n.Item == k) : Tree.FirstOrDefault();
        if (target is null) return;
        foreach (var n in AllNodes()) n.IsSelected = ReferenceEquals(n, target);
        SelectedNode = target;
    }

    void ShowSelection()
    {
        if (document is null || selectedNode is null) { Editor = null; Centre = PackageCentreKind.Empty; return; }
        var content = document.Content;
        switch (selectedNode.Kind)
        {
            case PackageNodeKind.Package: Editor = new PackageMetadataEditor(this, content); Centre = PackageCentreKind.Metadata; break;
            case PackageNodeKind.Localization: Editor = null; Centre = PackageCentreKind.Localization; RefreshLocalization(); break;
            case PackageNodeKind.Character when SelectedItem is PackageCharacter c:
                var (info, problem) = Describe(c);
                Editor = new PackageCharacterEditor(this, c, content, info, problem); Centre = PackageCentreKind.Character; break;
            case PackageNodeKind.Script when SelectedItem is PackageScript s: Editor = new PackageScriptEditor(this, s, content); Centre = PackageCentreKind.Script; break;
            case PackageNodeKind.Resource when SelectedItem is PackageResource r: Editor = new PackageResourceEditor(this, r, content); Centre = PackageCentreKind.Resource; break;
            default: Editor = null; Centre = PackageCentreKind.Group; break;
        }
        Changed(nameof(SelectedItem)); Changed(nameof(SelectedCharacterInfo)); Changed(nameof(SelectedBytes));
        RefreshCommands();
    }

    // ─────────────────────────── localization ───────────────────────────

    /// <summary>
    /// The localization table: one row per script or resource id, one column per package language plus the language-neutral variant.
    /// A cell shows the variant in that language, or which variant the SDK's language selection (CP §9, <see cref="CharacterPack.SelectResource"/>
    /// and <see cref="CharacterPack.SelectScript"/> on a snapshot) uses instead.
    /// </summary>
    public void RefreshLocalization()
    {
        Localization.Clear(); LocalizationColumns.Clear();
        if (document is null) return;
        var c = document.Content;
        var languages = c.Metadata.EffectiveLanguages.Where(l => !LanguageMatches(l, "und")).ToArray();
        LocalizationColumns.Add("");
        foreach (var l in languages) LocalizationColumns.Add(l);
        using var pack = PackageValidation.OpenSnapshot(c, out _, out var problem);
        int missing = 0;
        foreach (var group in c.Scripts.GroupBy(s => s.Id).Select(g => (Id: g.Key, Script: true, Langs: g.Select(s => s.Language).ToArray()))
                     .Concat(c.Resources.GroupBy(r => r.Id).Select(g => (Id: g.Key, Script: false, Langs: g.Select(r => r.Language).ToArray()))))
        {
            var row = new PackageLocalizationRow(group.Id, group.Script, group.Script ? "script" : c.Resources.First(r => r.Id == group.Id).Type);
            foreach (string column in LocalizationColumns)
            {
                bool present = group.Langs.Any(l => column.Length == 0 ? l is null : l is not null && LanguageMatches(l, column));
                string effective = "";
                if (!present && column.Length > 0 && pack is not null)
                {
                    string? selected = group.Script ? pack.SelectScript(group.Id, [column]) is { } s ? s.Language ?? "neutral" : null
                        : pack.SelectResource(group.Id, [column]) is { } r ? r.Language ?? "neutral" : null;
                    effective = selected is null ? "missing" : "→ " + selected;
                    // an id with only a language-neutral variant is not localized: the neutral variant serves every language
                    if (selected is null || group.Langs.Any(l => l is not null)) missing++;
                }
                row.Cells[column] = new PackageLocalizationCell(column, present, present ? "✓" : column.Length == 0 ? "" : effective);
            }
            Localization.Add(row);
        }
        LocalizationSummary = pack is null ? "Language selection unavailable: " + problem
            : missing == 0 ? "Every id has a variant in every package language." : $"{Count(missing, "missing translation")}: the cell shows the variant the SDK selects instead.";
        Changed(nameof(LocalizationSummary));
        Changed(nameof(LocalizationColumns));
    }

    // ─────────────────────────── helpers ───────────────────────────

    /// <summary>A valid id (CP §6.2) from a name: lowercase, invalid characters as hyphens, starting with a letter, at most 64 characters.</summary>
    public static string Sanitize(string name, string fallback)
    {
        var chars = name.Trim().ToLowerInvariant().Select(ch => ch is >= 'a' and <= 'z' or >= '0' and <= '9' ? ch : '-').ToArray();
        string id = string.Join("-", new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (id.Length == 0 || id[0] is < 'a' or > 'z') id = fallback + (id.Length > 0 ? "-" + id : "");
        return id.Length > 64 ? id[..64].TrimEnd('-') : id;
    }
    static string? SanitizeOrNull(string name) => name.Any(char.IsAsciiLetter) ? name : null;

    public static string UniqueId(string id, IEnumerable<string> taken)
    {
        var set = taken.ToHashSet(StringComparer.Ordinal);
        if (!set.Contains(id)) return id;
        for (int n = 2; ; n++) { string candidate = (id.Length > 60 ? id[..60] : id) + "-" + n; if (!set.Contains(candidate)) return candidate; }
    }

    void RefreshCommands()
    {
        foreach (var command in new[] { NewCommand, OpenCommand, SaveCommand, SaveAsCommand, CloseCommand, ValidateStructureCommand, ValidateContentCommand, ValidateDeepCommand,
            BuildCommand, AddCharacterFileCommand, AddCharacterFromWorkspaceCommand, AddScriptFileCommand, NewScriptCommand, AddScriptFromWorkspaceCommand,
            AddResourceFileCommand, NewTextResourceCommand, RemoveCommand, ReplaceCommand, OpenScriptCommand, OpenCharacterCommand, AddVariantCommand, PlayAudioCommand,
            UseAcsGuidCommand, UseEstimatedDurationCommand, SyncDeclarationsCommand })
            command.Refresh();
        AddLanguageCommand.Refresh(); RemoveLanguageCommand.Refresh(); MoveLanguageUpCommand.Refresh(); OpenRecentCommand.Refresh();
    }

    public void SavePanelSizes(double tree, double properties, double bottom)
        => settings.Update(s => s with { PackageTreeWidth = tree, PackagePropertiesWidth = properties, PackageBottomHeight = bottom });

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        validationTimer.Stop();
        foreach (var link in links.Values) link.Close();
        links.Clear();
        audio?.Dispose(); audio = null;
    }
}

/// <summary>One cell of the localization table.</summary>
public sealed record PackageLocalizationCell(string Language, bool Present, string Text);

/// <summary>One row of the localization table: a script or resource id and its variants by language ("" = language-neutral).</summary>
public sealed class PackageLocalizationRow(string id, bool isScript, string type)
{
    public string Id { get; } = id;
    public bool IsScript { get; } = isScript;
    public string Type { get; } = type;
    public Dictionary<string, PackageLocalizationCell> Cells { get; } = new(StringComparer.OrdinalIgnoreCase);
    public PackageLocalizationCell? this[string language] => Cells.GetValueOrDefault(language);
}
