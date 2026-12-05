using CharacterRuntime.Pack;
using CharacterStudio.Core.Packaging;
using Xunit;

namespace CharacterStudio.Tests;

/// <summary>Optional: the local Panda Demo assets (AGENTSTUDIO_PANDA_DEMO = the folder with PandaDemo.acs, .charscript and .charpack).
/// Read only; every package written goes to a temporary folder.</summary>
public sealed class PandaDemoFactAttribute : FactAttribute
{
    public static string? Folder => Environment.GetEnvironmentVariable("AGENTSTUDIO_PANDA_DEMO") is { Length: > 0 } f && File.Exists(Path.Combine(f, "PandaDemo.charpack")) ? f : null;
    public PandaDemoFactAttribute() { if (Folder is null) Skip = "Set AGENTSTUDIO_PANDA_DEMO to the Panda Demo folder (PandaDemo.acs, PandaDemo.charscript, PandaDemo.charpack)."; }
}

public sealed class PandaDemoPackageTests : IDisposable
{
    readonly string temp = Path.Combine(Path.GetTempPath(), "cs-panda-" + Guid.NewGuid().ToString("N"));
    public PandaDemoPackageTests() => Directory.CreateDirectory(temp);
    public void Dispose() { try { Directory.Delete(temp, true); } catch (IOException) { } }

    [PandaDemoFact]
    public void OriginalPackageOpensValidatesAndRoundTrips()
    {
        string original = Path.Combine(PandaDemoFactAttribute.Folder!, "PandaDemo.charpack");
        var opened = PackageFiles.Open(original);
        Assert.True(opened.Succeeded, opened.Error?.ToString());
        Assert.Empty(opened.Notes);
        var content = opened.Content!;
        Assert.Equal("io.github.lubomirklimes.characterruntime.panda-demo", content.Metadata.Id);
        Assert.Equal("panda", Assert.Single(content.Characters).Id);
        var script = Assert.Single(content.Scripts);
        Assert.Equal(["Main"], script.Entries);
        Assert.True(script.DeriveDeclarations);
        foreach (var level in new[] { PackValidationLevel.Structure, PackValidationLevel.Content, PackValidationLevel.Deep })
        {
            var v = PackageFiles.Validate(content, level);
            Assert.False(v.HasErrors, string.Join("\n", v.Diagnostics));
            Assert.Equal(PackValidationResult.Valid, v.Result);
        }
        string output = Path.Combine(temp, "rebuilt.charpack");
        var built = PackageFiles.Build(content, output);
        Assert.True(built.Succeeded, built.Failure + string.Join("\n", built.Diagnostics));
        using var reference = CharacterPack.Open(original).Pack!;
        // the same entries and hashes: the package digest is equal (CP §11.2), whatever the ZIP layout
        Assert.Equal(reference.Digest, built.Digest);
        var again = PackageFiles.Build(content, Path.Combine(temp, "again.charpack"));
        Assert.Equal(File.ReadAllBytes(output), File.ReadAllBytes(again.Path!));
    }
}
