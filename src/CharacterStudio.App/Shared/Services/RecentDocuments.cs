using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CharacterStudio.App;

/// <summary>A recently opened or saved document of any editor. <see cref="LastOpenedUtc"/> is null for entries migrated from the former
/// per-editor lists, which kept no times. A project is recorded by its <c>agentstudio.project.json</c> manifest.</summary>
public sealed record RecentDocument(string Path, DocumentKind Kind, string Name, DateTime? LastOpenedUtc)
{
    /// <summary>The file name, or the project folder's name for a project manifest.</summary>
    [JsonIgnore] public string FileName => Kind == DocumentKind.Project
        ? System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(Path)) ?? Path
        : System.IO.Path.GetFileName(Path);
    /// <summary>The document's name as shown: the file name, with the character name when it differs.</summary>
    [JsonIgnore] public string Title => Name.Length > 0 && !Name.Equals(FileName, StringComparison.OrdinalIgnoreCase)
        && !Name.Equals(System.IO.Path.GetFileNameWithoutExtension(FileName), StringComparison.OrdinalIgnoreCase) ? $"{FileName} ({Name})" : FileName;
    [JsonIgnore] public string KindLabel => DocumentKinds.Label(Kind);
    [JsonIgnore] public EditorKind Editor => DocumentKinds.EditorFor(Kind);
    /// <summary>The file still exists. A path that cannot be checked (for example, an unavailable network share) counts as missing.</summary>
    [JsonIgnore] public bool Exists { get { try { return File.Exists(Path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; } } }

    /// <summary>"Today 14:27", "Yesterday 18:03", "Jan 2, 2026 11:47" in local time, or "Earlier" when the time is not known.</summary>
    public string WhenText(DateTime nowLocal)
    {
        if (LastOpenedUtc is not { } utc) return "Earlier";
        var local = utc.ToLocalTime();
        var culture = CultureInfo.CurrentCulture;
        string time = local.ToString("t", culture);
        if (local.Date == nowLocal.Date) return "Today " + time;
        if (local.Date == nowLocal.Date.AddDays(-1)) return "Yesterday " + time;
        return local.ToString("MMM d, yyyy", CultureInfo.InvariantCulture) + " " + time;
    }
}

/// <summary>
/// The application's recently used documents across all editors (<c>%LOCALAPPDATA%\CharacterStudio\recent-documents.json</c>), most
/// recent first. Paths are stored in full form and compared without case, so one file is listed once. Failures to read or write are
/// ignored: the list is a convenience and never blocks opening or saving.
/// <para>While the file does not exist, the list is assembled once from the former lists: the recent characters and projects
/// (<c>recent-files.json</c>, or the AgentStudio-era file) and the recent scripts and packages of the Script editor settings. Those
/// files are never modified.</para>
/// </summary>
public sealed class RecentDocumentsStore
{
    public const int Capacity = 20;
    /// <summary>How many documents the Start window lists.</summary>
    public const int StartListSize = 5;
    public static string DefaultFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CharacterStudio", "recent-documents.json");
    public static string LegacyCharacterFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CharacterStudio", "recent-files.json");
    public static string AgentStudioCharacterFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AgentStudio", "recent-files.json");

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    readonly string? file;
    readonly IReadOnlyList<string> legacyCharacterFiles;
    readonly Func<ScriptSettings>? legacyScriptSettings;
    List<RecentDocument>? items;

    /// <param name="file">The list's file; null keeps the list in memory only (tests).</param>
    /// <param name="legacyCharacterFiles">Former character/project lists, first existing one wins (read only while <paramref name="file"/> does not exist).</param>
    /// <param name="legacyScriptSettings">The Script editor settings with the former recent scripts and packages.</param>
    public RecentDocumentsStore(string? file, IReadOnlyList<string>? legacyCharacterFiles = null, Func<ScriptSettings>? legacyScriptSettings = null)
    {
        this.file = file; this.legacyCharacterFiles = legacyCharacterFiles ?? []; this.legacyScriptSettings = legacyScriptSettings;
    }

    /// <summary>Raised after the list changed.</summary>
    public event Action? Changed;

    public IReadOnlyList<RecentDocument> Items => items ??= Load();

    /// <summary>The most recent <paramref name="count"/> documents.</summary>
    public IReadOnlyList<RecentDocument> Top(int count = StartListSize) => Items.Take(count).ToArray();

    /// <summary>Records a document that was opened or saved successfully. Unsupported paths and temporary package copies are ignored.</summary>
    public void Add(string path, string name = "", DateTime? whenUtc = null)
    {
        if (DocumentKinds.Normalize(path) is not { } full || DocumentKinds.Classify(full) is not { } kind || DocumentKinds.IsTemporaryCopy(full)) return;
        var list = Items.Where(r => !DocumentKinds.SamePath(r.Path, full)).ToList();
        list.Insert(0, new(full, kind, name ?? "", whenUtc ?? DateTime.UtcNow));
        Replace(list.Take(Capacity));
    }

    public void Remove(string path) => Replace(Items.Where(r => !DocumentKinds.SamePath(r.Path, path)));
    public int RemoveMissing() { int before = Items.Count; Replace(Items.Where(r => r.Exists)); return before - Items.Count; }
    public void Clear() => Replace([]);

    void Replace(IEnumerable<RecentDocument> next) { items = next.ToList(); Save(); Changed?.Invoke(); }

    List<RecentDocument> Load()
    {
        if (file is not null && File.Exists(file))
        {
            try { return Clean(JsonSerializer.Deserialize<List<RecentDocument>>(File.ReadAllText(file), Json) ?? []); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return []; }
        }
        return Migrate();
    }

    /// <summary>Drops invalid entries and duplicates (the first, most recent, wins) and re-derives each kind from its path.</summary>
    static List<RecentDocument> Clean(IEnumerable<RecentDocument?> entries)
    {
        var result = new List<RecentDocument>();
        foreach (var entry in entries)
        {
            if (entry is null || DocumentKinds.Normalize(entry.Path) is not { } full || DocumentKinds.Classify(full) is not { } kind) continue;
            if (result.Any(r => DocumentKinds.SamePath(r.Path, full))) continue;
            result.Add(entry with { Path = full, Kind = kind, Name = entry.Name ?? "" });
        }
        return result.Take(Capacity).ToList();
    }

    sealed record LegacyFile(string Path, bool IsProject, string Name, DateTime LastUsedUtc);

    List<RecentDocument> Migrate()
    {
        var merged = new List<RecentDocument>();
        foreach (string legacy in legacyCharacterFiles)
        {
            if (!File.Exists(legacy)) continue;
            try { merged.AddRange((JsonSerializer.Deserialize<List<LegacyFile>>(File.ReadAllText(legacy)) ?? []).Select(f => new RecentDocument(f.Path, DocumentKind.Character, f.Name, f.LastUsedUtc))); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { }
            break;
        }
        merged = [.. merged.OrderByDescending(r => r.LastOpenedUtc)];
        if (legacyScriptSettings?.Invoke() is { } scripts)
        {
            // the script and package lists kept no times: listed after the timed entries, alternating, in their own order
            int count = Math.Max(scripts.RecentScripts.Count, scripts.RecentPackages.Count);
            for (int i = 0; i < count; i++)
            {
                if (i < scripts.RecentPackages.Count) merged.Add(new(scripts.RecentPackages[i], DocumentKind.Package, "", null));
                if (i < scripts.RecentScripts.Count) merged.Add(new(scripts.RecentScripts[i], DocumentKind.Script, "", null));
            }
        }
        return Clean(merged);
    }

    void Save()
    {
        if (file is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            string temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(items, Json));
            File.Move(temp, file, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { }
    }
}
