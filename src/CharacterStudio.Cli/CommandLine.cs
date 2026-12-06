using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CharacterStudio.Cli;

/// <summary>The exit codes of every command (one contract for all 19 commands).</summary>
static class ExitCodes
{
    /// <summary>The command succeeded: the input is valid, the comparison found no difference.</summary>
    public const int Success = 0;
    /// <summary>Operational failure: an input cannot be read, an output exists or is protected, an ACS file cannot be read
    /// (error JSON on stderr, nothing on stdout).</summary>
    public const int Failure = 1;
    /// <summary>Invalid content or failed verification: the report is on stdout (an invalid script or package, a verification
    /// mismatch, a scan with failed files, a source that changed during export-frames).</summary>
    public const int Invalid = 2;
    /// <summary>A damaged ACS 1.5 file would be imported partially: the report is on stdout, nothing is written; rerun with --allow-partial.</summary>
    public const int PartialImport = 3;
    /// <summary>The command line is wrong (error JSON on stderr).</summary>
    public const int Usage = 64;
    /// <summary>Cancelled with Ctrl+C; staged output is removed.</summary>
    public const int Cancelled = 130;
}

/// <summary>The stable error codes of the <c>error</c> member of the error JSON on stderr. ACS reader errors keep the reader's own code
/// (<c>AcsFormatException.Code</c>, such as <c>signature</c> or <c>animation-limit</c>). .NET exception type names are never reported.</summary>
static class ErrorCodes
{
    public const string Usage = "usage";
    public const string NotFound = "not-found";
    public const string AccessDenied = "access-denied";
    public const string OutputExists = "output-exists";
    public const string DestinationNotEmpty = "destination-not-empty";
    public const string ProtectedDirectory = "protected-directory";
    public const string InvalidDestination = "invalid-destination";
    public const string InvalidArgument = "invalid-argument";
    public const string InvalidJson = "invalid-json";
    public const string NotSupported = "not-supported";
    public const string IoError = "io-error";
    public const string Cancelled = "cancelled";
    public const string InternalError = "internal-error";
}

/// <summary>A command-line mistake: reported on stderr with exit code 64.</summary>
sealed class UsageException(string message) : Exception(message);

/// <summary>An operational failure with a stable error code (<see cref="ErrorCodes"/>), exit code 1.</summary>
sealed class CommandException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// One command: its name, the synopsis shown by the global help, its own help, the options it accepts and what it runs. Every command
/// takes exactly one positional input.
/// </summary>
/// <param name="Values">Options that take a value (<c>--name value</c>), each at most once unless listed in <paramref name="Repeatable"/>.</param>
/// <param name="Flags">Options without a value, each at most once.</param>
/// <param name="Input">What the positional argument is, for error messages.</param>
/// <param name="Required">Value options that must be given (checked while parsing, before any file is touched).</param>
/// <param name="Utf8">Text and JSON are written as UTF-8 without escaping (script-* and pack-*); the ACS commands keep the default
/// console encoding and ASCII-escaped JSON.</param>
sealed record CommandSpec(string Name, string Synopsis, string Help, string Input, string[] Values, string[] Flags, Func<CommandArguments, int> Run,
    string[]? Repeatable = null, bool Utf8 = false, string[]? Required = null);

/// <summary>
/// The parsed command line of one command. Rules (the same for every command): options may appear anywhere after the command name;
/// <c>--</c> ends option parsing (a later argument is positional even when it starts with <c>-</c>); an unknown option, an option of
/// another command, a missing value, a value that looks like an option (starts with <c>--</c>), a repeated option (except repeatable
/// ones such as <c>--interface</c>), a missing required option, a missing input and an extra positional argument are usage errors. <c>--help</c> and <c>-h</c> are
/// handled before parsing.
/// </summary>
sealed class CommandArguments
{
    readonly Dictionary<string, List<string>> values = new(StringComparer.Ordinal);
    readonly HashSet<string> flags = new(StringComparer.Ordinal);
    public required CommandSpec Spec { get; init; }
    /// <summary>The single positional argument.</summary>
    public required string Input { get; init; }

    public static CommandArguments Parse(CommandSpec spec, string[] args)
    {
        var positional = new List<string>();
        var parsed = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var set = new HashSet<string>(StringComparer.Ordinal);
        bool literal = false;
        for (int i = 1; i < args.Length; i++)
        {
            string a = args[i];
            if (!literal && a == "--") { literal = true; continue; }
            if (literal || !a.StartsWith('-') || a.Length == 1) { positional.Add(a); continue; }
            if (spec.Flags.Contains(a, StringComparer.Ordinal))
            {
                if (!set.Add(a)) throw new UsageException($"{a} is given more than once.");
                continue;
            }
            if (!spec.Values.Contains(a, StringComparer.Ordinal))
                throw new UsageException($"Unknown option {a} for {spec.Name}. Run: characterstudio {spec.Name} --help");
            if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                throw new UsageException($"{a} needs a value.");
            if (!parsed.TryGetValue(a, out var list)) parsed[a] = list = [];
            else if (!(spec.Repeatable?.Contains(a, StringComparer.Ordinal) ?? false)) throw new UsageException($"{a} is given more than once.");
            list.Add(args[++i]);
        }
        if (positional.Count == 0) throw new UsageException($"The {spec.Input} is missing.");
        if (positional.Count > 1) throw new UsageException($"Unexpected argument \"{positional[1]}\" ({spec.Name} takes one {spec.Input}).");
        foreach (string option in spec.Required ?? [])
            if (!parsed.ContainsKey(option)) throw new UsageException($"{option} is required.");
        var result = new CommandArguments { Spec = spec, Input = positional[0] };
        foreach (var (key, list) in parsed) result.values[key] = list;
        result.flags.UnionWith(set);
        return result;
    }

    public bool Has(string flag) => flags.Contains(flag);
    public IReadOnlyList<string> All(string option) => values.TryGetValue(option, out var list) ? list : [];
    public string? Value(string option) => All(option) is { Count: > 0 } list ? list[0] : null;
    public string Required(string option, string what) => Value(option) ?? throw new UsageException($"{option} <{what}> is required.");

    /// <summary>An optional integer option: decimal digits only (no sign, no spaces), within [<paramref name="min"/>, <paramref name="max"/>].</summary>
    public int? Integer(string option, int min, int max)
    {
        if (Value(option) is not { } text) return null;
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value < min || value > max)
            throw new UsageException($"{option} must be a whole number from {min} to {max}: \"{text}\".");
        return value;
    }
}

/// <summary>Output of the commands: results on stdout, errors as one JSON object on stderr.</summary>
static class CommandOutput
{
    /// <summary>script-* and pack-* documents: camelCase members, enums as kebab-case strings, indented, UTF-8 without escaping non-ASCII
    /// text. Members are never omitted (absent values are null), so the keys of a document are stable.</summary>
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) },
    };

    /// <summary>ACS and project command documents (unchanged since 0.1): camelCase members, enums as numbers, non-ASCII text escaped.</summary>
    public static readonly JsonSerializerOptions AcsJson = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>The schema version of every script-* and pack-* JSON document.</summary>
    public const int SchemaVersion = 1;

    public static void UseUtf8() => Console.OutputEncoding = new UTF8Encoding(false);

    public static void WriteJson(object document) => Console.Out.WriteLine(JsonSerializer.Serialize(document, Json));

    public static void WriteAcsJson(object document) => Console.Out.WriteLine(JsonSerializer.Serialize(document, AcsJson));

    /// <summary>The error object on stderr: <c>{"error": code, "message": text}</c>, ASCII-escaped so that it reads correctly in any
    /// console encoding.</summary>
    public static void WriteError(string error, string message) => Console.Error.WriteLine(JsonSerializer.Serialize(new { error, message }, AcsJson));
}

/// <summary>Ctrl+C cancels the running command (exit code 130); staged output is removed.</summary>
sealed class ConsoleCancellation : IDisposable
{
    readonly CancellationTokenSource source = new();
    readonly ConsoleCancelEventHandler handler;

    public ConsoleCancellation()
    {
        handler = (_, e) => { e.Cancel = true; source.Cancel(); };
        Console.CancelKeyPress += handler;
    }

    public CancellationToken Token => source.Token;

    public void Dispose()
    {
        Console.CancelKeyPress -= handler;
        source.Dispose();
    }

    /// <summary>Test hook (undocumented): <c>CHARACTERSTUDIO_CLI_TEST_INTERRUPT=&lt;stage&gt;</c> cancels the command at that stage as Ctrl+C
    /// would, so that the tests can prove interrupted outputs leave nothing behind.</summary>
    public static void TestInterrupt(string stage)
    {
        if (string.Equals(Environment.GetEnvironmentVariable("CHARACTERSTUDIO_CLI_TEST_INTERRUPT"), stage, StringComparison.Ordinal))
            throw new OperationCanceledException("Interrupted at " + stage + " (test).");
    }
}
