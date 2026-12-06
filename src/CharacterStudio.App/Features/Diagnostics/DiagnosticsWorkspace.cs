using System.ComponentModel;
using System.Windows.Media.Imaging;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App;

public enum DiagnosticScope { CurrentFrame, CurrentAnimation, SelectedFrames, FrameRange, SelectedAnimations, Character }

/// <summary>One finding in the right-side Diagnostics panel (compact three-line row).</summary>
public sealed class FindingRow(DiagnosticIssue issue) : INotifyPropertyChanged
{
    bool stale;
    public event PropertyChangedEventHandler? PropertyChanged;
    public DiagnosticIssue Issue { get; } = issue;
    /// <summary>Group header in the results panel (rule, animation, frame or severity), set by the panel's grouping.</summary>
    public string GroupKey { get; internal set; } = "";
    public IssueSeverity Severity => Issue.Severity;
    public string Line1 => $"{Issue.Severity} · {(Issue.Location.AnimationName.Length > 0 ? Issue.Location.AnimationName : "Character")} · {Issue.Location.FrameText}" + (stale ? " · stale" : "");
    public string Line2 => Issue.Title;
    public string Line3 => string.Join(" · ", new[] { Issue.Headline.StartsWith(Issue.Location.RegionName ?? "\0", StringComparison.Ordinal) ? null : Issue.Location.RegionName, Issue.Headline }.Where(t => !string.IsNullOrEmpty(t)));
    public string ConfidenceText => Issue.Confidence == IssueConfidence.Deterministic ? "deterministic" : $"{Issue.Confidence.ToString().ToLowerInvariant()} confidence (heuristic)";
    public string ToolTip => $"{Issue.Title} ({Issue.RuleId}, {ConfidenceText})\n{Issue.Explanation}";
    /// <summary>The project changed after the analysis in a way that affects this finding; it is kept, marked, and not trusted until reanalysis.</summary>
    public bool IsStale { get => stale; set { if (stale == value) return; stale = value; PropertyChanged?.Invoke(this, new(nameof(IsStale))); PropertyChanged?.Invoke(this, new(nameof(Line1))); } }
    /// <summary>The list item's UI Automation name (without it a screen reader announces the type name).</summary>
    public override string ToString() => $"{Line1}: {Line2}";
}

public sealed record DiagnosticProfileItem(string Id, string Name, bool IsBuiltIn, string Description)
{
    public override string ToString() => IsBuiltIn || Name.EndsWith(" (custom)", StringComparison.Ordinal) ? Name : Name + " (custom)";
}

/// <summary>
/// Diagnostics in the Edit workspace. The Diagnostics tab chooses the scope, the profile and the rule categories and starts the analysis
/// (cancellable, with progress); the right-side Diagnostics panel lists the findings with filters, grouping, previous/next navigation, details
/// and commands. Selecting a finding navigates to its animation, frame and layer and highlights its evidence on the canvas; it never changes
/// artwork, the selection or the reference — explicit commands do (Select affected pixels, Show reference, Compare, Open Repair). Repairs
/// reuse the shared repair path (preview, review for several frames, one Undo step) and the affected scope is analyzed again afterwards.
///
/// Profiles: built-in profiles are code; editing one creates a customized copy stored in the project (history, Save, never compiled). A
/// read-only ACS uses built-in or session-local profiles and is never written. Finding lifetime: results belong to one document; frames whose
/// layer records changed since the analysis (edits, Undo/Redo, reorder) and every finding after a profile or region change are marked stale.
/// Ignore hides a finding for the session; suppressions (rule + animation, or one finding while its evidence pixels are unchanged) persist.
/// </summary>
public sealed partial class CharacterEditorViewModel
{
    DiagnosticScope diagnosticScope = DiagnosticScope.CurrentAnimation;
    int diagnosticRangeFrom = 1, diagnosticRangeTo = 1;
    string activeDiagnosticProfile = DiagnosticCatalog.General;
    ProjectDiagnosticSettings? sessionDiagnostics;
    bool diagStructural = true, diagRegion = true, diagSpatial = true, diagTemporal = true, diagContinuity = true, diagnosticsShowComparison, showDiagnosticOverlay = true;
    bool showErrors = true, showWarnings = true, showSuggestions = true, showInfo = true;
    string findingsSummary = "", categoryFilter = "", ruleFilter = "", animationFilter = "", regionFilter = "", diagnosticGroupBy = "None";
    IssueConfidence minimumConfidence = IssueConfidence.Low;
    CancellationTokenSource? findingsWork;
    DiagnosticRunResult? diagnosticResult;
    readonly List<FindingRow> findingRows = [];
    FindingRow[] visibleDiagnostics = [];
    FindingRow? selectedDiagnostic;
    List<FindingRow> selectedDiagnostics = [];
    readonly HashSet<string> ignoredFindings = [];
    readonly Dictionary<(int Animation, int Frame), string> analyzedFrames = [];
    PreviewSource? diagnosticsDocument; string diagnosticsConfigKey = "";
    RepairMethod diagnosticRepairMethod = RepairMethod.DominantNeighbor;
    BoundsRect diagnosticBounds = BoundsRect.Empty;

    public static IReadOnlyList<ChoiceOption<DiagnosticScope>> DiagnosticScopeOptions { get; } =
    [
        new(DiagnosticScope.CurrentFrame, "Current frame"), new(DiagnosticScope.CurrentAnimation, "Current animation"), new(DiagnosticScope.SelectedFrames, "Selected frames"),
        new(DiagnosticScope.FrameRange, "Frame range"), new(DiagnosticScope.SelectedAnimations, "Selected animations"), new(DiagnosticScope.Character, "Entire character"),
    ];
    public static IReadOnlyList<ChoiceOption<IssueConfidence>> ConfidenceOptions { get; } =
        [new(IssueConfidence.Low, "Any confidence"), new(IssueConfidence.Medium, "Medium or higher"), new(IssueConfidence.High, "High or deterministic"), new(IssueConfidence.Deterministic, "Deterministic only")];
    public static IReadOnlyList<string> DiagnosticGroupOptions { get; } = ["None", "Rule", "Animation", "Frame", "Severity"];

    public DiagnosticScope DiagnosticScope { get => diagnosticScope; set { if (Set(ref diagnosticScope, value)) { Changed(nameof(IsDiagnosticRange)); Changed(nameof(IsDiagnosticMultiAnimation)); } } }
    public bool IsDiagnosticRange => diagnosticScope == DiagnosticScope.FrameRange;
    public bool IsDiagnosticMultiAnimation => diagnosticScope == DiagnosticScope.SelectedAnimations;
    public int DiagnosticRangeFrom { get => diagnosticRangeFrom; set => Set(ref diagnosticRangeFrom, Math.Max(1, value)); }
    public int DiagnosticRangeTo { get => diagnosticRangeTo; set => Set(ref diagnosticRangeTo, Math.Max(1, value)); }
    public bool DiagnoseStructural { get => diagStructural; set => Set(ref diagStructural, value); }
    bool diagMouthAnchors;
    /// <summary>Include the read-only mouth anchor inspection in the next run (session only; never stored in the project).</summary>
    public bool DiagnoseMouthAnchors { get => diagMouthAnchors; set => Set(ref diagMouthAnchors, value); }
    IReadOnlyList<DiagnosticMarker> diagnosticMarkers = [];
    /// <summary>Canvas points of the selected finding (stored anchor and geometric estimate), drawn by the view while the evidence is shown.</summary>
    public IReadOnlyList<DiagnosticMarker> DiagnosticMarkers { get => diagnosticMarkers; private set => Set(ref diagnosticMarkers, value); }
    public bool DiagnoseRegions { get => diagRegion; set => Set(ref diagRegion, value); }
    public bool DiagnoseSpatial { get => diagSpatial; set => Set(ref diagSpatial, value); }
    public bool DiagnoseTemporal { get => diagTemporal; set => Set(ref diagTemporal, value); }
    public bool DiagnoseContinuity { get => diagContinuity; set => Set(ref diagContinuity, value); }
    /// <summary>The Diagnostics tab normally shows the plain frame; on, it shows the chosen comparison view.</summary>
    public bool DiagnosticsShowComparison { get => diagnosticsShowComparison; set { if (Set(ref diagnosticsShowComparison, value)) RefreshComparison(true); } }
    public bool ShowDiagnosticOverlay { get => showDiagnosticOverlay; set { if (Set(ref showDiagnosticOverlay, value)) ShowSelectedEvidence(); } }
    public string FindingsSummary { get => findingsSummary; private set => Set(ref findingsSummary, value); }
    public bool IsDiagnosing => findingsWork != null;
    public bool HasFindings => findingRows.Count > 0;
    public FindingRow[] FindingRows => visibleDiagnostics;
    public DiagnosticRunResult? DiagnosticResult => diagnosticResult;
    public FindingRow? SelectedDiagnostic { get => selectedDiagnostic; set { if (Set(ref selectedDiagnostic, value)) { selectedDiagnostics = value == null ? [] : [value]; DiagnosticSelectionChanged(); } } }
    public IReadOnlyList<FindingRow> SelectedDiagnostics => selectedDiagnostics;
    public string SelectedDiagnosticDetails => selectedDiagnostic is not { } row ? "Select a finding to see its evidence." : FindingDetails(row);
    /// <summary>Bounds of the selected finding in canvas pixels (drawn as an outline by the view).</summary>
    public BoundsRect DiagnosticBounds { get => diagnosticBounds; private set => Set(ref diagnosticBounds, value); }

    // Results filters (right panel).
    public bool ShowErrors { get => showErrors; set { if (Set(ref showErrors, value)) FilterDiagnostics(); } }
    public bool ShowWarnings { get => showWarnings; set { if (Set(ref showWarnings, value)) FilterDiagnostics(); } }
    public bool ShowSuggestions { get => showSuggestions; set { if (Set(ref showSuggestions, value)) FilterDiagnostics(); } }
    public bool ShowInfo { get => showInfo; set { if (Set(ref showInfo, value)) FilterDiagnostics(); } }
    public string DiagnosticCategoryFilter { get => categoryFilter; set { if (Set(ref categoryFilter, value ?? "")) FilterDiagnostics(); } }
    public string DiagnosticRuleFilter { get => ruleFilter; set { if (Set(ref ruleFilter, value ?? "")) FilterDiagnostics(); } }
    public string DiagnosticAnimationFilter { get => animationFilter; set { if (Set(ref animationFilter, value ?? "")) FilterDiagnostics(); } }
    public string DiagnosticRegionFilter { get => regionFilter; set { if (Set(ref regionFilter, value ?? "")) FilterDiagnostics(); } }
    public IssueConfidence MinimumConfidence { get => minimumConfidence; set { if (Set(ref minimumConfidence, value)) FilterDiagnostics(); } }
    public string DiagnosticGroupBy { get => diagnosticGroupBy; set { if (Set(ref diagnosticGroupBy, value ?? "None")) FilterDiagnostics(); } }
    public IReadOnlyList<ChoiceOption<string>> DiagnosticCategoryChoices => [new("", "All categories"), .. Enum.GetValues<IssueCategory>().Select(c => new ChoiceOption<string>(c.ToString(), CategoryLabel(c)))];
    public IReadOnlyList<ChoiceOption<string>> DiagnosticRuleChoices => [new("", "All rules"), .. findingRows.Select(r => r.Issue.RuleId).Distinct().Order().Select(id => new ChoiceOption<string>(id, DiagnosticCatalog.Rules.FirstOrDefault(r => r.Id == id)?.Title ?? id))];
    public IReadOnlyList<ChoiceOption<string>> DiagnosticAnimationChoices => [new("", "All animations"), .. findingRows.Select(r => r.Issue.Location.AnimationName).Where(n => n.Length > 0).Distinct().Select(n => new ChoiceOption<string>(n, n))];
    public IReadOnlyList<ChoiceOption<string>> DiagnosticRegionChoices => [new("", "All regions"), .. findingRows.Where(r => r.Issue.Location.RegionId != null).Select(r => (r.Issue.Location.RegionId!, r.Issue.Location.RegionName ?? r.Issue.Location.RegionId!)).Distinct().Select(x => new ChoiceOption<string>(x.Item1, x.Item2))];
    public string DiagnosticCountsText
    {
        get
        {
            if (findingRows.Count == 0) return diagnosticResult == null ? "No analysis yet" : "No findings";
            int Count(IssueSeverity s) => findingRows.Count(r => r.Severity == s);
            int stale = findingRows.Count(r => r.IsStale);
            return $"{findingRows.Count} findings · {Count(IssueSeverity.Error)} errors · {Count(IssueSeverity.Warning)} warnings · {Count(IssueSeverity.Suggestion)} suggestions · {Count(IssueSeverity.Info)} info"
                + (visibleDiagnostics.Length != findingRows.Count ? $" · {visibleDiagnostics.Length} shown" : "") + (stale > 0 ? $" · {stale} stale" : "");
        }
    }
    static string CategoryLabel(IssueCategory c) => c switch { IssueCategory.RegionConsistency => "Region consistency", IssueCategory.Spatial => "Spatial", IssueCategory.Temporal => "Temporal", IssueCategory.Continuity => "Continuity", _ => "Structural" };

    // Profiles.
    public IReadOnlyList<DiagnosticProfileItem> DiagnosticProfileItems =>
        [.. DiagnosticCatalog.BuiltInProfiles.Select(p => new DiagnosticProfileItem(p.Id, p.Name, true, p.Description)),
         .. (DiagnosticSettingsInUse?.Profiles ?? []).Select(p => new DiagnosticProfileItem(p.Id, p.Name, false, $"Customized from {p.BasedOn ?? "general"}: {p.Regions.Count} region and {p.Sequences.Count} sequence expectation(s)"))];
    public string ActiveDiagnosticProfileId
    {
        get => activeDiagnosticProfile;
        set { if (value == null || !Set(ref activeDiagnosticProfile, value)) return; Changed(nameof(ActiveDiagnosticProfile)); Changed(nameof(IsBuiltInDiagnosticProfile)); RefreshDiagnosticStaleness(); }
    }
    /// <summary>The resolved active profile, cached per (document, revision, session settings, profile ID) so bindings see one stable instance.</summary>
    public ResolvedProfile ActiveDiagnosticProfile
    {
        get
        {
            var key = (document, history?.Revision ?? -1, sessionDiagnostics, activeDiagnosticProfile);
            if (resolvedProfile == null || !Equals(resolvedProfileKey, key)) { resolvedProfile = DiagnosticCatalog.Resolve(DiagnosticSettingsInUse, activeDiagnosticProfile); resolvedProfileKey = key; }
            return resolvedProfile;
        }
    }
    ResolvedProfile? resolvedProfile; object? resolvedProfileKey;
    public bool IsBuiltInDiagnosticProfile => DiagnosticCatalog.IsBuiltIn(activeDiagnosticProfile);
    /// <summary>The project's diagnostic settings, or the session-local settings of a read-only ACS.</summary>
    public ProjectDiagnosticSettings? DiagnosticSettingsInUse => document?.Project is { } p ? p.DiagnosticSettings : sessionDiagnostics;
    public IReadOnlyList<DiagnosticSuppression> DiagnosticSuppressions => DiagnosticSettingsInUse?.Suppressions ?? [];

    // Repairs of the selected findings.
    // The list instance only changes when the available methods change: a new ItemsSource makes the ComboBox drop its selection.
    public IReadOnlyList<ChoiceOption<RepairMethod>> DiagnosticRepairOptions => repairOptions;
    IReadOnlyList<ChoiceOption<RepairMethod>> repairOptions = [];

    void RefreshRepairOptions()
    {
        var methods = selectedDiagnostics.Count == 0 ? [] : selectedDiagnostics.Select(r => r.Issue.Suggestions).Aggregate((a, b) => a.Intersect(b).ToArray()).ToArray();
        if (!methods.SequenceEqual(repairOptions.Select(o => o.Value)))
        { repairOptions = methods.Select(m => new ChoiceOption<RepairMethod>(m, DiagnosticRepair.Label(m))).ToArray(); Changed(nameof(DiagnosticRepairOptions)); }
        if (methods.Length > 0 && !methods.Contains(diagnosticRepairMethod)) diagnosticRepairMethod = methods[0];
        Changed(nameof(DiagnosticRepairMethod)); // re-selects the method in a ComboBox whose items were replaced
    }
    public RepairMethod DiagnosticRepairMethod { get => diagnosticRepairMethod; set => Set(ref diagnosticRepairMethod, value); }

    public RelayCommand AnalyzeDiagnosticsCommand { get; private set; } = null!;
    public RelayCommand CancelDiagnosticsCommand { get; private set; } = null!;
    public RelayCommand NextDiagnosticCommand { get; private set; } = null!;
    public RelayCommand PreviousDiagnosticCommand { get; private set; } = null!;
    public RelayCommand SelectAffectedPixelsCommand { get; private set; } = null!;
    public RelayCommand ShowFindingReferenceCommand { get; private set; } = null!;
    public RelayCommand CompareFindingCommand { get; private set; } = null!;
    public RelayCommand OpenRepairForFindingCommand { get; private set; } = null!;
    public RelayCommand IgnoreFindingCommand { get; private set; } = null!;
    public RelayCommand SuppressRuleCommand { get; private set; } = null!;
    public RelayCommand SuppressFindingCommand { get; private set; } = null!;
    public RelayCommand ReanalyzeFindingCommand { get; private set; } = null!;
    public RelayCommand PreviewDiagnosticRepairCommand { get; private set; } = null!;
    public RelayCommand EditDiagnosticProfileCommand { get; private set; } = null!;
    public RelayCommand CustomizeDiagnosticProfileCommand { get; private set; } = null!;
    /// <summary>Raised to show the profile editor (the window); tests may handle it instead.</summary>
    public event Action? DiagnosticProfileEditorRequested;
    /// <summary>Raised when a finding asks for the right-side Diagnostics panel to be shown.</summary>
    public event Action? DiagnosticsPanelRequested;

    void InitializeDiagnostics()
    {
        AnalyzeDiagnosticsCommand = new(() => EditorTask = AnalyzeDiagnosticsAsync(), () => CanCompare && !IsDiagnosing && selectedIndex >= 0);
        CancelDiagnosticsCommand = new(() => findingsWork?.Cancel(), () => IsDiagnosing);
        NextDiagnosticCommand = new(() => StepDiagnostic(1), () => visibleDiagnostics.Length > 0);
        PreviousDiagnosticCommand = new(() => StepDiagnostic(-1), () => visibleDiagnostics.Length > 0);
        SelectAffectedPixelsCommand = new(() => SelectFindingPixels(), () => selectedDiagnostic?.Issue is { } i && (i.Mask != null || !i.Location.Bounds.IsEmpty));
        ShowFindingReferenceCommand = new(() => ShowFindingReference(), () => selectedDiagnostic?.Issue.Location is { ReferenceAnimation: >= 0, ReferenceFrame: >= 0 });
        CompareFindingCommand = new(() => { ShowFindingReference(); if (CompareView == CompareView.OnionSkin || CompareView == CompareView.Current) CompareView = CompareView.PixelDifference; EditTab = EditTab.Compare; }, () => selectedDiagnostic != null && editWorkspace);
        OpenRepairForFindingCommand = new(() => { SelectFindingPixels(); ShowFindingReference(); if (CanUseEditingTabs) EditTab = EditTab.Repair; }, () => selectedDiagnostic != null && CanUseEditingTabs);
        IgnoreFindingCommand = new(() => IgnoreSelectedFindings(), () => selectedDiagnostics.Count > 0);
        SuppressRuleCommand = new(() => EditorTask = SuppressAsync(false), () => selectedDiagnostic != null && CanEditDiagnosticSettings);
        SuppressFindingCommand = new(() => EditorTask = SuppressAsync(true), () => selectedDiagnostic != null && CanEditDiagnosticSettings);
        ReanalyzeFindingCommand = new(() => EditorTask = ReanalyzeSelectedAsync(), () => selectedDiagnostic != null && !IsDiagnosing);
        PreviewDiagnosticRepairCommand = new(() => PreviewDiagnosticRepair(), () => selectedDiagnostics.Count > 0 && CanRepair && !IsDiagnosing);
        EditDiagnosticProfileCommand = new(() => DiagnosticProfileEditorRequested?.Invoke(), () => CanCompare);
        CustomizeDiagnosticProfileCommand = new(() => EditorTask = CustomizeDiagnosticProfileAsync(), () => CanEditDiagnosticSettings);
        PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(LoadedCharacter) or nameof(IsProject):
                    if (!ReferenceEquals(diagnosticsDocument, document)) ResetDiagnostics(); RefreshDiagnosticCommands(); break;
                case nameof(FrameRows):
                    diagnosticRangeTo = Math.Max(1, FrameRows.Length); Changed(nameof(DiagnosticRangeTo)); RefreshDiagnosticStaleness(); UpdateDiagnosticMarkers(); break;
                case nameof(CurrentImage): RefreshDiagnosticStaleness(); break;
                case nameof(SelectedAnimationIndex): UpdateDiagnosticMarkers(); RefreshDiagnosticCommands(); break;
                case nameof(SelectedFrameIndex): if (selectedDiagnostic != null) ShowSelectedEvidence(); break;
                case nameof(RegionPresetItems): RefreshDiagnosticStaleness(); break;
                case nameof(CanRepair) or nameof(CanCompare) or nameof(EditMode): RefreshDiagnosticCommands(); break;
            }
        };
    }

    bool CanEditDiagnosticSettings => document?.Project != null ? CanEditPresets : document?.Acs != null;

    void RefreshDiagnosticCommands()
    {
        foreach (var c in new[] { AnalyzeDiagnosticsCommand, CancelDiagnosticsCommand, NextDiagnosticCommand, PreviousDiagnosticCommand, SelectAffectedPixelsCommand, ShowFindingReferenceCommand, CompareFindingCommand,
            OpenRepairForFindingCommand, IgnoreFindingCommand, SuppressRuleCommand, SuppressFindingCommand, ReanalyzeFindingCommand, PreviewDiagnosticRepairCommand, EditDiagnosticProfileCommand, CustomizeDiagnosticProfileCommand }) c?.Refresh();
        Changed(nameof(IsDiagnosing)); Changed(nameof(HasFindings));
    }

    void ResetDiagnostics()
    {
        findingsWork?.Cancel(); diagnosticsDocument = document; sessionDiagnostics = null; diagnosticResult = null; findingRows.Clear(); ignoredFindings.Clear(); analyzedFrames.Clear();
        selectedDiagnostic = null; selectedDiagnostics = []; activeDiagnosticProfile = document?.Project?.DiagnosticSettings?.ActiveProfileId ?? DiagnosticCatalog.General;
        FindingsSummary = ""; FilterDiagnostics(); RefreshRepairOptions(); Changed(nameof(SelectedDiagnostic)); Changed(nameof(ActiveDiagnosticProfileId)); Changed(nameof(DiagnosticProfileItems)); Changed(nameof(ActiveDiagnosticProfile));
        if (highlightKind == "diagnostic") SetHighlight(null, ""); DiagnosticBounds = BoundsRect.Empty;
    }

    // ------------------------------------------------------------------------------------------------ analysis
    /// <summary>(animation, frame) targets of a diagnostic scope.</summary>
    public IReadOnlyList<(int Animation, int Frame)> DiagnosticTargets(DiagnosticScope scope)
    {
        if (CanvasSource is not { } source || selectedIndex < 0) return [];
        int count = source.FrameCount(selectedIndex), current = Math.Clamp(selectedFrame, 0, Math.Max(0, count - 1));
        return scope switch
        {
            DiagnosticScope.CurrentFrame => count == 0 ? [] : [(selectedIndex, current)],
            DiagnosticScope.SelectedFrames => (TimelineSelection.Length > 0 ? TimelineSelection : [current]).Where(f => f < count).Order().Select(f => (selectedIndex, f)).ToArray(),
            DiagnosticScope.FrameRange => Enumerable.Range(Math.Min(diagnosticRangeFrom, diagnosticRangeTo) - 1, Math.Abs(diagnosticRangeTo - diagnosticRangeFrom) + 1).Where(f => f >= 0 && f < count).Select(f => (selectedIndex, f)).ToArray(),
            DiagnosticScope.SelectedAnimations => ScopeAnimationFrames(false).ToArray(),
            DiagnosticScope.Character => ScopeAnimationFrames(true).ToArray(),
            _ => Enumerable.Range(0, count).Select(f => (selectedIndex, f)).ToArray(),
        };
    }

    Dictionary<string, (CanvasMask Mask, string Name)> DiagnosticRegions()
    {
        var result = new Dictionary<string, (CanvasMask, string)>(StringComparer.Ordinal);
        if (document?.Project is not { } project || CanvasSize() is not { } size) return result;
        foreach (var p in project.RegionPresets) if (ProjectDocument.RegionPresetMask(p, size.Width, size.Height, out _) is { } mask) result[p.Id] = (mask, p.Name);
        return result;
    }

    string ConfigKey() => System.Text.Json.JsonSerializer.Serialize(ActiveDiagnosticProfile) + "|" + string.Join(";", document?.Project?.RegionPresets.Select(p => p.Id + ":" + (p.Rectangle != null ? string.Join(",", p.Rectangle) : p.Runs?.Length.ToString())) ?? []);

    /// <summary>Runs the diagnostics on the scope (or on <paramref name="targets"/>, merging the results for those frames). Never changes the project.</summary>
    public async Task<DiagnosticRunResult?> AnalyzeDiagnosticsAsync(IReadOnlyList<(int Animation, int Frame)>? targets = null)
    {
        if (CanvasSource is not { } source || document is not { } doc) { StructureStatus = "Open a character or project first."; return null; }
        bool merge = targets != null; targets ??= DiagnosticTargets(diagnosticScope);
        if (targets.Count == 0) { StructureStatus = "No frames in the diagnostic scope."; return null; }
        var categories = new HashSet<IssueCategory>();
        if (diagStructural) categories.Add(IssueCategory.Structural); if (diagRegion) categories.Add(IssueCategory.RegionConsistency); if (diagSpatial) categories.Add(IssueCategory.Spatial);
        if (diagTemporal) categories.Add(IssueCategory.Temporal); if (diagContinuity) categories.Add(IssueCategory.Continuity);
        var request = new DiagnosticRequest
        {
            Source = source, Profile = ActiveDiagnosticProfile, Targets = targets, Project = doc.Project, Acs = doc.Project == null ? doc.Acs : null, Regions = DiagnosticRegions(), Categories = categories,
            Suppressions = DiagnosticSuppressions.ToArray(), Ignored = ignoredFindings.ToHashSet(), IncludeMouthAnchors = diagMouthAnchors,
        };
        long revision = history?.Revision ?? -1; string config = ConfigKey();
        findingsWork?.Cancel(); var work = findingsWork = new CancellationTokenSource(); RefreshDiagnosticCommands();
        FindingsSummary = $"Analyzing {targets.Count} frame(s)…";
        try
        {
            var result = await DiagnosticRunner.RunAsync(request, async (name, done, total) =>
            {
                if (done % 4 == 0) { FindingsSummary = $"Analyzing {name}… {done}/{total}"; await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background); }
                if (!ReferenceEquals(document, doc)) work.Cancel();
            }, work.Token);
            if (!ReferenceEquals(document, doc) || (history?.Revision ?? -1) != revision)
            { FindingsSummary = "Results discarded: the project changed during the analysis. Analyze again."; StructureStatus = FindingsSummary; return null; }
            var covered = targets.ToHashSet();
            if (merge) findingRows.RemoveAll(r => r.Issue.Location.Frame < 0 ? targets.Any(t => t.Animation == r.Issue.Location.Animation) : DiagnosticRepair.Frames(r.Issue).Any(f => covered.Contains((r.Issue.Location.Animation, f))));
            else { findingRows.Clear(); analyzedFrames.Clear(); }
            findingRows.AddRange(result.Issues.Select(i => new FindingRow(i)));
            foreach (var (a, f) in targets) analyzedFrames[(a, f)] = source.Details(a, f).LayerKey;
            diagnosticResult = result; diagnosticsDocument = doc; diagnosticsConfigKey = config;
            FindingsSummary = $"{result.FramesAnalyzed} frame(s) of {result.AnimationsAnalyzed} animation(s) in {result.Milliseconds:N0} ms · {DiagnosticCounts(result.Issues)}"
                + (result.Suppressed > 0 ? $" · {result.Suppressed} suppressed" : "") + (result.Ignored > 0 ? $" · {result.Ignored} ignored" : "") + (result.Truncated ? " · truncated" : "");
            StructureStatus = "Diagnostics: " + FindingsSummary;
            Changed(nameof(DiagnosticResult)); FilterDiagnostics(); UpdateDiagnosticMarkers(); RefreshDiagnosticStaleness();
            if (!merge && visibleDiagnostics.Length > 0) DiagnosticsPanelRequested?.Invoke();
            return result;
        }
        catch (OperationCanceledException) { FindingsSummary = "Analysis cancelled; nothing changed."; StructureStatus = FindingsSummary; return null; }
        finally { if (ReferenceEquals(findingsWork, work)) findingsWork = null; work.Dispose(); RefreshDiagnosticCommands(); }
    }

    static string DiagnosticCounts(IReadOnlyList<DiagnosticIssue> issues) => issues.Count == 0 ? "no findings"
        : $"{issues.Count} finding(s): " + string.Join(", ", issues.GroupBy(i => i.Severity).OrderBy(g => g.Key).Select(g => $"{g.Count()} {g.Key.ToString().ToLowerInvariant()}"));

    /// <summary>Marks findings stale whose frames (or neighbors used by temporal rules) changed since the analysis, or all of them when the profile
    /// or the regions changed. Stale findings stay visible, marked, until reanalysis.</summary>
    void RefreshDiagnosticStaleness()
    {
        if (findingRows.Count == 0 || CanvasSource is not { } source) return;
        if (!ReferenceEquals(diagnosticsDocument, document)) { ResetDiagnostics(); return; }
        bool configChanged = ConfigKey() != diagnosticsConfigKey; bool any = false;
        var changedFrames = new HashSet<(int, int)>();
        foreach (var ((a, f), key) in analyzedFrames)
            if (a >= source.AnimationCount || f >= source.FrameCount(a) || source.Details(a, f).LayerKey != key) changedFrames.Add((a, f));
        foreach (var row in findingRows)
        {
            var loc = row.Issue.Location; var frames = DiagnosticRepair.Frames(row.Issue);
            bool stale = configChanged || frames.Any(f => Enumerable.Range(f - 2, 5).Any(n => changedFrames.Contains((loc.Animation, n))))
                || loc.Frame < 0 && changedFrames.Any(c => c.Item1 == loc.Animation);
            if (row.IsStale != stale) { row.IsStale = stale; any = true; }
        }
        if (any) { Changed(nameof(DiagnosticCountsText)); UpdateDiagnosticMarkers(); }
    }

    // ------------------------------------------------------------------------------------------------ results panel
    void FilterDiagnostics()
    {
        IEnumerable<FindingRow> rows = findingRows.Where(r => r.Severity switch { IssueSeverity.Error => showErrors, IssueSeverity.Warning => showWarnings, IssueSeverity.Suggestion => showSuggestions, _ => showInfo })
            .Where(r => categoryFilter.Length == 0 || r.Issue.Category.ToString() == categoryFilter).Where(r => ruleFilter.Length == 0 || r.Issue.RuleId == ruleFilter)
            .Where(r => animationFilter.Length == 0 || r.Issue.Location.AnimationName == animationFilter).Where(r => regionFilter.Length == 0 || r.Issue.Location.RegionId == regionFilter)
            .Where(r => r.Issue.Confidence <= minimumConfidence);
        rows = diagnosticGroupBy switch
        {
            "Rule" => rows.OrderBy(r => r.Issue.RuleId).ThenBy(r => r.Issue.Location.Animation).ThenBy(r => r.Issue.Location.Frame),
            "Animation" or "Frame" => rows.OrderBy(r => r.Issue.Location.Animation).ThenBy(r => r.Issue.Location.Frame).ThenBy(r => r.Severity),
            _ => rows.OrderBy(r => r.Severity).ThenBy(r => r.Issue.Location.Animation).ThenBy(r => r.Issue.Location.Frame).ThenBy(r => r.Issue.RuleId),
        };
        visibleDiagnostics = rows.ToArray();
        foreach (var row in visibleDiagnostics)
            row.GroupKey = diagnosticGroupBy switch
            {
                "Rule" => DiagnosticCatalog.Rules.FirstOrDefault(r => r.Id == row.Issue.RuleId)?.Title ?? row.Issue.RuleId,
                "Animation" => row.Issue.Location.AnimationName.Length > 0 ? row.Issue.Location.AnimationName : "Character",
                "Frame" => $"{row.Issue.Location.AnimationName} {row.Issue.Location.FrameText}",
                "Severity" => row.Severity.ToString(), _ => "",
            };
        foreach (var name in new[] { nameof(FindingRows), nameof(DiagnosticCountsText), nameof(DiagnosticRuleChoices), nameof(DiagnosticAnimationChoices), nameof(DiagnosticRegionChoices), nameof(HasFindings) }) Changed(name);
        if (selectedDiagnostic != null && !visibleDiagnostics.Contains(selectedDiagnostic)) SelectedDiagnostic = null;
        NextDiagnosticCommand?.Refresh(); PreviousDiagnosticCommand?.Refresh();
    }

    /// <summary>The panel's multi-selection (repairs of several findings, ignore).</summary>
    public void SetSelectedDiagnostics(IEnumerable<FindingRow> rows)
    {
        selectedDiagnostics = rows.Distinct().ToList(); Changed(nameof(SelectedDiagnostics)); RefreshRepairOptions();
        RefreshDiagnosticCommands();
    }

    void DiagnosticSelectionChanged()
    {
        Changed(nameof(SelectedDiagnosticDetails)); Changed(nameof(SelectedDiagnostics)); RefreshRepairOptions();
        RefreshDiagnosticCommands();
        if (selectedDiagnostic is { } row) EditorTask = NavigateToFindingAsync(row);
        else { if (highlightKind == "diagnostic") SetHighlight(null, ""); DiagnosticBounds = BoundsRect.Empty; }
    }

    void StepDiagnostic(int direction)
    {
        if (visibleDiagnostics.Length == 0) return;
        int index = selectedDiagnostic == null ? (direction > 0 ? 0 : visibleDiagnostics.Length - 1) : Array.IndexOf(visibleDiagnostics, selectedDiagnostic) + direction;
        SelectedDiagnostic = visibleDiagnostics[(index % visibleDiagnostics.Length + visibleDiagnostics.Length) % visibleDiagnostics.Length];
    }

    /// <summary>Shows the finding: its animation, frame and layer, and its evidence on the canvas. Artwork, selection and reference are unchanged.</summary>
    public async Task NavigateToFindingAsync(FindingRow row)
    {
        var loc = row.Issue.Location;
        if (loc.Animation >= 0 && (loc.Animation != selectedIndex || loc.Frame >= 0 && loc.Frame != selectedFrame)) await NavigateToFrameAsync(loc.Animation, Math.Max(0, loc.Frame));
        if (loc.Layer >= 0 && loc.Layer < LayerRows.Length && document?.Project != null) SelectedLayerIndex = loc.Layer;
        ShowSelectedEvidence();
        StructureStatus = $"{row.Line1}: {row.Issue.Title}" + (loc.ReferenceFrame >= 0 && CanvasSource is { } s ? $" · reference {s.AnimationName(loc.ReferenceAnimation)} frame {loc.ReferenceFrame + 1} (Show reference / Compare)" : "") + ".";
    }

    /// <summary>The selected finding's evidence: its mask in the severity color and its bounds outline (only on the finding's own frames).</summary>
    void ShowSelectedEvidence()
    {
        if (selectedDiagnostic is not { } row || CanvasSize() is not { } size) { if (highlightKind == "diagnostic") SetHighlight(null, ""); DiagnosticBounds = BoundsRect.Empty; DiagnosticMarkers = []; return; }
        var loc = row.Issue.Location; var frames = DiagnosticRepair.Frames(row.Issue);
        bool here = loc.Animation == selectedIndex && (frames.Count == 0 || frames.Contains(selectedFrame));
        DiagnosticBounds = here && showDiagnosticOverlay ? loc.Bounds : BoundsRect.Empty;
        DiagnosticMarkers = here && showDiagnosticOverlay ? row.Issue.Markers : [];
        if (!here || !showDiagnosticOverlay || row.Issue.Mask is not { } mask) { if (highlightKind == "diagnostic") SetHighlight(null, ""); return; }
        var pixels = new byte[size.Width * size.Height * 4];
        var (b, g, r) = row.Severity switch { IssueSeverity.Error or IssueSeverity.Warning => (0x2B, 0x1E, 0xFF), IssueSeverity.Suggestion => (0x00, 0xB0, 0xFF), _ => (0xFF, 0x90, 0x1E) };
        foreach (int p in mask.Pixels(size.Width)) { int at = p * 4; pixels[at] = (byte)b; pixels[at + 1] = (byte)g; pixels[at + 2] = (byte)r; pixels[at + 3] = 235; }
        var bitmap = BitmapSource.Create(size.Width, size.Height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, size.Width * 4); bitmap.Freeze();
        SetHighlight(bitmap, "diagnostic");
    }

    string FindingDetails(FindingRow row)
    {
        var i = row.Issue; var loc = i.Location;
        var lines = new List<string> { $"{i.Title} — {i.Severity}, {row.ConfidenceText}", $"Rule {i.RuleId} · {CategoryLabel(i.Category)}", $"{(loc.AnimationName.Length > 0 ? loc.AnimationName : "Character")} · {loc.FrameText}"
            + (loc.Layer >= 0 ? $" · layer {loc.Layer + 1}" : "") + (loc.ImageId != null ? $" · image {loc.ImageId}" : "") + (!loc.Bounds.IsEmpty ? $" · {loc.Bounds}" : "") + (loc.RegionName != null ? $" · region {loc.RegionName}" : "") };
        if (loc.ReferenceFrame >= 0 && CanvasSource is { } s && loc.ReferenceAnimation < s.AnimationCount) lines.Add($"Reference: {s.AnimationName(loc.ReferenceAnimation)} frame {loc.ReferenceFrame + 1}");
        if (loc.Frames.Count > 1) lines.Add("Frames: " + string.Join(", ", loc.Frames.Select(f => f + 1)));
        lines.Add(i.Explanation);
        if (i.Evidence.Count > 0) lines.Add("Evidence: " + string.Join("; ", i.Evidence));
        if (i.Suggestions.Count > 0) lines.Add("Repair: " + string.Join(", ", i.Suggestions.Select(DiagnosticRepair.Label)) + (i.SuggestedOffset is { } o ? $" (suggested offset {o.Dx}, {o.Dy})" : ""));
        if (row.IsStale) lines.Add("STALE: the frame changed after the analysis; reanalyze to verify.");
        return string.Join("\n", lines);
    }

    /// <summary>Selects the finding's evidence pixels (or its bounds) as the shared selection, for repair tools.</summary>
    public void SelectFindingPixels()
    {
        if (selectedDiagnostics.Count == 0 || CanvasSize() is not { } size) return;
        var mask = new CanvasMask(size.Width, size.Height);
        foreach (var row in selectedDiagnostics.Where(r => r.Issue.Location.Animation == selectedIndex))
            mask = mask.Union(row.Issue.Mask?.ToMask(size.Width, size.Height) ?? CanvasMask.FromRectangle(size.Width, size.Height, row.Issue.Location.Bounds));
        if (mask.IsEmpty) { StructureStatus = "The selected finding has no pixels on this animation."; return; }
        EnsureSelection().Assign(mask); SelectionChanged(); StructureStatus = $"Selected the finding's pixels: {SelectionText}.";
    }

    /// <summary>Makes the finding's reference frame the locked comparison reference.</summary>
    public void ShowFindingReference()
    {
        if (selectedDiagnostic?.Issue.Location is not { ReferenceAnimation: >= 0, ReferenceFrame: >= 0 } loc) return;
        SetReferenceFrame(loc.ReferenceAnimation, loc.ReferenceFrame);
    }

    void IgnoreSelectedFindings()
    {
        foreach (var row in selectedDiagnostics) { ignoredFindings.Add(row.Issue.Key); findingRows.Remove(row); }
        StructureStatus = $"Ignored {selectedDiagnostics.Count} finding(s) for this session."; SelectedDiagnostic = null; FilterDiagnostics(); UpdateDiagnosticMarkers();
    }

    /// <summary>Persistent suppression: the rule in this animation (finding = false) or exactly this finding while its evidence is unchanged.</summary>
    public async Task<bool> SuppressAsync(bool finding)
    {
        if (selectedDiagnostic is not { } row) return false; var issue = row.Issue;
        var suppression = finding ? new DiagnosticSuppression { RuleId = issue.RuleId, FindingKey = issue.Key, Fingerprint = issue.Fingerprint, Animation = issue.Location.AnimationName.Length > 0 ? issue.Location.AnimationName : null }
            : new DiagnosticSuppression { RuleId = issue.RuleId, Animation = issue.Location.AnimationName.Length > 0 ? issue.Location.AnimationName : null };
        bool done = await UpdateDiagnosticSettingsAsync(s => s.Suppressions.Add(suppression), finding ? "Suppress finding" : $"Suppress {issue.RuleId} in {issue.Location.AnimationName}");
        if (done)
        {
            int removed = findingRows.RemoveAll(r => suppression.Matches(r.Issue)); SelectedDiagnostic = null; FilterDiagnostics(); UpdateDiagnosticMarkers();
            StructureStatus = $"Suppressed: {suppression.Describe()} ({removed} finding(s) hidden). Re-enable it in the profile settings.";
        }
        return done;
    }

    /// <summary>Removes a suppression (re-enables its findings at the next analysis).</summary>
    public Task<bool> RemoveSuppressionAsync(int index) => UpdateDiagnosticSettingsAsync(s => { if ((uint)index < (uint)s.Suppressions.Count) s.Suppressions.RemoveAt(index); }, "Re-enable suppressed findings");

    async Task ReanalyzeSelectedAsync()
    {
        if (selectedDiagnostic is not { } row || CanvasSource is not { } source) return; int a = row.Issue.Location.Animation;
        var targets = a < 0 ? DiagnosticTargets(diagnosticScope) : Enumerable.Range(0, source.FrameCount(a)).Select(f => (a, f)).ToArray();
        await AnalyzeDiagnosticsAsync(targets);
    }

    // ------------------------------------------------------------------------------------------------ markers
    void UpdateDiagnosticMarkers()
    {
        var byFrame = new Dictionary<int, List<FindingRow>>();
        foreach (var row in findingRows.Where(r => r.Issue.Location.Animation == selectedIndex))
            foreach (int f in DiagnosticRepair.Frames(row.Issue)) { if (!byFrame.TryGetValue(f, out var list)) byFrame[f] = list = []; list.Add(row); }
        foreach (var frame in FrameRows)
        {
            var review = frame.Review;
            if (!byFrame.TryGetValue(frame.Index, out var rows)) { review.DiagnosticLevel = ""; review.DiagnosticCount = 0; review.DiagnosticToolTip = null; continue; }
            var top = rows.Min(r => r.Severity); bool allStale = rows.All(r => r.IsStale);
            review.DiagnosticLevel = allStale ? "Stale" : top.ToString(); review.DiagnosticCount = rows.Count;
            review.DiagnosticToolTip = $"Frame {frame.Number}: {rows.Count} finding(s)" + (allStale ? " (stale)" : "") + "\n" + string.Join("\n", rows.OrderBy(r => r.Severity).Take(6).Select(r => $"{r.Severity}: {r.Issue.Title} {r.Issue.Headline}"))
                + (rows.Count > 6 ? $"\n… {rows.Count - 6} more" : "");
        }
    }

    // ------------------------------------------------------------------------------------------------ profiles
    /// <summary>Changes the diagnostic settings: through history for a project (one Undo step, saved, never compiled), in the session for a read-only ACS.</summary>
    public async Task<bool> UpdateDiagnosticSettingsAsync(Action<ProjectDiagnosticSettings> change, string label)
    {
        var settings = DiagnosticSettingsInUse is { } s ? DiagnosticCatalog.Copy(s) : new ProjectDiagnosticSettings(); change(settings);
        if (document?.Project == null) { sessionDiagnostics = settings; AfterDiagnosticSettingsChanged(); return true; }
        try
        {
            bool done = await ApplyStructureAsync((p, h, _) => p.SetDiagnosticSettings(h, settings, label), (_, before) => before, false, label);
            AfterDiagnosticSettingsChanged(); return done;
        }
        catch (Exception ex) when (IsExpected(ex) || ex is InvalidOperationException or AcsFormatException) { StructureStatus = "Cannot change the diagnostic settings: " + ex.Message; return false; }
    }

    void AfterDiagnosticSettingsChanged()
    {
        if (!DiagnosticProfileItems.Any(p => p.Id == activeDiagnosticProfile)) activeDiagnosticProfile = DiagnosticCatalog.General;
        Changed(nameof(DiagnosticProfileItems)); Changed(nameof(ActiveDiagnosticProfileId)); Changed(nameof(ActiveDiagnosticProfile)); Changed(nameof(IsBuiltInDiagnosticProfile)); Changed(nameof(DiagnosticSuppressions));
        RefreshDiagnosticStaleness(); RefreshDiagnosticCommands();
    }

    string NewDiagnosticProfileId()
    {
        var used = (DiagnosticSettingsInUse?.Profiles ?? []).Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        for (int n = 1; ; n++) { string id = $"profile-{n:D3}"; if (!used.Contains(id)) return id; }
    }

    /// <summary>Copies the active profile into an editable custom profile (built-in profiles themselves never change) and activates it.</summary>
    public async Task<string?> CustomizeDiagnosticProfileAsync(string? name = null)
    {
        string id = NewDiagnosticProfileId(), source = activeDiagnosticProfile; string title = name ?? ActiveDiagnosticProfile.Name + " (custom)";
        if (!await UpdateDiagnosticSettingsAsync(s => { s.Profiles.Add(DiagnosticCatalog.Customize(s, source, id, title)); s.ActiveProfileId = id; }, "Customize diagnostic profile")) return null;
        ActiveDiagnosticProfileId = id; return id;
    }

    /// <summary>Edits the active profile; a built-in profile is first copied into a custom one (one Undo step for both).</summary>
    public async Task<bool> EditActiveProfileAsync(Action<DiagnosticProfileData> edit, string label)
    {
        string id = activeDiagnosticProfile; bool builtIn = DiagnosticCatalog.IsBuiltIn(id) || DiagnosticSettingsInUse?.Profiles.All(p => p.Id != id) != false;
        string newId = builtIn ? NewDiagnosticProfileId() : id, title = ActiveDiagnosticProfile.Name + " (custom)";
        bool done = await UpdateDiagnosticSettingsAsync(s =>
        {
            if (builtIn) { s.Profiles.Add(DiagnosticCatalog.Customize(s, id, newId, title)); s.ActiveProfileId = newId; }
            edit(s.Profiles.First(p => p.Id == newId));
        }, label);
        if (done && builtIn) ActiveDiagnosticProfileId = newId;
        return done;
    }

    /// <summary>Declares how a named region should behave (static, reference, silhouette, color, may-change, excluded) in some animations.</summary>
    public Task<bool> AddRegionExpectationAsync(string regionId, string mode, IReadOnlyList<string>? animations = null, FrameReferenceData? reference = null, double tolerance = 0, double maxChangedPixels = 0) =>
        EditActiveProfileAsync(p => p.Regions.Add(new() { RegionId = regionId, Mode = mode, Animations = animations?.ToList(), Reference = reference, Tolerance = tolerance, MaxChangedPixels = maxChangedPixels }),
            $"Expect region {mode}");

    /// <summary>Adds a start pose, end pose, loop or transition expectation.</summary>
    public Task<bool> AddSequenceExpectationAsync(SequenceExpectationData expectation) => EditActiveProfileAsync(p => p.Sequences.Add(DiagnosticCatalog.Copy(expectation)), $"Expect {expectation.Kind} of {expectation.Animation}");

    public Task<bool> SetDiagnosticRuleAsync(string ruleId, bool? enabled = null, IReadOnlyDictionary<string, double>? settings = null, string? regionId = null, bool clearRegion = false) =>
        EditActiveProfileAsync(p =>
        {
            var rule = p.Rules.FirstOrDefault(r => r.RuleId == ruleId); if (rule == null) p.Rules.Add(rule = new() { RuleId = ruleId });
            if (enabled is { } e) rule.Enabled = e;
            if (settings != null) { rule.Settings ??= []; foreach (var (k, v) in settings) rule.Settings[k] = v; }
            if (regionId != null || clearRegion) rule.RegionId = regionId;
        }, $"Diagnostic rule {ruleId}");

    /// <summary>A reference to a frame of this character for expectations, with the fingerprint that detects later replacement.</summary>
    public FrameReferenceData? FrameReferenceOf(int animation, int frame) => CanvasSource is { } s && (uint)animation < (uint)s.AnimationCount && (uint)frame < (uint)s.FrameCount(animation)
        ? new() { Policy = "frame", Animation = s.AnimationName(animation), Frame = frame, Fingerprint = DiagnosticCatalog.FrameFingerprint(s, animation, frame) } : null;

    /// <summary>Transition expectations suggested by the ACS return metadata (not yet in the profile).</summary>
    public IReadOnlyList<SequenceExpectationData> SuggestedTransitions => CanvasSource is { } s ? DiagnosticRunner.SuggestTransitions(s)
        .Where(t => !ActiveDiagnosticProfile.Sequences.Any(x => x.Kind == "transition" && x.Animation.Equals(t.Animation, StringComparison.OrdinalIgnoreCase))).ToArray() : [];

    // ------------------------------------------------------------------------------------------------ repairs
    CanvasRaster? FindingReference(DiagnosticIssue issue)
    {
        if (issue.Location is { ReferenceAnimation: >= 0, ReferenceFrame: >= 0 } loc && FrameCanvasOf(loc.ReferenceAnimation, loc.ReferenceFrame) is { } c) return c.Raster;
        return RepairSource();
    }

    /// <summary>Previews the chosen repair of the selected finding(s): one frame on the canvas (Apply/Cancel), several frames in the review.</summary>
    public IReadOnlyList<BulkRepairRow>? PreviewDiagnosticRepair()
    {
        if (CanvasRenderer is not { } renderer || selectedDiagnostics.Count == 0) { StructureStatus = "Select findings of an editable project first."; return null; }
        var method = diagnosticRepairMethod;
        if (method == RepairMethod.Transform) { OpenTransformForFinding(); return null; }
        var byFrame = selectedDiagnostics.SelectMany(r => DiagnosticRepair.Frames(r.Issue).Select(f => (r.Issue.Location.Animation, Frame: f, r.Issue))).GroupBy(x => (x.Animation, x.Frame)).OrderBy(g => g.Key).ToList();
        if (byFrame.Count == 0) { StructureStatus = "The selected findings have no frame pixels to repair."; return null; }
        var rows = new List<BulkRepairRow>();
        foreach (var g in byFrame)
        {
            var issues = g.Select(x => x.Issue).ToArray();
            var (proposal, detail) = DiagnosticRepair.ProposeFrame(renderer, issues, g.Key.Frame, method, ActivePaletteIndex, FindingReference(issues[0]));
            rows.Add(new(g.Key.Animation, g.Key.Frame, renderer.AnimationName(g.Key.Animation), proposal, proposal is { IsApplicable: true }, proposal is { IsApplicable: true } ? BulkRowCategory.Candidate : BulkRowCategory.Unsupported,
                $"{issues.Length} finding(s)", proposal != null ? detail : "", proposal == null ? detail : proposal.UnresolvedPixels > 0 ? $"{proposal.UnresolvedPixels} px still covered" : ""));
        }
        if (rows.Count == 1 && rows[0].Animation == selectedIndex && rows[0].Frame == selectedFrame)
        {
            CancelRepairPreview();
            if (rows[0].Proposal is not { IsApplicable: true } p) { StructureStatus = "Cannot repair: " + rows[0].Warning; return rows; }
            repairPreview = p; patchPreview = null; repairPreviewLabel = $"{DiagnosticRepair.Label(method)} ({selectedDiagnostics.Count} finding(s), frame {selectedFrame + 1})";
            repairPreviewOperation = new(PatchOperationKind.DiagnosticRepair, "Diagnostic repair", null, p.TargetLayer);
            RepairInfo = $"{repairPreviewLabel}: {rows[0].Difference} · {p.Summary}"; ShowRepairPreviewHighlight(p);
            Changed(nameof(IsRepairPreviewActive)); Changed(nameof(RepairPreview)); RefreshRepairCommands(); RefreshComparison(true);
            StructureStatus = $"Repair preview: {rows[0].Difference}. Apply or Cancel; the frame is analyzed again after Apply."; return rows;
        }
        long revision = history?.Revision ?? -1; int frames = rows.Count(r => r.CanInclude), pixels = rows.Where(r => r.CanInclude).Sum(r => r.Proposal!.ChangedPixels);
        RequestBulkReview(new("Repair Findings", $"{selectedDiagnostics.Count} finding(s) on {rows.Count} frame(s): {frames} can be repaired, {pixels:N0} px change",
            $"Method: {DiagnosticRepair.Label(method)}. Each frame's pixels are changed in the layer that shows them; the palette is not changed; shared images are copied unless 'Shared everywhere' is on. Apply is one Undo step; the affected animations are analyzed again.",
            chosen => ApplyDiagnosticRepairAsync(chosen, revision)), rows);
        return rows;
    }

    void ShowRepairPreviewHighlight(RepairProposal p)
    {
        if (CanvasSize() is not { } size) return; var pixels = new byte[size.Width * size.Height * 4];
        for (int i = 0; i < p.Result.PixelCount; i++)
        {
            if (p.Result.IsOpaque(i) == p.Original.IsOpaque(i) && p.Result.IndexAt(i) == p.Original.IndexAt(i)) continue; int at = i * 4;
            if (p.Result.IsOpaque(i)) { int c = p.Result.Rgb(i); pixels[at] = (byte)c; pixels[at + 1] = (byte)(c >> 8); pixels[at + 2] = (byte)(c >> 16); pixels[at + 3] = 255; }
            else { pixels[at] = 0x8A; pixels[at + 1] = 0x21; pixels[at + 2] = 0xE0; pixels[at + 3] = 200; }
        }
        var bitmap = BitmapSource.Create(size.Width, size.Height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, size.Width * 4); bitmap.Freeze(); SetHighlight(bitmap, "patch");
    }

    async Task<bool> ApplyDiagnosticRepairAsync(IReadOnlyList<BulkRepairRow> rows, long revision)
    {
        var chosen = rows.Where(r => r.Include && r.Proposal != null).Select(r => r.Proposal!).ToArray();
        if (chosen.Length == 0) { StructureStatus = "No frames selected for the repair."; return false; }
        if ((history?.Revision ?? -1) != revision) { StructureStatus = "The project changed after the review was prepared; review again."; return false; }
        bool done = await CommitRepairAsync(chosen, $"Repair {selectedDiagnostics.Count} finding(s) in {chosen.Length} frame(s)", markRepaired: false);
        if (done) await ReanalyzeAfterRepairAsync(chosen.Select(p => p.Animation).Distinct());
        return done;
    }

    /// <summary>After a diagnostic repair: the affected animations are analyzed again (their previous results are replaced).</summary>
    async Task ReanalyzeAfterRepairAsync(IEnumerable<int> animations)
    {
        if (CanvasSource is not { } source) return;
        var previous = analyzedFrames.Keys.ToHashSet(); var targets = animations.SelectMany(a => Enumerable.Range(0, source.FrameCount(a)).Select(f => (a, f))).Where(t => previous.Count == 0 || previous.Contains(t)).ToArray();
        if (targets.Length > 0) await AnalyzeDiagnosticsAsync(targets);
    }

    void OpenTransformForFinding()
    {
        if (selectedDiagnostic?.Issue is not { } issue || !CanUseEditingTabs) return;
        EditTab = EditTab.Transform; TransformScope = TransformScope.CurrentFrame;
        if (issue.SuggestedOffset is { } o) { TransformOffsetX = o.Dx; TransformOffsetY = o.Dy; }
        StructureStatus = issue.SuggestedOffset is { } s ? $"Transform: the suggested correction {s.Dx}, {s.Dy} px is previewed for frame {selectedFrame + 1}; check it and Apply, or Cancel." : "Transform: correct the frame and Apply, or Cancel.";
    }
}
