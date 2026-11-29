using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CharacterStudio.App;

/// <summary>A recently opened original ACS file or editable project (its agentstudio.project.json manifest).</summary>
// Derived display members are not persisted.
public sealed record RecentFile(string Path, bool IsProject, string Name, DateTime LastUsedUtc)
{
    [JsonIgnore] public string FileName => IsProject ? System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(Path)) ?? Path : System.IO.Path.GetFileName(Path);
    [JsonIgnore] public string Kind => IsProject ? "Project" : "ACS";
    [JsonIgnore] public string Title => Name.Length > 0 && !Name.Equals(FileName, StringComparison.OrdinalIgnoreCase) ? $"{Name} — {FileName}" : FileName;
    [JsonIgnore] public bool Exists => File.Exists(Path);
}

/// <summary>Small persisted most-recently-used list (per user, under LocalApplicationData). Failures to read or write are
/// ignored: recent files are a convenience and must never block opening or saving a document. While <paramref name="file"/> does not
/// exist yet, the list is read from <paramref name="legacyFile"/> (the list written under the former AgentStudio name); the legacy file
/// is never modified or deleted.</summary>
public sealed class RecentFilesStore(string file, int capacity = 12, string? legacyFile = null)
{
    public static string DefaultFile => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CharacterStudio", "recent-files.json");
    /// <summary>The recent-files list of releases named AgentStudio, read once when <see cref="DefaultFile"/> does not exist.</summary>
    public static string LegacyDefaultFile => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AgentStudio", "recent-files.json");
    List<RecentFile>? items;
    public IReadOnlyList<RecentFile> Items => items ??= Load();
    List<RecentFile> Load()
    {
        string source = !File.Exists(file) && legacyFile != null && File.Exists(legacyFile) ? legacyFile : file;
        try { return File.Exists(source) ? JsonSerializer.Deserialize<List<RecentFile>>(File.ReadAllText(source)) ?? [] : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { return []; }
    }
    public void Add(string path, bool isProject, string name)
    {
        string full = System.IO.Path.GetFullPath(path);
        var list = Items.Where(r => !r.Path.Equals(full, StringComparison.OrdinalIgnoreCase)).ToList();
        list.Insert(0, new(full, isProject, name, DateTime.UtcNow));
        items = list.Take(capacity).ToList(); Save();
    }
    public void Remove(string path) { items = Items.Where(r => !r.Path.Equals(path, StringComparison.OrdinalIgnoreCase)).ToList(); Save(); }
    public int RemoveMissing() { int before = Items.Count; items = Items.Where(r => r.Exists).ToList(); Save(); return before - items.Count; }
    public void Clear() { items = []; Save(); }
    void Save()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            string temp = file + ".tmp"; File.WriteAllText(temp, JsonSerializer.Serialize(items, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, file, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { }
    }
}
