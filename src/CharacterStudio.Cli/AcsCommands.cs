using System.Security.Cryptography;
using System.Text.RegularExpressions;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.Cli;

/// <summary>
/// The ACS and editable-project commands. ACS 2.x and ACS 1.5 (compound files, recognized by their signature) are read by the
/// CharacterRuntime readers. JSON documents are written with <see cref="CommandOutput.AcsJson"/> (their schemas are unchanged since 0.1
/// except where the help says otherwise); hashes are upper-case hexadecimal as in the project format.
/// </summary>
static class AcsCommands
{
    // ───────────────────────── help ─────────────────────────

    const string Ending = """

        Errors are one JSON object on stderr: {"error": <code>, "message": <text>}; see characterstudio --help for the codes.
        """;

    public const string InspectHelp = """
        characterstudio inspect <file.acs>

        Prints the character as JSON: ACS 2.x the reader's model (header, names, palette, states, animations with frames, image and sound
        locators, warnings); ACS 1.5 format "acs15" with the container, the header, isPartial, unavailable animations, findings,
        conventions and the converted character. Nothing is written.

        Exit codes: 0 inspected, 1 the file cannot be read or is not an ACS file (the reader's error code), 64 usage error.

        Example:
          characterstudio inspect Panda.acs
        """ + Ending;

    public const string ScanHelp = """
        characterstudio scan <directory> --json <report.json> [--recursive] [--overwrite]
        characterstudio scan <directory> --out <report.json> [--recursive] [--overwrite]

        Parses every *.acs file of the folder (with --recursive also of its subfolders) and writes a JSON report: schemaVersion 2,
        totals and one row per file (relative path, size, sha256, signature, candidateVersion, major, minor, outcome
        parsed|unsupported|failed, reason, warnings, animationCount, frameCount, scope, parsed). Image and audio payloads are not decoded.
        Here --json names the report FILE (it is not the output switch of the script-* and pack-* commands); --out is the same option
        under its usual name. The report must not be inside the scanned folder or a protected directory; an existing report is replaced
        only with --overwrite (through a temporary file). stdout gets one summary line: total=N parsed=N unsupported=N failed=N.
        Report schemaVersion 2 (CharacterStudio 1.0) removed the per-file placeholders decoded, played, faithfulPlayback, decompiled,
        compiled and roundtrip of schemaVersion 1; a read failure's reason is "<error code>: <message>".

        Exit codes: 0 every file parsed or is unsupported, 2 at least one file failed (the report is written), 1 cannot read or write
        (output-exists, protected-directory, invalid-destination, not-found), 64 usage error, 130 cancelled.

        Example:
          characterstudio scan C:\Characters --recursive --json C:\Reports\scan.json
        """ + Ending;

    public const string ExportFramesHelp = """
        characterstudio export-frames <file.acs> --animation <name> --out <directory> [--overwrite]

        Composes every frame of one animation (names are case-sensitive) as a color-key sequential preview and writes frame-0000.png,
        frame-0001.png, ..., contact-sheet.png (up to 12 sampled frames) and frames.json (schemaVersion 1: source, sourceSha256Before,
        sourceSha256After, sourceUnchanged, animation, scope, warnings, frames with index, filename, durationMs, width, height, sha256 of
        the RGBA pixels, opaque pixel count and bounds). Branches, returns, audio and mouth overlays are not applied.
        Output folder: a new or empty folder is used. A folder that is not empty is refused unless --overwrite is given; then only the
        files this command writes (frame-NNNN.png, contact-sheet.png, frames.json) are replaced, stale frame-NNNN.png files of a longer
        earlier export are deleted, and every other file and subfolder is kept. Files are staged in a sibling folder and published when
        complete; frames.json is written last. Protected directories and paths through links or junctions are refused.

        Exit codes: 0 exported, 2 exported but the source file changed during the export (see sourceUnchanged), 1 cannot read or write
        (not-found, output-exists, destination-not-empty, protected-directory, invalid-destination, ACS reader codes), 64 usage error,
        130 cancelled (nothing published).

        Example:
          characterstudio export-frames Panda.acs --animation Wave --out frames\wave
        """ + Ending;

    public const string ExportSpriteSheetHelp = """
        characterstudio export-sprite-sheet <file.acs> --animation <name> --out <file.png> [--columns <1-1024>] [--overwrite]

        Composes every frame of one animation (names are case-sensitive) into one PNG sprite sheet, --columns frames per row (default 6).
        An existing PNG is replaced only with --overwrite; the sheet is written to a temporary file and moved into place when complete.
        The output must end with .png, must not be the source file, a protected directory or a path through a link or junction.
        stdout: "Exported N frames of <name>: WxH; <output>".

        Exit codes: 0 exported, 1 cannot read or write (not-found, output-exists, protected-directory, invalid-destination, ACS reader
        codes), 64 usage error.

        Example:
          characterstudio export-sprite-sheet Panda.acs --animation Wave --out wave.png --columns 8
        """ + Ending;

    public const string ExportMouthHelp = """
        characterstudio export-mouth <file.acs> --animation <name> --frame <index> --shape <shape> --out <file.png> [--overwrite]

        Composes one frame (0-based --frame) with its mouth overlay for --shape: Closed, Wide1, Wide2, Wide3, Wide4, Medium or Narrow
        (case-insensitive; numbers are not accepted). The frame must have exactly one drawable record for the shape. Prints JSON
        {animation, frame, shape, output, warnings}. An existing PNG is replaced only with --overwrite (through a temporary file).
        ACS 1.5 files store no mouth overlays.

        Exit codes: 0 exported, 1 cannot export (not-found for an unknown animation or frame, not-supported when the frame has no
        drawable overlay for the shape, output-exists, protected-directory, invalid-destination, ACS reader codes), 64 usage error.

        Example:
          characterstudio export-mouth Panda-talk.acs --animation Speak --frame 0 --shape Wide2 --out speak-wide2.png
        """ + Ending;

    public const string VerifyCompiledHelp = """
        characterstudio verify-compiled <project-directory> --acs <file.acs> [--reloaded-project <directory>]

        Compares a compiled ACS with the editable project it was compiled from (and optionally a project reloaded from it) and prints
        JSON {acs, reloadedProject}, each with equal and the differences. Nothing is written.

        Exit codes: 0 equal, 2 different (the report is on stdout), 1 cannot read (not-found, ACS reader codes such as
        animation-limit), 64 usage error.

        Example:
          characterstudio verify-compiled PandaProject --acs Panda.acs
        """ + Ending;

    public const string CompileProjectHelp = """
        characterstudio compile-project <project-directory> --out <new-file.acs>

        Validates the editable project and compiles it to a NEW ACS 2.x file (written to a temporary file, read back by the ACS reader,
        then moved into place). Existing files are never replaced: there is no --overwrite. Prints JSON {output, sha256, bytes, images,
        sounds, animations, notices}.

        Exit codes: 0 compiled, 1 cannot compile (not-found, output-exists, protected-directory, invalid-destination, project and reader
        codes), 64 usage error (also when --out does not end with .acs), 130 cancelled.

        Example:
          characterstudio compile-project PandaProject --out PandaRebuilt.acs
        """ + Ending;

    public const string DecompileHelp = """
        characterstudio decompile <file.acs> --out <new-directory> [--allow-partial]

        Decompiles an ACS file into a NEW editable project folder (staged, then published). Prints JSON {project, sourceSha256, images,
        sounds, animations}; ACS 1.5 adds sourceFormat and the import report. A damaged ACS 1.5 file whose intact animations can be
        imported is refused with exit code 3 and the report {error: "legacy-partial", message, report} on stdout; rerun with
        --allow-partial to import the intact animations. Existing folders are never replaced.

        Exit codes: 0 decompiled, 3 partial ACS 1.5 import needs --allow-partial (nothing written), 1 cannot decompile (not-found,
        output-exists, protected-directory, invalid-destination, ACS reader codes), 64 usage error, 130 cancelled.

        Example:
          characterstudio decompile Panda.acs --out PandaProject
        """ + Ending;

    public const string ExportAcdHelp = """
        characterstudio export-acd <project-directory | file.acs> --out <new-directory> [--name <stem>] [--allow-partial]

        Exports Microsoft Agent Character Editor sources (<stem>.acd and the images and sounds it names) into a NEW folder. An ACS file
        is decompiled into a temporary project first (deleted afterwards). --name sets the file stem (default: the character's name).
        A damaged ACS 1.5 file is refused like decompile (exit code 3, report on stdout) unless --allow-partial is given.
        Prints JSON {source, result}.

        Exit codes: 0 exported, 3 partial ACS 1.5 import needs --allow-partial (nothing written), 1 cannot export (not-found,
        output-exists, protected-directory, invalid-destination, invalid-argument, ACS reader codes), 64 usage error, 130 cancelled.

        Example:
          characterstudio export-acd Panda.acs --out PandaAcd --name panda
        """ + Ending;

    public const string ProjectInspectHelp = """
        characterstudio project-inspect <project-directory>

        Opens an editable project and prints JSON {schemaVersion, sourceSha256, images, sounds, animations (names), warnings}.
        schemaVersion is the PROJECT format's schema version (agentstudio.project.json), not a version of this output.

        Exit codes: 0 inspected, 1 the project cannot be opened (not-found, project codes), 64 usage error.

        Example:
          characterstudio project-inspect PandaProject
        """ + Ending;

    public const string ProjectExportSpriteSheetHelp = """
        characterstudio project-export-sprite-sheet <project-directory> --animation <name> --out <file.png> [--columns <1-1024>] [--overwrite]

        Composes one animation of an editable project (without compiling it) into a PNG sprite sheet, --columns frames per row (default
        6). The output must end with .png and must not be inside the project folder or a protected directory; an existing PNG is
        replaced only with --overwrite (through a temporary file).

        Exit codes: 0 exported, 1 cannot read or write (not-found, output-exists, protected-directory, invalid-destination), 64 usage
        error.

        Example:
          characterstudio project-export-sprite-sheet PandaProject --animation Greet --out greet.png
        """ + Ending;

    public const string VerifyProjectHelp = """
        characterstudio verify-project <file.acs> --project <directory>

        Compares an ACS file with an editable project (typically one decompiled from it) and prints JSON {equal, differenceCount,
        differences, ...}. Nothing is written.

        Exit codes: 0 equal, 2 different (the report is on stdout), 1 cannot read (not-found, ACS reader codes such as animation-limit),
        64 usage error.

        Example:
          characterstudio verify-project Panda.acs --project PandaProject
        """ + Ending;

    public const string MouthAnchorsHelp = """
        characterstudio mouth-anchors <file.acs | project-directory>

        Read-only diagnostics of the stored mouth anchor words of every frame with mouth overlays, compared with the geometric center of
        the overlays' opaque pixels (an estimate; the meaning of the stored words is unverified). Prints JSON with totals and one
        measurement per frame. ACS 1.5 files store no mouth anchors (not-supported): decompile them and inspect the project.

        Exit codes: 0 measured, 1 cannot read (not-found, not-supported, ACS reader codes), 64 usage error.

        Example:
          characterstudio mouth-anchors Genie.acs
        """ + Ending;

    public static readonly CommandSpec[] Specs =
    [
        new("inspect", "inspect <file.acs>", InspectHelp, "ACS file", [], [], Inspect),
        new("scan", "scan <directory> --json <report.json> [--recursive] [--overwrite]", ScanHelp, "folder", ["--json", "--out"], ["--recursive", "--overwrite"], Scan),
        new("export-frames", "export-frames <file.acs> --animation <name> --out <directory> [--overwrite]", ExportFramesHelp, "ACS file",
            ["--animation", "--out"], ["--overwrite"], ExportFrames, Required: ["--animation", "--out"]),
        new("export-sprite-sheet", "export-sprite-sheet <file.acs> --animation <name> --out <file.png> [--columns 6] [--overwrite]", ExportSpriteSheetHelp, "ACS file",
            ["--animation", "--out", "--columns"], ["--overwrite"], ExportSpriteSheet, Required: ["--animation", "--out"]),
        new("export-mouth", "export-mouth <file.acs> --animation <name> --frame <index> --shape <Closed|Wide1-4|Medium|Narrow> --out <file.png> [--overwrite]", ExportMouthHelp, "ACS file",
            ["--animation", "--frame", "--shape", "--out"], ["--overwrite"], ExportMouth, Required: ["--animation", "--frame", "--shape", "--out"]),
        new("verify-compiled", "verify-compiled <project-directory> --acs <file.acs> [--reloaded-project <directory>]", VerifyCompiledHelp, "project folder",
            ["--acs", "--reloaded-project"], [], VerifyCompiled, Required: ["--acs"]),
        new("compile-project", "compile-project <project-directory> --out <new-file.acs>", CompileProjectHelp, "project folder", ["--out"], [], CompileProject, Required: ["--out"]),
        new("decompile", "decompile <file.acs> --out <new-directory> [--allow-partial]", DecompileHelp, "ACS file", ["--out"], ["--allow-partial"], Decompile, Required: ["--out"]),
        new("export-acd", "export-acd <project-directory | file.acs> --out <new-directory> [--name <stem>] [--allow-partial]", ExportAcdHelp, "project folder or ACS file",
            ["--out", "--name"], ["--allow-partial"], ExportAcd, Required: ["--out"]),
        new("project-inspect", "project-inspect <project-directory>", ProjectInspectHelp, "project folder", [], [], ProjectInspect),
        new("project-export-sprite-sheet", "project-export-sprite-sheet <project-directory> --animation <name> --out <file.png> [--columns 6] [--overwrite]",
            ProjectExportSpriteSheetHelp, "project folder", ["--animation", "--out", "--columns"], ["--overwrite"], ProjectExportSpriteSheet, Required: ["--animation", "--out"]),
        new("verify-project", "verify-project <file.acs> --project <directory>", VerifyProjectHelp, "ACS file", ["--project"], [], VerifyProject, Required: ["--project"]),
        new("mouth-anchors", "mouth-anchors <file.acs | project-directory>", MouthAnchorsHelp, "ACS file or project folder", [], [], MouthAnchors),
    ];

    // ───────────────────────── shared ─────────────────────────

    /// <summary>ACS 1.5 compound files are recognized by their signature; ACS 2.x keeps its reader.</summary>
    static bool IsLegacy(string path)
    {
        Span<byte> head = stackalloc byte[8];
        using var s = File.OpenRead(path);
        return s.ReadAtLeast(head, 8, throwOnEndOfStream: false) == 8 && CompoundFile.HasSignature(head);
    }

    static IAcsDocument OpenDocument(string path) => IsLegacy(path) ? Acs15Document.Open(path) : AcsDocument.Open(path);

    static int AnimationIndex(Character character, string name)
    {
        int index = Array.FindIndex(character.Animations, a => a.Name.Equals(name, StringComparison.Ordinal));
        return index >= 0 ? index : throw new CommandException(ErrorCodes.NotFound, $"The character has no animation \"{name}\" (names are case-sensitive).");
    }

    static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    /// <summary>The report of a damaged ACS 1.5 file that would be imported partially (exit code 3, stdout).</summary>
    static int PartialRefused(LegacyImportReport report)
    {
        CommandOutput.WriteAcsJson(new
        {
            error = "legacy-partial",
            message = $"{report.Unavailable.Count} damaged animation(s) would be omitted; rerun with --allow-partial to import the intact animations. Nothing was written.",
            report,
        });
        return ExitCodes.PartialImport;
    }

    static MouthShape Shape(string text)
    {
        foreach (string name in Enum.GetNames<MouthShape>())
            if (name.Equals(text, StringComparison.OrdinalIgnoreCase)) return Enum.Parse<MouthShape>(name);
        throw new UsageException($"Unknown --shape \"{text}\": use Closed, Wide1, Wide2, Wide3, Wide4, Medium or Narrow (case-insensitive).");
    }

    // ───────────────────────── read-only commands ─────────────────────────

    static int Inspect(CommandArguments a)
    {
        string path = Outputs.ExistingFile(a.Input, "ACS file");
        if (IsLegacy(path))
        {
            // ACS 1.5: the converted inspection model plus the raw legacy facts and the loading report (unavailable animations, findings, conventions).
            var legacy = Acs15Document.Open(path); var h = legacy.Header;
            CommandOutput.WriteAcsJson(new
            {
                format = "acs15", version = h.Version.ToString(),
                container = new { legacy.File.Container.MajorVersion, legacy.File.Container.SectorSize, rootClsid = legacy.File.Container.RootClsid, streams = legacy.File.Container.Streams.Select(s => new { s.Name, s.Length }) },
                header = new
                {
                    h.Id, h.Name, h.Description, h.ExtraDescription, h.Width, h.Height, h.TransparentIndex, h.Style, h.Tts,
                    balloon = h.Balloon == null ? null : new { h.Balloon.Lines, h.Balloon.CharactersPerLine, h.Balloon.Foreground, h.Balloon.Background, h.Balloon.Border, h.Balloon.FontName, h.Balloon.FontHeight, h.Balloon.FontWeight, tail = Convert.ToHexString(h.Balloon.Tail) },
                    paletteCount = h.Palette.Length, animations = h.Animations.Select(x => new { x.Name, x.StreamName, x.ReturnName, x.Checksum }), states = h.States,
                },
                isPartial = legacy.IsPartial, unavailable = legacy.Unavailable, findings = legacy.Findings, conventions = legacy.Conventions,
                character = legacy.Character,
            });
            return ExitCodes.Success;
        }
        CommandOutput.WriteAcsJson(AcsReader.ReadFile(path));
        return ExitCodes.Success;
    }

    static int ProjectInspect(CommandArguments a)
    {
        var p = ProjectDocument.Open(Outputs.ExistingFolder(a.Input, "project folder"));
        CommandOutput.WriteAcsJson(new
        {
            p.Model.SchemaVersion, p.Model.SourceSha256, images = p.Model.Images.Count, sounds = p.Model.Sounds.Count,
            animations = p.Model.Animations.Select(x => x.Name), warnings = p.Warnings,
        });
        return ExitCodes.Success;
    }

    static int VerifyCompiled(CommandArguments a)
    {
        var expected = ProjectDocument.Open(Outputs.ExistingFolder(a.Input, "project folder"));
        string acs = Outputs.ExistingFile(a.Required("--acs", "file.acs"), "--acs file");
        string? reloadedPath = a.Value("--reloaded-project") is { } r ? Outputs.ExistingFolder(r, "--reloaded-project folder") : null;
        var check = CompilationComparison.Compare(expected, acs);
        var reloaded = reloadedPath is null ? null : CompilationComparison.CompareProjects(expected, ProjectDocument.Open(reloadedPath));
        CommandOutput.WriteAcsJson(new { acs = check, reloadedProject = reloaded });
        return check.Equal && (reloaded?.Equal ?? true) ? ExitCodes.Success : ExitCodes.Invalid;
    }

    static int VerifyProject(CommandArguments a)
    {
        string acs = Outputs.ExistingFile(a.Input, "ACS file");
        string project = Outputs.ExistingFolder(a.Required("--project", "directory"), "--project folder");
        var result = ProjectComparison.Compare(acs, project);
        CommandOutput.WriteAcsJson(result);
        return result.Equal ? ExitCodes.Success : ExitCodes.Invalid;
    }

    static int MouthAnchors(CommandArguments a)
    {
        // Read-only mouth anchor inspection of an ACS file or an editable project (nothing is written).
        string input = Path.GetFullPath(a.Input);
        bool project = Directory.Exists(input);
        Character character; IFrameCanvasSource renderer; Func<uint, (int, int)?> size;
        if (project) { var p = ProjectDocument.Open(input); character = p.ToPlaybackCharacter(); renderer = new ProjectCanvasRenderer(p); size = i => i < p.Model.Images.Count ? (p.Model.Images[(int)i].Width, p.Model.Images[(int)i].Height) : null; }
        else
        {
            input = Outputs.ExistingFile(a.Input, "ACS file or project folder");
            if (IsLegacy(input)) throw new CommandException(ErrorCodes.NotSupported, "ACS 1.5 files store no mouth anchors; decompile the file and inspect the project (its synthesized records use 0,0).");
            var d = AcsDocument.Open(input); character = d.Character; renderer = new AcsCanvasRenderer(d);
            size = i => { try { var x = d.DecodeIndexedImage(i); return (x.Width, x.Height); } catch (AcsFormatException) { return null; } };
        }
        var targets = character.Animations.SelectMany((x, i) => Enumerable.Range(0, x.Frames.Length).Where(f => x.Frames[f].MouthOverlayBytes.Length > 0).Select(f => (i, f)));
        var frames = MouthAnchorDiagnostics.Measure(character, targets, size, (x, f, s) => MouthAnchorDiagnostics.OpaqueBounds(renderer, x, f, s));
        var stored = frames.Where(m => !m.Zero).ToArray();
        CommandOutput.WriteAcsJson(new
        {
            scope = "stored mouth anchor words vs the geometric center of the union of the overlays' opaque pixels (estimate, not the correct anchor; meaning unverified); read-only",
            frames = frames.Count, zero = frames.Count(m => m.Zero), stored = stored.Length, consistentAcrossShapes = stored.Count(m => m.Consistent), inside = stored.Count(m => m.Inside),
            within1px = stored.Count(m => Math.Abs(m.DeltaX) <= 1 && Math.Abs(m.DeltaY) <= 1), within3px = stored.Count(m => Math.Abs(m.DeltaX) <= 3 && Math.Abs(m.DeltaY) <= 3),
            maxAbsDelta = stored.Length == 0 ? 0 : stored.Max(m => Math.Max(Math.Abs(m.DeltaX), Math.Abs(m.DeltaY))),
            measurements = frames.Select(m => new { m.AnimationName, m.Frame, stored = new[] { m.Stored.X, m.Stored.Y }, center = new[] { m.CenterX, m.CenterY }, rectangle = m.MouthRectangle, imageRectangle = m.ImageRectangle, m.Consistent, m.Zero, m.Inside, m.DeltaX, m.DeltaY, shapes = m.Records.Count }),
        });
        return ExitCodes.Success;
    }

    // ───────────────────────── scan ─────────────────────────

    static int Scan(CommandArguments a)
    {
        if (a.Value("--json") is not null && a.Value("--out") is not null) throw new UsageException("Give the report path once: --json <report.json> or --out <report.json>.");
        string report = a.Value("--json") ?? a.Value("--out") ?? throw new UsageException("scan requires --json <report.json> (the report file; --out is the same option).");
        bool overwrite = a.Has("--overwrite");
        string root = Outputs.ExistingFolder(a.Input, "folder");
        string output = Outputs.Destination(report, a.Value("--json") is null ? "--out" : "--json", inputFolders: [root]);
        Outputs.CheckFile(output, overwrite);
        using var cancel = new ConsoleCancellation();
        var rows = new List<object>(); int passed = 0, failed = 0, unsupported = 0;
        foreach (string path in Directory.EnumerateFiles(root, "*", a.Has("--recursive") ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                     .Where(p => Path.GetExtension(p).Equals(".acs", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
        {
            cancel.Token.ThrowIfCancellationRequested();
            string? hash = null, signature = null, candidate = null, reason = null; string outcome;
            int? animationCount = null, frameCount = null; ushort? major = null, minor = null; string[] warnings = [];
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    hash = Convert.ToHexString(SHA256.HashData(stream)); stream.Position = 0;
                    byte[] header = new byte[Math.Min(8, (int)Math.Min(stream.Length, 8))]; stream.ReadExactly(header);
                    signature = Convert.ToHexString(header);
                    candidate = signature.StartsWith("C3ABCDAB") ? "ACS2-candidate" : signature.StartsWith("C1ABCDAB") || signature.StartsWith("D0CF11E0") ? "legacy-candidate" : "unknown";
                }
                if (signature!.StartsWith("D0CF11E0"))
                {
                    // ACS 1.5: parsed by the legacy reader; damaged animations are listed as warnings (the file still parses).
                    var legacy = Acs15Document.Open(path); major = legacy.Header.Version.Major; minor = legacy.Header.Version.Minor;
                    animationCount = legacy.Character.Animations.Length; frameCount = legacy.Character.Animations.Sum(x => x.Frames.Length);
                    warnings = legacy.Unavailable.Select(u => $"Animation '{u.Name}' unavailable ({u.Category}/{u.Kind}): {u.Message}").Concat(legacy.Findings).ToArray();
                }
                else
                {
                    var c = AcsReader.ReadFile(path); major = c.Major; minor = c.Minor;
                    animationCount = c.Animations.Length; frameCount = c.Animations.Sum(x => x.Frames.Length); warnings = c.Warnings;
                }
                outcome = "parsed"; passed++;
            }
            catch (AcsFormatException ex) { outcome = ex.Code.StartsWith("unsupported") ? "unsupported" : "failed"; reason = ex.Code + ": " + ex.Message; if (outcome == "unsupported") unsupported++; else failed++; }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                outcome = "failed"; reason = Commands.ErrorCode(ex) + ": " + ex.Message; failed++;
            }
            rows.Add(new
            {
                path = Path.GetRelativePath(root, path), size = new FileInfo(path).Length, sha256 = hash, signature, candidateVersion = candidate,
                major, minor, outcome, reason, warnings, animationCount, frameCount,
                scope = "metadata,palette,states,animation-frames,asset-locators; image/audio payloads not decoded",
                parsed = outcome == "parsed",
            });
        }
        byte[] json = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 2, total = rows.Count, parsed = passed, unsupported, failed, files = rows }, CommandOutput.AcsJson);
        Outputs.WriteFile(output, overwrite, s => s.Write(json), cancel.Token);
        Console.WriteLine($"total={rows.Count} parsed={passed} unsupported={unsupported} failed={failed}");
        return failed > 0 ? ExitCodes.Invalid : ExitCodes.Success;
    }

    // ───────────────────────── exports ─────────────────────────

    static readonly Regex FrameFile = new(@"^frame-\d{4,}\.png$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    static bool FramesOwn(string name) => FrameFile.IsMatch(name) || name.Equals("contact-sheet.png", StringComparison.OrdinalIgnoreCase) || name.Equals("frames.json", StringComparison.OrdinalIgnoreCase);

    static int ExportFrames(CommandArguments a)
    {
        string source = Outputs.ExistingFile(a.Input, "ACS file");
        string name = a.Required("--animation", "name");
        bool overwrite = a.Has("--overwrite");
        string output = Outputs.Destination(a.Required("--out", "directory"), "--out", inputFiles: [source]);
        FolderExport.Check(output, overwrite, FramesOwn, [source]);
        using var cancel = new ConsoleCancellation();
        string before = Sha256(source);
        var document = OpenDocument(source);
        var animation = document.DecodeAnimation(AnimationIndex(document.Character, name), cancel.Token);
        using var export = FolderExport.Begin(output, overwrite, FramesOwn, "frames.json", [source]);
        var rows = new List<object>();
        for (int i = 0; i < animation.Frames.Count; i++)
        {
            cancel.Token.ThrowIfCancellationRequested();
            var bitmap = animation.Frames[i]; byte[] pixels = bitmap.ToArray(); int opaque = 0, minX = bitmap.Width, minY = bitmap.Height, maxX = -1, maxY = -1;
            for (int y = 0; y < bitmap.Height; y++) for (int x = 0; x < bitmap.Width; x++) if (pixels[(y * bitmap.Width + x) * 4 + 3] != 0) { opaque++; minX = Math.Min(minX, x); minY = Math.Min(minY, y); maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y); }
            string filename = $"frame-{i:D4}.png";
            using (var stream = new FileStream(export.StagedPath(filename), FileMode.CreateNew, FileAccess.Write, FileShare.None)) PngWriter.Write(stream, bitmap);
            rows.Add(new { index = i, filename, durationMs = animation.DurationsMs[i], width = bitmap.Width, height = bitmap.Height, sha256 = Convert.ToHexString(SHA256.HashData(pixels)), opaque, bounds = new[] { minX, minY, maxX, maxY } });
        }
        int count = Math.Min(12, animation.Frames.Count), columns = Math.Min(4, count);
        if (count > 0)
        {
            var samples = Enumerable.Range(0, count).Select(i => animation.Frames[(int)((long)i * (animation.Frames.Count - 1) / Math.Max(1, count - 1))]).ToArray();
            var sheet = SpriteSheet.Create(samples, columns, new(MaxBytes: 16 * 1024 * 1024));
            using var stream = new FileStream(export.StagedPath("contact-sheet.png"), FileMode.CreateNew, FileAccess.Write, FileShare.None); PngWriter.Write(stream, sheet);
        }
        string after = Sha256(source);
        File.WriteAllText(export.StagedPath("frames.json"), System.Text.Json.JsonSerializer.Serialize(new
        {
            schemaVersion = 1, source = document.Source, sourceSha256Before = before, sourceSha256After = after, sourceUnchanged = before == after, animation = animation.Name,
            scope = "color-key sequential preview; auxiliary regions not applied; no branches/returns/audio/mouth", warnings = animation.Warnings, frames = rows,
        }, CommandOutput.AcsJson));
        export.Publish(cancel.Token);
        Console.WriteLine($"Exported {rows.Count} frames of {name}; source unchanged={before == after}; {output}");
        return before == after ? ExitCodes.Success : ExitCodes.Invalid;
    }

    static int ExportSpriteSheet(CommandArguments a)
    {
        string name = a.Required("--animation", "name");
        int columns = a.Integer("--columns", 1, 1024) ?? 6;
        bool overwrite = a.Has("--overwrite");
        Outputs.RequireExtension(a.Required("--out", "file.png"), "--out", ".png");
        string source = Outputs.ExistingFile(a.Input, "ACS file");
        string output = Outputs.Destination(a.Required("--out", "file.png"), "--out", ".png", inputFiles: [source]);
        Outputs.CheckFile(output, overwrite);
        using var cancel = new ConsoleCancellation();
        var doc = OpenDocument(source);
        var animation = doc.DecodeAnimation(AnimationIndex(doc.Character, name), cancel.Token);
        var sheet = SpriteSheet.Create(animation.Frames, columns);
        Outputs.WriteFile(output, overwrite, s => PngWriter.Write(s, sheet), cancel.Token);
        Console.WriteLine($"Exported {animation.Frames.Count} frames of {name}: {sheet.Width}x{sheet.Height}; {output}");
        return ExitCodes.Success;
    }

    static int ExportMouth(CommandArguments a)
    {
        string name = a.Required("--animation", "name");
        int frame = a.Integer("--frame", 0, int.MaxValue) ?? throw new UsageException("--frame <index> is required.");
        var shape = Shape(a.Required("--shape", "shape"));
        bool overwrite = a.Has("--overwrite");
        Outputs.RequireExtension(a.Required("--out", "file.png"), "--out", ".png");
        string source = Outputs.ExistingFile(a.Input, "ACS file");
        string output = Outputs.Destination(a.Required("--out", "file.png"), "--out", ".png", inputFiles: [source]);
        Outputs.CheckFile(output, overwrite);
        var doc = OpenDocument(source);
        int index = AnimationIndex(doc.Character, name);
        int frames = doc.Character.Animations[index].Frames.Length;
        if (frame >= frames) throw new CommandException(ErrorCodes.NotFound, $"Animation \"{name}\" has {frames} frame(s); --frame {frame} does not exist.");
        using var cancel = new ConsoleCancellation();
        var result = doc.DecodeMouthFrame(index, frame, shape, cancel.Token);
        Outputs.WriteFile(output, overwrite, s => PngWriter.Write(s, result.Bitmap), cancel.Token);
        CommandOutput.WriteAcsJson(new { animation = name, frame, shape = shape.ToString(), output, warnings = result.Warnings });
        return ExitCodes.Success;
    }

    static int ProjectExportSpriteSheet(CommandArguments a)
    {
        string name = a.Required("--animation", "name");
        int columns = a.Integer("--columns", 1, 1024) ?? 6;
        bool overwrite = a.Has("--overwrite");
        Outputs.RequireExtension(a.Required("--out", "file.png"), "--out", ".png");
        string folder = Outputs.ExistingFolder(a.Input, "project folder");
        string output = Outputs.Destination(a.Required("--out", "file.png"), "--out", ".png", inputFolders: [folder]);
        Outputs.CheckFile(output, overwrite);
        using var cancel = new ConsoleCancellation();
        var p = ProjectDocument.Open(folder, cancellation: cancel.Token);
        int index = p.Model.Animations.FindIndex(x => x.Name == name);
        if (index < 0) throw new CommandException(ErrorCodes.NotFound, $"The project has no animation \"{name}\" (names are case-sensitive).");
        var decoded = p.DecodeAnimation(index);
        var bitmap = SpriteSheet.Create(decoded.Frames, columns);
        Outputs.WriteFile(output, overwrite, s => PngWriter.Write(s, bitmap), cancel.Token);
        Console.WriteLine($"Exported {decoded.Frames.Count} project frames without ACS access.");
        return ExitCodes.Success;
    }

    // ───────────────────────── project producers (new outputs only) ─────────────────────────

    static int CompileProject(CommandArguments a)
    {
        Outputs.RequireExtension(a.Required("--out", "new-file.acs"), "--out", ".acs");
        string folder = Outputs.ExistingFolder(a.Input, "project folder");
        string output = Outputs.Destination(a.Required("--out", "new-file.acs"), "--out", ".acs", inputFolders: [folder]);
        Outputs.MustNotExist(output);
        using var cancel = new ConsoleCancellation();
        var project = ProjectDocument.Open(folder, cancellation: cancel.Token);
        var result = AcsCompiler.Compile(project, output, cancel.Token);
        CommandOutput.WriteAcsJson(result);
        return ExitCodes.Success;
    }

    static int Decompile(CommandArguments a)
    {
        string input = Outputs.ExistingFile(a.Input, "ACS file");
        string output = Outputs.Destination(a.Required("--out", "new-directory"), "--out", inputFiles: [input]);
        Outputs.MustNotExist(output);
        using var cancel = new ConsoleCancellation();
        if (IsLegacy(input))
        {
            // Partial ACS 1.5 characters are imported only with --allow-partial; without it the report is printed and exit code 3 is returned.
            var report = LegacyImport.Inspect(input, cancel.Token);
            if (report.IsPartial && !a.Has("--allow-partial")) return PartialRefused(report);
            var (legacyModel, legacyReport) = LegacyImport.Decompile(input, output, new(AllowPartial: report.IsPartial), cancel.Token);
            CommandOutput.WriteAcsJson(new { project = output, legacyModel.SourceSha256, legacyModel.SourceFormat, images = legacyModel.Images.Count, sounds = legacyModel.Sounds.Count, animations = legacyModel.Animations.Count, report = legacyReport });
            return ExitCodes.Success;
        }
        var model = ProjectStore.Decompile(input, output, cancel.Token);
        CommandOutput.WriteAcsJson(new { project = output, model.SourceSha256, images = model.Images.Count, sounds = model.Sounds.Count, animations = model.Animations.Count });
        return ExitCodes.Success;
    }

    static int ExportAcd(CommandArguments a)
    {
        // A project directory is exported directly; an ACS file is decompiled into a temporary project first (deleted afterwards).
        string input = Path.GetFullPath(a.Input);
        bool isProject = Directory.Exists(input);
        if (!isProject) input = Outputs.ExistingFile(a.Input, "project folder or ACS file");
        string output = Outputs.Destination(a.Required("--out", "new-directory"), "--out", inputFiles: isProject ? null : [input], inputFolders: isProject ? [input] : null);
        Outputs.MustNotExist(output);
        using var cancel = new ConsoleCancellation();
        string? temporary = null;
        try
        {
            string projectDirectory = input;
            if (!isProject)
            {
                if (IsLegacy(input))
                {
                    var report = LegacyImport.Inspect(input, cancel.Token);
                    if (report.IsPartial && !a.Has("--allow-partial")) return PartialRefused(report);
                    temporary = Path.Combine(Path.GetTempPath(), "agentstudio-acd-source-" + Guid.NewGuid().ToString("N"));
                    LegacyImport.Decompile(input, temporary, new(AllowPartial: report.IsPartial), cancel.Token);
                }
                else
                {
                    temporary = Path.Combine(Path.GetTempPath(), "agentstudio-acd-source-" + Guid.NewGuid().ToString("N"));
                    ProjectStore.Decompile(input, temporary, cancel.Token);
                }
                projectDirectory = temporary;
            }
            var project = ProjectDocument.Open(projectDirectory, cancellation: cancel.Token);
            var result = AcdExporter.Export(project, output, new(a.Value("--name")), temporary == null ? projectDirectory : null, cancel.Token);
            CommandOutput.WriteAcsJson(new { source = input, result });
            return ExitCodes.Success;
        }
        finally { if (temporary != null && Directory.Exists(temporary)) Directory.Delete(temporary, true); }
    }
}
