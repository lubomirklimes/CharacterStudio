using System.IO.Compression;
using System.Text.Json;
using CharacterRuntime.Pack;
using CharacterStudio.Imaging;

namespace CharacterStudio.Core.Packaging;

/// <summary>One extracted file: its archive path, size, SHA-256 and whether the bytes read back from disk match the manifest.</summary>
public sealed record PackageExtractedEntry(string Path, long Size, string Sha256, bool Verified);

/// <summary>The outcome of <see cref="PackageExtraction.Extract"/>. <see cref="Invalid"/> separates a package the SDK refuses (or whose
/// entries do not match its manifest) from an operational failure (destination, I/O).</summary>
public sealed record PackageExtractResult(bool Succeeded, string? Destination, string? Digest, IReadOnlyList<PackageExtractedEntry> Entries,
    IReadOnlyList<PackageDiagnostic> Diagnostics, string? Failure, bool Invalid);

/// <summary>
/// Extracts a <c>.charpack</c> into a folder that holds its manifest (<c>characterpack.json</c>, the original bytes) and every declared entry at
/// its archive path with its original bytes: the source layout <see cref="PackageSources"/> reads, so the folder builds the package again.
/// <list type="bullet">
/// <item>The package must pass the SDK's structure validation first (CP §10: invalid, absolute or traversing paths, links and special
/// files, duplicate and colliding entries are refused there); every path is checked again before it is written.</item>
/// <item>The destination must not exist (or be an empty folder) and must not be in a protected directory; nothing is ever overwritten.</item>
/// <item>Files are written into a new staging folder next to the destination, read back and compared with the manifest's SHA-256, and only
/// then is the staging folder renamed to the destination. A failure removes the staging folder, so no partial destination is left.</item>
/// </list>
/// </summary>
public static class PackageExtraction
{
    public static PackageExtractResult Extract(string package, string destination, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(package); ArgumentNullException.ThrowIfNull(destination);
        string source = Path.GetFullPath(package), target = Path.GetFullPath(destination);
        PackageExtractResult Fail(string failure, bool invalid = false, IReadOnlyList<PackageDiagnostic>? diagnostics = null)
            => new(false, target, null, [], diagnostics ?? [], failure, invalid);

        if (ProtectedLocations.Contains(target)) return Fail($"{target} is inside a protected directory; choose another folder.");
        if (File.Exists(target)) return Fail("A file has the destination's name; extraction never replaces files.");
        bool emptyFolder = Directory.Exists(target);
        if (emptyFolder && Directory.EnumerateFileSystemEntries(target).Any()) return Fail("The destination folder is not empty; extraction never overwrites files.");
        if (emptyFolder && PackageSources.IsReparsePoint(target)) return Fail("The destination folder is a symbolic link or another reparse point.");
        if (!File.Exists(source)) throw new FileNotFoundException("The package does not exist: " + source, source);

        // the SDK's structure checks first; nothing is written for a package it refuses
        var opened = CharacterPack.Open(source);
        string? digest = opened.Pack?.Digest;
        PackValidationReport report;
        using (opened.Pack) report = opened.Validate(PackValidationLevel.Structure);
        var structure = report.Diagnostics.Select(d => new PackageDiagnostic(PackageDiagnosticSource.Structure, d.Severity, d.Code, d.Message, d.Path, Detail: d.Detail)).ToArray();
        if (!opened.Succeeded || report.Result == PackValidationResult.Invalid)
            return Fail("The package is not structurally valid: nothing was extracted.", invalid: true, structure);

        // the manifest's original bytes and every declared entry (by the manifest JSON, so entries of a newer minor version are kept too)
        var files = new List<(string Path, byte[] Bytes, string? Sha256)>();
        using (var zip = ZipFile.OpenRead(source))
        {
            byte[] Read(string path)
            {
                var entry = zip.GetEntry(path) ?? throw new InvalidDataException($"The archive has no entry \"{path}\".");
                using var stream = entry.Open();
                using var buffer = new MemoryStream();
                stream.CopyTo(buffer);
                return buffer.ToArray();
            }
            byte[] manifest = Read(PackageSources.ManifestName);
            files.Add((PackageSources.ManifestName, manifest, null));
            using var json = JsonDocument.Parse(manifest);
            foreach (string section in new[] { "characters", "scripts", "resources" })
            {
                if (!json.RootElement.TryGetProperty(section, out var list) || list.ValueKind != JsonValueKind.Array) continue;
                foreach (var item in list.EnumerateArray())
                {
                    string path = item.GetProperty("path").GetString()!;
                    if (files.Any(f => f.Path == path)) continue;
                    files.Add((path, Read(path), item.GetProperty("sha256").GetString()));
                }
            }
        }
        var mismatched = files.Where(f => f.Sha256 is { } expected && CharacterPackBuilder.Sha256(f.Bytes) != expected)
            .Select(f => new PackageDiagnostic(PackageDiagnosticSource.Content, PackSeverity.Error, PackCodes.Integrity, "The SHA-256 of the entry differs from the manifest's sha256.", f.Path))
            .ToArray();
        if (mismatched.Length > 0) return Fail("Entries do not match the manifest: nothing was extracted.", invalid: true, [.. structure, .. mismatched]);
        foreach (var (path, _, _) in files)
            if (PackageSources.CheckRelative(path) is { } problem)
                return Fail(problem.Message + " Nothing was extracted.", invalid: true, [.. structure, new(PackageDiagnosticSource.Structure, PackSeverity.Error, problem.Code, problem.Message, path)]);

        string parent = Path.GetDirectoryName(target) ?? throw new ArgumentException("The destination has no parent folder.");
        string staging = Path.Combine(parent, "." + Path.GetFileName(target) + ".extract-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(parent);
            Directory.CreateDirectory(staging);
            var written = new List<PackageExtractedEntry>();
            foreach (var (path, bytes, sha256) in files)
            {
                cancellation.ThrowIfCancellationRequested();
                string file = Path.GetFullPath(Path.Combine(staging, path.Replace('/', Path.DirectorySeparatorChar)));
                if (!PackageSources.IsInside(staging, file)) throw new InvalidDataException($"\"{path}\" would leave the destination.");
                string folder = Path.GetDirectoryName(file)!;
                Directory.CreateDirectory(folder);
                // the staging folder is new, so no link can exist below it; checked anyway before every write
                for (string? f = folder; f is not null && PackageSources.IsInside(staging, f); f = Path.GetDirectoryName(f))
                    if (PackageSources.IsReparsePoint(f)) throw new InvalidDataException($"\"{path}\" would be written through a reparse point.");
                using (var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes);
                    stream.Flush(flushToDisk: true);
                }
                string actual = CharacterPackBuilder.Sha256(File.ReadAllBytes(file));
                bool verified = actual == (sha256 ?? CharacterPackBuilder.Sha256(bytes));
                if (!verified) throw new IOException($"\"{path}\" reads back with different bytes.");
                written.Add(new PackageExtractedEntry(path, bytes.LongLength, actual, verified));
            }
            cancellation.ThrowIfCancellationRequested();
            if (emptyFolder) Directory.Delete(target);
            Directory.Move(staging, target);
            return new(true, target, digest, written, structure, null, false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException)
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            if (emptyFolder && !Directory.Exists(target)) { try { Directory.CreateDirectory(target); } catch (IOException) { } }
            if (ex is OperationCanceledException) throw;
            return Fail("The package cannot be extracted: " + ex.Message + " Nothing was left at the destination.", invalid: ex is InvalidDataException);
        }
    }
}
