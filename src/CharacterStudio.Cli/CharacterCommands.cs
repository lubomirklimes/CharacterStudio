using System.Text.Json;

namespace CharacterStudio.Cli;

/// <summary>
/// The CharacterScript and CharacterPack commands. Each takes its options anywhere after the command name, prints text or, with
/// <c>--json</c>, one JSON document on stdout (schemaVersion 1), and writes errors as JSON on stderr. Exit codes: 0 success, 1 operational
/// failure, 2 invalid script or package, 64 usage error, 130 cancelled (<see cref="ExitCodes"/>).
/// </summary>
static class CharacterCommands
{
    static readonly Dictionary<string, (Func<string[], int> Run, string Help)> Commands = new(StringComparer.Ordinal)
    {
        ["script-validate"] = (ScriptCommands.Validate, ScriptCommands.ValidateHelp),
        ["script-inspect"] = (ScriptCommands.Inspect, ScriptCommands.InspectHelp),
        ["pack-create"] = (PackCommands.Create, PackCommands.CreateHelp),
        ["pack-inspect"] = (PackCommands.Inspect, PackCommands.InspectHelp),
        ["pack-validate"] = (PackCommands.Validate, PackCommands.ValidateHelp),
        ["pack-extract"] = (PackCommands.Extract, PackCommands.ExtractHelp),
    };

    public static string? Find(string name) => Commands.ContainsKey(name) ? name : null;

    public const string Usage = "CharacterScript and CharacterPack (each accepts --help and --json; exit codes 0 success, 1 operational failure, 2 invalid script or package, 64 usage error): "
        + "script-validate <file.charscript | file.charpack> [--package <file.charpack>] [--script <id>] [--language <tag>] [--interface <file.json>]... | "
        + "script-inspect <file.charscript | file.charpack> [same options] | "
        + "pack-create <characterpack.json | folder> --out <file.charpack> [--overwrite] | "
        + "pack-inspect <file.charpack> | "
        + "pack-validate <file.charpack> [--level structure|content|deep] [--interface <file.json>]... | "
        + "pack-extract <file.charpack> --out <new-folder>";

    public static int Run(string name, string[] args)
    {
        CommandOutput.UseUtf8();
        try { return Commands[name].Run(args); }
        catch (UsageException ex)
        {
            CommandOutput.WriteError("usage", ex.Message);
            Console.Error.WriteLine(Commands[name].Help);
            return ExitCodes.Usage;
        }
        catch (OperationCanceledException) { CommandOutput.WriteError("cancelled", "Operation cancelled; nothing was left behind."); return ExitCodes.Cancelled; }
        catch (CommandException ex) { CommandOutput.WriteError(ex.Code, ex.Message); return ExitCodes.Failure; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or JsonException or NotSupportedException)
        {
            string code = ex switch
            {
                FileNotFoundException or DirectoryNotFoundException => "not-found",
                UnauthorizedAccessException => "access-denied",
                ArgumentException => "invalid-argument",
                JsonException => "invalid-json",
                _ => "io-error",
            };
            CommandOutput.WriteError(code, ex.Message);
            return ExitCodes.Failure;
        }
    }
}
