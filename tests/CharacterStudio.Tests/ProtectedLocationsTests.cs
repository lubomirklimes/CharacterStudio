using System.Text;
using Xunit;
using CharacterStudio.Imaging;

namespace CharacterStudio.Tests;

/// <summary>Default and configured write protection. Nothing is protected without configuration; environment variables and the
/// persistent settings list only add roots.</summary>
public sealed class ProtectedLocationsTests : IDisposable
{
    readonly string work = Path.Combine(Path.GetTempPath(), "agentstudio-protected-settings-" + Guid.NewGuid().ToString("N"));
    public ProtectedLocationsTests() => Directory.CreateDirectory(work);
    public void Dispose() => Directory.Delete(work, true);

    static Func<string, string?> Env(Dictionary<string, string> values) => name => values.GetValueOrDefault(name);
    static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    [Fact] public void DefaultsHoldNoMachineSpecificDirectoriesWithoutConfiguration()
    {
        Assert.Empty(ProtectedLocations.Resolve(Env([]), windows: true));
        Assert.Empty(ProtectedLocations.Resolve(Env([]), windows: false));
        Assert.Empty(ProtectedLocations.Resolve(Env([]), windows: true, configured: []));
        // Every library consumer (CLI, tools, tests) starts from the process defaults; tests only add their own temporary root.
        Assert.All(ProtectedLocations.Defaults, d => Assert.Contains(d, ProtectedLocations.Roots));
        Assert.True(ProtectedLocations.Contains(ProtectedTestRoot.Inside("sub", "file.png")));
    }

    [Fact] public void ConfiguredCorpusExtraRootsAndSettingsAreAddedNeverSubstituted()
    {
        string a = Path.Combine(Path.GetTempPath(), "protected-a"), b = Path.Combine(Path.GetTempPath(), "protected-b"), corpus = Path.Combine(Path.GetTempPath(), "my-corpus");
        string configured = Path.Combine(Path.GetTempPath(), "configured-root");
        var roots = ProtectedLocations.Resolve(Env(new() { [ProtectedLocations.RootsVariable] = $"{a}{Path.PathSeparator} {Path.PathSeparator}{b}{Path.DirectorySeparatorChar}{Path.PathSeparator}{a}",
            [ProtectedLocations.CorpusVariable] = corpus }), windows: OperatingSystem.IsWindows(), configured: [configured, a]);
        Assert.Equal([Full(a), Full(b), Full(corpus), Full(configured)], roots); // duplicates and blanks dropped
        Assert.True(ProtectedLocations.Contains(Path.Combine(corpus, "x", "y.acs"), roots));
        Assert.True(ProtectedLocations.Contains(b, roots));
        Assert.True(ProtectedLocations.Contains(Path.Combine(configured, "nested", "deeper", "out.acs"), roots));
    }

    [Fact] public void ContainmentIsPathAwareAndCaseInsensitiveOnWindows()
    {
        string root = Path.Combine(Path.GetTempPath(), "Corpus");
        string[] roots = [root];
        Assert.True(ProtectedLocations.Contains(root, roots));
        Assert.True(ProtectedLocations.Contains(Path.Combine(root, "a", "b.png"), roots));
        Assert.False(ProtectedLocations.Contains(root + "-sibling", roots)); // prefix of a name is not containment
        Assert.False(ProtectedLocations.Contains(Path.GetTempPath(), roots));
        Assert.True(ProtectedLocations.Contains(Path.Combine(root, "a", "..", "b.png"), roots));
        Assert.False(ProtectedLocations.Contains(Path.Combine(root, "..", "b.png"), roots));
        Assert.Equal(OperatingSystem.IsWindows(), ProtectedLocations.Contains(Path.Combine(root.ToUpperInvariant(), "x.png"), roots));
    }

    [Fact] public void RelativeDestinationsAreResolvedAgainstTheWorkingDirectory()
    {
        string root = Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "protected-relative"));
        Assert.True(ProtectedLocations.Contains(Path.Combine("protected-relative", "out.png"), [root]));
        Assert.True(ProtectedLocations.Contains(Path.Combine("other", "..", "protected-relative", "x", "y.acs"), [root]));
        Assert.False(ProtectedLocations.Contains("protected-relative-sibling", [root]));
    }

    [Fact] public void ExportValidationUsesTheConfiguredOrPassedRoots()
    {
        string root = Path.Combine(Path.GetTempPath(), "custom-protected-" + Guid.NewGuid().ToString("N"));
        Assert.Throws<ArgumentException>(() => PngExport.ValidateDestination(Path.Combine(root, "out.png"), protectedRoots: [root]));
        Assert.Equal(Path.GetFullPath(Path.Combine(root, "out.png")), PngExport.ValidateDestination(Path.Combine(root, "out.png"), protectedRoots: []));
        Assert.Throws<ArgumentException>(() => PngExport.ValidateDestination(ProtectedTestRoot.Inside("Best", "out.png"))); // default roots
    }

    [Fact] public void SettingsRoundTripNormalizedAndDeduplicated()
    {
        string file = Path.Combine(work, "settings", "protected-directories.json");
        Assert.Empty(ProtectedLocations.LoadSettings(file)); // absent file: nothing configured
        string a = Path.Combine(work, "Library"), b = Path.Combine(work, "Sources");
        var stored = ProtectedLocations.SaveSettings(file, [a + Path.DirectorySeparatorChar, b, Path.Combine(work, "x", "..", "Sources")]);
        Assert.Equal([Full(a), Full(b)], stored);
        Assert.Equal(stored, ProtectedLocations.LoadSettings(file));
        if (OperatingSystem.IsWindows()) Assert.Equal([Full(a)], ProtectedLocations.SaveSettings(file, [a, a.ToUpperInvariant()]));
        Assert.Empty(ProtectedLocations.SaveSettings(file, []));
        Assert.Empty(ProtectedLocations.LoadSettings(file));
        Assert.False(File.Exists(file + ".tmp"));
    }

    [Fact] public void SettingsRejectRelativeEntriesAndDamagedFilesInsteadOfDroppingProtection()
    {
        string file = Path.Combine(work, "protected-directories.json");
        Assert.Throws<ArgumentException>(() => ProtectedLocations.SaveSettings(file, ["relative\\folder"]));
        Assert.Throws<ArgumentException>(() => ProtectedLocations.NormalizeConfigured(" "));
        Assert.False(File.Exists(file)); // nothing written for an invalid list
        File.WriteAllText(file, "{ not json", Encoding.UTF8);
        Assert.Throws<InvalidDataException>(() => ProtectedLocations.LoadSettings(file));
        File.WriteAllText(file, """{"schemaVersion":1,"protectedDirectories":["relative"]}""", Encoding.UTF8);
        Assert.Throws<InvalidDataException>(() => ProtectedLocations.LoadSettings(file));
    }
}
