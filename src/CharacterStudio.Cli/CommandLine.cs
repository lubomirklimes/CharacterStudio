using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CharacterStudio.Cli;

/// <summary>Exit codes of the script-* and pack-* commands (the ACS commands keep theirs; 0, 1 and 130 mean the same everywhere).</summary>
static class ExitCodes
{
    /// <summary>The command succeeded; a validated script or package has no errors.</summary>
    public const int Success = 0;
    /// <summary>Operational failure: a file cannot be read or written, a destination exists or is protected (error JSON on stderr).</summary>
    public const int Failure = 1;
    /// <summary>The input is invalid: validation found errors or a package or script was refused (the report is on stdout).</summary>
    public const int Invalid = 2;
    /// <summary>The command line is wrong: unknown option, missing argument (error JSON on stderr).</summary>
    public const int Usage = 64;
    public const int Cancelled = 130;
}

/// <summary>A command-line mistake: reported on stderr with exit code 64.</summary>
sealed class UsageException(string message) : Exception(message);

/// <summary>An operational failure with a stable error code (exit code 1): <c>output-exists</c>, <c>destination-not-empty</c>,
/// <c>protected-directory</c>, <c>not-found</c>, <c>io-error</c>.</summary>
sealed class CommandException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// The options of one command: positional arguments, <c>--name value</c> options (repeatable ones collect every value) and flags. Options
/// may appear anywhere after the command name; <c>--</c> ends option parsing. Unknown options are usage errors.
/// </summary>
sealed class CommandArguments
{
    readonly Dictionary<string, List<string>> values = new(StringComparer.Ordinal);
    readonly HashSet<string> flags = new(StringComparer.Ordinal);
    public List<string> Positional { get; } = [];

    public static CommandArguments Parse(string[] args, IReadOnlyCollection<string> valueOptions, IReadOnlyCollection<string> flagOptions)
    {
        var result = new CommandArguments();
        bool literal = false;
        for (int i = 1; i < args.Length; i++)
        {
            string a = args[i];
            if (!literal && a == "--") { literal = true; continue; }
            if (literal || !a.StartsWith("--", StringComparison.Ordinal) || a.Length == 2) { result.Positional.Add(a); continue; }
            if (flagOptions.Contains(a)) { result.flags.Add(a); continue; }
            if (!valueOptions.Contains(a)) throw new UsageException($"Unknown option {a} for {args[0]}. Run: characterstudio {args[0]} --help");
            if (i + 1 >= args.Length) throw new UsageException($"{a} needs a value.");
            if (!result.values.TryGetValue(a, out var list)) result.values[a] = list = [];
            list.Add(args[++i]);
        }
        return result;
    }

    public bool Has(string flag) => flags.Contains(flag);
    public IReadOnlyList<string> All(string option) => values.TryGetValue(option, out var list) ? list : [];
    public string? Value(string option)
    {
        var all = All(option);
        if (all.Count > 1) throw new UsageException($"{option} is given more than once.");
        return all.Count == 1 ? all[0] : null;
    }
    public string Required(string option, string what) => Value(option) ?? throw new UsageException($"{option} <{what}> is required.");

    /// <summary>The single positional argument (the input file).</summary>
    public string Input(string what)
    {
        if (Positional.Count == 0) throw new UsageException($"The {what} is missing.");
        if (Positional.Count > 1) throw new UsageException($"Unexpected argument \"{Positional[1]}\".");
        return Positional[0];
    }
}

/// <summary>Output of the script-* and pack-* commands: one JSON document on stdout with <c>--json</c>, otherwise text; errors always as
/// JSON on stderr (the convention of every command).</summary>
static class CommandOutput
{
    /// <summary>camelCase members, enums as camelCase strings, indented, UTF-8 without escaping non-ASCII text. Members are never omitted
    /// (absent values are null), so the keys of a document are stable.</summary>
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) },
    };

    /// <summary>The schema version of every script-* and pack-* JSON document.</summary>
    public const int SchemaVersion = 1;

    public static void UseUtf8()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
    }

    public static void WriteJson(object document) => Console.Out.WriteLine(JsonSerializer.Serialize(document, Json));

    public static void WriteError(string error, string message) => Console.Error.WriteLine(JsonSerializer.Serialize(new { error, message }, Json));
}
