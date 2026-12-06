using System.Text.Json;
using Xunit;

namespace CharacterStudio.Tests;

/// <summary>
/// The command-line contract shared by all 19 commands, through the real CLI process: help (stdout, exit code 0), strict argument
/// parsing (unknown, foreign, missing, repeated and value-less options, missing and extra inputs, invalid values: exit code 64 before any
/// file is touched), stable error codes on stderr (never .NET type names) and the global usage.
/// </summary>
public sealed class CliContractTests : IDisposable
{
    readonly string temp = Path.Combine(Path.GetTempPath(), "cs cli smlouva " + Guid.NewGuid().ToString("N")[..8]);
    public CliContractTests() => Directory.CreateDirectory(temp);
    public void Dispose() { try { Directory.Delete(temp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    string P(params string[] parts) => Path.Combine([temp, .. parts]);

    /// <summary>Every command with its required options (values that parse; the files need not exist for usage errors).</summary>
    public static readonly (string Command, string[] Required)[] Commands =
    [
        ("inspect", []), ("scan", ["--json", "report.json"]), ("export-frames", ["--animation", "Wave", "--out", "frames"]),
        ("export-sprite-sheet", ["--animation", "Wave", "--out", "sheet.png"]),
        ("export-mouth", ["--animation", "Speak", "--frame", "0", "--shape", "Closed", "--out", "mouth.png"]),
        ("verify-compiled", ["--acs", "x.acs"]), ("compile-project", ["--out", "new.acs"]), ("decompile", ["--out", "new"]), ("export-acd", ["--out", "new"]),
        ("project-inspect", []), ("project-export-sprite-sheet", ["--animation", "Wave", "--out", "sheet.png"]), ("verify-project", ["--project", "p"]),
        ("mouth-anchors", []), ("script-validate", []), ("script-inspect", []), ("pack-create", ["--out", "new.charpack"]), ("pack-inspect", []),
        ("pack-validate", []), ("pack-extract", ["--out", "new"]),
    ];

    public static TheoryData<string> CommandNames() => [.. Commands.Select(c => c.Command)];

    static string[] Required(string command) => Commands.Single(c => c.Command == command).Required;

    CliProcess.Result Usage(params string[] args)
    {
        var r = CliProcess.Run(args);
        Assert.True(r.ExitCode == 64, string.Join(' ', args) + "\n" + r);
        Assert.Equal("usage", r.Error.GetProperty("error").GetString());
        Assert.Equal("", r.Stdout);
        return r;
    }

    [Theory]
    [MemberData(nameof(CommandNames))]
    public void EveryCommandHasItsOwnHelpOnStdout(string command)
    {
        foreach (string[] args in new[] { new[] { command, "--help" }, [command, "-h"], ["help", command], [command, P("x"), "--bogus", "--help"] })
        {
            var help = CliProcess.Run(args);
            Assert.True(help.ExitCode == 0, string.Join(' ', args) + "\n" + help);
            Assert.Contains("characterstudio " + command, help.Stdout);
            Assert.Contains("Exit codes", help.Stdout);
            Assert.Contains("Example", help.Stdout);
            Assert.Equal("", help.Stderr);
        }
    }

    [Theory]
    [MemberData(nameof(CommandNames))]
    public void EveryCommandRejectsUnknownMissingRepeatedAndExtraArguments(string command)
    {
        string input = P("vstup neexistuje");
        string[] required = Required(command);
        var unknown = Usage([command, input, .. required, "--bogus"]);
        Assert.Contains("--bogus", unknown.Error.GetProperty("message").GetString());
        Assert.Contains($"Usage: characterstudio {command}", unknown.Stderr);
        Usage([command, input, .. required, "-x"]);                                       // single-dash options are not inputs
        Usage([command, .. required]);                                                     // the input is missing
        Usage([command, input, P("druhý"), .. required]);                                  // one input only
        for (int i = 0; i < required.Length; i += 2)
        {
            Usage([command, input, .. required.Where((_, k) => k != i && k != i + 1)]);    // a required option is missing
            Usage([command, input, .. required, required[i], required[i + 1]]);            // given twice
            Usage([command, input, .. required[..(i + 1)]]);                               // the last option has no value
            Usage([command, input, .. required.Select((v, k) => k == i + 1 ? "--" + v : v)]); // a value that looks like an option
        }
        // flags are not repeatable either
        if (command is "export-frames" or "export-sprite-sheet" or "scan" or "pack-create") Usage([command, input, .. required, "--overwrite", "--overwrite"]);
        if (command.StartsWith("pack-") || command.StartsWith("script-")) Usage([command, input, .. required, "--json", "--json"]);
    }

    [Theory]
    [InlineData("inspect", "--overwrite")]
    [InlineData("inspect", "--json")]                       // ACS commands always print JSON: no switch
    [InlineData("project-inspect", "--columns")]
    [InlineData("compile-project", "--overwrite")]          // compile-project never replaces
    [InlineData("decompile", "--overwrite")]
    [InlineData("export-acd", "--overwrite")]
    [InlineData("pack-extract", "--language")]              // H7: --language belongs to script-validate and script-inspect
    [InlineData("pack-extract", "--overwrite")]
    [InlineData("verify-project", "--acs")]
    [InlineData("pack-inspect", "--level")]
    public void OptionsOfOtherCommandsAreUsageErrors(string command, string option)
    {
        string[] withValue = option is "--columns" or "--language" or "--acs" or "--level" ? [option, "x"] : [option];
        Usage([command, P("x"), .. Required(command), .. withValue]);
    }

    [Theory]
    [InlineData("export-sprite-sheet", "--columns", "0")]
    [InlineData("export-sprite-sheet", "--columns", "abc")]
    [InlineData("export-sprite-sheet", "--columns", "+3")]
    [InlineData("export-sprite-sheet", "--columns", "1025")]
    [InlineData("project-export-sprite-sheet", "--columns", "-1")]
    [InlineData("export-mouth", "--frame", "-1")]
    [InlineData("export-mouth", "--frame", "x")]
    [InlineData("export-mouth", "--shape", "1")]            // numbers are not shapes
    [InlineData("export-mouth", "--shape", "Wide5")]
    [InlineData("pack-validate", "--level", "deepest")]
    [InlineData("export-sprite-sheet", "--out", "sheet.jpg")]
    [InlineData("export-mouth", "--out", "mouth.bmp")]
    [InlineData("project-export-sprite-sheet", "--out", "sheet")]
    [InlineData("compile-project", "--out", "new.zip")]
    [InlineData("pack-create", "--out", "new.zip")]
    public void InvalidOptionValuesAreUsageErrorsBeforeAnyFileIsRead(string command, string option, string value)
    {
        string[] required = Required(command);
        int at = Array.IndexOf(required, option);
        string[] args = at >= 0 ? [.. required[..at], option, value, .. required[(at + 2)..]] : [.. required, option, value];
        Usage([command, P("neexistuje"), .. args]);                                        // usage, not not-found: the input is never opened
    }

    [Fact]
    public void ScanTakesItsReportPathOnceAndNeverReadsJsonAsASwitch()
    {
        Usage("scan", temp);
        Usage("scan", temp, "--json");
        Usage("scan", temp, "--json", "--recursive");                                     // --json is the report path, never a switch
        Usage("scan", temp, "--json", P("a.json"), "--out", P("b.json"));
        Assert.False(File.Exists(P("a.json")) || File.Exists(P("b.json")));
    }

    [Fact]
    public void DoubleDashEndsOptionsSoAnInputMayStartWithADash()
    {
        // the tests cannot choose the working directory, so a relative input that starts with "-" is one that does not exist here
        Usage("inspect", "-postava.acs");                                                   // an unknown option
        var r = CliProcess.Run("inspect", "--", "-postava.acs");                            // the input: not found, but not a usage error
        Assert.True(r.ExitCode == 1, r.ToString());
        Assert.Equal("not-found", r.Error.GetProperty("error").GetString());
        string acs = CliAcsFixture.Write(P("postava.acs"));
        var ok = CliProcess.Run("inspect", "--", acs);
        Assert.True(ok.ExitCode == 0, ok.ToString());
        Assert.Equal(16, ok.Json.GetProperty("width").GetInt32());
        Usage("inspect", "--", acs, "--help-me");                                           // after -- everything is positional: two inputs
    }

    [Fact]
    public void GlobalHelpVersionAndUnknownCommands()
    {
        var help = CliProcess.Run("--help");
        Assert.True(help.ExitCode == 0, help.ToString());
        Assert.Equal("", help.Stderr);
        foreach (var (command, _) in Commands) Assert.Contains("  " + command + " ", help.Stdout);
        foreach (string text in new[] { "Exit codes", "64", "130", "output-exists", "--overwrite", "protected directories" }) Assert.Contains(text, help.Stdout);
        Assert.Equal(0, CliProcess.Run("-h").ExitCode);
        Assert.Equal(0, CliProcess.Run("help").ExitCode);

        var version = CliProcess.Run("--version");
        Assert.Equal(0, version.ExitCode);
        Assert.Matches(@"^\d+\.\d+\.\d+", version.Stdout);

        var none = CliProcess.Run();
        Assert.Equal(64, none.ExitCode);
        Assert.Equal("usage", none.Error.GetProperty("error").GetString());
        Assert.Equal("", none.Stdout);
        Assert.Contains("compile-project <project-directory> --out <new-file.acs>", none.Stderr);

        foreach (string[] args in new[] { new[] { "bogus" }, ["--json"], ["help", "bogus"], ["--version", "x"] })
        {
            var unknown = CliProcess.Run(args);
            Assert.True(unknown.ExitCode == 64, unknown.ToString());
            Assert.Equal("usage", unknown.Error.GetProperty("error").GetString());
            Assert.Equal("", unknown.Stdout);
        }
    }

    /// <summary>CharacterLibrary's skill checks the CLI with <c>--help</c> (exit code 0) and looks for these commands in stdout + stderr.</summary>
    [Fact]
    public void HelpListsTheCommandsCharacterLibraryRequires()
    {
        var help = CliProcess.Run("--help");
        Assert.Equal(0, help.ExitCode);
        foreach (string command in new[] { "project-inspect", "compile-project", "verify-compiled", "inspect", "decompile", "verify-project", "export-frames" })
            Assert.Contains(command + " ", help.Stdout + help.Stderr);
    }

    [Fact]
    public void ErrorsCarryStableCodesNotExceptionTypeNames()
    {
        string notAcs = P("není acs.acs");
        File.WriteAllText(notAcs, "not an ACS file");
        foreach (string[] args in new[]
        {
            new[] { "inspect", notAcs }, ["inspect", P("chybí.acs")], ["decompile", notAcs, "--out", P("nový")], ["project-inspect", P("chybí")],
            ["verify-project", notAcs, "--project", P("chybí")], ["mouth-anchors", P("chybí.acs")], ["export-frames", notAcs, "--animation", "Wave", "--out", P("snímky")],
            ["pack-inspect", P("chybí.charpack")], ["script-validate", P("chybí.charscript")],
        })
        {
            var r = CliProcess.Run(args);
            Assert.True(r.ExitCode == 1, string.Join(' ', args) + "\n" + r);
            Assert.Equal("", r.Stdout);
            string code = r.Error.GetProperty("error").GetString()!;
            Assert.Matches("^[a-z][a-z0-9-]*$", code);
            Assert.DoesNotContain("Exception", code);
        }
        Assert.Equal("not-found", CliProcess.Run("inspect", P("chybí.acs")).Error.GetProperty("error").GetString());
        Assert.False(Directory.Exists(P("nový")) || Directory.Exists(P("snímky")));
    }

    [Fact]
    public void ErrorJsonIsOneObjectOnStderr()
    {
        var r = CliProcess.Run("inspect", P("chybí.acs"));
        string json = r.Stderr.Trim();
        using var document = JsonDocument.Parse(json);
        Assert.Equal(["error", "message"], document.RootElement.EnumerateObject().Select(p => p.Name));
    }
}
