using System.IO;
using System.Text;
using CharacterStudio.Imaging;

namespace CharacterStudio.App;

/// <summary>
/// One CharacterScript source document (<c>.charscript</c>, UTF-8) open in the Script workspace, or an untitled one. <see cref="Text"/> is
/// the exact editor text without a byte-order mark: a mark read from the file is remembered and written back, so a round trip preserves the
/// file. <see cref="Version"/> increases with every text change; analyses and execution snapshots name the version they were made from.
/// </summary>
public sealed class ScriptDocument : ScriptObservable
{
    public const string Extension = ".charscript";
    public const string FileFilter = "CharacterScript (*.charscript)|*.charscript|All files (*.*)|*.*";
    static readonly UTF8Encoding Utf8 = new(false), Utf8Bom = new(true);
    string text, savedText, title;
    string? filePath;
    int version;

    ScriptDocument(string title, string text, string? path, bool bom)
    {
        this.title = title; this.text = savedText = text; filePath = path; HasByteOrderMark = bom;
    }

    /// <summary>A new untitled document with the given text (unsaved; <see cref="IsModified"/> only after an edit).</summary>
    public static ScriptDocument New(string title, string text) => new(title, StripBom(text, out _), null, false);

    /// <summary>A script entry of the open package (<see cref="IScriptPackageLink"/>): Save applies the text to the package; there is no file.</summary>
    public static ScriptDocument Embedded(IScriptPackageLink link, string text)
    {
        ArgumentNullException.ThrowIfNull(link);
        return new(EmbeddedTitle(link), StripBom(text, out _), null, false) { Package = link };
    }

    static string EmbeddedTitle(IScriptPackageLink link) => $"{link.ItemTitle} — {link.PackageTitle}";

    /// <summary>The package script entry this document edits, or null for a standalone document.</summary>
    public IScriptPackageLink? Package { get; private set; }
    public bool IsEmbedded => Package is not null;

    /// <summary>The package entry was renamed or the package retitled: the document's title follows.</summary>
    public void RefreshEmbeddedTitle() { if (Package is { } link) Title = EmbeddedTitle(link); }

    /// <summary>Applies the text to the package's script entry (the Save of an embedded document).</summary>
    public void ApplyToPackage()
    {
        if (Package is not { } link) throw new InvalidOperationException("The document is not part of a package.");
        if (!link.IsAlive) throw new InvalidOperationException("The script is no longer part of the open package; use Save As to keep the text in a file.");
        if (!link.Apply(text, out var problem)) throw new InvalidOperationException(problem ?? "The package did not accept the text.");
        MarkSaved();
    }

    /// <summary>Reads a script file (UTF-8; a byte-order mark is stripped from the text and remembered). Invalid UTF-8 is decoded with
    /// replacement characters; the SDK parse of the text then reports the problem.</summary>
    public static ScriptDocument Open(string path)
    {
        string full = Path.GetFullPath(path);
        byte[] bytes = File.ReadAllBytes(full);
        bool bom = bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]);
        string content = Utf8.GetString(bom ? bytes.AsSpan(3) : bytes);
        return new(Path.GetFileName(full), content, full, bom);
    }

    public string Title { get => title; private set => Set(ref title, value); }
    public string? FilePath { get => filePath; private set { if (Set(ref filePath, value)) Changed(nameof(IsUntitled)); } }
    public bool IsUntitled => filePath is null && Package is null;
    public bool HasByteOrderMark { get; private set; }
    /// <summary>The text differs from the last opened or saved text.</summary>
    public bool IsModified => text != savedText;
    /// <summary>Increases with every change of <see cref="Text"/>.</summary>
    public int Version => version;

    /// <summary>The exact source text (no byte-order mark).</summary>
    public string Text
    {
        get => text;
        set
        {
            value = StripBom(value ?? "", out _);
            if (value == text) return;
            bool wasModified = IsModified;
            text = value; version++;
            Changed(); Changed(nameof(Version));
            if (wasModified != IsModified) Changed(nameof(IsModified));
        }
    }

    /// <summary>Writes the document to its file.</summary>
    public void Save()
    {
        if (Package is not null) { ApplyToPackage(); return; }
        if (filePath is null) throw new InvalidOperationException("The document has no file yet: use Save As.");
        Write(filePath);
    }

    /// <summary>Writes the document to <paramref name="path"/> and makes it the document's file.</summary>
    public void SaveAs(string path)
    {
        string full = Path.GetFullPath(path);
        Write(full);
        // Save As of a package script makes a standalone copy: the document leaves the package (which keeps its last applied text).
        Package = null; Changed(nameof(Package)); Changed(nameof(IsEmbedded)); Changed(nameof(IsUntitled));
        FilePath = full; Title = Path.GetFileName(full);
    }

    void Write(string path)
    {
        if (ProtectedLocations.Contains(path))
            throw new InvalidOperationException($"{path} is inside a protected directory (Open ▾ › Settings…); choose another folder.");
        string temp = path + ".tmp";
        File.WriteAllText(temp, text, HasByteOrderMark ? Utf8Bom : Utf8);
        File.Move(temp, path, overwrite: true);
        MarkSaved();
    }

    /// <summary>The current text is now the saved text.</summary>
    public void MarkSaved()
    {
        bool was = IsModified;
        savedText = text;
        if (was) Changed(nameof(IsModified));
    }

    static string StripBom(string value, out bool stripped)
    {
        stripped = value.Length > 0 && value[0] == '﻿';
        return stripped ? value[1..] : value;
    }

    public override string ToString() => Title + (IsModified ? " *" : "");
}
