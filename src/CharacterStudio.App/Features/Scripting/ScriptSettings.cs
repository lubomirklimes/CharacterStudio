using System.IO;
using System.Text.Json;

namespace CharacterStudio.App;

/// <summary>User preferences of the Script workspace: editor font size and tab width, panel sizes, the selected bottom panel, the last
/// selected workspace, the recently used script files and the recently used packages of the Package workspace. Nothing about a run (values, events, breakpoints) is stored.</summary>
public sealed record ScriptSettings
{
    public const double DefaultFontSize = 13, MinFontSize = 8, MaxFontSize = 32;
    public double FontSize { get; init; } = DefaultFontSize;
    public int TabWidth { get; init; } = 4;
    public double LeftPanelWidth { get; init; } = 270;
    public double StagePanelWidth { get; init; } = 380;
    public double BottomPanelHeight { get; init; } = 210;
    public int BottomPanelTab { get; init; }
    /// <summary>"Character", "Script" or "Package".</summary>
    public string Workspace { get; init; } = "Character";
    public IReadOnlyList<string> RecentScripts { get; init; } = [];
    public IReadOnlyList<string> RecentPackages { get; init; } = [];
    /// <summary>Package workspace panels: contents tree width, properties width, diagnostics height.</summary>
    public double PackageTreeWidth { get; init; } = 240;
    public double PackagePropertiesWidth { get; init; } = 300;
    public double PackageBottomHeight { get; init; } = 170;

    /// <summary>The same settings with values outside their ranges replaced by defaults.</summary>
    public ScriptSettings Normalized() => this with
    {
        FontSize = double.IsFinite(FontSize) ? Math.Clamp(FontSize, MinFontSize, MaxFontSize) : DefaultFontSize,
        TabWidth = TabWidth is >= 1 and <= 16 ? TabWidth : 4,
        LeftPanelWidth = Size(LeftPanelWidth, 140, 600, 270),
        StagePanelWidth = Size(StagePanelWidth, 200, 1200, 380),
        BottomPanelHeight = Size(BottomPanelHeight, 90, 900, 210),
        BottomPanelTab = Math.Max(0, BottomPanelTab),
        Workspace = Workspace is "Script" or "Package" ? Workspace : "Character",
        RecentScripts = [.. (RecentScripts ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).Take(ScriptSettingsStore.RecentCapacity)],
        RecentPackages = [.. (RecentPackages ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).Take(ScriptSettingsStore.RecentCapacity)],
        PackageTreeWidth = Size(PackageTreeWidth, 150, 600, 240),
        PackagePropertiesWidth = Size(PackagePropertiesWidth, 200, 700, 300),
        PackageBottomHeight = Size(PackageBottomHeight, 80, 900, 170),
    };

    static double Size(double value, double min, double max, double fallback) => double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}

/// <summary>
/// Persists <see cref="ScriptSettings"/> next to the recent-files list (<c>%LOCALAPPDATA%\CharacterStudio\script-workspace.json</c>), with
/// the same rules: a damaged or unreadable file gives the defaults, and a failed write never blocks the application. A store without a
/// file keeps the settings in memory (windows created by tests).
/// </summary>
public sealed class ScriptSettingsStore(string? file)
{
    public const int RecentCapacity = 12;
    public static string DefaultFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CharacterStudio", "script-workspace.json");
    ScriptSettings? current;

    public ScriptSettings Current => current ??= Load();

    ScriptSettings Load()
    {
        if (file is null) return new ScriptSettings();
        try { return File.Exists(file) ? (JsonSerializer.Deserialize<ScriptSettings>(File.ReadAllText(file)) ?? new()).Normalized() : new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return new(); }
    }

    public void Update(Func<ScriptSettings, ScriptSettings> change)
    {
        var next = change(Current).Normalized();
        if (next == current) return;
        current = next;
        if (file is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            string temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(next, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, file, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { }
    }

    /// <summary>Puts a package file first in the recent packages list.</summary>
    public void RememberPackage(string path) => Update(s => s with { RecentPackages = [Path.GetFullPath(path), .. s.RecentPackages.Where(p => !p.Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))] });

    /// <summary>Puts a script file first in the recent list.</summary>
    public void Remember(string path) => Update(s => s with { RecentScripts = [Path.GetFullPath(path), .. s.RecentScripts.Where(p => !p.Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))] });
}
