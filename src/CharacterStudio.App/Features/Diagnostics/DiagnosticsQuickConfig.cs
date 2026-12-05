using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App;

/// <summary>Compact expectation and sensitivity controls of the Diagnostics tab's second row (the full editor is the profile window).</summary>
public sealed partial class CharacterEditorViewModel
{
    string? expectationRegion; string expectationMode = "static";

    public static IReadOnlyList<ChoiceOption<string>> ExpectationModeOptions { get; } =
    [
        new("static", "Static"), new("reference", "Reference"), new("silhouette", "Silhouette"), new("color", "Color"), new("may-change", "May change"), new("excluded", "Excluded"),
    ];
    public string? ExpectationRegionId { get => expectationRegion; set { if (Set(ref expectationRegion, value)) AddRegionExpectationCommand?.Refresh(); } }
    public string ExpectationMode { get => expectationMode; set => Set(ref expectationMode, value ?? "static"); }

    /// <summary>Contour contamination contrast of the active profile; changing it customizes the profile (one Undo step per change).</summary>
    public double ContourContrast
    {
        get => ActiveDiagnosticProfile.Setting("color.contour-contamination", "contrast");
        set { if (Math.Abs(value - ContourContrast) < 0.5) return; EditorTask = SetContourContrastAsync(Math.Round(value)); }
    }

    async Task SetContourContrastAsync(double value)
    {
        await SetDiagnosticRuleAsync("color.contour-contamination", settings: new Dictionary<string, double> { ["contrast"] = value });
        Changed(nameof(ContourContrast));
    }

    public RelayCommand AddRegionExpectationCommand { get; private set; } = null!;
    public RelayCommand AddEndPoseExpectationCommand { get; private set; } = null!;

    void InitializeDiagnosticQuickConfig()
    {
        AddRegionExpectationCommand = new(() => EditorTask = AddQuickExpectationAsync(), () => expectationRegion != null && CanEditDiagnosticSettings && selectedIndex >= 0);
        AddEndPoseExpectationCommand = new(() => EditorTask = AddQuickEndPoseAsync(), () => CanEditDiagnosticSettings && selectedIndex >= 0 && ResolveReference() != null);
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ActiveDiagnosticProfileId) or nameof(ActiveDiagnosticProfile) or nameof(DiagnosticProfileItems)) Changed(nameof(ContourContrast));
            if (e.PropertyName is nameof(ReferenceText) or nameof(SelectedAnimationIndex) or nameof(IsProject) or nameof(IsDirty)) { AddEndPoseExpectationCommand.Refresh(); AddRegionExpectationCommand.Refresh(); }
        };
    }

    async Task AddQuickExpectationAsync()
    {
        if (expectationRegion == null || CanvasSource is not { } source || selectedIndex < 0) return;
        FrameReferenceData? reference = referenceChoice == ReferenceChoice.Frame && ResolveReference() is { } r ? FrameReferenceOf(r.Animation, r.Frame) : null;
        if (expectationMode == "reference" && reference == null) { StructureStatus = "Lock a reference frame first: a reference expectation compares the region with it."; return; }
        string name = source.AnimationName(selectedIndex);
        if (await AddRegionExpectationAsync(expectationRegion, expectationMode, [name], expectationMode is "static" or "reference" or "silhouette" or "color" ? reference : null))
            StructureStatus = $"Expectation added: region '{RegionPresetItems.FirstOrDefault(p => p.Id == expectationRegion)?.Name}' is {expectationMode} in {name}"
                + (reference != null ? $" (reference {reference.Animation} frame {reference.Frame + 1})" : expectationMode == "static" ? " (reference: its first frame)" : "") + ".";
    }

    async Task AddQuickEndPoseAsync()
    {
        if (CanvasSource is not { } source || selectedIndex < 0 || ResolveReference() is not { } r) return;
        var target = FrameReferenceOf(r.Animation, r.Frame); string name = source.AnimationName(selectedIndex);
        if (await AddSequenceExpectationAsync(new() { Kind = "end-pose", Animation = name, Target = target }))
            StructureStatus = $"Expectation added: {name} ends in the pose of {target!.Animation} frame {target.Frame + 1}.";
    }
}
