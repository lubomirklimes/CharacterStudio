using CharacterRuntime.Acs;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App;

/// <summary>Task tabs of the Edit workspace's contextual strip. A future Diagnostics tab (A5/A6) is added here and in the strip.</summary>
public enum EditTab { Tools, Compare, Transform, Repair, Diagnostics }

/// <summary>
/// B1 unified editing workspace: Preview | Edit. Preview is playback and inspection; Edit shows one contextual strip with the task tabs
/// Tools, Compare, Transform and Repair above the canvas. All tabs share one state (selection, reference, zoom, comparison and brush
/// settings, palette index, scopes): switching tabs never clears it.
///
/// Tool activation policy: exactly one canvas tool is active and it always belongs to the visible tab. Each tab remembers its own last
/// tool (Tools: Move layer; Compare and Repair: rectangle selection; Transform: the transform handles), so switching tabs can never turn a
/// drag into painting, transforming or layer movement the user did not choose in that tab. Choosing a tool of another tab opens that tab.
/// Unapplied previews are never committed by navigation: leaving Transform keeps the pending values unapplied (they come back when the
/// tab is reopened), leaving Repair discards the one-frame repair preview, and an unfinished stroke or drag is cancelled.
/// </summary>
public sealed partial class MainWindowViewModel
{
    EditTab editTab = EditTab.Tools;
    bool showComparisonInTools;
    readonly Dictionary<EditTab, CanvasTool> tabTools = new()
    {
        [EditTab.Tools] = CanvasTool.MoveLayer, [EditTab.Compare] = CanvasTool.Rectangle, [EditTab.Transform] = CanvasTool.TransformHandles, [EditTab.Repair] = CanvasTool.Rectangle,
        [EditTab.Diagnostics] = CanvasTool.Rectangle,
    };

    /// <summary>Preview | Edit: true when the Edit workspace is shown.</summary>
    public bool EditMode { get => editWorkspace; set => SetEditWorkspace(value); }
    /// <summary>Preview is the mode when Edit is off.</summary>
    public bool IsPreviewMode { get => !editWorkspace; set { if (value) EditMode = false; Changed(nameof(IsPreviewMode)); } }
    /// <summary>"Edit" for projects; "Inspect" for a directly opened ACS, which can only be compared.</summary>
    public string EditModeLabel => IsInspectionOnly ? "Inspect" : "Edit";
    public string EditModeHint => !CanCompare ? "Open a character or project to edit or compare it." : IsInspectionOnly
        ? "Inspect this read-only ACS: compare frames, mouth overlays and reference PNGs. Decompile to edit."
        : "Edit the selected frame: bitmap tools, comparison, animation transform and region repair.";

    public EditTab EditTab
    {
        get => editTab;
        set
        {
            if (value == editTab) return;
            if (value is EditTab.Transform or EditTab.Repair && IsInspectionOnly) { StructureStatus = "Read-only ACS: Transform and Repair need an editable project (Decompile first)."; Changed(); return; }
            if (editWorkspace) LeaveTab(editTab);
            tabTools[editTab] = canvasTool;
            // The visible picture depends on the tab (Tools shows the plain frame), so the canvas surfaces must be re-evaluated too.
            editTab = value; Changed(); RaiseTabFlags(); RaiseCanvasFlags();
            SetCanvasToolCore(tabTools[value]);
            if (editWorkspace) EnterTab(value);
            RefreshComparison(true);
        }
    }
    public bool IsToolsTab { get => editTab == EditTab.Tools; set { if (value) EditTab = EditTab.Tools; } }
    public bool IsCompareTab { get => editTab == EditTab.Compare; set { if (value) EditTab = EditTab.Compare; } }
    public bool IsTransformTab { get => editTab == EditTab.Transform; set { if (value) EditTab = EditTab.Transform; } }
    public bool IsRepairTab { get => editTab == EditTab.Repair; set { if (value) EditTab = EditTab.Repair; } }
    /// <summary>A5/A6: the Diagnostics tab configures and starts analysis; the right-side Diagnostics panel shows the findings.</summary>
    public bool IsDiagnosticsTab { get => editTab == EditTab.Diagnostics; set { if (value) EditTab = EditTab.Diagnostics; } }
    /// <summary>Transform and Repair change pixels: they need an editable project.</summary>
    public bool CanUseEditingTabs => CanCompare && !IsInspectionOnly;

    /// <summary>The Tools tab normally shows the plain frame; this shows the chosen comparison view there too (for example onion skin while painting).</summary>
    public bool ShowComparisonInTools { get => showComparisonInTools; set { if (Set(ref showComparisonInTools, value)) { RaiseCanvasFlags(); RefreshComparison(true); } } }
    /// <summary>True when the canvas shows the comparison picture (every Edit tab except Tools without the overlay).</summary>
    public bool IsCompareVisible => editWorkspace && (editTab != EditTab.Tools || showComparisonInTools || IsInspectionOnly);
    /// <summary>The comparison picture is hidden while a bitmap stroke is previewed (the stroke preview shows the full result).</summary>
    public bool ShowsComparePicture => IsCompareVisible && paintPreview == null;
    /// <summary>The playback picture is shown in Preview and in the Tools tab without the comparison overlay.</summary>
    public bool ShowsPlaybackPicture => !IsCompareVisible && paintPreview == null;
    /// <summary>The tool canvas receives pointer input for every tool except Move layer (which uses the layer canvas).</summary>
    public bool CanvasCapturesInput => editWorkspace && canvasTool != CanvasTool.MoveLayer;

    /// <summary>The compact status chip at the top-left of the canvas: the result that matters for the visible tab (comparison
    /// numbers, transform scope, repair target or analysis). Transient operation messages stay in the status bar.</summary>
    public string CanvasStatusText => !editWorkspace ? "" : editTab switch
    {
        EditTab.Tools => showComparisonInTools ? compareSummary : "",
        EditTab.Compare => compareSummary,
        EditTab.Transform => !transformActive ? "" : transformReport + (TransformRecipeText.Length > 0 ? " · " + TransformRecipeText : ""),
        EditTab.Diagnostics => findingsSummary,
        _ => repairPreview != null ? repairInfo : analysis.Count > 0 || analysisWork != null ? analysisSummary : string.Join(" · ", new[] { repairInfo, compareSummary }.Where(t => t.Length > 0)),
    };
    public bool HasCanvasStatus => CanvasStatusText.Length > 0;

    void InitializeEditingWorkspace()
    {
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(CompareSummary) or nameof(TransformReport) or nameof(RepairInfo) or nameof(AnalysisSummary) or nameof(EditTab) or nameof(EditMode) or nameof(FindingsSummary)
                or nameof(ShowComparisonInTools) or nameof(IsRepairPreviewActive) or nameof(IsTransformActive) or nameof(TransformRecipeText) or nameof(HasAnalysis))
            { Changed(nameof(CanvasStatusText)); Changed(nameof(HasCanvasStatus)); }
        };
    }

    void SetEditWorkspace(bool value)
    {
        if (value && !CanCompare) value = false;
        if (editWorkspace == value) { Changed(nameof(EditMode)); Changed(nameof(IsPreviewMode)); return; }
        if (!value) LeaveTab(editTab);
        editWorkspace = value;
        if (value && IsInspectionOnly && editTab is EditTab.Tools or EditTab.Transform or EditTab.Repair) { editTab = EditTab.Compare; SetCanvasToolCore(tabTools[editTab]); RaiseTabFlags(); }
        if (value) { if (IsPreviewPlaying && PauseCommand.CanExecute(null)) PauseCommand.Execute(null); EnterTab(editTab); }
        else StopBlink();
        CancelLayerGesture();
        Changed(nameof(EditMode)); Changed(nameof(IsPreviewMode)); Changed(nameof(CompareMode)); RaiseTabFlags(); RaiseCanvasFlags();
        Changed(nameof(CanDirectEdit)); Changed(nameof(DirectEditHint));
        RefreshComparison(true); RefreshComparisonCommands(); RefreshRepairCommands(); SelectAllCommand?.Refresh();
    }

    void RaiseTabFlags()
    {
        foreach (var name in new[] { nameof(EditTab), nameof(IsToolsTab), nameof(IsCompareTab), nameof(IsTransformTab), nameof(IsRepairTab), nameof(IsDiagnosticsTab), nameof(CompareMode), nameof(CanUseEditingTabs) }) Changed(name);
    }

    void RaiseCanvasFlags()
    {
        foreach (var name in new[] { nameof(IsCompareVisible), nameof(ShowsComparePicture), nameof(ShowsPlaybackPicture), nameof(IsSideBySide), nameof(CanvasCapturesInput), nameof(ShowsHighlightOverlay) }) Changed(name);
    }

    /// <summary>Leaving a tab never commits: gestures are cancelled, the repair preview is discarded and an unapplied transform is suspended.</summary>
    void LeaveTab(EditTab tab)
    {
        CancelCanvasPointer();
        if (repairPreview != null) { CancelRepairPreview(); StructureStatus = "The repair preview was discarded; nothing was applied."; }
        if (tab == EditTab.Transform) SuspendTransform();
    }

    void EnterTab(EditTab tab)
    {
        if (tab == EditTab.Transform && !transformActive && CanAuthorFrames) StartTransformSession();
    }

    /// <summary>The tab a tool belongs to, or null for the selection tools that Tools, Compare and Repair all offer.</summary>
    static EditTab? OwnerTab(CanvasTool tool) => tool switch
    {
        CanvasTool.RestoreBrush or CanvasTool.CloneBrush => EditTab.Repair,
        CanvasTool.TransformHandles => EditTab.Transform,
        CanvasTool.PlaceReference => EditTab.Compare,
        CanvasTool.Rectangle or CanvasTool.AddToMask or CanvasTool.SubtractFromMask => null,
        _ => EditTab.Tools,
    };

    static bool ToolBelongs(EditTab tab, CanvasTool tool) => OwnerTab(tool) is { } owner ? owner == tab : tab != EditTab.Transform;
}
