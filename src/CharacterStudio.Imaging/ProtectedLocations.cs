using System.Text.Json;

namespace CharacterStudio.Imaging;

/// <summary>
/// The single configuration point for the editor workspace's write protection: folders that CharacterStudio export, save and compile
/// operations never write into (read-only reference corpora, reference applications and source checkouts). It is editor/host
/// configuration, not runtime behavior: no CharacterRuntime library contains or consults it.
/// </summary>
/// <remarks>
/// <para>The default protected roots (<see cref="Defaults"/>) are the union of: every folder listed in the environment variable
/// <see cref="RootsVariable"/> (separated by <see cref="Path.PathSeparator"/>), the corpus folder named by <see cref="CorpusVariable"/>,
/// and the folders the user configured in <see cref="SettingsFile"/> (edited in the application's Settings dialog). Nothing is protected
/// by default on a machine without configuration; configuration only adds protection.</para>
/// <para>Library consumers that never configure anything themselves (the CLI, diagnostic tools) read the same environment variables and
/// settings file, so they get the same protection as the editor. A host that needs a different policy assigns <see cref="Roots"/>, or
/// passes its own list to <see cref="Contains(string, IEnumerable{string}?)"/> / <c>PngExport.ValidateDestination</c>.</para>
/// </remarks>
public static class ProtectedLocations
{
    /// <summary>Environment variable with additional protected folders, separated by <see cref="Path.PathSeparator"/>.</summary>
    public const string RootsVariable = "AGENTSTUDIO_PROTECTED_ROOTS";
    /// <summary>Environment variable naming the local character corpus (also used by the corpus-gated tests); it is always protected.</summary>
    public const string CorpusVariable = "AGENTSTUDIO_CORPUS";

    /// <summary>The per-user list of protected folders, next to the recent-files list (<c>%LOCALAPPDATA%\CharacterStudio</c>).</summary>
    public static string SettingsFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CharacterStudio", "protected-directories.json");

    /// <summary>The character corpus named by <see cref="CorpusVariable"/>, or null when none is configured.</summary>
    public static string? Corpus => Environment.GetEnvironmentVariable(CorpusVariable) is { Length: > 0 } configured ? configured : null;

    /// <summary>Why <see cref="SettingsFile"/> could not be read at startup (null when it was read or does not exist). The file is never
    /// overwritten while this is set, so a damaged list is reported instead of silently dropping its protection.</summary>
    public static string? SettingsError { get; private set; }

    /// <summary>The default protected roots for this process (see the remarks), resolved once at startup.</summary>
    public static IReadOnlyList<string> Defaults { get; } = Resolve(Environment.GetEnvironmentVariable, OperatingSystem.IsWindows(), LoadStartupSettings());

    /// <summary>The protected roots used when a caller does not pass its own list.</summary>
    public static IReadOnlyList<string> Roots { get; set; } = Defaults;

    static IReadOnlyList<string> LoadStartupSettings()
    {
        try { return LoadSettings(SettingsFile); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { SettingsError = ex.Message; return []; }
    }

    /// <summary>Resolves the default roots from an environment lookup and the configured folders: configured roots variable, configured
    /// corpus, then <paramref name="configured"/>. Duplicates are removed; entries are full paths without trailing separators.</summary>
    public static IReadOnlyList<string> Resolve(Func<string, string?> environment, bool windows, IEnumerable<string>? configured = null)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var comparer = windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var result = new List<string>(); var seen = new HashSet<string>(comparer);
        void Add(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            string full;
            try { full = Normalize(path.Trim()); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return; }
            if (seen.Add(full)) result.Add(full);
        }
        foreach (string entry in (environment(RootsVariable) ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)) Add(entry);
        Add(environment(CorpusVariable));
        foreach (string entry in configured ?? []) Add(entry);
        return result.AsReadOnly();
    }

    /// <summary>Re-resolves <see cref="Roots"/> with a new list of configured folders (after the Settings dialog saved them).</summary>
    public static void Apply(IEnumerable<string> configured) => Roots = Resolve(Environment.GetEnvironmentVariable, OperatingSystem.IsWindows(), configured);

    /// <summary>Full path without a trailing separator.</summary>
    static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>Validates one folder for the persistent list: it must be a fully qualified path (a relative entry would change meaning with
    /// the working directory). Returns the normalized full path.</summary>
    public static string NormalizeConfigured(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string trimmed = path.Trim();
        if (trimmed.Length == 0 || !Path.IsPathFullyQualified(trimmed)) throw new ArgumentException("A protected directory must be a full path, such as C:\\Characters.", nameof(path));
        return Normalize(trimmed);
    }

    /// <summary>Normalizes, validates and de-duplicates a list of configured folders, keeping the first occurrence of each.</summary>
    public static IReadOnlyList<string> NormalizeConfigured(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        return paths.Select(NormalizeConfigured).Where(seen.Add).ToList().AsReadOnly();
    }

    sealed record SettingsDocument(int SchemaVersion, List<string> ProtectedDirectories);
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Reads the configured folders from <paramref name="file"/>; an absent file is an empty list. A file that cannot be parsed,
    /// or that holds an invalid entry, throws <see cref="InvalidDataException"/> rather than being treated as "nothing protected".</summary>
    public static IReadOnlyList<string> LoadSettings(string file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (!File.Exists(file)) return [];
        try
        {
            var document = JsonSerializer.Deserialize<SettingsDocument>(File.ReadAllBytes(file), Json) ?? throw new JsonException("The file is empty.");
            return NormalizeConfigured(document.ProtectedDirectories ?? []);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new InvalidDataException($"The protected directories in '{file}' cannot be read: {ex.Message}", ex);
        }
    }

    /// <summary>Writes the configured folders to <paramref name="file"/> (normalized, validated, de-duplicated) through a temporary file,
    /// so an interrupted write never leaves a partial list. Returns the list as stored.</summary>
    public static IReadOnlyList<string> SaveSettings(string file, IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(file);
        var list = NormalizeConfigured(paths);
        string full = Path.GetFullPath(file);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string temporary = full + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(new SettingsDocument(1, [.. list]), Json));
        File.Move(temporary, full, true);
        return list;
    }

    /// <summary>True when <paramref name="path"/> is one of <paramref name="roots"/> (default <see cref="Roots"/>) or lies inside one.
    /// Comparison ignores case on Windows. Paths are compared after full-path normalization; links are not resolved here (callers that
    /// write also refuse link traversal).</summary>
    public static bool Contains(string path, IEnumerable<string>? roots = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string full = Normalize(path);
        foreach (string root in roots ?? Roots)
        {
            string protectedRoot = Normalize(root);
            if (full.Equals(protectedRoot, comparison) || full.StartsWith(protectedRoot + Path.DirectorySeparatorChar, comparison)) return true;
        }
        return false;
    }
}
