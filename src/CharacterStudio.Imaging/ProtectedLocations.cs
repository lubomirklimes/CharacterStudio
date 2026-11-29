namespace CharacterStudio.Imaging;

/// <summary>
/// The single configuration point for the editor workspace's write protection: folders that CharacterStudio export, save and compile
/// operations never write into (read-only reference corpora, reference applications and source checkouts). It is editor/host
/// configuration, not runtime behavior: no CharacterRuntime library contains or consults it.
/// </summary>
/// <remarks>
/// <para>The default protected roots (<see cref="Defaults"/>) are the union of: every folder listed in the environment variable
/// <see cref="RootsVariable"/> (separated by <see cref="Path.PathSeparator"/>), the corpus folder named by <see cref="CorpusVariable"/>,
/// and the folders of the original development workspace (<see cref="WorkspaceDefaults"/>, Windows only). Configuration only adds
/// protection; protecting a folder that does not exist on a machine is harmless, so the workspace folders stay protected by default
/// and nothing that was protected before becomes writable.</para>
/// <para>Library consumers that never configure anything (the CLI, diagnostic tools, tests) therefore get the same protection as the
/// editor. A host that needs a different policy assigns <see cref="Roots"/> at startup, or passes its own list to
/// <see cref="Contains(string, IEnumerable{string}?)"/> / <c>PngExport.ValidateDestination</c>.</para>
/// </remarks>
public static class ProtectedLocations
{
    /// <summary>Environment variable with additional protected folders, separated by <see cref="Path.PathSeparator"/>.</summary>
    public const string RootsVariable = "AGENTSTUDIO_PROTECTED_ROOTS";
    /// <summary>Environment variable naming the local character corpus (also used by the corpus-gated tests); it is always protected.</summary>
    public const string CorpusVariable = "AGENTSTUDIO_CORPUS";
    /// <summary>The read-only character corpus of the original development workspace.</summary>
    public const string WorkspaceCorpus = "C:/Agent/Libraries";

    /// <summary>The character corpus: the folder named by <see cref="CorpusVariable"/>, else <see cref="WorkspaceCorpus"/>.</summary>
    public static string Corpus => Environment.GetEnvironmentVariable(CorpusVariable) is { Length: > 0 } configured ? configured : WorkspaceCorpus;
    /// <summary>The protected folders of the original development workspace (Windows only): the corpus, reference applications and sources.</summary>
    public static IReadOnlyList<string> WorkspaceDefaults { get; } = OperatingSystem.IsWindows() ? [WorkspaceCorpus, "C:/Agent/Apps", "C:/Agent/Src"] : [];
    /// <summary>The default protected roots for this process (see the remarks), resolved once at startup.</summary>
    public static IReadOnlyList<string> Defaults { get; } = Resolve(Environment.GetEnvironmentVariable, OperatingSystem.IsWindows());
    /// <summary>The protected roots used when a caller does not pass its own list.</summary>
    public static IReadOnlyList<string> Roots { get; set; } = Defaults;

    /// <summary>Resolves the default roots from an environment lookup: configured roots, configured corpus, then the workspace folders.
    /// Duplicates are removed; entries are full paths without trailing separators.</summary>
    public static IReadOnlyList<string> Resolve(Func<string, string?> environment, bool windows)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var comparer = windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var result = new List<string>(); var seen = new HashSet<string>(comparer);
        void Add(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            string full;
            try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Trim())); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return; }
            if (seen.Add(full)) result.Add(full);
        }
        foreach (string entry in (environment(RootsVariable) ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)) Add(entry);
        Add(environment(CorpusVariable));
        if (windows) foreach (string entry in new[] { WorkspaceCorpus, "C:/Agent/Apps", "C:/Agent/Src" }) Add(entry);
        return result.AsReadOnly();
    }

    /// <summary>True when <paramref name="path"/> is one of <paramref name="roots"/> (default <see cref="Roots"/>) or lies inside one.
    /// Comparison ignores case on Windows. Paths are compared after full-path normalization; links are not resolved here (callers that
    /// write also refuse link traversal).</summary>
    public static bool Contains(string path, IEnumerable<string>? roots = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        foreach (string root in roots ?? Roots)
        {
            string protectedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            if (full.Equals(protectedRoot, comparison) || full.StartsWith(protectedRoot + Path.DirectorySeparatorChar, comparison)) return true;
        }
        return false;
    }
}
