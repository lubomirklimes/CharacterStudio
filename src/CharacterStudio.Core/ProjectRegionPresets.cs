using CharacterRuntime.Acs;
using CharacterStudio.Imaging.Repair;
using CharacterRuntime.Core;

namespace CharacterStudio.Core;

/// <summary>
/// B3 named region presets: reusable selections stored in the editable project (editor-only metadata next to ImportSettings, never
/// compiled). Every change is one history entry, so presets follow Undo/Redo, dirty tracking and Save like any other project edit.
/// Presets belong to one canvas size; a preset of another size is preserved and reported, never applied with wrong coordinates.
/// </summary>
public sealed partial class ProjectDocument
{
    public IReadOnlyList<ProjectRegionPreset> RegionPresets => Model.RegionPresets ?? [];

    /// <summary>Replaces the preset list as ONE history entry. Returns false when nothing changes.</summary>
    public bool SetRegionPresets(ProjectEditHistory history, IReadOnlyList<ProjectRegionPreset> presets, string label)
    {
        ArgumentNullException.ThrowIfNull(history); ArgumentNullException.ThrowIfNull(presets); history.RequireProject(Model);
        var after = presets.Select(Copy).ToList(); ProjectValidation.RegionPresets(after, limits);
        var before = Model.RegionPresets?.Select(Copy).ToList();
        List<ProjectRegionPreset>? Stored(List<ProjectRegionPreset>? list) => list is { Count: > 0 } ? list.Select(Copy).ToList() : null;
        return history.ApplyMutation(-1, -1, label, () => Model.RegionPresets = Stored(after), () => Model.RegionPresets = Stored(before));
    }

    public static ProjectRegionPreset Copy(ProjectRegionPreset p) => new()
    {
        Id = p.Id, Name = p.Name, Description = p.Description, CanvasWidth = p.CanvasWidth, CanvasHeight = p.CanvasHeight,
        Rectangle = p.Rectangle?.ToArray(), Runs = p.Runs?.ToArray(),
    };

    /// <summary>A preset holding <paramref name="mask"/>: a rectangle when the mask is one, otherwise run-length encoded.</summary>
    public static ProjectRegionPreset CreateRegionPreset(string id, string name, CanvasMask mask, string? description = null)
    {
        ArgumentNullException.ThrowIfNull(mask); if (mask.IsEmpty) throw new ArgumentException("Select a region first.", nameof(mask));
        var b = mask.Bounds;
        return new()
        {
            Id = id, Name = name.Trim(), Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(), CanvasWidth = mask.Width, CanvasHeight = mask.Height,
            Rectangle = mask.IsRectangle ? [b.Left, b.Top, b.Width, b.Height] : null, Runs = mask.IsRectangle ? null : mask.ToRuns(),
        };
    }

    /// <summary>The preset's mask for a canvas of <paramref name="width"/> × <paramref name="height"/>, or null with the reason when it
    /// belongs to another canvas size.</summary>
    public static CanvasMask? RegionPresetMask(ProjectRegionPreset preset, int width, int height, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(preset);
        if (preset.CanvasWidth != width || preset.CanvasHeight != height)
        { problem = $"'{preset.Name}' was saved for a {preset.CanvasWidth}×{preset.CanvasHeight} canvas; this character is {width}×{height}. It is kept but cannot be used here."; return null; }
        problem = null;
        if (preset.Rectangle is { Length: 4 } r) return CanvasMask.FromRectangle(width, height, new(r[0], r[1], r[0] + r[2], r[1] + r[3]));
        return CanvasMask.FromRuns(width, height, preset.Runs ?? throw new ArgumentException("The preset has no region.", nameof(preset)));
    }

    /// <summary>A new preset ID that no preset uses yet.</summary>
    public string NewRegionPresetId()
    {
        var used = RegionPresets.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        for (int n = 1; ; n++) { string id = $"region-{n:D3}"; if (!used.Contains(id)) return id; }
    }
}
