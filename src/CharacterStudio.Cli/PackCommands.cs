using CharacterRuntime.Pack;
using CharacterRuntime.ScriptPack;
using CharacterStudio.Core.Packaging;
using CharacterStudio.Imaging;

namespace CharacterStudio.Cli;

/// <summary>
/// <c>pack-create</c>, <c>pack-inspect</c>, <c>pack-validate</c> and <c>pack-extract</c>. Packages are read and validated only by the published
/// CharacterPack reader and validator (with the pack bridge's script checker); building uses CharacterStudio.Core's package builder
/// (<see cref="PackageFiles.Build"/>, the one the Package workspace uses), reading a source folder <see cref="PackageSources"/>, and
/// extraction <see cref="PackageExtraction"/>.
/// </summary>
static class PackCommands
{
    public const string CreateHelp = """
        characterstudio pack-create <characterpack.json | source-folder> --out <file.charpack> [--overwrite] [--interface <description.json>]... [--json]

        Builds a CharacterPack from a characterpack.json manifest and the files its entries name (paths relative to the manifest's
        folder: the layout pack-extract writes). size and sha256 are always computed from the files; a script's entries,
        hostCharacters and hostObjects, an MP3 resource's durationMs and requires.characterScript are derived when the manifest omits
        them. Files the manifest does not name are not packaged. Input files are only read.
        The archive is written to a temporary file next to the output and must pass structure, content and deep validation before it
        replaces the output; a failed build leaves an existing output unchanged. An existing output is replaced only with
        --overwrite. Protected directories are refused. The same input gives the same bytes with the same .NET runtime.

        Exit codes: 0 built, 2 the package is invalid (nothing written), 1 cannot read or write (output exists, protected, I/O), 64 usage error.

        Examples:
          characterstudio pack-create work/characterpack.json --out dist/demo.charpack
          characterstudio pack-create work --out dist/demo.charpack --overwrite --json
        """;

    public const string InspectHelp = """
        characterstudio pack-inspect <file.charpack> [--json]

        Shows a package's identity, format version, digest (CharacterPack.md §11.2), metadata, characters (with what the ACS reader
        reports), scripts with their entry points, resources with media types and sizes, languages and localized variants, host
        requirements and every entry's size and SHA-256 (verified against the archive bytes).

        Exit codes: 0 inspected, 2 the package cannot be opened (the SDK's error is reported), 1 the file cannot be read, 64 usage error.

        Example:
          characterstudio pack-inspect demo.charpack --json
        """;

    public const string ValidateHelp = """
        characterstudio pack-validate <file.charpack> [--level structure|content|deep] [--interface <description.json>]... [--json]

        Validates a package with the CharacterRuntime SDK at the chosen level (default deep): structure (archive and manifest), content
        (entry bytes, hashes, media types, characters, script parsing) or deep (scripts validated against the package, references,
        host requirements, variants, MP3 durations). Diagnostics carry the entry path or manifest JSON pointer, the item they concern
        and, for scripts, the source line and column. --interface supplies host interface descriptions for deep script validation.

        Exit codes: 0 valid (result "valid" or "valid-unchecked"), 2 invalid, 1 the file cannot be read, 64 usage error.

        Examples:
          characterstudio pack-validate demo.charpack
          characterstudio pack-validate demo.charpack --level structure --json
        """;

    public const string ExtractHelp = """
        characterstudio pack-extract <file.charpack> --out <new-folder> [--json]

        Extracts the manifest (characterpack.json, original bytes) and every declared entry at its archive path with its original bytes,
        so that pack-create rebuilds the package from the folder. The package must pass structure validation; entry hashes are checked
        before and after writing; unsafe paths, links and protected directories are refused. The destination must not exist or must be
        an empty folder; nothing is overwritten. Files are written to a staging folder that becomes the destination only when everything
        succeeded, so a failure leaves no partial destination.

        Exit codes: 0 extracted, 2 the package is invalid (nothing written), 1 cannot write (destination exists, protected, I/O), 64 usage error.

        Example (extract, validate, rebuild):
          characterstudio pack-extract demo.charpack --out work
          characterstudio pack-create work --out rebuilt.charpack
          characterstudio pack-validate rebuilt.charpack --json
        """;

    public static readonly CommandSpec[] Specs =
    [
        new("pack-create", "pack-create <characterpack.json | folder> --out <file.charpack> [--overwrite] [--interface <description.json>]... [--json]", CreateHelp,
            "manifest or source folder", ["--out", "--interface"], ["--json", "--overwrite"], Create, Repeatable: ["--interface"], Utf8: true, Required: ["--out"]),
        new("pack-inspect", "pack-inspect <file.charpack> [--json]", InspectHelp, "package file", [], ["--json"], Inspect, Utf8: true),
        new("pack-validate", "pack-validate <file.charpack> [--level structure|content|deep] [--interface <description.json>]... [--json]", ValidateHelp,
            "package file", ["--level", "--interface"], ["--json"], Validate, Repeatable: ["--interface"], Utf8: true),
        new("pack-extract", "pack-extract <file.charpack> --out <new-folder> [--json]", ExtractHelp, "package file", ["--out"], ["--json"], Extract, Utf8: true, Required: ["--out"]),
    ];

    // ───────────────────────── pack-inspect ─────────────────────────

    static int Inspect(CommandArguments a)
    {
        string path = Outputs.ExistingFile(a.Input, "package file");
        bool json = a.Has("--json");
        byte[] archive = File.ReadAllBytes(path);
        var opened = CharacterPack.Open(archive);
        if (!opened.Succeeded)
        {
            var e = opened.Error!;
            if (json) CommandOutput.WriteJson(new { schemaVersion = CommandOutput.SchemaVersion, command = "pack-inspect", path, opened = false, error = PackRow(e) });
            else Console.Out.WriteLine($"{path}: cannot be opened: {e}");
            return ExitCodes.Invalid;
        }
        using var pack = opened.Pack!;
        var m = pack.Manifest;
        // the entry bytes as stored (verified against the manifest) and the ACS reader's view of each character
        var content = PackageFiles.Open(archive).Content;
        var bytesByPath = content?.Items.Where(i => i.Path is not null).ToDictionary(i => i.Path!, i => i.Bytes, StringComparer.Ordinal) ?? [];
        bool Verified(PackEntry e) => bytesByPath.TryGetValue(e.Path, out var b) && b.Length == e.Size && CharacterPackBuilder.Sha256(b.Span) == e.Sha256;
        EntryRow Entry(PackEntry e) => new(e.Path, e.Size, e.Sha256, Verified(e));

        var scriptIds = m.Scripts.Select(s => s.Id).Distinct(StringComparer.Ordinal).ToArray();
        var resourceIds = m.Resources.Select(r => r.Id).Distinct(StringComparer.Ordinal).ToArray();
        var document = new
        {
            schemaVersion = CommandOutput.SchemaVersion, command = "pack-inspect", path, opened = true,
            fileSize = archive.LongLength, fileSha256 = CharacterPackBuilder.Sha256(archive),
            formatVersion = m.FormatVersion.ToString(), newerMinorVersion = m.IsNewerMinorVersion, id = m.Id, version = m.Version, digest = pack.Digest,
            name = Text(m.Name), description = Text(m.Description),
            authors = m.Authors.Select(x => new { name = x.Name, url = x.Url, email = x.Email }),
            copyright = m.Copyright, license = m.License, licenseText = m.LicenseText,
            languages = m.Languages, preview = m.Preview, icon = m.Icon, defaultCharacter = m.DefaultCharacter, defaultScript = m.DefaultScript,
            requires = new { characterScript = m.RequiredScriptVersion?.ToString() },
            characters = m.Characters.Select(c =>
            {
                var info = bytesByPath.TryGetValue(c.Path, out var b) ? PackageAssets.TryDescribeCharacter(b, c.Path, out _) : null;
                return new
                {
                    id = c.Id, entry = Entry(c), name = Text(c.Name), description = Text(c.Description), languages = c.Languages, guid = c.Guid, preview = c.Preview, icon = c.Icon,
                    acs = info is null ? null : new
                    {
                        format = info.Format.ToString(), guid = info.Guid, name = info.Name, width = info.Width, height = info.Height,
                        animations = info.Animations.Count, states = info.States, languages = info.Languages,
                    },
                };
            }),
            scripts = m.Scripts.Select(s => new
            {
                id = s.Id, language = s.Language, entry = Entry(s), title = Text(s.Title), entries = s.Entries,
                hostCharacters = s.HostCharacters, hostObjects = s.HostObjects.Select(h => new { name = h.Name, @interface = h.Interface }),
            }),
            resources = m.Resources.Select(r => new
            {
                id = r.Id, language = r.Language, type = r.Type, entry = Entry(r), durationMs = r.DurationMs, description = Text(r.Description),
            }),
            localization = new
            {
                languages = m.Languages,
                scripts = scriptIds.Select(id => new { id, variants = m.Scripts.Where(s => s.Id == id).Select(s => s.Language) }),
                resources = resourceIds.Select(id => new { id, variants = m.Resources.Where(r => r.Id == id).Select(r => r.Language) }),
            },
            hostRequirements = new
            {
                characters = m.Scripts.SelectMany(s => s.HostCharacters).Distinct(StringComparer.Ordinal),
                objects = m.Scripts.SelectMany(s => s.HostObjects).Distinct().Select(h => new { name = h.Name, @interface = h.Interface }),
            },
            warnings = pack.Warnings.Select(PackRow),
        };
        if (json) { CommandOutput.WriteJson(document); return ExitCodes.Success; }

        var w = Console.Out;
        w.WriteLine($"{m.Id} {m.Version}  \"{m.Name}\"  (CharacterPack {m.FormatVersion})");
        w.WriteLine($"  file     {path}  {PackageAssets.FormatSize(archive.LongLength)}");
        w.WriteLine($"  digest   {pack.Digest}");
        w.WriteLine($"  languages {string.Join(", ", m.Languages)}; default character {m.DefaultCharacter ?? "-"}; default script {m.DefaultScript ?? "-"}; requires CharacterScript {m.RequiredScriptVersion?.ToString() ?? "-"}");
        foreach (var c in document.characters)
            w.WriteLine($"  character {c.id,-20} {c.acs?.format ?? "unreadable"} {c.acs?.width}x{c.acs?.height}, {c.acs?.animations} animations  {Describe(c.entry)}");
        foreach (var s in m.Scripts)
            w.WriteLine($"  script    {s.Id + (s.Language is null ? "" : " [" + s.Language + "]"),-20} entries {string.Join(", ", s.Entries)}{(s.HostCharacters.Count + s.HostObjects.Count > 0 ? "; host " + string.Join(", ", s.HostCharacters.Concat(s.HostObjects.Select(h => h.Name + " As " + h.Interface))) : "")}  {Describe(Entry(s))}");
        foreach (var r in m.Resources)
            w.WriteLine($"  resource  {r.Id + (r.Language is null ? "" : " [" + r.Language + "]"),-20} {r.Type}{(r.DurationMs is int d ? $", {d} ms" : "")}  {Describe(Entry(r))}");
        foreach (var warning in pack.Warnings) w.WriteLine($"  warning {warning}");
        return ExitCodes.Success;
    }

    /// <summary>An entry of pack-inspect: path, size and SHA-256 declared by the manifest, and whether the stored bytes match them.</summary>
    sealed record EntryRow(string Path, long Size, string Sha256, bool Verified);

    static string Describe(EntryRow e) => $"{e.Path}  {e.Size} B  {e.Sha256}{(e.Verified ? "" : "  HASH MISMATCH")}";

    /// <summary>A localized text as the manifest writes it: a string, or an object of language tags (document order).</summary>
    static object? Text(LocalizedText? text) => text is null ? null : text.Text is { } plain ? plain
        : text.Translations.ToDictionary(t => t.Key, t => t.Value) as object;

    // ───────────────────────── pack-validate ─────────────────────────

    static int Validate(CommandArguments a)
    {
        var level = (a.Value("--level") ?? "deep").ToLowerInvariant() switch
        {
            "structure" => PackValidationLevel.Structure,
            "content" => PackValidationLevel.Content,
            "deep" => PackValidationLevel.Deep,
            var other => throw new UsageException($"Unknown --level \"{other}\": use structure, content or deep."),
        };
        string path = Outputs.ExistingFile(a.Input, "package file");
        var interfaces = InterfaceTexts(a);
        byte[] archive = File.ReadAllBytes(path);
        var opened = CharacterPack.Open(archive);
        PackValidationReport report;
        string? digest = opened.Pack?.Digest;
        using (opened.Pack) report = opened.Validate(level, level == PackValidationLevel.Structure ? null : new ScriptPackChecker(), interfaces);
        // map to the package's items (kind, id, language) where the pointer or path names one
        var content = opened.Succeeded ? PackageFiles.Open(archive).Content : null;
        var rows = content is null
            ? report.Diagnostics.Select(d => Row(new PackageDiagnostic(PackageDiagnosticSource.Structure, d.Severity, d.Code, d.Message, d.Path, Line: d.Line, Column: d.Column, Detail: d.Detail), null)).ToList()
            : PackageValidation.Map(content, report.Diagnostics, level).Select(d => Row(d, d.Item is { } key ? content.Find(key) : null)).ToList();
        int errors = report.Diagnostics.Count(d => d.IsError);
        if (a.Has("--json"))
            CommandOutput.WriteJson(new
            {
                schemaVersion = CommandOutput.SchemaVersion, command = "pack-validate", path, level, result = report.Result, digest,
                errors, warnings = report.Diagnostics.Count - errors, totalDiagnostics = report.TotalDiagnostics, truncated = report.IsTruncated, diagnostics = rows,
            });
        else
        {
            foreach (var r in rows) Console.Out.WriteLine(r.Text(path));
            Console.Out.WriteLine($"{path}: {Kebab(report.Result)} at {Kebab(level)} level ({errors} error(s), {report.Diagnostics.Count - errors} warning(s))");
        }
        return report.Result == PackValidationResult.Invalid ? ExitCodes.Invalid : ExitCodes.Success;
    }

    // ───────────────────────── pack-create ─────────────────────────

    static int Create(CommandArguments a)
    {
        string input = a.Input;
        string output = Outputs.Destination(a.Required("--out", "file.charpack"), "--out", PackageFiles.Extension);
        bool json = a.Has("--json");
        if (Directory.Exists(output)) throw new CommandException(ErrorCodes.OutputExists, "A folder has the output's name: " + output);
        if (File.Exists(output) && !a.Has("--overwrite")) throw new CommandException(ErrorCodes.OutputExists, $"The output exists: {output}. Pass --overwrite to replace it (it is replaced only after a successful build).");
        var interfaces = InterfaceTexts(a);

        var source = PackageSources.Load(input);
        if (!source.Succeeded) return BuildRefused(json, source.ManifestPath, output, source.Diagnostics, source.Derived, "The package source is invalid: nothing was written.", source.Content);
        var built = PackageFiles.Build(source.Content!, output, source.SourceFiles, interfaces);
        if (!built.Succeeded)
        {
            if (built.Report is null && !built.Diagnostics.Any(d => d.IsError)) throw new CommandException(ErrorCodes.IoError, built.Failure ?? "The package cannot be written.");
            return BuildRefused(json, source.ManifestPath, output, [.. source.Diagnostics, .. built.Diagnostics], source.Derived, built.Failure, source.Content);
        }
        byte[] written = File.ReadAllBytes(output);
        using var pack = CharacterPack.Open(written).Pack!;
        var entries = pack.Characters.Cast<PackEntry>().Concat(pack.Scripts).Concat(pack.Resources).Select(e => new { path = e.Path, size = e.Size, sha256 = e.Sha256 }).ToArray();
        var diagnostics = source.Diagnostics.Concat(built.Diagnostics).Select(d => RowIn(d, source.Content)).ToArray();
        if (json)
            CommandOutput.WriteJson(new
            {
                schemaVersion = CommandOutput.SchemaVersion, command = "pack-create", manifest = source.ManifestPath, output, built = true,
                size = written.LongLength, sha256 = CharacterPackBuilder.Sha256(written), digest = built.Digest, result = built.Report?.Result,
                characters = built.Characters, scripts = built.Scripts, resources = built.Resources, derived = source.Derived, entries, diagnostics,
            });
        else
        {
            foreach (var d in diagnostics) Console.Out.WriteLine(d.Text(output));
            Console.Out.WriteLine($"Built {output}: {built.Characters} character(s), {built.Scripts} script(s), {built.Resources} resource(s), {PackageAssets.FormatSize(written.LongLength)}; {Kebab(built.Report!.Result)}");
            Console.Out.WriteLine($"  digest {built.Digest}");
            if (source.Derived.Count > 0) Console.Out.WriteLine($"  derived {string.Join(", ", source.Derived)}");
        }
        return ExitCodes.Success;
    }

    static int BuildRefused(bool json, string manifest, string output, IEnumerable<PackageDiagnostic> diagnostics, IReadOnlyList<string> derived, string? failure, PackageContent? content)
    {
        var rows = diagnostics.Select(d => RowIn(d, content)).ToArray();
        if (json)
            CommandOutput.WriteJson(new
            {
                schemaVersion = CommandOutput.SchemaVersion, command = "pack-create", manifest, output, built = false, failure, derived, diagnostics = rows,
            });
        else
        {
            foreach (var r in rows) Console.Out.WriteLine(r.Text(manifest));
            Console.Out.WriteLine(failure ?? "The package is invalid: nothing was written.");
        }
        return ExitCodes.Invalid;
    }

    // ───────────────────────── pack-extract ─────────────────────────

    static int Extract(CommandArguments a)
    {
        string path = Outputs.ExistingFile(a.Input, "package file");
        string output = Outputs.Destination(a.Required("--out", "new-folder"), "--out", inputFiles: [path]);
        if (File.Exists(output)) throw new CommandException(ErrorCodes.OutputExists, "A file has the destination's name: " + output);
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any()) throw new CommandException(ErrorCodes.DestinationNotEmpty, $"The destination folder is not empty: {output}. Extraction never overwrites files.");
        using var cancel = new ConsoleCancellation();
        var result = PackageExtraction.Extract(path, output, cancel.Token);
        if (!result.Succeeded && !result.Invalid) throw new CommandException(ErrorCodes.IoError, result.Failure ?? "The package cannot be extracted.");
        var rows = result.Diagnostics.Select(d => Row(d, (PackageItem?)null)).ToArray();
        if (a.Has("--json"))
            CommandOutput.WriteJson(new
            {
                schemaVersion = CommandOutput.SchemaVersion, command = "pack-extract", path, output = result.Destination, extracted = result.Succeeded,
                failure = result.Failure, digest = result.Digest, manifest = result.Succeeded ? Path.Combine(result.Destination!, PackageSources.ManifestName) : null,
                entries = result.Entries.Select(e => new { path = e.Path, size = e.Size, sha256 = e.Sha256, verified = e.Verified }), diagnostics = rows,
            });
        else
        {
            foreach (var r in rows) Console.Out.WriteLine(r.Text(path));
            Console.Out.WriteLine(result.Succeeded ? $"Extracted {result.Entries.Count} file(s) to {result.Destination}; hashes verified." : result.Failure);
        }
        return result.Succeeded ? ExitCodes.Success : ExitCodes.Invalid;
    }

    // ───────────────────────── shared ─────────────────────────

    static IReadOnlyList<string>? InterfaceTexts(CommandArguments a)
        => a.All("--interface") is { Count: > 0 } files ? [.. files.Select(f => File.ReadAllText(Path.GetFullPath(f)))] : null;

    static string Kebab<T>(T value) where T : struct, Enum => System.Text.Json.JsonNamingPolicy.KebabCaseLower.ConvertName(value.ToString());

    static object? PackRow(PackDiagnostic? d) => d is null ? null : new { code = d.Code, severity = d.IsError ? "error" : "warning", path = d.Path, message = d.Message, detail = d.Detail };

    /// <summary>One package diagnostic: CP §15 code (or the CharacterScript code of a passed-through script warning), severity, the check
    /// that found it, the entry path or manifest JSON pointer, the item it concerns, and a script source position when there is one.</summary>
    sealed record DiagnosticRow(string Code, string Severity, string Check, string Path, string Message, string? Detail, int Line, int Column, object? Item)
    {
        public string Text(string file) => $"{file}{(Path.Length > 0 ? " " + Path : "")}{(Line > 0 ? $":{Line}:{Column}" : "")}: {Severity} {Code}{(Detail is null ? "" : " (" + Detail + ")")}: {Message}";
    }

    /// <summary>A diagnostic whose item is looked up in <paramref name="content"/> by its key (pack-create: the source content).</summary>
    static DiagnosticRow RowIn(PackageDiagnostic d, PackageContent? content) => Row(d, d.Item is { } key ? content?.Find(key) : null);

    /// <summary>The item is <c>{kind, id, path, language}</c>; when the item is not in the content but the diagnostic names one, kind and id
    /// come from the diagnostic (path and language null); null when the diagnostic concerns no item.</summary>
    static DiagnosticRow Row(PackageDiagnostic d, PackageItem? item) => new(d.Code, d.IsError ? "error" : "warning", Kebab(d.Source), d.Location, d.Message, d.Detail,
        d.Line, d.Column, item is not null ? new
        {
            kind = item.Kind, id = (string?)item.Id, path = item.Path,
            language = item switch { PackageScript s => s.Language, PackageResource r => r.Language, _ => null },
        } : d.ItemKind is null ? null : new { kind = d.ItemKind, id = d.ItemId, path = (string?)null, language = (string?)null });
}
