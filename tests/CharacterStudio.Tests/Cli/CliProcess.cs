using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace CharacterStudio.Tests;

/// <summary>
/// Runs the built <c>characterstudio</c> executable (the CharacterStudio.Cli output of the same configuration as the tests) as a separate
/// process, so tests see the real exit codes, stdout and stderr. Shared by CharacterStudio.Tests and CharacterStudio.App.Tests.
/// </summary>
internal static class CliProcess
{
    static string Root([CallerFilePath] string path = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", "..", ".."));

    /// <summary>The CLI executable of the test configuration (Debug or Release).</summary>
    public static string Executable { get; } = Locate();

    static string Locate()
    {
        string configuration = typeof(CliProcess).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration ?? "Debug";
        string exe = Path.Combine(Root(), "src", "CharacterStudio.Cli", "bin", configuration, "net10.0", OperatingSystem.IsWindows() ? "characterstudio.exe" : "characterstudio");
        return File.Exists(exe) ? exe : throw new FileNotFoundException("Build CharacterStudio.Cli first (the test projects reference it): " + exe, exe);
    }

    public sealed record Result(int ExitCode, string Stdout, string Stderr)
    {
        /// <summary>The JSON document on stdout.</summary>
        public JsonElement Json => JsonDocument.Parse(Stdout).RootElement.Clone();
        /// <summary>The error JSON object on stderr (the first object; usage help may follow it).</summary>
        public JsonElement Error
        {
            get
            {
                int start = Stderr.IndexOf('{'), end = Stderr.IndexOf("\n}", start, StringComparison.Ordinal);
                return JsonDocument.Parse(Stderr[start..(end + 2)]).RootElement.Clone();
            }
        }
        public override string ToString() => $"exit {ExitCode}\nstdout:\n{Stdout}\nstderr:\n{Stderr}";
    }

    public static Result Run(IEnumerable<string> args, IReadOnlyDictionary<string, string>? environment = null)
    {
        var start = new ProcessStartInfo(Executable)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (string a in args) start.ArgumentList.Add(a);
        foreach (var (key, value) in environment ?? new Dictionary<string, string>()) start.Environment[key] = value;
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(120_000)) { process.Kill(entireProcessTree: true); throw new TimeoutException("characterstudio did not finish: " + string.Join(' ', args)); }
        process.WaitForExit();
        return new Result(process.ExitCode, stdout.Result, stderr.Result);
    }

    public static Result Run(params string[] args) => Run((IEnumerable<string>)args);
}
