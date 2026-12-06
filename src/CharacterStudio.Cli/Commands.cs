using System.Reflection;
using System.Text.Json;
using CharacterRuntime.Acs;
using CharacterStudio.Imaging;

namespace CharacterStudio.Cli;

/// <summary>
/// The 19 commands and the one dispatcher they share: argument parsing (<see cref="CommandArguments"/>), help (<c>--help</c> on stdout,
/// exit code 0), error JSON on stderr with stable codes (<see cref="ErrorCodes"/>) and exit codes (<see cref="ExitCodes"/>).
/// </summary>
static class Commands
{
    static readonly CommandSpec[] All = [.. AcsCommands.Specs, .. ScriptCommands.Specs, .. PackCommands.Specs];

    static CommandSpec? Find(string name) => All.FirstOrDefault(c => c.Name == name);

    static string Version => typeof(Commands).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "unknown";

    static string Synopses(IEnumerable<CommandSpec> specs) => string.Join(Environment.NewLine, specs.Select(s => "  " + s.Synopsis));

    static string CommandList => $"""
        ACS and project commands (JSON or a summary line on stdout; ACS 1.5 compound files are recognized by inspect, scan, decompile,
        export-acd, export-frames, export-sprite-sheet, export-mouth and verify-project):
        {Synopses(AcsCommands.Specs)}

        CharacterScript and CharacterPack commands (text, or one JSON document with --json, schemaVersion 1):
        {Synopses(ScriptCommands.Specs.Concat(PackCommands.Specs))}
        """;

    public static string GlobalHelp => $"""
        characterstudio {Version} - CharacterStudio command-line tool

        Usage:
          characterstudio <command> <input> [options]
          characterstudio <command> --help        help for one command (stdout, exit code 0)
          characterstudio --help | --version

        {CommandList}

        Options may appear in any order after the command name; "--" ends the options (for an input that starts with "-").
        Unknown options, options of another command, missing or repeated options, invalid values and extra arguments are usage
        errors. In scan, --json <report.json> names the report file (elsewhere --json is a switch for JSON output).

        Exit codes:
          0    success (valid, equal)
          1    operational failure: error JSON on stderr, nothing on stdout
          2    invalid content or failed verification: the report is on stdout (invalid script or package, verification
               mismatch, scan with failed files, source changed during export-frames)
          3    a damaged ACS 1.5 file would be imported partially (decompile, export-acd): report on stdout, nothing written;
               rerun with --allow-partial
          64   usage error: error JSON on stderr
          130  cancelled (Ctrl+C): staged output removed, nothing published

        Errors (stderr): {"{"}"error": <code>, "message": <text>{"}"} with code usage, not-found, access-denied, output-exists,
        destination-not-empty, protected-directory, invalid-destination, invalid-argument, invalid-json, not-supported, io-error,
        cancelled or internal-error, or the ACS reader's own code (such as signature or animation-limit).

        Outputs: an existing file is replaced only with --overwrite (export-sprite-sheet, export-mouth, project-export-sprite-sheet,
        scan, pack-create), always through a temporary file. export-frames uses a new or empty folder; with --overwrite it replaces
        only its own files in a folder that is not empty. compile-project, decompile and export-acd need a new path; pack-extract a
        new or empty folder. Nothing is written into protected directories (AGENTSTUDIO_PROTECTED_ROOTS, AGENTSTUDIO_CORPUS, the
        editor's Settings), through links or junctions, or onto an input.
        """;

    static bool IsHelp(string a) => a is "--help" or "-h";

    public static int Run(string[] args)
    {
        if (ProtectedLocations.SettingsError is { } settingsError)
            Console.Error.WriteLine("Warning: " + settingsError + " Only folders from environment variables are protected.");
        if (args.Length == 0)
        {
            CommandOutput.WriteError(ErrorCodes.Usage, "No command given.");
            Console.Error.WriteLine(GlobalHelp);
            return ExitCodes.Usage;
        }
        if (IsHelp(args[0]) || args[0] == "help")
        {
            if (args.Length == 1) { Console.Out.WriteLine(GlobalHelp); return ExitCodes.Success; }
            if (args.Length == 2 && Find(args[1]) is { } topic) { Console.Out.WriteLine(topic.Help); return ExitCodes.Success; }
            return UnknownCommand(string.Join(' ', args.Skip(1)));
        }
        if (args[0] == "--version")
        {
            if (args.Length > 1) return UnknownCommand(string.Join(' ', args));
            Console.Out.WriteLine(Version);
            return ExitCodes.Success;
        }
        if (Find(args[0]) is not { } spec) return UnknownCommand(args[0]);
        if (spec.Utf8) CommandOutput.UseUtf8();
        // --help (or -h) anywhere before "--" shows the command's help, whatever else is on the line
        if (args.Skip(1).TakeWhile(a => a != "--").Any(IsHelp)) { Console.Out.WriteLine(spec.Help); return ExitCodes.Success; }
        return Execute(spec, args);
    }

    static int UnknownCommand(string name)
    {
        CommandOutput.WriteError(ErrorCodes.Usage, $"Unknown command \"{name}\". Run: characterstudio --help");
        Console.Error.WriteLine(CommandList);
        return ExitCodes.Usage;
    }

    static int Execute(CommandSpec spec, string[] args)
    {
        try
        {
            return spec.Run(CommandArguments.Parse(spec, args));
        }
        catch (UsageException ex)
        {
            CommandOutput.WriteError(ErrorCodes.Usage, ex.Message);
            Console.Error.WriteLine($"Usage: characterstudio {spec.Synopsis}{Environment.NewLine}Run: characterstudio {spec.Name} --help");
            return ExitCodes.Usage;
        }
        catch (OperationCanceledException)
        {
            CommandOutput.WriteError(ErrorCodes.Cancelled, "Operation cancelled; staged output was removed and nothing was published.");
            return ExitCodes.Cancelled;
        }
        catch (Exception ex)
        {
            CommandOutput.WriteError(ErrorCode(ex), ex.Message);
            return ExitCodes.Failure;
        }
    }

    /// <summary>The stable error code of an exception (never a .NET type name).</summary>
    public static string ErrorCode(Exception ex) => ex switch
    {
        CommandException c => c.Code,
        AcsFormatException f => f.Code,
        FileNotFoundException or DirectoryNotFoundException => ErrorCodes.NotFound,
        UnauthorizedAccessException => ErrorCodes.AccessDenied,
        JsonException => ErrorCodes.InvalidJson,
        IOException or InvalidDataException => ErrorCodes.IoError,
        ArgumentException or FormatException or OverflowException => ErrorCodes.InvalidArgument,
        NotSupportedException => ErrorCodes.NotSupported,
        _ => ErrorCodes.InternalError,
    };
}
