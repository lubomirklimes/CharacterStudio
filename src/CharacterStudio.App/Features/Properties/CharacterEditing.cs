using System.Globalization;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App;

/// <summary>One authoring check shown in Properties › Checks. Clicking it navigates to <see cref="Diagnostic"/>'s target.</summary>
public sealed record DiagnosticRow(ProjectDiagnostic Diagnostic)
{
    public string SeverityText => Diagnostic.Severity switch { DiagnosticSeverity.Error => "Error", DiagnosticSeverity.Warning => "Warning", _ => "Runtime" };
    public string Glyph => Diagnostic.Severity switch { DiagnosticSeverity.Error => "", DiagnosticSeverity.Warning => "", _ => "" };
    public string Color => Diagnostic.Severity switch { DiagnosticSeverity.Error => "#A33A28", DiagnosticSeverity.Warning => "#9A6A00", _ => "#3A5F8F" };
    public string Message => Diagnostic.Message;
    public override string ToString() => $"{SeverityText}: {Message}";
    public string ToolTip => (Diagnostic.Severity switch
    {
        DiagnosticSeverity.Error => "Blocks Compile ACS.",
        DiagnosticSeverity.Warning => "Compiles, but probably not what you intend.",
        _ => "Compiles unchanged; Microsoft Agent / Double Agent may ignore it or behave differently.",
    }) + (Diagnostic.Animation >= 0 || Diagnostic.Target != null ? " Click to go there." : "");
}

/// <summary>A localized name entry offered by the language picker.</summary>
public sealed record LanguageChoice(int Index, ushort Language, string Label);

// Palette colors, palette remap with preview, localized names and authoring checks, all through the shared history.
public sealed partial class CharacterEditorViewModel
{
    int selectedPaletteIndex = -1, selectedLanguage;
    string paletteColorDraft = "", paletteEditStatus = "", remapTargetDraft = "", remapPreviewText = "", newLanguageDraft = "";
    bool remapAllowTransparency;
    PaletteRemapPreview? remapPreview; (int From, int To, bool Allow, long Revision)? remapPreviewKey;
    DiagnosticRow[] diagnosticRows = [];
    string diagnosticsSummary = "", diagnosticsStatus = "";
    (object? Document, long Revision) analyzed;
    CancellationTokenSource diagnosticsWork = new();

    public RelayCommand ApplyPaletteColorCommand { get; private set; } = null!;
    public RelayCommand PreviewRemapCommand { get; private set; } = null!;
    public RelayCommand ApplyRemapCommand { get; private set; } = null!;
    public RelayCommand AddLanguageCommand { get; private set; } = null!;
    public RelayCommand RemoveLanguageCommand { get; private set; } = null!;
    public event Action<string>? DiagnosticNavigationRequested;
    public Task DiagnosticsTask { get; private set; } = Task.CompletedTask;
    public Task PaletteTask { get; private set; } = Task.CompletedTask;

    bool CanEditCharacterWide => CanEditCharacterInfo && history != null && !HasPendingEdits && !IsPreviewPlaying && !requestPresentation;

    // ---- Palette ----
    public int SelectedPaletteIndex
    {
        get => selectedPaletteIndex;
        set
        {
            int count = document?.Character.Palette.Length ?? 0;
            if (value < -1 || value >= count) value = -1;
            if (!Set(ref selectedPaletteIndex, value)) return;
            PaletteColorDraft = value >= 0 ? Hex(document!.Character.Palette[value]) : "";
            remapPreview = null; RemapPreviewText = ""; PaletteEditStatus = "";
            Changed(nameof(SelectedPaletteText)); RefreshPaletteCommands();
        }
    }
    public string SelectedPaletteText => document?.Character is { } c && selectedPaletteIndex >= 0
        ? $"Index {selectedPaletteIndex} · {Hex(c.Palette[selectedPaletteIndex])}{(selectedPaletteIndex == c.TransparentIndex ? " · transparent key" : "")}"
        : "Select a color to edit it.";
    public string PaletteColorDraft { get => paletteColorDraft; set { if (Set(ref paletteColorDraft, value)) RefreshPaletteCommands(); } }
    public string PaletteEditStatus { get => paletteEditStatus; private set => Set(ref paletteEditStatus, value); }
    public string RemapTargetDraft { get => remapTargetDraft; set { if (Set(ref remapTargetDraft, value)) { remapPreview = null; RemapPreviewText = ""; RefreshPaletteCommands(); } } }
    public bool RemapAllowTransparency { get => remapAllowTransparency; set { if (Set(ref remapAllowTransparency, value)) { remapPreview = null; RemapPreviewText = ""; RefreshPaletteCommands(); } } }
    public string RemapPreviewText { get => remapPreviewText; private set => Set(ref remapPreviewText, value); }
    public bool CanEditPalette => CanEditCharacterWide && selectedPaletteIndex >= 0;

    static string Hex(uint color) => "#" + (color & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture);
    static bool TryColor(string text, out uint rgb)
    {
        rgb = 0; string t = text.Trim().TrimStart('#');
        return t.Length == 6 && uint.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb);
    }
    bool TryRemapTarget(out int to) => int.TryParse(remapTargetDraft.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out to)
        && to >= 0 && to < (document?.Character.Palette.Length ?? 0) && to != selectedPaletteIndex;

    async Task ApplyPaletteColorAsync()
    {
        if (!CanEditPalette || !TryColor(paletteColorDraft, out uint rgb)) { PaletteEditStatus = "Enter a color as #RRGGBB."; return; }
        try
        {
            if (!document!.Project!.SetPaletteColors(history!, new Dictionary<int, uint> { [selectedPaletteIndex] = rgb })) { PaletteEditStatus = "The color is unchanged."; return; }
            PaletteEditStatus = $"Palette index {selectedPaletteIndex} is now {Hex(rgb)}. Pixels keep their indices.";
            await AfterCharacterWideEditAsync();
        }
        catch (Exception ex) when (IsExpected(ex) || ex is InvalidOperationException) { PaletteEditStatus = ex.Message; }
    }
    async Task PreviewRemapAsync()
    {
        if (!CanEditPalette || !TryRemapTarget(out int to)) { RemapPreviewText = "Choose a different palette index (0–" + ((document?.Character.Palette.Length ?? 1) - 1) + ") to move the pixels to."; return; }
        var p = document!.Project!; int from = selectedPaletteIndex; bool allow = remapAllowTransparency; long revision = history!.Revision;
        RemapPreviewText = "Checking every image…";
        try
        {
            var preview = await Task.Run(() => p.PreviewPaletteRemap(ProjectDocument.RedirectIndex((byte)from, (byte)to), null, allow));
            if (!ReferenceEquals(p, document?.Project) || history?.Revision != revision) return;
            remapPreview = preview; remapPreviewKey = (from, to, allow, revision);
            var top = preview.Images.Where(i => i.ChangedPixels > 0).OrderByDescending(i => i.ChangedPixels).Take(4).Select(i => $"{i.ImageId} ({i.ChangedPixels})");
            RemapPreviewText = preview.Summary + (preview.Images.Count > 0 ? "\nMost affected: " + string.Join(", ", top) : "")
                + (preview.Problems.Count > 0 ? "\nCannot apply: " + string.Join(" ", preview.Problems.Take(3)) : "");
        }
        catch (Exception ex) when (IsExpected(ex) || ex is InvalidOperationException) { RemapPreviewText = ex.Message; }
        finally { RefreshPaletteCommands(); }
    }
    bool CanApplyRemap => CanEditPalette && remapPreview is { CanApply: true } && TryRemapTarget(out int to)
        && remapPreviewKey == (selectedPaletteIndex, to, remapAllowTransparency, history!.Revision);
    async Task ApplyRemapAsync()
    {
        if (!CanApplyRemap || !TryRemapTarget(out int to)) return;
        int from = selectedPaletteIndex;
        try
        {
            if (!document!.Project!.ApplyPaletteRemap(history!, ProjectDocument.RedirectIndex((byte)from, (byte)to), null, remapAllowTransparency)) return;
            PaletteEditStatus = $"Pixels using index {from} now use index {to} ({remapPreview!.ChangedPixels:N0} pixels). One Undo step.";
            remapPreview = null; RemapPreviewText = "";
            await AfterCharacterWideEditAsync();
        }
        catch (Exception ex) when (IsExpected(ex) || ex is InvalidOperationException) { PaletteEditStatus = ex.Message; }
    }
    async Task AfterCharacterWideEditAsync()
    {
        int keep = selectedPaletteIndex;
        IsDirty = history!.IsDirty; document!.RefreshCharacter(); Changed(nameof(LoadedCharacter));
        // The swatch list rebuilds its items (and clears its selection); keep editing the same color.
        if (keep >= 0 && keep < document.Character.Palette.Length) { selectedPaletteIndex = keep; paletteColorDraft = Hex(document.Character.Palette[keep]); Changed(nameof(SelectedPaletteIndex)); Changed(nameof(PaletteColorDraft)); }
        UndoCommand.Refresh(); RedoCommand.Refresh();
        if (selectedIndex >= 0) await RefreshEditedVisualsAsync(Math.Max(0, selectedFrame), Math.Max(0, selectedLayer));
        Changed(nameof(SelectedPaletteText)); RefreshPaletteCommands();
    }
    void RefreshPaletteCommands()
    {
        Changed(nameof(CanEditPalette));
        foreach (var c in new[] { ApplyPaletteColorCommand, PreviewRemapCommand, ApplyRemapCommand, AddLanguageCommand, RemoveLanguageCommand }) c?.Refresh();
    }

    // ---- Localized names: the existing name/description editor edits the selected language ----
    public LanguageChoice[] LanguageChoices => (document?.Project?.Model.Metadata.Names ?? (IEnumerable<LocalizedName>)(document?.Character.Names ?? []))
        .Select((n, i) => new LanguageChoice(i, n.Language, LanguageLabel(n.Language))).ToArray();
    static string LanguageLabel(ushort id)
    {
        try { return $"{CultureInfo.GetCultureInfo(id).EnglishName} ({id})"; } catch (CultureNotFoundException) { return $"Language {id}"; }
    }
    public int SelectedLanguage
    {
        get => selectedLanguage;
        set { if (value < 0) return; if (Set(ref selectedLanguage, value)) { RevertCharacterInfo(); RefreshPaletteCommands(); } }
    }
    public string NewLanguageDraft { get => newLanguageDraft; set { if (Set(ref newLanguageDraft, value)) AddLanguageCommand?.Refresh(); } }
    LocalizedName? SelectedName => document?.Project?.Model.Metadata.Names.ElementAtOrDefault(selectedLanguage);
    bool TryNewLanguage(out ushort id)
    {
        id = 0; string t = newLanguageDraft.Trim();
        if (ushort.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out id) && id > 0) return true;
        try { var culture = CultureInfo.GetCultureInfo(t); id = (ushort)culture.LCID; return id is > 0 and < 0x1000 || culture.LCID is > 0 and <= ushort.MaxValue; }
        catch (CultureNotFoundException) { return false; }
    }
    void AddLanguage()
    {
        if (!CanEditCharacterWide || !TryNewLanguage(out ushort id)) { CharacterInfoError = "Enter a language ID such as 1033 or a culture name such as cs-CZ."; return; }
        var names = document!.Project!.Model.Metadata.Names.ToList(); var copy = names.ElementAtOrDefault(selectedLanguage) ?? names.FirstOrDefault();
        names.Add(new(id, copy?.Name ?? "Character", copy?.Description ?? "", ""));
        try
        {
            if (!document.Project.SetLocalizedNames(history!, names)) return;
            NewLanguageDraft = ""; AfterNamesEdit(names.Count - 1, $"Added {LanguageLabel(id)}. Edit its name and description.");
        }
        catch (ArgumentException ex) { CharacterInfoError = ex.Message; }
    }
    void RemoveLanguage()
    {
        var names = document?.Project?.Model.Metadata.Names.ToList();
        if (!CanEditCharacterWide || names == null || names.Count < 2 || selectedLanguage >= names.Count) return;
        var removed = names[selectedLanguage]; names.RemoveAt(selectedLanguage);
        try { if (document!.Project!.SetLocalizedNames(history!, names)) AfterNamesEdit(0, $"Removed {LanguageLabel(removed.Language)}."); }
        catch (ArgumentException ex) { CharacterInfoError = ex.Message; }
    }
    void AfterNamesEdit(int select, string status)
    {
        IsDirty = history!.IsDirty; document!.RefreshCharacter(); Changed(nameof(LoadedCharacter)); Changed(nameof(LanguageChoices));
        selectedLanguage = -1; SelectedLanguage = Math.Clamp(select, 0, Math.Max(0, LanguageChoices.Length - 1));
        UndoCommand.Refresh(); RedoCommand.Refresh(); EditStatus = status;
    }

    // ---- Authoring checks ----
    public DiagnosticRow[] DiagnosticRows { get => diagnosticRows; private set => Set(ref diagnosticRows, value); }
    public string DiagnosticsSummary { get => diagnosticsSummary; private set => Set(ref diagnosticsSummary, value); }
    public string DiagnosticsStatus { get => diagnosticsStatus; private set => Set(ref diagnosticsStatus, value); }
    public bool HasDiagnostics => diagnosticRows.Length > 0;

    /// <summary>Re-runs the checks on a detached snapshot when the project or its history revision changed.</summary>
    public void RefreshDiagnostics(bool force = false)
    {
        var p = document?.Project; long revision = history?.Revision ?? -1;
        if (p == null) { analyzed = (null, -1); DiagnosticRows = []; DiagnosticsSummary = ""; DiagnosticsStatus = ""; Changed(nameof(HasDiagnostics)); return; }
        if (!force && ReferenceEquals(analyzed.Document, p) && analyzed.Revision == revision) return;
        analyzed = (p, revision); diagnosticsWork.Cancel(); diagnosticsWork.Dispose(); diagnosticsWork = new(); var token = diagnosticsWork.Token;
        ProjectDocument snapshot;
        try { snapshot = p.Snapshot(); } catch (Exception ex) when (IsExpected(ex)) { DiagnosticsStatus = ex.Message; return; }
        DiagnosticsStatus = "Checking…";
        DiagnosticsTask = RunDiagnosticsAsync(snapshot, p, revision, token);
    }
    async Task RunDiagnosticsAsync(ProjectDocument snapshot, ProjectDocument owner, long revision, CancellationToken token)
    {
        try
        {
            var found = await Task.Run(() => ProjectDiagnostics.Analyze(snapshot, token), token);
            if (token.IsCancellationRequested || disposed || !ReferenceEquals(owner, document?.Project) || history?.Revision != revision) return;
            DiagnosticRows = found.Select(d => new DiagnosticRow(d)).ToArray(); Changed(nameof(HasDiagnostics));
            int errors = found.Count(d => d.Severity == DiagnosticSeverity.Error), warnings = found.Count(d => d.Severity == DiagnosticSeverity.Warning), runtime = found.Count - errors - warnings;
            DiagnosticsSummary = found.Count == 0 ? "No problems found" : string.Join(" · ", new[]
            {
                errors > 0 ? $"{errors} {(errors == 1 ? "error" : "errors")}" : null,
                warnings > 0 ? $"{warnings} {(warnings == 1 ? "warning" : "warnings")}" : null,
                runtime > 0 ? $"{runtime} runtime {(runtime == 1 ? "note" : "notes")}" : null,
            }.OfType<string>());
            DiagnosticsStatus = errors > 0 ? "Errors block Compile ACS. Click a row to go to it." : found.Count > 0 ? "The character compiles. Click a row to go to it." : "";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (IsExpected(ex) || ex is InvalidOperationException) { DiagnosticsStatus = "Checks unavailable: " + ex.Message; }
    }
    /// <summary>Selects the animation/frame of a check, or asks the window to show the related tab/section.</summary>
    public async Task NavigateToDiagnosticAsync(DiagnosticRow row)
    {
        var d = row.Diagnostic;
        if (d.Animation >= 0 && document != null && d.Animation < document.Character.Animations.Length)
        {
            if (selectedIndex != d.Animation) { SelectedAnimationIndex = d.Animation; await SelectionTask; }
            if (d.Frame >= 0 && d.Frame < FrameRows.Length) SelectedFrameIndex = d.Frame;
            DiagnosticNavigationRequested?.Invoke(d.Frame >= 0 ? "frame" : "animation");
            return;
        }
        if (d.Target is { } target)
        {
            if (target == "palette" && document?.Character is { } c) SelectedPaletteIndex = -1;
            DiagnosticNavigationRequested?.Invoke(target.StartsWith("image:", StringComparison.Ordinal) ? "images" : target);
        }
    }

    void InitializeCharacterEditing()
    {
        ApplyPaletteColorCommand = new(() => PaletteTask = ApplyPaletteColorAsync(), () => CanEditPalette && TryColor(paletteColorDraft, out _));
        PreviewRemapCommand = new(() => PaletteTask = PreviewRemapAsync(), () => CanEditPalette && remapTargetDraft.Trim().Length > 0);
        ApplyRemapCommand = new(() => PaletteTask = ApplyRemapAsync(), () => CanApplyRemap);
        AddLanguageCommand = new(AddLanguage, () => CanEditCharacterWide && newLanguageDraft.Trim().Length > 0);
        RemoveLanguageCommand = new(RemoveLanguage, () => CanEditCharacterWide && (document?.Project?.Model.Metadata.Names.Count ?? 0) > 1);
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(LoadedCharacter) or nameof(IsProject))
            {
                if (e.PropertyName == nameof(IsProject) || selectedPaletteIndex >= (document?.Character.Palette.Length ?? 0)) { selectedPaletteIndex = -1; Changed(nameof(SelectedPaletteIndex)); }
                if (selectedLanguage >= LanguageChoices.Length) { selectedLanguage = 0; Changed(nameof(SelectedLanguage)); }
                Changed(nameof(LanguageChoices)); Changed(nameof(SelectedPaletteText));
            }
            if (e.PropertyName is nameof(LoadedCharacter) or nameof(IsProject) or nameof(IsDirty) or nameof(FrameRows) or nameof(AnimationNames)) RefreshDiagnostics();
            if (e.PropertyName is nameof(IsProject) or nameof(IsFileBusy) or nameof(LoadedCharacter) or nameof(IsPreviewPlaying) or nameof(IsDirty)) RefreshPaletteCommands();
        };
    }
}
