using System.IO.Compression;
using CharacterRuntime.Pack;
using CharacterRuntime.ScriptPack;
using CharacterStudio.Imaging;

namespace CharacterStudio.Core.Packaging;

/// <summary>A package opened for editing: its content, the SDK's open result (warnings), notes about entries whose bytes do not match
/// the manifest, and a reason when the package can be inspected but not written back.</summary>
public sealed record PackageOpenResult(PackageContent? Content, PackDiagnostic? Error, IReadOnlyList<PackDiagnostic> Warnings, IReadOnlyList<string> Notes,
    string? ReadOnlyReason)
{
    public bool Succeeded => Content is not null;
}

/// <summary>What happened when a package was written: the output, its size and digest, the counts and the validation report of the
/// written file.</summary>
public sealed record PackageWriteResult(bool Succeeded, string? Path, long Size, string? Digest, int Characters, int Scripts, int Resources,
    PackValidationReport? Report, IReadOnlyList<PackageDiagnostic> Diagnostics, string? Failure);

/// <summary>
/// Reading and writing <c>.charpack</c> files for the authoring workflow. Opening goes through the published CharacterRuntime.Pack reader
/// (CP §12 <c>open</c>: the archive structure and manifest checks); only when it accepts the archive are the entry bytes taken out of it,
/// with <see cref="ZipArchive"/> (the SDK reads characters only as decoded sources, CP §12, so the raw ACS bytes are not available from it),
/// and each one compared with the manifest's size and SHA-256. Writing builds the archive with <see cref="CharacterPackBuilder"/> into a
/// temporary file next to the output, validates that file with the SDK, and only then replaces the output (atomic rename on the same
/// volume); a failure leaves any existing output unchanged and removes the temporary file.
/// </summary>
public static class PackageFiles
{
    public const string Extension = ".charpack";

    /// <summary>Opens a package for editing.</summary>
    public static PackageOpenResult Open(string path, PackOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        string full = Path.GetFullPath(path);
        var opened = CharacterPack.Open(full, options);
        if (!opened.Succeeded) return new(null, opened.Error, opened.Warnings, [], null);
        using var pack = opened.Pack!;
        using var zip = ZipFile.OpenRead(full);
        return Read(pack, zip, opened.Warnings);
    }

    /// <summary>Opens a package held in memory for editing (the same reading as <see cref="Open(string, PackOptions?)"/>): used for an
    /// archive assembled from a manifest and its source files before it is built.</summary>
    public static PackageOpenResult Open(byte[] archive, PackOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(archive);
        var opened = CharacterPack.Open(archive, options);
        if (!opened.Succeeded) return new(null, opened.Error, opened.Warnings, [], null);
        using var pack = opened.Pack!;
        using var zip = new ZipArchive(new MemoryStream(archive, writable: false), ZipArchiveMode.Read);
        return Read(pack, zip, opened.Warnings);
    }

    /// <summary>The authoring content of an archive the SDK opened: the entry bytes (each compared with the manifest's size and SHA-256)
    /// and the manifest members, with the optional members the SDK model cannot tell apart from absent ones taken from the manifest JSON.</summary>
    static PackageOpenResult Read(CharacterPack pack, ZipArchive zip, IReadOnlyList<PackDiagnostic> warnings)
    {
        var manifest = pack.Manifest;
        var notes = new List<string>();
        var bytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        System.Text.Json.JsonElement root = default;
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.EndsWith('/')) continue;
            using var stream = entry.Open();
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            if (entry.FullName == "characterpack.json")
            {
                using var json = System.Text.Json.JsonDocument.Parse(buffer.ToArray());
                root = json.RootElement.Clone();
            }
            else bytes[entry.FullName] = buffer.ToArray();
        }
        bool Declares(string member) => root.ValueKind == System.Text.Json.JsonValueKind.Object && root.TryGetProperty(member, out _);
        // whether a character entry (by its JSON pointer, /characters/n) declares languages (an empty declared list is kept)
        bool DeclaresCharacterLanguages(string pointer)
            => int.TryParse(pointer.Split('/').LastOrDefault(), out int index) && root.ValueKind == System.Text.Json.JsonValueKind.Object
            && root.TryGetProperty("characters", out var list) && list.ValueKind == System.Text.Json.JsonValueKind.Array && index < list.GetArrayLength()
            && list[index].ValueKind == System.Text.Json.JsonValueKind.Object && list[index].TryGetProperty("languages", out _);
        ReadOnlyMemory<byte> Read(PackEntry e)
        {
            if (!bytes.TryGetValue(e.Path, out var b)) { notes.Add($"{e.Path}: the entry cannot be read."); return ReadOnlyMemory<byte>.Empty; }
            if (b.LongLength != e.Size || CharacterPackBuilder.Sha256(b) != e.Sha256)
                notes.Add($"{e.Path}: the bytes do not match the manifest's size and SHA-256. They are kept as they are; saving the package declares their actual hash, so check the item first.");
            return b;
        }
        var content = new PackageContent
        {
            Metadata = new PackageMetadata
            {
                FormatVersion = manifest.FormatVersion.ToString(),
                Id = manifest.Id, Version = manifest.Version, Name = PackageText.From(manifest.Name)!, Description = PackageText.From(manifest.Description),
                Authors = manifest.Authors.Count == 0 && !Declares("authors") ? null : [.. manifest.Authors.Select(a => new PackageAuthor(a.Name, a.Url, a.Email))],
                Copyright = manifest.Copyright, License = manifest.License, LicenseText = manifest.LicenseText,
                Languages = Declares("languages") ? [.. manifest.Languages] : null,
                Preview = manifest.Preview, Icon = manifest.Icon, DefaultCharacter = manifest.DefaultCharacter, DefaultScript = manifest.DefaultScript,
                RequiredScriptVersion = manifest.RequiredScriptVersion?.ToString(),
            },
            Characters = [.. manifest.Characters.Select(c => new PackageCharacter
            {
                Id = c.Id, Path = c.Path, Bytes = Read(c), Origin = PackageItemOrigin.Package,
                Name = PackageText.From(c.Name), Description = PackageText.From(c.Description),
                Languages = c.Languages.Count == 0 && !DeclaresCharacterLanguages(c.Pointer) ? null : [.. c.Languages], Preview = c.Preview, Icon = c.Icon, Guid = c.Guid,
            })],
            Scripts = [.. manifest.Scripts.Select(s =>
            {
                var script = new PackageScript
                {
                    Id = s.Id, Language = s.Language, Path = s.Path, Bytes = Read(s), Origin = PackageItemOrigin.Package, Title = PackageText.From(s.Title),
                    Entries = [.. s.Entries], HostCharacters = [.. s.HostCharacters], HostObjects = [.. s.HostObjects.Select(h => new PackageHostObject(h.Name, h.Interface))],
                };
                // declarations equal to what the text declares stay derived (they follow later edits); any difference is kept as written
                return script with { DeriveDeclarations = PackageScripts.Declarations(script.Bytes.Span) is { } d && PackageScripts.DeclarationsMatch(script, d) };
            })],
            Resources = [.. manifest.Resources.Select(r => new PackageResource
            {
                Id = r.Id, Language = r.Language, Path = r.Path, Bytes = Read(r), Origin = PackageItemOrigin.Package,
                Type = r.Type, DurationMs = r.DurationMs, Description = PackageText.From(r.Description),
            })],
            WriteEmptyScripts = manifest.Scripts.Count == 0 && Declares("scripts"),
            WriteEmptyResources = manifest.Resources.Count == 0 && Declares("resources"),
        };
        string? readOnly = manifest.IsNewerMinorVersion
            ? $"The package uses CharacterPack {manifest.FormatVersion}, newer than the 1.0 this version of CharacterStudio writes: it can be inspected, validated and run, but not saved."
            : null;
        return new(content, null, warnings, notes, readOnly);
    }

    /// <summary>Validates content at a level with the SDK (structure, content or deep; the script steps through
    /// <see cref="ScriptPackChecker"/>) by building it in memory. Never writes a file.</summary>
    public static PackageValidation Validate(PackageContent content, PackValidationLevel level, IReadOnlyList<string>? interfaceDescriptions = null, CancellationToken cancellation = default)
        => PackageValidation.Run(content, level, interfaceDescriptions, cancellation);

    /// <summary>
    /// Writes the content to <paramref name="output"/> as a package document (Save): the written file must pass the SDK's structure
    /// validation (so it can be opened again); content and deep problems are allowed in a saved document and reported.
    /// </summary>
    public static PackageWriteResult Save(PackageContent content, string output, IEnumerable<string>? sourceFiles = null, CancellationToken cancellation = default)
        => Write(content, output, PackValidationLevel.Structure, requireValid: false, sourceFiles, cancellation);

    /// <summary>
    /// Builds a release package (Build CharacterPack): the written archive must pass the SDK's structure, content and deep validation with no
    /// error (warnings and a <c>valid-unchecked</c> result are reported, not refused) before it replaces <paramref name="output"/>.
    /// </summary>
    public static PackageWriteResult Build(PackageContent content, string output, IEnumerable<string>? sourceFiles = null, IReadOnlyList<string>? interfaceDescriptions = null,
        CancellationToken cancellation = default)
        => Write(content, output, PackValidationLevel.Deep, requireValid: true, sourceFiles, cancellation, interfaceDescriptions);

    static PackageWriteResult Write(PackageContent content, string output, PackValidationLevel level, bool requireValid, IEnumerable<string>? sourceFiles,
        CancellationToken cancellation, IReadOnlyList<string>? interfaceDescriptions = null)
    {
        ArgumentNullException.ThrowIfNull(content); ArgumentNullException.ThrowIfNull(output);
        string full;
        try { full = Path.GetFullPath(output); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return Fail(null, "The output path is not valid: " + ex.Message); }
        if (!full.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) return Fail(full, $"Choose a {Extension} output file.");
        if (ProtectedLocations.Contains(full)) return Fail(full, $"{full} is inside a protected directory (☰ › Settings…); choose another folder.");
        foreach (string source in sourceFiles ?? [])
            if (SamePath(source, full)) return Fail(full, $"{Path.GetFileName(full)} is a source file of this package; choose another output file.");
        if (Directory.Exists(full)) return Fail(full, "A folder has that name.");

        if (content.Metadata.FormatVersion != "1.0")
            return Fail(full, $"The package uses CharacterPack {content.Metadata.FormatVersion}; CharacterStudio writes CharacterPack 1.0 only, so it cannot be saved or built.");
        var authoring = PackageValidation.Authoring(content);
        if (authoring.Any(d => d.IsError))
            return new(false, full, 0, null, 0, 0, 0, null, authoring, "The package has errors that must be fixed first (see Diagnostics).");

        PackageBuildOutput built;
        try { built = CharacterPackBuilder.Build(content); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return Fail(full, "The package cannot be written: " + ex.Message); }
        cancellation.ThrowIfCancellationRequested();

        string folder = Path.GetDirectoryName(full)!;
        string temporary = Path.Combine(folder, "." + Path.GetFileName(full) + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp");
        try
        {
            Directory.CreateDirectory(folder);
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(built.Bytes);
                file.Flush(flushToDisk: true);
            }
            cancellation.ThrowIfCancellationRequested();
            // the SDK checks the bytes that were actually written, read back from disk
            var opened = CharacterPack.Open(temporary);
            var report = opened.Validate(level, level == PackValidationLevel.Structure ? null : new ScriptPackChecker(), interfaceDescriptions);
            var diagnostics = authoring.Concat(PackageValidation.Map(built.Written, report.Diagnostics, level)).ToArray();
            string? digest = opened.Pack?.Digest;
            opened.Pack?.Dispose();
            if (!opened.Succeeded || (requireValid && report.Result == PackValidationResult.Invalid))
            {
                Delete(temporary);
                return new(false, full, 0, null, 0, 0, 0, report, diagnostics,
                    opened.Succeeded ? "The package is not valid (see Diagnostics): nothing was written." : "The written archive does not open: " + opened.Error?.ToString().TrimEnd('.') + ". Nothing was written.");
            }
            cancellation.ThrowIfCancellationRequested();
            File.Move(temporary, full, overwrite: true);
            var c = built.Written;
            return new(true, full, built.Bytes.LongLength, digest, c.Characters.Count, c.Scripts.Count, c.Resources.Count, report, diagnostics, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Delete(temporary);
            if (ex is OperationCanceledException) throw;
            return Fail(full, "The package cannot be written: " + ex.Message);
        }
    }

    static PackageWriteResult Fail(string? path, string failure) => new(false, path, 0, null, 0, 0, 0, null, [], failure);

    static void Delete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    static bool SamePath(string? a, string b)
    {
        if (string.IsNullOrEmpty(a)) return false;
        try { return string.Equals(Path.GetFullPath(a), b, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }
}
