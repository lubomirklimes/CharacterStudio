using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App;

/// <summary>A region preset in the compact selector.</summary>
public sealed record RegionPresetItem(string Id, string Name, string? Description, bool IsCompatible, string ToolTip)
{
    public string Label => IsCompatible ? Name : Name + " (other canvas size)";
    public override string ToString() => Label;
}

/// <summary>
/// Named region presets in the Edit workspace. Loading a preset replaces the shared selection, so the same region is immediately
/// available to comparison, transform measurement, bitmap editing, region repair and multi-frame analysis in every tab. Presets are
/// stored in the project (editor-only) through history: create, update, rename, duplicate and delete are each one Undo step and are saved
/// with the project. A preset of another canvas size is listed but never applied.
/// </summary>
public sealed partial class CharacterEditorViewModel
{
    RegionPresetItem[] regionPresetItems = [];
    string? activeRegionPreset;
    bool regionPresetModified;

    /// <summary>Asks for a preset name (title, initial name); null cancels. Set by the window; tests may replace it.</summary>
    public Func<string, string, Task<string?>>? NamePrompt { get; set; }
    public RegionPresetItem[] RegionPresetItems { get => regionPresetItems; private set => Set(ref regionPresetItems, value); }
    public bool HasRegionPresets => regionPresetItems.Length > 0;
    /// <summary>The preset whose region is the current selection (cleared when the selection is edited by hand).</summary>
    public string? ActiveRegionPresetId
    {
        get => activeRegionPreset;
        set { if (value == activeRegionPreset) return; if (value == null) { activeRegionPreset = null; Changed(); RefreshRegionPresetCommands(); return; } LoadRegionPreset(value); }
    }
    public RegionPresetItem? ActiveRegionPreset => regionPresetItems.FirstOrDefault(p => p.Id == activeRegionPreset);
    /// <summary>The selection was edited after the active preset was loaded: the preset is unchanged until "Update Region from Selection".</summary>
    public bool IsRegionPresetModified { get => regionPresetModified; private set => Set(ref regionPresetModified, value); }

    public RelayCommand SaveRegionPresetCommand { get; private set; } = null!;
    public RelayCommand UpdateRegionPresetCommand { get; private set; } = null!;
    public RelayCommand RenameRegionPresetCommand { get; private set; } = null!;
    public RelayCommand DuplicateRegionPresetCommand { get; private set; } = null!;
    public RelayCommand DeleteRegionPresetCommand { get; private set; } = null!;

    void InitializeRegionPresets()
    {
        SaveRegionPresetCommand = new(() => EditorTask = SaveRegionPresetAsync(), () => CanEditPresets && HasSelection);
        UpdateRegionPresetCommand = new(() => EditorTask = UpdateRegionPresetAsync(), () => CanEditPresets && HasSelection && ActiveRegionPreset != null);
        PropertyChanged += (_, e) => { if (e.PropertyName is nameof(IsRegionPresetModified)) UpdateRegionPresetCommand.Refresh(); };
        RenameRegionPresetCommand = new(() => EditorTask = RenameRegionPresetAsync(), () => CanEditPresets && ActiveRegionPreset != null);
        DuplicateRegionPresetCommand = new(() => EditorTask = DuplicateRegionPresetAsync(), () => CanEditPresets && ActiveRegionPreset != null);
        DeleteRegionPresetCommand = new(() => EditorTask = DeleteRegionPresetAsync(), () => CanEditPresets && ActiveRegionPreset != null);
        PropertyChanged += (_, e) => { if (e.PropertyName is nameof(IsProject) or nameof(IsFileBusy) or nameof(IsDirty) or nameof(LoadedCharacter)) { RefreshRegionPresets(); } };
    }

    bool CanEditPresets => IsProject && !IsFileBusy && history != null && !refreshingStructure;

    void RefreshRegionPresetCommands()
    {
        foreach (var c in new[] { SaveRegionPresetCommand, UpdateRegionPresetCommand, RenameRegionPresetCommand, DuplicateRegionPresetCommand, DeleteRegionPresetCommand }) c?.Refresh();
    }

    /// <summary>Rebuilds the selector from the project (after edits, Undo/Redo, Save and document changes).</summary>
    void RefreshRegionPresets()
    {
        var project = document?.Project; var size = CanvasSize();
        var items = project == null || size == null ? [] : project.RegionPresets.Select(p =>
        {
            bool compatible = p.CanvasWidth == size.Value.Width && p.CanvasHeight == size.Value.Height;
            string shape = p.Rectangle is { } r ? $"{r[2]}×{r[3]} at {r[0]},{r[1]}" : "pixel mask";
            return new RegionPresetItem(p.Id, p.Name, p.Description, compatible,
                $"{p.Name}: {shape} on a {p.CanvasWidth}×{p.CanvasHeight} canvas" + (compatible ? "" : " — not usable on this canvas") + (p.Description != null ? "\n" + p.Description : ""));
        }).ToArray();
        if (!items.Select(i => i.ToolTip + i.Id).SequenceEqual(regionPresetItems.Select(i => i.ToolTip + i.Id))) RegionPresetItems = items;
        if (activeRegionPreset != null && items.All(i => i.Id != activeRegionPreset)) { activeRegionPreset = null; Changed(nameof(ActiveRegionPresetId)); }
        Changed(nameof(HasRegionPresets)); Changed(nameof(ActiveRegionPreset)); RefreshRegionPresetCommands();
    }

    /// <summary>Selects the preset's region (it becomes the shared selection). A preset of another canvas size is refused with the reason.</summary>
    public bool LoadRegionPreset(string id)
    {
        if (document?.Project?.RegionPresets.FirstOrDefault(p => p.Id == id) is not { } preset || CanvasSize() is not { } size) return false;
        try
        {
            if (ProjectDocument.RegionPresetMask(preset, size.Width, size.Height, out var problem) is not { } mask) { StructureStatus = problem!; Changed(nameof(ActiveRegionPresetId)); return false; }
            if (!SelectMask(mask)) return false;
            activeRegionPreset = id; IsRegionPresetModified = false; Changed(nameof(ActiveRegionPresetId)); Changed(nameof(ActiveRegionPreset)); RefreshRegionPresetCommands();
            StructureStatus = $"Region '{preset.Name}' selected: {SelectionText}."; return true;
        }
        catch (ArgumentException ex) { StructureStatus = $"Region '{preset.Name}' cannot be used: {ex.Message}"; return false; }
    }

    void SelectionEditedByUser() { if (activeRegionPreset != null) IsRegionPresetModified = true; }

    bool CommitPresets(IReadOnlyList<ProjectRegionPreset> presets, string label)
    {
        if (document?.Project is not { } project || history == null) return false;
        try
        {
            if (!project.SetRegionPresets(history, presets, label)) { StructureStatus = "No change: " + label + "."; return false; }
            IsDirty = history.IsDirty; RefreshDurationCommands(); RefreshRegionPresets(); StructureStatus = label + "."; return true;
        }
        catch (Exception ex) when (ex is AcsFormatException or ArgumentException or InvalidOperationException) { StructureStatus = "Cannot change region presets: " + ex.Message; return false; }
    }

    async Task<string?> AskName(string title, string initial)
    {
        string? name = NamePrompt == null ? initial : await NamePrompt(title, initial);
        name = name?.Trim(); if (string.IsNullOrEmpty(name)) return null;
        if (name.Length > 80) { StructureStatus = "Region names are limited to 80 characters."; return null; }
        return name;
    }

    /// <summary>Saves the current selection as a new named preset.</summary>
    public async Task<bool> SaveRegionPresetAsync(string? name = null)
    {
        if (document?.Project is not { } project || Selection is not { } mask) { StructureStatus = "Select a region first."; return false; }
        name ??= await AskName("Save Region Preset", $"Region {project.RegionPresets.Count + 1}"); if (name == null) return false;
        var preset = ProjectDocument.CreateRegionPreset(project.NewRegionPresetId(), name, mask);
        if (!CommitPresets([.. project.RegionPresets, preset], $"Save region '{name}'")) return false;
        activeRegionPreset = preset.Id; IsRegionPresetModified = false; Changed(nameof(ActiveRegionPresetId)); Changed(nameof(ActiveRegionPreset)); RefreshRegionPresetCommands(); return true;
    }

    /// <summary>Replaces the active preset's region with the current selection.</summary>
    public Task<bool> UpdateRegionPresetAsync()
    {
        if (document?.Project is not { } project || Selection is not { } mask || activeRegionPreset is not { } id) return Task.FromResult(false);
        var old = project.RegionPresets.First(p => p.Id == id);
        var updated = ProjectDocument.CreateRegionPreset(id, old.Name, mask, old.Description);
        bool done = CommitPresets(project.RegionPresets.Select(p => p.Id == id ? updated : p).ToArray(), $"Update region '{old.Name}'");
        if (done) { activeRegionPreset = id; IsRegionPresetModified = false; Changed(nameof(ActiveRegionPresetId)); Changed(nameof(ActiveRegionPreset)); }
        return Task.FromResult(done);
    }

    public async Task<bool> RenameRegionPresetAsync(string? name = null)
    {
        if (document?.Project is not { } project || activeRegionPreset is not { } id) return false;
        var old = project.RegionPresets.First(p => p.Id == id);
        name ??= await AskName("Rename Region Preset", old.Name); if (name == null || name == old.Name) return false;
        var renamed = ProjectDocument.Copy(old); renamed.Name = name;
        bool done = CommitPresets(project.RegionPresets.Select(p => p.Id == id ? renamed : p).ToArray(), $"Rename region '{old.Name}' to '{name}'");
        if (done) { activeRegionPreset = id; Changed(nameof(ActiveRegionPresetId)); }
        return done;
    }

    public Task<bool> DuplicateRegionPresetAsync()
    {
        if (document?.Project is not { } project || activeRegionPreset is not { } id) return Task.FromResult(false);
        var copy = ProjectDocument.Copy(project.RegionPresets.First(p => p.Id == id)); copy.Id = project.NewRegionPresetId();
        string stem = copy.Name.Length > 72 ? copy.Name[..72] : copy.Name; copy.Name = stem + " copy";
        var list = project.RegionPresets.ToList(); list.Insert(list.FindIndex(p => p.Id == id) + 1, copy);
        bool done = CommitPresets(list, $"Duplicate region '{stem}'");
        if (done) { activeRegionPreset = copy.Id; Changed(nameof(ActiveRegionPresetId)); Changed(nameof(ActiveRegionPreset)); }
        return Task.FromResult(done);
    }

    public async Task<bool> DeleteRegionPresetAsync()
    {
        if (document?.Project is not { } project || activeRegionPreset is not { } id) return false;
        var old = project.RegionPresets.First(p => p.Id == id);
        if (ConfirmPrompt != null && !await ConfirmPrompt($"Delete the region preset '{old.Name}'? The current selection stays. Undo restores the preset.")) return false;
        bool done = CommitPresets(project.RegionPresets.Where(p => p.Id != id).ToArray(), $"Delete region '{old.Name}'");
        if (done) { activeRegionPreset = null; Changed(nameof(ActiveRegionPresetId)); Changed(nameof(ActiveRegionPreset)); RefreshRegionPresetCommands(); }
        return done;
    }
}
