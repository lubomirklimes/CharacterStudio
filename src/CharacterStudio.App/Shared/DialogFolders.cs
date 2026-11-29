using System.IO;
using CharacterStudio.Imaging;

namespace CharacterStudio.App;

/// <summary>Initial folders of the file dialogs, derived from what the user has open — never from where the application is built or
/// installed (formerly <c>AppContext.BaseDirectory/../../../../../artifacts/…</c>, which exists only in the development tree).</summary>
public static class DialogFolders
{
    static string Documents => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    /// <summary>The first existing candidate folder that outputs may be written into (not a protected location), else Documents.</summary>
    public static string ForOutput(params string?[] candidates)
    {
        foreach (string? candidate in candidates)
            if (Exists(candidate) && !ProtectedLocations.Contains(candidate!)) return Path.GetFullPath(candidate!);
        return Documents;
    }

    /// <summary>The first existing candidate folder for an Open dialog (protected folders are fine to read from), else Documents.</summary>
    public static string ForOpen(params string?[] candidates)
    {
        foreach (string? candidate in candidates)
            if (Exists(candidate)) return Path.GetFullPath(candidate!);
        return Documents;
    }

    /// <summary>The folder that contains <paramref name="path"/>, or null.</summary>
    public static string? Parent(string? path) => string.IsNullOrEmpty(path) ? null : Path.GetDirectoryName(Path.GetFullPath(path));

    static bool Exists(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return false;
        try { return Directory.Exists(folder); } catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { return false; }
    }
}
