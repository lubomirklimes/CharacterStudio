using System.IO;
using CharacterStudio.Imaging;

namespace CharacterStudio.Tests;

/// <summary>One temporary protected directory per test process, added once to <see cref="ProtectedLocations.Roots"/>, so tests check
/// write protection without depending on any machine's configuration. The folder is created (empty) so dialogs can start there.</summary>
internal static class ProtectedTestRoot
{
    static readonly Lazy<string> root = new(() =>
    {
        string path = Path.Combine(Path.GetTempPath(), "characterstudio-protected-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        lock (typeof(ProtectedLocations)) ProtectedLocations.Roots = [.. ProtectedLocations.Roots, path];
        return path;
    });

    /// <summary>The protected directory (full path).</summary>
    public static string Root => root.Value;
    /// <summary>A path inside the protected directory.</summary>
    public static string Inside(params string[] parts) => Path.Combine([root.Value, .. parts]);
}
