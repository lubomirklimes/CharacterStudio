using CharacterStudio.Imaging;

namespace CharacterStudio.Cli;

/// <summary>
/// Input and output path rules shared by every command that reads or writes files.
/// <list type="bullet">
/// <item>Outputs are never written into a protected directory (<see cref="ProtectedLocations"/>), never through a symbolic link or
/// junction, and never onto an input.</item>
/// <item>A file output is written to a temporary file next to it and moved into place only when complete; an existing file is replaced only
/// with <c>--overwrite</c> (<see cref="WriteFile"/>).</item>
/// <item>A folder output is staged in a sibling folder and published only when complete (<see cref="FolderExport"/>).</item>
/// </list>
/// </summary>
static class Outputs
{
    static StringComparison Comparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    static string Full(string path, string what)
    {
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new UsageException($"The {what} is not a valid path: \"{path}\".");
        }
    }

    /// <summary>An existing input file (full path).</summary>
    public static string ExistingFile(string path, string what)
    {
        string full = Full(path, what);
        if (Directory.Exists(full)) throw new CommandException(ErrorCodes.NotFound, $"The {what} is a folder, not a file: {full}");
        return File.Exists(full) ? full : throw new CommandException(ErrorCodes.NotFound, $"The {what} does not exist: {full}");
    }

    /// <summary>An existing input folder (full path).</summary>
    public static string ExistingFolder(string path, string what)
    {
        string full = Full(path, what);
        if (File.Exists(full)) throw new CommandException(ErrorCodes.NotFound, $"The {what} is a file, not a folder: {full}");
        return Directory.Exists(full) ? full : throw new CommandException(ErrorCodes.NotFound, $"The {what} does not exist: {full}");
    }

    public static bool IsInside(string path, string folder)
    {
        string p = Path.TrimEndingDirectorySeparator(path), f = Path.TrimEndingDirectorySeparator(folder);
        return p.Equals(f, Comparison) || p.StartsWith(f + Path.DirectorySeparatorChar, Comparison);
    }

    /// <summary>A usage error unless <paramref name="path"/> ends with <paramref name="extension"/> (checked before any input is read).</summary>
    public static void RequireExtension(string path, string option, string extension)
    {
        if (!Path.GetExtension(path.TrimEnd()).Equals(extension, StringComparison.OrdinalIgnoreCase))
            throw new UsageException($"{option} must name a {extension} file.");
    }

    /// <summary>
    /// Validates an output path given with <paramref name="option"/>: a valid path with the required <paramref name="extension"/> (usage
    /// error otherwise), outside every protected directory, not an input file and not inside an input folder, and not through a symbolic
    /// link or junction. Existence is checked separately (it depends on the command's overwrite rule). Returns the full path.
    /// </summary>
    public static string Destination(string path, string option, string? extension = null, IEnumerable<string>? inputFiles = null, IEnumerable<string>? inputFolders = null)
    {
        string full = Full(path, option + " path");
        if (extension is not null && !Path.GetExtension(full).Equals(extension, StringComparison.OrdinalIgnoreCase))
            throw new UsageException($"{option} must name a {extension} file.");
        if (ProtectedLocations.Contains(full))
            throw new CommandException(ErrorCodes.ProtectedDirectory, $"{full} is inside a protected directory; nothing was written.");
        foreach (string input in inputFiles ?? [])
            if (full.Equals(Path.GetFullPath(input), Comparison))
                throw new CommandException(ErrorCodes.InvalidDestination, $"The output cannot be the input file: {full}");
        foreach (string folder in inputFolders ?? [])
            if (IsInside(full, Path.GetFullPath(folder)))
                throw new CommandException(ErrorCodes.InvalidDestination, $"The output cannot be inside the input folder {Path.GetFullPath(folder)}: {full}");
        NoLinks(full);
        return full;
    }

    /// <summary>Refuses a path whose existing part runs through a symbolic link or junction (it could lead into a protected directory).</summary>
    public static void NoLinks(string full)
    {
        for (string? candidate = full; candidate != null; candidate = Path.GetDirectoryName(candidate))
            if ((File.Exists(candidate) || Directory.Exists(candidate)) && (File.GetAttributes(candidate) & FileAttributes.ReparsePoint) != 0)
                throw new CommandException(ErrorCodes.InvalidDestination, $"Output paths through symbolic links or junctions are not supported: {candidate}");
    }

    /// <summary>Refuses an output that must be new (compile-project, decompile, export-acd).</summary>
    public static void MustNotExist(string full)
    {
        if (File.Exists(full) || Directory.Exists(full))
            throw new CommandException(ErrorCodes.OutputExists, $"The output exists: {full}. This command never replaces existing files or folders; choose a new path.");
    }

    /// <summary>Refuses an existing file output without <paramref name="overwrite"/>, and a folder with the output's name.</summary>
    public static void CheckFile(string full, bool overwrite)
    {
        if (Directory.Exists(full)) throw new CommandException(ErrorCodes.OutputExists, "A folder has the output's name: " + full);
        if (File.Exists(full) && !overwrite)
            throw new CommandException(ErrorCodes.OutputExists, $"The output exists: {full}. Pass --overwrite to replace it.");
    }

    /// <summary>Writes a file output through a temporary file in the same folder, moved into place only when complete: an interrupted or
    /// failed write leaves an existing output unchanged and no temporary file. Without <paramref name="overwrite"/> an output created
    /// meanwhile by someone else is not replaced either.</summary>
    public static void WriteFile(string full, bool overwrite, Action<Stream> write, CancellationToken cancellation = default)
    {
        CheckFile(full, overwrite);
        string folder = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(folder);
        string temporary = Path.Combine(folder, ".characterstudio-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                write(stream);
                stream.Flush(true);
            }
            cancellation.ThrowIfCancellationRequested();
            ConsoleCancellation.TestInterrupt("publish");
            NoLinks(full);
            try { File.Move(temporary, full, overwrite); }
            catch (IOException) when (!overwrite && (File.Exists(full) || Directory.Exists(full)))
            {
                throw new CommandException(ErrorCodes.OutputExists, $"The output was created by another process meanwhile: {full}. Pass --overwrite to replace it.");
            }
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}

/// <summary>
/// A folder output (export-frames). Policy:
/// <list type="bullet">
/// <item>A new folder, or an existing empty folder, is used directly.</item>
/// <item>An existing folder that is not empty is refused (<c>destination-not-empty</c>) unless <c>--overwrite</c> is given; then only the
/// files the command owns (<see cref="Owns"/>) are replaced or, when stale, deleted. Other files and every subfolder are kept; nothing is
/// deleted recursively.</item>
/// <item>Everything is first written to a staging folder next to the destination. A new destination is published by renaming the staging
/// folder; into an existing folder the manifest is removed first and written last, so a folder with a manifest is always complete.</item>
/// <item>A failure or Ctrl+C before publishing removes the staging folder and leaves the destination unchanged.</item>
/// </list>
/// </summary>
sealed class FolderExport : IDisposable
{
    readonly Func<string, bool> owns;
    readonly string manifest;
    public string Destination { get; }
    public string Staging { get; }

    FolderExport(string destination, string staging, Func<string, bool> owns, string manifest)
    {
        Destination = destination; Staging = staging; this.owns = owns; this.manifest = manifest;
    }

    public bool Owns(string fileName) => owns(fileName);

    /// <summary>Checks the destination against the policy without writing anything (before a long decode).</summary>
    public static void Check(string destination, bool overwrite, Func<string, bool> owns, IEnumerable<string>? inputFiles = null)
    {
        if (File.Exists(destination)) throw new CommandException(ErrorCodes.OutputExists, "A file has the destination folder's name: " + destination);
        if (!Directory.Exists(destination)) return;
        var entries = Directory.GetFileSystemEntries(destination);
        if (entries.Length > 0 && !overwrite)
            throw new CommandException(ErrorCodes.DestinationNotEmpty,
                $"The destination folder is not empty: {destination}. Pass --overwrite to replace the files this command writes there (other files are kept).");
        foreach (string entry in entries)
            if (Directory.Exists(entry) && owns(Path.GetFileName(entry)))
                throw new CommandException(ErrorCodes.InvalidDestination, "A folder has the name of an output file: " + entry);
        // an input in the destination folder named like an output file would be replaced
        foreach (string input in (inputFiles ?? []).Select(Path.GetFullPath))
            if (Path.GetDirectoryName(input) is { } folder && Outputs.IsInside(folder, destination) && Outputs.IsInside(destination, folder) && owns(Path.GetFileName(input)))
                throw new CommandException(ErrorCodes.InvalidDestination, "The input file has the name of an output file: " + input);
    }

    /// <summary>Checks the destination again and creates the staging folder.</summary>
    public static FolderExport Begin(string destination, bool overwrite, Func<string, bool> owns, string manifest, IEnumerable<string>? inputFiles = null)
    {
        Check(destination, overwrite, owns, inputFiles);
        string parent = Path.GetDirectoryName(destination) ?? throw new CommandException(ErrorCodes.InvalidDestination, "A drive root cannot be an export folder: " + destination);
        Directory.CreateDirectory(parent);
        string staging = Path.Combine(parent, ".characterstudio-staging-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        return new FolderExport(destination, staging, owns, manifest);
    }

    public string StagedPath(string fileName) => Path.Combine(Staging, fileName);

    /// <summary>Moves the staged files into the destination (see the class remarks).</summary>
    public void Publish(CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        ConsoleCancellation.TestInterrupt("publish");
        Outputs.NoLinks(Destination);
        if (!Directory.Exists(Destination))
        {
            try { Directory.Move(Staging, Destination); return; }
            catch (IOException) when (Directory.Exists(Destination) || File.Exists(Destination))
            {
                throw new CommandException(ErrorCodes.OutputExists, "The destination was created by another process meanwhile: " + Destination);
            }
        }
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var staged = Directory.GetFiles(Staging).Select(f => Path.GetFileName(f)!).ToHashSet(comparer);
        string target = Path.Combine(Destination, manifest);
        if (File.Exists(target)) File.Delete(target);
        foreach (string name in staged.Where(n => !comparer.Equals(n, manifest)).Order(StringComparer.Ordinal))
            File.Move(Path.Combine(Staging, name), Path.Combine(Destination, name), true);
        foreach (string file in Directory.GetFiles(Destination))
        {
            string name = Path.GetFileName(file);
            if (owns(name) && !staged.Contains(name)) File.Delete(file);
        }
        if (staged.Contains(manifest)) File.Move(Path.Combine(Staging, manifest), target, true);
        Directory.Delete(Staging);
    }

    /// <summary>Removes the staging folder (only the folder this export created) when it was not published.</summary>
    public void Dispose()
    {
        if (Directory.Exists(Staging)) Directory.Delete(Staging, true);
    }
}
