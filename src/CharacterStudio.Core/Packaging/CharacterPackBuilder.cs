using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using CharacterRuntime.Pack;
using CharacterStudio.Imaging;

namespace CharacterStudio.Core.Packaging;

/// <summary>One written archive entry: its path, the item it came from (null for the manifest), size, SHA-256 and ZIP method.</summary>
public sealed record PackageBuiltEntry(string Path, Guid? Item, long Size, string Sha256, bool Deflated);

/// <summary>An archive produced by <see cref="CharacterPackBuilder.Build"/>: the bytes, the manifest written into it, the entries and the
/// content as written (paths assigned, script declarations resolved).</summary>
public sealed record PackageBuildOutput(byte[] Bytes, string ManifestJson, IReadOnlyList<PackageBuiltEntry> Entries, PackageContent Written);

/// <summary>
/// Builds CharacterPack 1.0 archives (CharacterPack.md) from <see cref="PackageContent"/>. The SDK has no package writer, so this is the
/// authoring-side writer; the published CharacterRuntime.Pack reader stays authoritative and checks every archive written to disk
/// (<see cref="PackageFiles"/>).
/// <list type="bullet">
/// <item>Manifest <c>characterpack.json</c> at the root (CP §2.2): UTF-8 JSON without a byte-order mark, integers only (§5.1), members in
/// the order of the specification tables, two-space indentation; <c>size</c> and <c>sha256</c> computed from the entry bytes (§11.1).</item>
/// <item>Entry paths: kept from an opened package while an item's id and language are unchanged; otherwise derived from kind, language and
/// id in the recommended layout (§3): <c>characters/&lt;id&gt;.acs</c>, <c>scripts/[&lt;lang&gt;/]&lt;id&gt;.charscript</c>,
/// <c>images/</c>, <c>audio/[&lt;lang&gt;/]</c>, <c>docs/[&lt;lang&gt;/]</c>, <c>data/[&lt;lang&gt;/]</c>; language subfolders in lowercase
/// (§6.1), a numeric suffix when a derived path is taken.</item>
/// <item>ZIP (§10.1) through <see cref="ZipArchive"/> on a seekable stream: no ZIP64, no data descriptors, no directory entries, no
/// extra fields beyond what .NET writes, the manifest first and every other entry in ordinal path order, method 8 (deflate) except for
/// already compressed data (PNG, JPEG, MP3: method 0), and one fixed timestamp (1980-01-01 00:00).</item>
/// </list>
/// The output is a function of the content: for the same content and the same .NET runtime (its DEFLATE implementation) the bytes are
/// identical. Another runtime version may compress differently; the entry bytes, hashes and the package digest (§11.2) do not change.
/// </summary>
public static class CharacterPackBuilder
{
    /// <summary>The single timestamp of every entry (the earliest DOS date).</summary>
    public static readonly DateTimeOffset EntryTimestamp = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    static readonly JsonWriterOptions JsonOptions = new() { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, IndentSize = 2, NewLine = "\n" };

    /// <summary>Resolves derived values (paths, script declarations, <c>requires</c>) and writes the archive into memory.</summary>
    /// <param name="content">The authoring state.</param>
    /// <param name="storeOnly">Every entry stored (method 0) instead of deflated: for in-memory validation and run snapshots, where the
    /// archive is never written to disk. Entry bytes, manifest and digest are the same as with compression.</param>
    public static PackageBuildOutput Build(PackageContent content, bool storeOnly = false)
    {
        ArgumentNullException.ThrowIfNull(content);
        var written = Prepare(content);
        string manifest = WriteManifest(written);
        byte[] manifestBytes = new UTF8Encoding(false).GetBytes(manifest);

        var files = new List<(string Path, Guid? Item, ReadOnlyMemory<byte> Bytes, bool Deflate)> { (PackPathsManifest, null, manifestBytes, !storeOnly) };
        foreach (var item in written.Items.OrderBy(i => i.Path, StringComparer.Ordinal))
            files.Add((item.Path!, item.Key, item.Bytes, !storeOnly && Deflate(item)));

        using var stream = new MemoryStream();
        var entries = new List<PackageBuiltEntry>();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: Encoding.ASCII))
        {
            foreach (var (path, item, bytes, deflate) in files)
            {
                var entry = zip.CreateEntry(path, deflate ? CompressionLevel.SmallestSize : CompressionLevel.NoCompression);
                entry.LastWriteTime = EntryTimestamp;
                entry.ExternalAttributes = 0;   // file type unset (CP §10.1: allowed, never a link or a special file)
                using (var output = entry.Open()) output.Write(bytes.Span);
                entries.Add(new PackageBuiltEntry(path, item, bytes.Length, Sha256(bytes.Span), deflate));
            }
        }
        return new PackageBuildOutput(stream.ToArray(), manifest, entries, written);
    }

    const string PackPathsManifest = "characterpack.json";

    static bool Deflate(PackageItem item) => item is not PackageResource r || r.Type is not ("image/png" or "image/jpeg" or "audio/mpeg");

    public static string Sha256(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>The content as it will be written: script declarations derived where requested, <c>requires.characterScript</c> present when
    /// there are scripts, and a path for every item.</summary>
    public static PackageContent Prepare(PackageContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var metadata = content.Metadata;
        if (content.Scripts.Count > 0 && string.IsNullOrEmpty(metadata.RequiredScriptVersion))
            metadata = metadata with { RequiredScriptVersion = PackageScripts.SupportedVersionText };
        var taken = new HashSet<string>(StringComparer.Ordinal);
        // kept paths first, so a derived path never takes one an unchanged item already has
        foreach (var item in content.Items) if (item.Path is { } p) taken.Add(p);
        string Assign(PackageItem item)
        {
            if (item.Path is { } kept) return kept;
            string path = DerivePath(item);
            if (taken.Add(path)) return path;
            int slash = path.LastIndexOf('/') + 1, dot = path.LastIndexOf('.');
            string folder = path[..slash], stem = path[slash..dot], ext = path[dot..];
            for (int n = 2; ; n++) { string candidate = folder + FitSegment(stem, "-" + n + ext); if (taken.Add(candidate)) return candidate; }
        }
        return content with
        {
            Metadata = metadata,
            Characters = [.. content.Characters.Select(c => c with { Path = Assign(c) })],
            Scripts = [.. content.Scripts.Select(s => PackageScripts.Resolve(s) with { Path = Assign(s) })],
            Resources = [.. content.Resources.Select(r => r with { Path = Assign(r) })],
        };
    }

    /// <summary>A file name segment of at most 64 characters (CP §6.1): a long stem is shortened so the extension fits. Ids are at
    /// most 64 characters (CP §6.2), so <c>&lt;id&gt;.charscript</c> could exceed the segment limit.</summary>
    static string FitSegment(string stem, string suffix)
    {
        const int Max = 64;
        if (stem.Length + suffix.Length > Max) stem = stem[..Math.Max(1, Max - suffix.Length)];
        return stem + suffix;
    }

    /// <summary>The recommended path of an item (CP §3) from its kind, language and id (the file name shortened to the 64-character segment
    /// limit of CP §6.1 when the id is long).</summary>
    public static string DerivePath(PackageItem item)
    {
        string path = DeriveLayoutPath(item);
        int slash = path.LastIndexOf('/') + 1, dot = path.LastIndexOf('.');
        return path[..slash] + FitSegment(path[slash..dot], path[dot..]);
    }

    static string DeriveLayoutPath(PackageItem item)
    {
        static string Lang(string? language) => language is { Length: > 0 } l ? l.ToLowerInvariant() + "/" : "";
        return item switch
        {
            PackageCharacter c => $"characters/{c.Id}.acs",
            PackageScript s => $"scripts/{Lang(s.Language)}{s.Id}.charscript",
            PackageResource r => r.Type switch
            {
                "image/png" => $"images/{Lang(r.Language)}{r.Id}.png",
                "image/jpeg" => $"images/{Lang(r.Language)}{r.Id}.jpg",
                "audio/wav" => $"audio/{Lang(r.Language)}{r.Id}.wav",
                "audio/mpeg" => $"audio/{Lang(r.Language)}{r.Id}.mp3",
                "text/markdown" => $"docs/{Lang(r.Language)}{r.Id}.md",
                "text/plain" => $"docs/{Lang(r.Language)}{r.Id}.txt",
                _ => $"data/{Lang(r.Language)}{r.Id}.json",
            },
            _ => throw new ArgumentException("Unknown item kind.", nameof(item)),
        };
    }

    /// <summary>The manifest JSON of prepared content (paths assigned).</summary>
    public static string WriteManifest(PackageContent written)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, JsonOptions))
        {
            var m = written.Metadata;
            w.WriteStartObject();
            w.WriteString("characterpack", m.FormatVersion);
            w.WriteString("id", m.Id);
            w.WriteString("version", m.Version);
            Text(w, "name", m.Name);
            Text(w, "description", m.Description);
            if (m.Authors is { } authors)
            {
                w.WriteStartArray("authors");
                foreach (var a in authors)
                {
                    w.WriteStartObject();
                    w.WriteString("name", a.Name);
                    if (a.Url is not null) w.WriteString("url", a.Url);
                    if (a.Email is not null) w.WriteString("email", a.Email);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            }
            Optional(w, "copyright", m.Copyright);
            Optional(w, "license", m.License);
            Optional(w, "licenseText", m.LicenseText);
            Strings(w, "languages", m.Languages);
            Optional(w, "preview", m.Preview);
            Optional(w, "icon", m.Icon);
            Optional(w, "defaultCharacter", m.DefaultCharacter);
            Optional(w, "defaultScript", m.DefaultScript);
            if (m.RequiredScriptVersion is { } required)
            {
                w.WriteStartObject("requires");
                w.WriteString("characterScript", required);
                w.WriteEndObject();
            }
            w.WriteStartArray("characters");
            foreach (var c in written.Characters)
            {
                w.WriteStartObject();
                w.WriteString("id", c.Id);
                Entry(w, c);
                Text(w, "name", c.Name);
                Text(w, "description", c.Description);
                Strings(w, "languages", c.Languages);
                Optional(w, "preview", c.Preview);
                Optional(w, "icon", c.Icon);
                Optional(w, "guid", c.Guid);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            if (written.Scripts.Count > 0 || written.WriteEmptyScripts)
            {
                w.WriteStartArray("scripts");
                foreach (var s in written.Scripts)
                {
                    w.WriteStartObject();
                    w.WriteString("id", s.Id);
                    Optional(w, "language", s.Language);
                    Entry(w, s);
                    Strings(w, "entries", s.Entries);
                    Text(w, "title", s.Title);
                    if (s.HostCharacters.Count > 0) Strings(w, "hostCharacters", s.HostCharacters);
                    if (s.HostObjects.Count > 0)
                    {
                        w.WriteStartArray("hostObjects");
                        foreach (var h in s.HostObjects) { w.WriteStartObject(); w.WriteString("name", h.Name); w.WriteString("interface", h.Interface); w.WriteEndObject(); }
                        w.WriteEndArray();
                    }
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            }
            if (written.Resources.Count > 0 || written.WriteEmptyResources)
            {
                w.WriteStartArray("resources");
                foreach (var r in written.Resources)
                {
                    w.WriteStartObject();
                    w.WriteString("id", r.Id);
                    Optional(w, "language", r.Language);
                    w.WriteString("type", r.Type);
                    Entry(w, r);
                    if (r.DurationMs is int d) w.WriteNumber("durationMs", d);
                    Text(w, "description", r.Description);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            }
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray()) + "\n";
    }

    static void Entry(Utf8JsonWriter w, PackageItem item)
    {
        w.WriteString("path", item.Path);
        w.WriteNumber("size", item.Bytes.Length);
        w.WriteString("sha256", Sha256(item.Bytes.Span));
    }

    static void Optional(Utf8JsonWriter w, string name, string? value) { if (value is not null) w.WriteString(name, value); }

    static void Strings(Utf8JsonWriter w, string name, IReadOnlyList<string>? values)
    {
        if (values is null) return;
        w.WriteStartArray(name);
        foreach (string v in values) w.WriteStringValue(v);
        w.WriteEndArray();
    }

    static void Text(Utf8JsonWriter w, string name, PackageText? text)
    {
        if (text is null) return;
        if (text.Text is { } plain) { w.WriteString(name, plain); return; }
        w.WriteStartObject(name);
        foreach (var (language, value) in text.Translations) w.WriteString(language, value);
        w.WriteEndObject();
    }
}
