using CharacterRuntime.Pack;
using Xunit;

namespace CharacterStudio.Tests;

/// <summary>
/// Optional (AGENTSTUDIO_PANDA_DEMO): the Panda Demo workflow through the CLI executable — validate and inspect the standalone script,
/// inspect and deeply validate the original package and its embedded script, extract it, rebuild the extracted folder, and compare the
/// logical package digest and every entry hash. The originals are only read (their hashes are compared before and after).
/// </summary>
public sealed class CliPandaDemoTests : IDisposable
{
    readonly string temp = Path.Combine(Path.GetTempPath(), "cs cli panda " + Guid.NewGuid().ToString("N")[..8]);
    public CliPandaDemoTests() => Directory.CreateDirectory(temp);
    public void Dispose() { try { Directory.Delete(temp, true); } catch (IOException) { } }

    static string Original(string name) => Path.Combine(PandaDemoFactAttribute.Folder!, name);

    static CliProcess.Result Ok(params string[] args)
    {
        var r = CliProcess.Run(args);
        Assert.True(r.ExitCode == 0, string.Join(' ', args) + "\n" + r);
        return r;
    }

    [PandaDemoFact]
    public void ExtractRebuildRoundTripKeepsTheDigestAndEveryEntryHash()
    {
        var before = CliPackageFixture.Snapshot(PandaDemoFactAttribute.Folder!);

        var script = Ok("script-validate", Original("PandaDemo.charscript"), "--package", Original("PandaDemo.charpack"), "--json").Json;
        Assert.True(script.GetProperty("valid").GetBoolean());
        Assert.Equal(0, script.GetProperty("warnings").GetInt32());
        var inspect = Ok("script-inspect", Original("PandaDemo.charscript"), "--package", Original("PandaDemo.charpack"), "--json").Json;
        Assert.Equal("Main", inspect.GetProperty("entryPoints")[0].GetProperty("name").GetString());
        Assert.True(inspect.GetProperty("references").GetProperty("characters")[0].GetProperty("resolved").GetBoolean());

        var package = Ok("pack-inspect", Original("PandaDemo.charpack"), "--json").Json;
        Assert.Equal("io.github.lubomirklimes.characterruntime.panda-demo", package.GetProperty("id").GetString());
        Assert.All(package.GetProperty("characters").EnumerateArray().Concat(package.GetProperty("scripts").EnumerateArray()),
            e => Assert.True(e.GetProperty("entry").GetProperty("verified").GetBoolean()));
        Assert.Equal("valid", Ok("pack-validate", Original("PandaDemo.charpack"), "--level", "deep", "--json").Json.GetProperty("result").GetString());
        var embedded = Ok("script-validate", Original("PandaDemo.charpack"), "--json").Json;
        Assert.Equal("panda-demo", embedded.GetProperty("source").GetProperty("script").GetString());
        Assert.True(embedded.GetProperty("valid").GetBoolean());
        Ok("script-inspect", Original("PandaDemo.charpack"), "--script", "panda-demo", "--json");

        string folder = Path.Combine(temp, "rozbalená panda");
        var extracted = Ok("pack-extract", Original("PandaDemo.charpack"), "--out", folder, "--json").Json;
        string rebuilt = Path.Combine(temp, "znovu sestavená.charpack");
        var built = Ok("pack-create", folder, "--out", rebuilt, "--json").Json;
        Assert.Equal(package.GetProperty("digest").GetString(), built.GetProperty("digest").GetString());
        Assert.Equal(extracted.GetProperty("digest").GetString(), built.GetProperty("digest").GetString());
        Assert.Equal("valid", Ok("pack-validate", rebuilt, "--json").Json.GetProperty("result").GetString());

        using var a = CharacterPack.Open(Original("PandaDemo.charpack")).Pack!;
        using var b = CharacterPack.Open(rebuilt).Pack!;
        Assert.Equal(a.Digest, b.Digest);
        static IEnumerable<(string, string, long, string)> Entries(CharacterPack p)
            => p.Characters.Cast<PackEntry>().Concat(p.Scripts).Concat(p.Resources).Select(e => (e.Id, e.Path, e.Size, e.Sha256));
        Assert.Equal(Entries(a), Entries(b));
        Assert.Equal(before, CliPackageFixture.Snapshot(PandaDemoFactAttribute.Folder!));
    }
}
