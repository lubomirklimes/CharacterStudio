using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using CharacterRuntime.Pack;

namespace CharacterStudio.Core.Packaging;

/// <summary>A package assembled from a manifest and its source folder: the content to build (null when it cannot be read), the problems
/// found, every file read (never written) and the manifest members that were derived because the manifest left them out.</summary>
public sealed record PackageSourceResult(string ManifestPath, PackageContent? Content, IReadOnlyList<PackageDiagnostic> Diagnostics,
    IReadOnlyList<string> SourceFiles, IReadOnlyList<string> Derived)
{
    public bool Succeeded => Content is not null && !Diagnostics.Any(d => d.IsError);
}

/// <summary>
/// Reads a package source: a <c>characterpack.json</c> manifest (CharacterPack.md §5) whose entry <c>path</c>s name files relative to the
/// manifest's folder, the layout <see cref="PackageExtraction"/> writes. No other project format is used.
/// <list type="bullet">
/// <item>Entry files are read only; a path must be a relative archive path (CP §6.1: <c>/</c>-separated, no <c>.</c>, <c>..</c> or empty
/// segments, no backslash or colon), must stay inside the folder and must not pass through a symbolic link or other reparse point.</item>
/// <item><c>size</c> and <c>sha256</c> are always computed from the files (CP §11.1). Members a builder derives are filled in only when the
/// manifest leaves them out: a script's <c>entries</c>, <c>hostCharacters</c> and <c>hostObjects</c> from the CharacterScript SDK, an MP3
/// resource's <c>durationMs</c> from the CP §8.1 estimate, and <c>requires.characterScript</c> when there are scripts.</item>
/// <item>The manifest and the files are put into an archive in memory and opened with the published CharacterPack reader (through
/// <see cref="PackageFiles.Open(byte[], PackOptions?)"/>), so the manifest rules are the SDK's.</item>
/// </list>
/// </summary>
public static class PackageSources
{
    public const string ManifestName = "characterpack.json";

    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The manifest of an input that is either the manifest file or the folder that contains <c>characterpack.json</c>.</summary>
    public static string ManifestPath(string input) => Directory.Exists(input) ? Path.Combine(Path.GetFullPath(input), ManifestName) : Path.GetFullPath(input);

    /// <summary>Reads the manifest and its entry files. I/O failures of the manifest itself throw (<see cref="IOException"/>,
    /// <see cref="UnauthorizedAccessException"/>); problems of the content are diagnostics.</summary>
    public static PackageSourceResult Load(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        string manifestPath = ManifestPath(input);
        string folder = Path.GetDirectoryName(manifestPath)!;
        var diagnostics = new List<PackageDiagnostic>();
        var files = new List<string> { manifestPath };
        var derived = new List<string>();
        PackageSourceResult Failed() => new(manifestPath, null, diagnostics, files, derived);
        void Error(string code, string location, string message) => diagnostics.Add(new(PackageDiagnosticSource.Authoring, PackSeverity.Error, code, message, location));

        if (!File.Exists(manifestPath)) throw new FileNotFoundException($"No {ManifestName} manifest: {manifestPath}", manifestPath);
        if (IsReparsePoint(manifestPath)) { Error(PackCodes.Symlink, "", "The manifest is a symbolic link or another reparse point."); return Failed(); }
        byte[] manifestBytes = File.ReadAllBytes(manifestPath);
        JsonNode? parsed;
        try { parsed = JsonNode.Parse(manifestBytes, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow }); }
        catch (JsonException ex) { Error(PackCodes.ManifestSyntax, "", "The manifest is not valid JSON: " + ex.Message); return Failed(); }
        if (parsed is not JsonObject root) { Error(PackCodes.ManifestInvalid, "", "The manifest must be a JSON object."); return Failed(); }

        var entries = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (string section in new[] { "characters", "scripts", "resources" })
        {
            if (root[section] is not JsonArray list) continue;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] is not JsonObject item || item["path"] is not JsonValue pathValue || !pathValue.TryGetValue<string>(out var relative)) continue;
                string pointer = $"/{section}/{i}";
                if (Resolve(folder, relative, out string file) is { } problem) { Error(problem.Code, pointer + "/path", problem.Message); continue; }
                byte[] bytes = File.ReadAllBytes(file);
                files.Add(file);
                entries.TryAdd(relative, bytes);
                item["size"] = bytes.LongLength;
                item["sha256"] = CharacterPackBuilder.Sha256(bytes);
                if (section == "scripts" && item["entries"] is null && PackageScripts.Declarations(bytes) is not { } _)
                {
                    // entries cannot be derived from a script that does not parse: its parse errors are the problem to report
                    foreach (var e in CharacterRuntime.Script.CharacterScript.Parse(bytes).Diagnostics.Where(e => e.IsError))
                        diagnostics.Add(new(PackageDiagnosticSource.Content, PackSeverity.Error, PackCodes.ScriptInvalid, e.Message, relative,
                            Line: e.Span.StartLine, Column: e.Span.StartColumn, Detail: e.Code));
                }
                else if (section == "scripts" && item["entries"] is null && PackageScripts.Declarations(bytes) is { } d)
                {
                    item["entries"] = new JsonArray([.. d.Entries.Select(e => (JsonNode)JsonValue.Create(e))]);
                    derived.Add(pointer + "/entries");
                    if (item["hostCharacters"] is null && d.HostCharacters.Count > 0)
                    {
                        item["hostCharacters"] = new JsonArray([.. d.HostCharacters.Select(h => (JsonNode)JsonValue.Create(h))]);
                        derived.Add(pointer + "/hostCharacters");
                    }
                    if (item["hostObjects"] is null && d.HostObjects.Count > 0)
                    {
                        item["hostObjects"] = new JsonArray([.. d.HostObjects.Select(h => (JsonNode)new JsonObject { ["name"] = h.Name, ["interface"] = h.Interface })]);
                        derived.Add(pointer + "/hostObjects");
                    }
                }
                if (section == "resources" && item["durationMs"] is null && item["type"] is JsonValue t && t.TryGetValue<string>(out var type) && type == "audio/mpeg"
                    && PackageAssets.SuggestMp3Duration(bytes) is int duration)
                {
                    item["durationMs"] = duration;
                    derived.Add(pointer + "/durationMs");
                }
            }
        }
        if (root["scripts"] is JsonArray { Count: > 0 } && root["requires"] is null)
        {
            root["requires"] = new JsonObject { ["characterScript"] = PackageScripts.SupportedVersionText };
            derived.Add("/requires/characterScript");
        }
        if (diagnostics.Any(d => d.IsError)) return Failed();

        byte[] archive = Archive(new UTF8Encoding(false).GetBytes(root.ToJsonString(Indented)), entries);
        var opened = PackageFiles.Open(archive);
        foreach (var w in opened.Warnings) diagnostics.Add(new(PackageDiagnosticSource.Structure, w.Severity, w.Code, w.Message, w.Path, Detail: w.Detail));
        if (!opened.Succeeded)
        {
            var e = opened.Error!;
            diagnostics.Add(new(PackageDiagnosticSource.Structure, e.Severity, e.Code, e.Message, e.Path, Detail: e.Detail));
            return Failed();
        }
        // the SDK only names the entry files' content as the manifest declares it; files in the folder that no entry names are not packaged
        return new(manifestPath, opened.Content!, diagnostics, files, derived);
    }

    /// <summary>A store-only archive of the manifest and the entries, for the SDK's reader (never written to disk).</summary>
    static byte[] Archive(byte[] manifest, IReadOnlyDictionary<string, byte[]> entries)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: Encoding.UTF8))
        {
            void Add(string path, byte[] bytes)
            {
                var entry = zip.CreateEntry(path, CompressionLevel.NoCompression);
                entry.LastWriteTime = CharacterPackBuilder.EntryTimestamp;
                using var output = entry.Open();
                output.Write(bytes);
            }
            Add(ManifestName, manifest);
            foreach (var (path, bytes) in entries.OrderBy(e => e.Key, StringComparer.Ordinal)) Add(path, bytes);
        }
        return stream.ToArray();
    }

    /// <summary>A problem with an entry path in a source folder or an extraction destination.</summary>
    public sealed record PathProblem(string Code, string Message);

    /// <summary>
    /// The file an archive path names inside <paramref name="folder"/>, or the problem: a path that is not a plain relative archive path
    /// (<c>invalid-path</c>), one that passes through a symbolic link, junction or other reparse point (<c>symlink</c>), or a missing file
    /// (<c>missing-entry</c>).
    /// </summary>
    public static PathProblem? Resolve(string folder, string relative, out string file)
    {
        file = "";
        if (CheckRelative(relative) is { } invalid) return invalid;
        string root = Path.GetFullPath(folder);
        string current = root;
        string[] segments = relative.Split('/');
        for (int i = 0; i < segments.Length; i++)
        {
            current = Path.Combine(current, segments[i]);
            bool last = i == segments.Length - 1;
            if (last ? !File.Exists(current) : !Directory.Exists(current))
                return new(PackCodes.MissingEntry, $"\"{relative}\" does not exist in {root}.");
            if (IsReparsePoint(current)) return new(PackCodes.Symlink, $"\"{relative}\" passes through a symbolic link or another reparse point; it is not read.");
        }
        file = Path.GetFullPath(current);
        return IsInside(root, file) ? null : new(PackCodes.InvalidPath, $"\"{relative}\" leaves the source folder.");
    }

    /// <summary>Null when <paramref name="relative"/> is a plain relative archive path that names a file inside a folder on any file system:
    /// <c>/</c>-separated non-empty segments, none <c>.</c> or <c>..</c>, no backslash, colon, control character or leading slash, and no
    /// segment a Windows path would reinterpret (trailing dot or space, reserved device names). The SDK checks the full CP §6.1 rules.</summary>
    public static PathProblem? CheckRelative(string relative)
    {
        static PathProblem Invalid(string relative, string why) => new(PackCodes.InvalidPath, $"\"{relative}\" is not a relative archive path: {why}.");
        if (string.IsNullOrEmpty(relative)) return Invalid(relative, "it is empty");
        if (relative.StartsWith('/')) return Invalid(relative, "it starts with /");
        if (relative.Any(c => c == '\\' || c == ':' || char.IsControl(c))) return Invalid(relative, "it contains a backslash, colon or control character");
        foreach (string segment in relative.Split('/'))
        {
            if (segment.Length == 0 || segment is "." or "..") return Invalid(relative, "it has an empty, . or .. segment");
            if (segment.EndsWith('.') || segment.EndsWith(' ')) return Invalid(relative, "a segment ends with a dot or space");
            string stem = segment.Split('.')[0].ToUpperInvariant();
            if (stem is "CON" or "PRN" or "AUX" or "NUL" || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsAsciiDigit(stem[3])))
                return Invalid(relative, "a segment is a reserved device name");
        }
        return null;
    }

    public static bool IsReparsePoint(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>True when <paramref name="path"/> is strictly inside <paramref name="root"/> (both full paths).</summary>
    public static bool IsInside(string root, string path)
    {
        string prefix = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, PathComparison) && path.Length > prefix.Length;
    }
}
