using System.IO;
using System.Text.Json;

namespace CharacterStudio.App;

/// <summary>Application-wide preferences. Editor-specific preferences stay with their editors (<see cref="ScriptSettings"/>).</summary>
public sealed record AppSettings
{
    /// <summary>Reopen the most recent document instead of showing the Start window. Off by default.</summary>
    public bool OpenLastOnStartup { get; init; }
}

/// <summary>Persists <see cref="AppSettings"/> in <c>%LOCALAPPDATA%\CharacterStudio\app-settings.json</c>. A damaged or unreadable file
/// gives the defaults, and a failed write never blocks the application. A store without a file keeps the settings in memory (tests).</summary>
public sealed class AppSettingsStore(string? file)
{
    public static string DefaultFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CharacterStudio", "app-settings.json");
    AppSettings? current;

    public AppSettings Current => current ??= Load();

    AppSettings Load()
    {
        if (file is null) return new();
        try { return File.Exists(file) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(file)) ?? new() : new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return new(); }
    }

    public void Update(Func<AppSettings, AppSettings> change)
    {
        var next = change(Current);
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
}
