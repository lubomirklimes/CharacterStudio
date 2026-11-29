using CharacterRuntime.Acs;
namespace CharacterStudio.Imaging;

/// <summary>Local PNG export safety shared by the viewer and CLI.</summary>
public static class PngExport
{
    public static string SuggestedName(string source, string animation) =>
        Sanitize(Path.GetFileNameWithoutExtension(source)) + "-" + Sanitize(animation) + ".png";

    public static string Sanitize(string name)
    {
        const string invalid = "<>:\"/\\|?*";
        string clean = new(name.Select(c => c < 32 || invalid.Contains(c) ? '_' : c).ToArray());
        clean = clean.Trim().TrimEnd('.', ' ');
        if (clean.Length == 0) clean = "animation";
        if (clean.Length > 80) clean = clean[..80].TrimEnd('.', ' ');
        string stem = clean.Split('.')[0];
        if (new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" }.Contains(stem, StringComparer.OrdinalIgnoreCase))
            clean = "_" + clean;
        return clean;
    }

    public static string ValidateDestination(string path, string? original = null, IEnumerable<string>? protectedRoots = null, string extension = ".png")
    {
        string output = Path.GetFullPath(path);
        if (!Path.GetExtension(output).Equals(extension, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Choose a {extension} output file.");
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (original != null && output.Equals(Path.GetFullPath(original), comparison))
            throw new ArgumentException("The original source file cannot be an export destination.");
        if (ProtectedLocations.Contains(output, protectedRoots))
            throw new ArgumentException("Exports cannot be written into read-only reference or corpus directories.");
        // Reject links/junctions rather than following an apparent safe path into the read-only corpus.
        for (string? candidate = output; candidate != null; candidate = Path.GetDirectoryName(candidate))
            if ((File.Exists(candidate) || Directory.Exists(candidate)) && (File.GetAttributes(candidate) & FileAttributes.ReparsePoint) != 0)
                throw new ArgumentException("Export paths through symbolic links or junctions are not supported.");
        return output;
    }

    public static void Write(string path, RgbaBitmap bitmap, CancellationToken cancellation = default, string? original = null)
    {
        string output = ValidateDestination(path, original);
        AtomicFile.Write(output, stream => PngWriter.Write(stream, bitmap, cancellation), cancellation);
    }
}

/// <summary>Writes into a unique sibling temporary file, then replaces the destination with a same-directory rename.</summary>
public static class AtomicFile
{
    public static void Write(string destination, Action<Stream> write, CancellationToken cancellation = default)
    {
        string output = Path.GetFullPath(destination), directory = Path.GetDirectoryName(output)!;
        cancellation.ThrowIfCancellationRequested();
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, ".agentstudio-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                write(stream); cancellation.ThrowIfCancellationRequested(); stream.Flush(true);
            }
            cancellation.ThrowIfCancellationRequested();
            File.Move(temporary, output, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
