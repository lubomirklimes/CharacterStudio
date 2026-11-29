using Xunit;
using CharacterStudio.Imaging;

namespace CharacterStudio.Tests;

/// <summary>3B-6 (DI-PROTECTED-ROOTS): default and configured write protection. Configuration only adds roots; the workspace defaults
/// stay protected, so nothing that was protected before becomes writable.</summary>
public sealed class ProtectedLocationsTests
{
    static Func<string, string?> Env(Dictionary<string, string> values) => name => values.GetValueOrDefault(name);
    static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    [Fact] public void DefaultsKeepTheWorkspaceRootsOnWindowsAndNothingElseWithoutConfiguration()
    {
        var windows = ProtectedLocations.Resolve(Env([]), windows: true);
        Assert.Equal(new[] { "C:/Agent/Libraries", "C:/Agent/Apps", "C:/Agent/Src" }.Select(Full), windows);
        Assert.Empty(ProtectedLocations.Resolve(Env([]), windows: false));
        // The process defaults are what every library consumer (CLI, tools, tests) gets without configuring anything.
        Assert.Equal(ProtectedLocations.Defaults, ProtectedLocations.Roots);
        if (OperatingSystem.IsWindows())
            foreach (string root in ProtectedLocations.WorkspaceDefaults) Assert.True(ProtectedLocations.Contains(root + "/sub/file.png"));
    }

    [Fact] public void ConfiguredCorpusAndExtraRootsAreAddedNeverSubstituted()
    {
        string a = Path.Combine(Path.GetTempPath(), "protected-a"), b = Path.Combine(Path.GetTempPath(), "protected-b"), corpus = Path.Combine(Path.GetTempPath(), "my-corpus");
        var roots = ProtectedLocations.Resolve(Env(new() { [ProtectedLocations.RootsVariable] = $"{a}{Path.PathSeparator} {Path.PathSeparator}{b}{Path.DirectorySeparatorChar}{Path.PathSeparator}{a}",
            [ProtectedLocations.CorpusVariable] = corpus }), windows: OperatingSystem.IsWindows());
        Assert.Equal(Full(a), roots[0]); Assert.Equal(Full(b), roots[1]); Assert.Equal(Full(corpus), roots[2]); // duplicates and blanks dropped
        if (OperatingSystem.IsWindows()) Assert.Contains(Full("C:/Agent/Libraries"), roots); // workspace defaults kept
        Assert.True(ProtectedLocations.Contains(Path.Combine(corpus, "x", "y.acs"), roots));
        Assert.True(ProtectedLocations.Contains(b, roots));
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

    [Fact] public void ExportValidationUsesTheConfiguredOrPassedRoots()
    {
        string root = Path.Combine(Path.GetTempPath(), "custom-protected-" + Guid.NewGuid().ToString("N"));
        Assert.Throws<ArgumentException>(() => PngExport.ValidateDestination(Path.Combine(root, "out.png"), protectedRoots: [root]));
        Assert.Equal(Path.GetFullPath(Path.Combine(root, "out.png")), PngExport.ValidateDestination(Path.Combine(root, "out.png"), protectedRoots: []));
        if (OperatingSystem.IsWindows())
            Assert.Throws<ArgumentException>(() => PngExport.ValidateDestination("C:/Agent/Libraries/Best/out.png")); // default roots
    }
}
