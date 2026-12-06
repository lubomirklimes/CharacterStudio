using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CharacterRuntime.Pack;
using Xunit;

namespace CharacterStudio.Tests;

/// <summary>
/// The pack-* commands through the real CLI process: exit codes, JSON output, deterministic builds, extract → rebuild round trips, and
/// refusals (malformed packages, wrong hashes, unsupported versions, missing files, unsafe paths, protected directories, existing outputs,
/// failed builds). Paths contain spaces and non-ASCII characters throughout.
/// </summary>
public sealed class CliPackageCommandTests : IDisposable
{
    readonly string temp = Path.Combine(Path.GetTempPath(), "cs cli tésty " + Guid.NewGuid().ToString("N")[..8]);
    public CliPackageCommandTests() => Directory.CreateDirectory(temp);
    public void Dispose() { try { Directory.Delete(temp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    string P(params string[] parts) => Path.Combine([temp, .. parts]);

    static CliProcess.Result Run(params string[] args) => CliProcess.Run(args);

    /// <summary>Writes the synthetic source and builds it.</summary>
    string Built(string name = "pakět.charpack", Action<JsonObject>? edit = null)
    {
        string source = P("zdroj " + Guid.NewGuid().ToString("N")[..4]);
        CliPackageFixture.Write(source, edit);
        var r = Run("pack-create", source, "--out", P(name), "--json");
        Assert.True(r.ExitCode == 0, r.ToString());
        return P(name);
    }

    [Fact]
    public void CreateBuildsTheSyntheticPackageWithDerivedMembersAndValidatesItDeeply()
    {
        string source = P("zdroj s mezerami");
        string manifest = CliPackageFixture.Write(source);
        var before = CliPackageFixture.Snapshot(source);
        var r = Run("pack-create", manifest, "--out", P("výstup", "balíček.charpack"), "--json");
        Assert.True(r.ExitCode == 0, r.ToString());
        Assert.Equal("", r.Stderr);
        var json = r.Json;
        Assert.Equal(1, json.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("pack-create", json.GetProperty("command").GetString());
        Assert.True(json.GetProperty("built").GetBoolean());
        Assert.Equal("valid", json.GetProperty("result").GetString());
        Assert.Equal(2, json.GetProperty("characters").GetInt32());
        Assert.Equal(4, json.GetProperty("scripts").GetInt32());
        Assert.Equal(6, json.GetProperty("resources").GetInt32());
        string[] derived = [.. json.GetProperty("derived").EnumerateArray().Select(e => e.GetString()!)];
        Assert.Contains("/scripts/1/entries", derived);
        Assert.Contains("/scripts/3/hostCharacters", derived);
        Assert.Contains("/resources/2/durationMs", derived);
        Assert.Contains("/requires/characterScript", derived);
        Assert.DoesNotContain("/scripts/0/entries", derived);                          // declared entries are kept
        Assert.Equal(CliPackageFixture.Files.Length, json.GetProperty("entries").GetArrayLength() + 1);
        // inputs are never modified
        Assert.Equal(before, CliPackageFixture.Snapshot(source));

        using var pack = CharacterPack.Open(P("výstup", "balíček.charpack")).Pack!;
        Assert.Equal(json.GetProperty("digest").GetString(), pack.Digest);
        Assert.Equal(["guide"], pack.Scripts.Single(s => s.Id == "host-greeting").HostCharacters);
        Assert.Equal(["Main", "Second"], pack.Scripts.Single(s => s.Id == "dialogue" && s.Language == "cs").Entries);
        Assert.Equal(PackageTestKit.Mp3EstimateMs(20), pack.Resources.Single(x => x.Id == "hello-audio").DurationMs);
        Assert.Equal(PackValidationResult.Valid, pack.Validate(PackValidationLevel.Deep, new CharacterRuntime.ScriptPack.ScriptPackChecker()).Result);
    }

    [Fact]
    public void CreateIsDeterministicAndExtractRebuildRoundTripsByteForByte()
    {
        string first = Built("první.charpack");
        string source = Directory.GetDirectories(temp).Single(d => Path.GetFileName(d).StartsWith("zdroj"));
        var again = Run("pack-create", source, "--out", P("druhý.charpack"));
        Assert.True(again.ExitCode == 0, again.ToString());
        Assert.Equal(File.ReadAllBytes(first), File.ReadAllBytes(P("druhý.charpack")));

        var x = Run("pack-extract", first, "--out", P("rozbaleno ž"), "--json");
        Assert.True(x.ExitCode == 0, x.ToString());
        var xj = x.Json;
        Assert.True(xj.GetProperty("extracted").GetBoolean());
        Assert.All(xj.GetProperty("entries").EnumerateArray(), e => Assert.True(e.GetProperty("verified").GetBoolean()));
        Assert.Equal(Path.Combine(P("rozbaleno ž"), "characterpack.json"), xj.GetProperty("manifest").GetString());
        string[] files = [.. Directory.GetFiles(P("rozbaleno ž"), "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(P("rozbaleno ž"), f).Replace('\\', '/')).Order(StringComparer.Ordinal)];
        Assert.Equal(CliPackageFixture.Files.Order(StringComparer.Ordinal), files);
        Assert.Empty(Directory.GetDirectories(temp, ".*extract-*"));                    // no staging folder left

        var rebuilt = Run("pack-create", P("rozbaleno ž"), "--out", P("znovu.charpack"), "--json");
        Assert.True(rebuilt.ExitCode == 0, rebuilt.ToString());
        Assert.Empty(rebuilt.Json.GetProperty("derived").EnumerateArray());            // everything is declared after extraction
        Assert.Equal(xj.GetProperty("digest").GetString(), rebuilt.Json.GetProperty("digest").GetString());
        Assert.Equal(File.ReadAllBytes(first), File.ReadAllBytes(P("znovu.charpack")));
    }

    [Fact]
    public void InspectReportsIdentityContentsLocalizationHostRequirementsAndVerifiedHashes()
    {
        string package = Built();
        var r = Run("pack-inspect", package, "--json");
        Assert.True(r.ExitCode == 0, r.ToString());
        var j = r.Json;
        Assert.Equal("org.example.cli-test", j.GetProperty("id").GetString());
        Assert.Equal("1.0", j.GetProperty("formatVersion").GetString());
        Assert.Equal("1.2.3", j.GetProperty("version").GetString());
        Assert.Equal(64, j.GetProperty("digest").GetString()!.Length);
        Assert.Equal("Test CLI", j.GetProperty("name").GetProperty("cs").GetString());
        Assert.Equal(["en", "cs", "de-CH"], j.GetProperty("languages").EnumerateArray().Select(e => e.GetString()));
        var panda = j.GetProperty("characters")[0];
        Assert.Equal("panda", panda.GetProperty("id").GetString());
        Assert.Equal(3, panda.GetProperty("acs").GetProperty("animations").GetInt32());
        Assert.True(panda.GetProperty("entry").GetProperty("verified").GetBoolean());
        var scripts = j.GetProperty("scripts").EnumerateArray().ToArray();
        Assert.Equal(["Main", "Second"], scripts[0].GetProperty("entries").EnumerateArray().Select(e => e.GetString()));
        var resources = j.GetProperty("resources").EnumerateArray().ToArray();
        Assert.Contains(resources, x => x.GetProperty("type").GetString() == "audio/mpeg" && x.GetProperty("durationMs").GetInt32() > 0);
        Assert.All(resources, x => Assert.True(x.GetProperty("entry").GetProperty("size").GetInt64() > 0));
        var greeting = j.GetProperty("localization").GetProperty("resources").EnumerateArray().Single(e => e.GetProperty("id").GetString() == "greeting");
        Assert.Equal([null, "cs", "de-CH"], greeting.GetProperty("variants").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["guide"], j.GetProperty("hostRequirements").GetProperty("characters").EnumerateArray().Select(e => e.GetString()));

        var text = Run("pack-inspect", package);
        Assert.Equal(0, text.ExitCode);
        Assert.Contains("org.example.cli-test 1.2.3", text.Stdout);
        Assert.Contains("resource  greeting [de-CH]", text.Stdout);
    }

    [Fact]
    public void ValidateSelectsTheLevelAndReportsScriptLocationsAndItems()
    {
        string package = Built();
        foreach (string level in new[] { "structure", "content", "deep" })
        {
            var r = Run("pack-validate", package, "--level", level, "--json");
            Assert.True(r.ExitCode == 0, r.ToString());
            Assert.Equal(level, r.Json.GetProperty("level").GetString());
            Assert.Equal("valid", r.Json.GetProperty("result").GetString());
        }
        Assert.Equal("deep", Run("pack-validate", package, "--json").Json.GetProperty("level").GetString());
        Assert.Equal(64, Run("pack-validate", package, "--level", "deepest").ExitCode);

        // a package whose script references a character it does not have: invalid at the deep level only
        string broken = P("chybná postava.charpack");
        File.WriteAllBytes(broken, Rewrite(File.ReadAllBytes(package), "scripts/intro.charscript", PackageTestKit.Utf8(PackageTestKit.MissingCharacterScript)));
        Assert.Equal(0, Run("pack-validate", broken, "--level", "content").ExitCode);
        var deep = Run("pack-validate", broken, "--json");
        Assert.True(deep.ExitCode == 2, deep.ToString());
        Assert.Equal("invalid", deep.Json.GetProperty("result").GetString());
        var d = deep.Json.GetProperty("diagnostics").EnumerateArray().First(x => x.GetProperty("severity").GetString() == "error");
        Assert.Equal("script-reference", d.GetProperty("code").GetString());
        Assert.Equal("intro", d.GetProperty("item").GetProperty("id").GetString());
        Assert.Equal("script", d.GetProperty("item").GetProperty("kind").GetString());
        Assert.True(d.GetProperty("line").GetInt32() > 0, deep.Stdout);
        Assert.Equal(6, d.GetProperty("line").GetInt32());
    }

    [Fact]
    public void MalformedWrongHashAndUnsupportedVersionPackagesAreInvalidAndNeverExtracted()
    {
        string package = Built();
        string garbage = P("rozbitý.charpack");
        File.WriteAllBytes(garbage, Encoding.ASCII.GetBytes("PK\u0003\u0004 not really a zip archive"));
        foreach (var args in new[] { new[] { "pack-validate", garbage }, ["pack-inspect", garbage], ["pack-extract", garbage, "--out", P("nic")] })
        {
            var r = Run([.. args, "--json"]);
            Assert.True(r.ExitCode == 2, string.Join(' ', args) + "\n" + r);
            Assert.False(Directory.Exists(P("nic")));
        }

        // a wrong sha256 in the manifest: structure is fine, content is not
        var entries = PackageTestKit.Entries(File.ReadAllBytes(package));
        string manifest = Encoding.UTF8.GetString(entries["characterpack.json"]);
        string hash = CharacterStudio.Core.Packaging.CharacterPackBuilder.Sha256(entries["audio/chime.wav"]);
        string wrongHash = P("špatný hash.charpack");
        File.WriteAllBytes(wrongHash, PackageTestKit.Zip(entries.Select(e => (e.Key, e.Key == "characterpack.json" ? Encoding.UTF8.GetBytes(manifest.Replace(hash, new string('0', 64))) : e.Value))));
        Assert.Equal(0, Run("pack-validate", wrongHash, "--level", "structure").ExitCode);
        var content = Run("pack-validate", wrongHash, "--level", "content", "--json");
        Assert.True(content.ExitCode == 2, content.ToString());
        Assert.Contains(content.Json.GetProperty("diagnostics").EnumerateArray(), x => x.GetProperty("code").GetString() == "integrity" && x.GetProperty("path").GetString() == "audio/chime.wav");
        var inspect = Run("pack-inspect", wrongHash, "--json");
        Assert.Equal(0, inspect.ExitCode);
        Assert.Contains(inspect.Json.GetProperty("resources").EnumerateArray(), r => !r.GetProperty("entry").GetProperty("verified").GetBoolean());
        var extract = Run("pack-extract", wrongHash, "--out", P("špatně"), "--json");
        Assert.True(extract.ExitCode == 2, extract.ToString());
        Assert.False(Directory.Exists(P("špatně")));
        Assert.Contains(extract.Json.GetProperty("diagnostics").EnumerateArray(), x => x.GetProperty("code").GetString() == "integrity");

        // an unsupported format version
        string future = P("budoucí.charpack");
        File.WriteAllBytes(future, PackageTestKit.Zip(entries.Select(e => (e.Key, e.Key == "characterpack.json" ? Encoding.UTF8.GetBytes(manifest.Replace("\"characterpack\": \"1.0\"", "\"characterpack\": \"2.0\"")) : e.Value))));
        var v = Run("pack-validate", future, "--json");
        Assert.True(v.ExitCode == 2, v.ToString());
        Assert.Equal("unsupported-version", v.Json.GetProperty("diagnostics")[0].GetProperty("code").GetString());
        Assert.Equal("unsupported-version", Run("pack-inspect", future, "--json").Json.GetProperty("error").GetProperty("code").GetString());
        string source = P("budoucí zdroj");
        CliPackageFixture.Write(source, m => m["characterpack"] = "2.0");
        var create = Run("pack-create", source, "--out", P("budoucí2.charpack"), "--json");
        Assert.True(create.ExitCode == 2, create.ToString());
        Assert.False(File.Exists(P("budoucí2.charpack")));
    }

    [Fact]
    public void UnsafeArchivePathsAreRefusedAndNothingIsWrittenOutsideTheDestination()
    {
        string evil = P("zlý.charpack");
        string manifest = """{"characterpack":"1.0","id":"org.example.evil","version":"1.0.0","name":"Evil","characters":[],"resources":[{"id":"x","type":"text/plain","path":"../escape.txt","size":2,"sha256":"%H"}]}"""
            .Replace("%H", CharacterStudio.Core.Packaging.CharacterPackBuilder.Sha256("hi"u8));
        File.WriteAllBytes(evil, PackageTestKit.Zip([("characterpack.json", Encoding.UTF8.GetBytes(manifest)), ("../escape.txt", "hi"u8.ToArray())]));
        var r = Run("pack-extract", evil, "--out", P("cíl", "uvnitř"), "--json");
        Assert.True(r.ExitCode == 2, r.ToString());
        Assert.False(Directory.Exists(P("cíl", "uvnitř")));
        Assert.False(File.Exists(P("cíl", "escape.txt")));
        Assert.False(File.Exists(P("escape.txt")));

        // a source manifest naming a file outside its folder
        string source = P("zdroj ven");
        CliPackageFixture.Write(source, m => m["resources"]![0]!["path"] = "../outside.png");
        File.WriteAllBytes(P("outside.png"), PackageTestKit.Png());
        var c = Run("pack-create", source, "--out", P("ven.charpack"), "--json");
        Assert.True(c.ExitCode == 2, c.ToString());
        Assert.Equal("invalid-path", c.Json.GetProperty("diagnostics")[0].GetProperty("code").GetString());
        Assert.False(File.Exists(P("ven.charpack")));
    }

    [Fact]
    public void SourceFilesBehindJunctionsAreNotRead()
    {
        if (!OperatingSystem.IsWindows()) return;
        string source = P("zdroj spojení");
        CliPackageFixture.Write(source);
        string elsewhere = P("jinde");
        Directory.Move(Path.Combine(source, "audio"), elsewhere);
        // a directory junction needs no privilege (a symbolic link would)
        using (var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", Path.Combine(source, "audio"), elsewhere]) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!)
        {
            mklink.StandardOutput.ReadToEnd();
            mklink.WaitForExit();
            Assert.Equal(0, mklink.ExitCode);
        }
        var r = Run("pack-create", source, "--out", P("spojení.charpack"), "--json");
        Assert.True(r.ExitCode == 2, r.ToString());
        Assert.Contains(r.Json.GetProperty("diagnostics").EnumerateArray(), d => d.GetProperty("code").GetString() == "symlink" && d.GetProperty("path").GetString() == "/resources/1/path");
        Assert.False(File.Exists(P("spojení.charpack")));
    }

    [Fact]
    public void ProtectedDirectoriesAreRefusedForBuildsAndExtraction()
    {
        string package = Built();
        string protectedRoot = P("chráněno");
        Directory.CreateDirectory(protectedRoot);
        var env = new Dictionary<string, string> { ["AGENTSTUDIO_PROTECTED_ROOTS"] = protectedRoot };
        string source = Directory.GetDirectories(temp).Single(d => Path.GetFileName(d).StartsWith("zdroj"));
        var create = CliProcess.Run(["pack-create", source, "--out", Path.Combine(protectedRoot, "a.charpack")], env);
        Assert.True(create.ExitCode == 1, create.ToString());
        Assert.Equal("protected-directory", create.Error.GetProperty("error").GetString());
        var extract = CliProcess.Run(["pack-extract", package, "--out", Path.Combine(protectedRoot, "out")], env);
        Assert.True(extract.ExitCode == 1, extract.ToString());
        Assert.Equal("protected-directory", extract.Error.GetProperty("error").GetString());
        Assert.Empty(Directory.EnumerateFileSystemEntries(protectedRoot));
    }

    [Fact]
    public void ExistingOutputsNeedOverwriteAndAFailedBuildKeepsThem()
    {
        string package = Built();
        byte[] original = File.ReadAllBytes(package);
        string source = Directory.GetDirectories(temp).Single(d => Path.GetFileName(d).StartsWith("zdroj"));

        var refused = Run("pack-create", source, "--out", package);
        Assert.True(refused.ExitCode == 1, refused.ToString());
        Assert.Equal("output-exists", refused.Error.GetProperty("error").GetString());

        // an invalid script: the build fails, the existing output stays byte for byte, no temporary file is left
        File.WriteAllText(Path.Combine(source, "scripts", "intro.charscript"), "Version 1.0\r\nPublic Sub Main(\r\n");
        var failed = Run("pack-create", source, "--out", package, "--overwrite", "--json");
        Assert.True(failed.ExitCode == 2, failed.ToString());
        Assert.False(failed.Json.GetProperty("built").GetBoolean());
        Assert.Contains(failed.Json.GetProperty("diagnostics").EnumerateArray(), d => d.GetProperty("severity").GetString() == "error" && d.GetProperty("line").GetInt32() > 0);
        Assert.Equal(original, File.ReadAllBytes(package));
        Assert.Empty(Directory.GetFiles(temp, "*.tmp", SearchOption.AllDirectories));

        // a missing resource file
        File.WriteAllText(Path.Combine(source, "scripts", "intro.charscript"), PackageTestKit.MainScript);
        File.Delete(Path.Combine(source, "audio", "chime.wav"));
        var missing = Run("pack-create", source, "--out", package, "--overwrite", "--json");
        Assert.True(missing.ExitCode == 2, missing.ToString());
        Assert.Equal("missing-entry", missing.Json.GetProperty("diagnostics")[0].GetProperty("code").GetString());
        Assert.Equal("/resources/1/path", missing.Json.GetProperty("diagnostics")[0].GetProperty("path").GetString());
        Assert.Equal(original, File.ReadAllBytes(package));

        // with every file back, --overwrite replaces the output
        File.WriteAllBytes(Path.Combine(source, "audio", "chime.wav"), PackageTestKit.Wav());
        File.WriteAllText(Path.Combine(source, "scripts", "intro.charscript"), PackageTestKit.MainScript.Replace("Wave", "Happy"));
        var replaced = Run("pack-create", source, "--out", package, "--overwrite");
        Assert.True(replaced.ExitCode == 0, replaced.ToString());
        Assert.NotEqual(original, File.ReadAllBytes(package));

        // extraction never writes into a non-empty folder; an empty one is used
        Directory.CreateDirectory(P("plná"));
        File.WriteAllText(P("plná", "keep.txt"), "keep");
        var full = Run("pack-extract", package, "--out", P("plná"));
        Assert.True(full.ExitCode == 1, full.ToString());
        Assert.Equal("destination-not-empty", full.Error.GetProperty("error").GetString());
        Assert.Equal(["keep.txt"], Directory.GetFileSystemEntries(P("plná")).Select(Path.GetFileName));
        Directory.CreateDirectory(P("prázdná"));
        Assert.Equal(0, Run("pack-extract", package, "--out", P("prázdná")).ExitCode);
        Assert.True(File.Exists(P("prázdná", "characterpack.json")));
    }

    [Fact]
    public void HelpUsageErrorsAndMissingFilesUseTheDocumentedExitCodes()
    {
        foreach (string command in new[] { "script-validate", "script-inspect", "pack-create", "pack-inspect", "pack-validate", "pack-extract" })
        {
            var help = Run(command, "--help");
            Assert.True(help.ExitCode == 0, help.ToString());
            Assert.Contains("characterstudio " + command, help.Stdout);
            Assert.Contains("Exit codes", help.Stdout);
            Assert.Contains("Example", help.Stdout);
            var unknown = Run(command, "x", "--bogus");
            Assert.True(unknown.ExitCode == 64, unknown.ToString());
            Assert.Equal("usage", unknown.Error.GetProperty("error").GetString());
            Assert.Equal("", unknown.Stdout);
        }
        Assert.Equal(64, Run("pack-create", P("x")).ExitCode);                          // --out is required
        Assert.Equal(64, Run("pack-extract", P("x.charpack")).ExitCode);
        var notFound = Run("pack-inspect", P("neexistuje.charpack"), "--json");
        Assert.True(notFound.ExitCode == 1, notFound.ToString());
        Assert.Equal("not-found", notFound.Error.GetProperty("error").GetString());
        Assert.Equal("", notFound.Stdout);
        // without a command: a usage error with the command list on stderr (see CliContractTests for the whole contract)
        var usage = Run();
        Assert.Equal(64, usage.ExitCode);
        Assert.Contains("pack-extract <file.charpack> --out <new-folder>", usage.Stderr);
        Assert.Contains("compile-project <project-directory> --out <new-file.acs>", usage.Stderr);
    }

    /// <summary>The archive with one entry replaced (the manifest declares the new size and hash), written by the package builder.</summary>
    static byte[] Rewrite(byte[] package, string path, byte[] bytes)
    {
        var opened = CharacterStudio.Core.Packaging.PackageFiles.Open(package);
        var content = opened.Content!;
        var script = content.Scripts.Single(s => s.Path == path);
        content = content.With(script with { Bytes = bytes });
        return CharacterStudio.Core.Packaging.CharacterPackBuilder.Build(content).Bytes;
    }
}
