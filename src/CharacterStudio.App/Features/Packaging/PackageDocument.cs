using System.IO;
using CharacterStudio.Core.Packaging;

namespace CharacterStudio.App;

/// <summary>
/// The package open in the Package workspace: its editable authoring state (<see cref="Content"/>, immutable snapshots replaced on every
/// edit), the <c>.charpack</c> file it was opened from or saved to, and whether it changed since. The document is the package file itself:
/// Save writes a CharacterPack that the SDK opens again (CharacterStudio adds no project format of its own); external source files are
/// read once when they are added and never written.
/// </summary>
public sealed class PackageDocument : ScriptObservable
{
    PackageContent content;
    string? filePath;
    int revision, savedRevision;

    PackageDocument(PackageContent content, string? path, string? readOnlyReason, IReadOnlyList<string> notes)
    {
        this.content = content; filePath = path; ReadOnlyReason = readOnlyReason; OpenNotes = notes;
    }

    public static PackageDocument New(PackageContent content) => new(content, null, null, []) { savedRevision = -1 };
    public static PackageDocument Opened(PackageContent content, string path, string? readOnlyReason, IReadOnlyList<string> notes) => new(content, Path.GetFullPath(path), readOnlyReason, notes);

    /// <summary>The current authoring state (an immutable snapshot).</summary>
    public PackageContent Content => content;
    /// <summary>Increases with every edit; validation results and run snapshots name the revision they were made from.</summary>
    public int Revision => revision;
    public string? FilePath => filePath;
    public bool IsUntitled => filePath is null;
    public string Title => filePath is null ? "Untitled package" : Path.GetFileName(filePath);
    public bool IsModified => revision != savedRevision;
    /// <summary>Why the package can be inspected but not saved (a newer format minor version), or null.</summary>
    public string? ReadOnlyReason { get; }
    public bool IsReadOnly => ReadOnlyReason is not null;
    /// <summary>Notes from opening (entries whose bytes do not match the manifest).</summary>
    public IReadOnlyList<string> OpenNotes { get; }

    /// <summary>Raised after every change of <see cref="Content"/>.</summary>
    public event EventHandler? ContentChanged;

    /// <summary>Replaces the authoring state (one edit).</summary>
    public void Update(PackageContent next)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (ReferenceEquals(next, content)) return;
        if (IsReadOnly) throw new InvalidOperationException(ReadOnlyReason);
        bool was = IsModified;
        content = next; revision++;
        Changed(nameof(Content)); Changed(nameof(Revision));
        if (was != IsModified) Changed(nameof(IsModified));
        ContentChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The content was written to <paramref name="path"/>; the document is now that file and unmodified.</summary>
    public void MarkSaved(string path)
    {
        filePath = Path.GetFullPath(path);
        savedRevision = revision;
        Changed(nameof(FilePath)); Changed(nameof(Title)); Changed(nameof(IsUntitled)); Changed(nameof(IsModified));
    }

    /// <summary>Every local file an item was read from in this session (a package is never written over one of them).</summary>
    public IEnumerable<string> SourceFiles => content.Items.Select(i => i.SourcePath).OfType<string>();
}
