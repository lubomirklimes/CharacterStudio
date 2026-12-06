using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace CharacterStudio.Tests;

/// <summary>
/// The ACS and project commands through the real CLI process: the decompile → compile → verify workflow with the JSON members that
/// CharacterLibrary's automation reads, and the output policy of every file producer (existing files and folders, --overwrite, owned
/// files only, protected directories, outputs onto inputs, interrupted publication). Paths contain spaces and non-ASCII characters.
/// </summary>
public sealed class CliAcsCommandTests : IDisposable
{
    readonly string temp = Path.Combine(Path.GetTempPath(), "cs cli acs č " + Guid.NewGuid().ToString("N")[..8]);
    readonly string acs;
    public CliAcsCommandTests()
    {
        Directory.CreateDirectory(temp);
        acs = CliAcsFixture.Write(P("vstup", "postava s mezerou.acs"));
    }
    public void Dispose() { try { Directory.Delete(temp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    string P(params string[] parts) => Path.Combine([temp, .. parts]);

    static CliProcess.Result Ok(params string[] args)
    {
        var r = CliProcess.Run(args);
        Assert.True(r.ExitCode == 0, string.Join(' ', args) + "\n" + r);
        return r;
    }

    static CliProcess.Result Fails(int exit, string code, string[] args, IReadOnlyDictionary<string, string>? environment = null)
    {
        var r = CliProcess.Run(args, environment);
        Assert.True(r.ExitCode == exit, string.Join(' ', args) + "\n" + r);
        Assert.Equal(code, r.Error.GetProperty("error").GetString());
        Assert.Equal("", r.Stdout);
        return r;
    }

    /// <summary>No staging folder or temporary file of the CLI is left anywhere below the test folder.</summary>
    void NothingStaged()
    {
        Assert.Empty(Directory.GetDirectories(temp, ".characterstudio-*", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(temp, ".characterstudio-*", SearchOption.AllDirectories));
    }

    static Dictionary<string, byte[]> Files(string folder) => Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
        .ToDictionary(f => Path.GetRelativePath(folder, f), File.ReadAllBytes, StringComparer.Ordinal);

    [Fact]
    public void DecompileCompileVerifyWorkflowKeepsTheMembersCharacterLibraryReads()
    {
        byte[] original = File.ReadAllBytes(acs);
        var inspected = Ok("inspect", acs).Json;
        Assert.Equal((16, 16, 0), (inspected.GetProperty("width").GetInt32(), inspected.GetProperty("height").GetInt32(), inspected.GetProperty("transparentIndex").GetInt32()));
        var wave = inspected.GetProperty("animations").EnumerateArray().Single(a => a.GetProperty("name").GetString()!.Equals("Wave", StringComparison.OrdinalIgnoreCase));
        Assert.Equal([10, 20, 30], wave.GetProperty("frames").EnumerateArray().Select(f => f.GetProperty("durationTicks").GetInt32()));

        string project = P("projekt");
        var decompiled = Ok("decompile", acs, "--out", project).Json;
        Assert.Equal(project, decompiled.GetProperty("project").GetString());
        Assert.Equal(3, decompiled.GetProperty("animations").GetInt32());
        var projectInfo = Ok("project-inspect", project).Json;
        string[] names = [.. projectInfo.GetProperty("animations").EnumerateArray().Select(a => a.GetString()!)];
        Assert.Equal(3, names.Length);
        Assert.Equal(1, projectInfo.GetProperty("schemaVersion").GetInt32());                     // the project format's schema version

        string compiled = P("výstup", "znovu.acs");
        var result = Ok("compile-project", project, "--out", compiled).Json;
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(compiled))), result.GetProperty("sha256").GetString()!.ToUpperInvariant());
        var verified = Ok("verify-compiled", project, "--acs", compiled).Json;
        Assert.True(verified.GetProperty("acs").GetProperty("equal").GetBoolean());
        // CharacterLibrary's round trip: decompile the compiled file and compare
        string roundTrip = P("zpět");
        Ok("decompile", compiled, "--out", roundTrip);
        Assert.True(Ok("verify-project", compiled, "--project", roundTrip).Json.GetProperty("equal").GetBoolean());
        // a difference is exit code 2 with the report on stdout (the original project keeps the source layout of the original file)
        var different = CliProcess.Run("verify-project", compiled, "--project", project);
        Assert.True(different.ExitCode == 2, different.ToString());
        Assert.False(different.Json.GetProperty("equal").GetBoolean());
        Assert.Equal("", different.Stderr);

        string acd = P("acd");
        var exported = Ok("export-acd", acs, "--out", acd, "--name", "postava").Json;
        Assert.Equal(acs, exported.GetProperty("source").GetString());
        Assert.True(File.Exists(Path.Combine(acd, "postava.acd")));
        Assert.Equal(original, File.ReadAllBytes(acs));
        NothingStaged();
    }

    [Fact]
    public void NewOutputCommandsNeverReplaceExistingFilesOrFolders()
    {
        string project = P("projekt");
        Ok("decompile", acs, "--out", project);
        var before = Files(project);
        Fails(1, "output-exists", ["decompile", acs, "--out", project]);
        File.WriteAllText(P("existuje.acs"), "keep");
        Fails(1, "output-exists", ["compile-project", project, "--out", P("existuje.acs")]);
        Assert.Equal("keep", File.ReadAllText(P("existuje.acs")));
        Directory.CreateDirectory(P("prázdná"));
        Fails(1, "output-exists", ["export-acd", project, "--out", P("prázdná")]);
        Fails(1, "invalid-destination", ["compile-project", project, "--out", Path.Combine(project, "uvnitř.acs")]);
        Fails(1, "invalid-destination", ["export-acd", project, "--out", Path.Combine(project, "acd")]);
        Assert.Equal(before.Keys.Order(), Files(project).Keys.Order());
    }

    [Theory]
    [InlineData("export-sprite-sheet")]
    [InlineData("export-mouth")]
    [InlineData("project-export-sprite-sheet")]
    [InlineData("scan")]
    public void FileOutputsAreReplacedOnlyWithOverwriteAndAtomically(string command)
    {
        string input = command == "project-export-sprite-sheet" ? P("projekt") : command == "scan" ? P("vstup") : acs;
        if (command == "project-export-sprite-sheet") Ok("decompile", acs, "--out", input);
        string output = P("výstupy", command == "scan" ? "zpráva.json" : "obrázek.png");
        string[] args = command switch
        {
            "export-mouth" => ["export-mouth", input, "--animation", "Speak", "--frame", "0", "--shape", "wide2", "--out", output],
            "scan" => ["scan", input, "--json", output],
            "project-export-sprite-sheet" => [command, input, "--animation", Ok("project-inspect", input).Json.GetProperty("animations")[0].GetString()!, "--out", output],
            _ => [command, input, "--animation", "Wave", "--out", output],
        };
        var first = Ok(args);
        if (command == "export-mouth") Assert.Equal("Wide2", first.Json.GetProperty("shape").GetString());   // case-insensitive shape
        byte[] written = File.ReadAllBytes(output);

        File.WriteAllText(output, "existing");
        var refused = Fails(1, "output-exists", args);
        Assert.Contains("--overwrite", refused.Error.GetProperty("message").GetString());
        Assert.Equal("existing", File.ReadAllText(output));

        // an interrupted replacement (Ctrl+C before the rename) leaves the existing output and no temporary file
        var interrupted = CliProcess.Run([.. args, "--overwrite"], new Dictionary<string, string> { ["CHARACTERSTUDIO_CLI_TEST_INTERRUPT"] = "publish" });
        Assert.True(interrupted.ExitCode == 130, interrupted.ToString());
        Assert.Equal("cancelled", interrupted.Error.GetProperty("error").GetString());
        Assert.Equal("existing", File.ReadAllText(output));
        NothingStaged();

        Ok([.. args, "--overwrite"]);
        if (command != "scan") Assert.Equal(written, File.ReadAllBytes(output));
        else Assert.Equal(2, JsonNode.Parse(File.ReadAllText(output))!["schemaVersion"]!.GetValue<int>());

        // a folder with the output's name is never replaced
        File.Delete(output);
        Directory.CreateDirectory(output);
        Fails(1, "output-exists", [.. args, "--overwrite"]);
        NothingStaged();
    }

    [Fact]
    public void ExportsRefuseTheirOwnInputAsOutput()
    {
        string png = P("vstup", "postava.png");
        File.Copy(acs, png);
        byte[] bytes = File.ReadAllBytes(png);
        Fails(1, "invalid-destination", ["export-sprite-sheet", png, "--animation", "Wave", "--out", png, "--overwrite"]);
        Fails(1, "invalid-destination", ["export-mouth", png, "--animation", "Speak", "--frame", "0", "--shape", "Closed", "--out", png, "--overwrite"]);
        Fails(1, "invalid-destination", ["scan", P("vstup"), "--json", P("vstup", "zpráva.json")]);     // the report is never inside the scanned folder
        Assert.Equal(bytes, File.ReadAllBytes(png));
        // an input named like an output file in the export folder would be replaced
        string named = P("vstup", "frames.json");
        File.Copy(acs, named);
        Fails(1, "invalid-destination", ["export-frames", named, "--animation", "Wave", "--out", P("vstup"), "--overwrite"]);
        Assert.Equal(File.ReadAllBytes(acs), File.ReadAllBytes(named));
    }

    [Fact]
    public void ExportFramesUsesANewOrEmptyFolderAndOverwriteReplacesOnlyItsOwnFiles()
    {
        string frames = P("snímky ž");
        var first = Ok("export-frames", acs, "--animation", "Wave", "--out", frames);
        Assert.Contains("source unchanged=True", first.Stdout);
        Assert.Equal(["contact-sheet.png", "frame-0000.png", "frame-0001.png", "frame-0002.png", "frames.json"], Directory.GetFiles(frames).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        var manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(frames, "frames.json")))!;
        Assert.Equal(1, manifest["schemaVersion"]!.GetValue<int>());
        Assert.True(manifest["sourceUnchanged"]!.GetValue<bool>());
        Assert.Equal([100, 200, 300], manifest["frames"]!.AsArray().Select(f => f!["durationMs"]!.GetValue<int>()));
        NothingStaged();

        // a folder that is not empty is refused without --overwrite and left unchanged
        var before = Files(frames);
        var refused = Fails(1, "destination-not-empty", ["export-frames", acs, "--animation", "Greet", "--out", frames]);
        Assert.Contains("--overwrite", refused.Error.GetProperty("message").GetString());
        Assert.Equal(before.Keys.Order(), Files(frames).Keys.Order());

        // --overwrite: own files replaced, stale frames of the longer export deleted, everything else kept (no recursive deletion)
        File.WriteAllText(Path.Combine(frames, "poznámky.txt"), "keep");
        Directory.CreateDirectory(Path.Combine(frames, "podsložka"));
        File.WriteAllText(Path.Combine(frames, "podsložka", "frame-0000.png"), "keep too");
        File.WriteAllText(Path.Combine(frames, "frame-0099.png"), "stale");
        File.WriteAllText(Path.Combine(frames, "frame-0000.png.bak"), "not ours");
        Ok("export-frames", acs, "--animation", "Greet", "--out", frames, "--overwrite");
        Assert.Equal(["contact-sheet.png", "frame-0000.png", "frame-0000.png.bak", "frame-0001.png", "frames.json", "poznámky.txt"],
            Directory.GetFiles(frames).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("keep too", File.ReadAllText(Path.Combine(frames, "podsložka", "frame-0000.png")));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(frames, "poznámky.txt")));
        Assert.Equal("Greet", JsonNode.Parse(File.ReadAllText(Path.Combine(frames, "frames.json")))!["animation"]!.GetValue<string>(), ignoreCase: true);
        NothingStaged();

        // an existing empty folder is used without --overwrite
        Directory.CreateDirectory(P("prázdná"));
        Ok("export-frames", acs, "--animation", "Wave", "--out", P("prázdná"));
        Assert.Equal(5, Directory.GetFiles(P("prázdná")).Length);

        // a file with the folder's name, or a folder with an output file's name, is refused
        File.WriteAllText(P("soubor"), "x");
        Fails(1, "output-exists", ["export-frames", acs, "--animation", "Wave", "--out", P("soubor"), "--overwrite"]);
        File.Delete(Path.Combine(frames, "frames.json"));
        Directory.CreateDirectory(Path.Combine(frames, "frames.json"));
        Fails(1, "invalid-destination", ["export-frames", acs, "--animation", "Wave", "--out", frames, "--overwrite"]);
        Assert.True(Directory.Exists(Path.Combine(frames, "frames.json")));
        NothingStaged();
    }

    [Fact]
    public void ExportFramesInterruptedBeforePublishingLeavesNothingBehind()
    {
        var interrupt = new Dictionary<string, string> { ["CHARACTERSTUDIO_CLI_TEST_INTERRUPT"] = "publish" };
        // a new folder is not created
        string fresh = P("nová");
        var r = CliProcess.Run(["export-frames", acs, "--animation", "Wave", "--out", fresh], interrupt);
        Assert.True(r.ExitCode == 130, r.ToString());
        Assert.Equal("cancelled", r.Error.GetProperty("error").GetString());
        Assert.False(Directory.Exists(fresh));
        NothingStaged();

        // an existing export is left exactly as it was
        string frames = P("snímky");
        Ok("export-frames", acs, "--animation", "Wave", "--out", frames);
        var before = Files(frames);
        var again = CliProcess.Run(["export-frames", acs, "--animation", "Greet", "--out", frames, "--overwrite"], interrupt);
        Assert.Equal(130, again.ExitCode);
        var after = Files(frames);
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        Assert.All(before, f => Assert.Equal(f.Value, after[f.Key]));
        NothingStaged();
    }

    [Fact]
    public void ProtectedDirectoriesAreRefusedByEveryProducer()
    {
        string protectedRoot = P("chráněno");
        Directory.CreateDirectory(protectedRoot);
        string project = P("projekt");
        Ok("decompile", acs, "--out", project);
        var env = new Dictionary<string, string> { ["AGENTSTUDIO_PROTECTED_ROOTS"] = protectedRoot };
        string Inside(string name) => Path.Combine(protectedRoot, name);
        foreach (string[] args in new[]
        {
            new[] { "export-frames", acs, "--animation", "Wave", "--out", Inside("snímky") },
            ["export-frames", acs, "--animation", "Wave", "--out", protectedRoot, "--overwrite"],
            ["export-sprite-sheet", acs, "--animation", "Wave", "--out", Inside("a.png"), "--overwrite"],
            ["export-mouth", acs, "--animation", "Speak", "--frame", "0", "--shape", "Closed", "--out", Inside("m.png")],
            ["project-export-sprite-sheet", project, "--animation", Ok("project-inspect", project).Json.GetProperty("animations")[0].GetString()!, "--out", Inside("p.png")],
            ["scan", P("vstup"), "--json", Inside("scan.json"), "--overwrite"],
            ["compile-project", project, "--out", Inside("c.acs")],
            ["decompile", acs, "--out", Inside("projekt")],
            ["export-acd", acs, "--out", Inside("acd")],
        })
            Fails(1, "protected-directory", args, env);
        Assert.Empty(Directory.EnumerateFileSystemEntries(protectedRoot));
        NothingStaged();
    }

    [Fact]
    public void ScanReportSchemaVersion2HasNoPlaceholdersAndFailedFilesGiveExitCode2()
    {
        string folder = P("korpus");
        Directory.CreateDirectory(Path.Combine(folder, "pod"));
        File.Copy(acs, Path.Combine(folder, "a.acs"));
        File.Copy(acs, Path.Combine(folder, "pod", "b.acs"));
        string report = P("zpráva.json");
        var r = Ok("scan", folder, "--json", report);
        Assert.Equal("total=1 parsed=1 unsupported=0 failed=0", r.Stdout.Trim());
        var json = JsonNode.Parse(File.ReadAllText(report))!;
        Assert.Equal(2, json["schemaVersion"]!.GetValue<int>());
        var row = json["files"]![0]!.AsObject();
        foreach (string obsolete in new[] { "decoded", "played", "faithfulPlayback", "decompiled", "compiled", "roundtrip" }) Assert.False(row.ContainsKey(obsolete), obsolete);
        foreach (string member in new[] { "path", "size", "sha256", "signature", "candidateVersion", "major", "minor", "outcome", "reason", "warnings", "animationCount", "frameCount", "scope", "parsed" })
            Assert.True(row.ContainsKey(member), member);

        File.WriteAllText(Path.Combine(folder, "pod", "rozbitý.acs"), "not an ACS file");
        var failed = CliProcess.Run("scan", folder, "--out", report, "--recursive", "--overwrite");
        Assert.True(failed.ExitCode == 2, failed.ToString());
        Assert.Equal("total=3 parsed=2 unsupported=0 failed=1", failed.Stdout.Trim());
        var broken = JsonNode.Parse(File.ReadAllText(report))!["files"]!.AsArray().Single(f => f!["outcome"]!.GetValue<string>() == "failed")!;
        Assert.DoesNotContain("Exception", broken["reason"]!.GetValue<string>());
    }

    [Fact]
    public void LookupsOfMissingAnimationsAndFramesAreNotFound()
    {
        Fails(1, "not-found", ["export-frames", acs, "--animation", "wave", "--out", P("x")]);                  // names are case-sensitive
        Fails(1, "not-found", ["export-sprite-sheet", acs, "--animation", "Dance", "--out", P("x.png")]);
        Fails(1, "not-found", ["export-mouth", acs, "--animation", "Speak", "--frame", "1", "--shape", "Closed", "--out", P("x.png")]);
        Fails(1, "not-supported", ["export-mouth", acs, "--animation", "Wave", "--frame", "0", "--shape", "Closed", "--out", P("x.png")]);
        Assert.False(Directory.Exists(P("x")) || File.Exists(P("x.png")));
    }

    /// <summary>C10: a package without scripts is not a command-line mistake.</summary>
    [Fact]
    public void ScriptCommandsOnAPackageWithoutScriptsReportNotFound()
    {
        string source = P("bez skriptů");
        CliPackageFixture.Write(source, m => { m.Remove("scripts"); m.Remove("defaultScript"); });
        foreach (string script in Directory.GetFiles(Path.Combine(source, "scripts"), "*", SearchOption.AllDirectories)) File.Delete(script);
        string package = P("bez skriptů.charpack");
        var built = CliProcess.Run("pack-create", source, "--out", package);
        Assert.True(built.ExitCode == 0, built.ToString());
        foreach (string command in new[] { "script-validate", "script-inspect" })
        {
            var r = Fails(1, "not-found", [command, package, "--json"]);
            Assert.Contains("no scripts", r.Error.GetProperty("message").GetString());
        }
    }

    /// <summary>C9: pack-create maps its diagnostics to the package items like pack-validate.</summary>
    [Fact]
    public void PackCreateDiagnosticsNameTheirItems()
    {
        string source = P("zdroj");
        CliPackageFixture.Write(source);
        File.WriteAllText(Path.Combine(source, "scripts", "intro.charscript"), PackageTestKit.MissingCharacterScript);
        var r = CliProcess.Run("pack-create", source, "--out", P("x.charpack"), "--json");
        Assert.True(r.ExitCode == 2, r.ToString());
        var error = r.Json.GetProperty("diagnostics").EnumerateArray().First(d => d.GetProperty("severity").GetString() == "error");
        Assert.Equal(JsonValueKind.Object, error.GetProperty("item").ValueKind);
        Assert.Equal("script", error.GetProperty("item").GetProperty("kind").GetString());
        Assert.Equal("intro", error.GetProperty("item").GetProperty("id").GetString());
        Assert.False(File.Exists(P("x.charpack")));
    }
}
