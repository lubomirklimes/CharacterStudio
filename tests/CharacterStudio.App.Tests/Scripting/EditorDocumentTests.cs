using System.IO;
using System.Text;
using CharacterStudio.Tests;
using Xunit;

namespace CharacterStudio.App.Tests;

public sealed class ScriptingEditorDocumentTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "characterstudio-script-" + Guid.NewGuid().ToString("N"));

    public ScriptingEditorDocumentTests() => Directory.CreateDirectory(folder);
    public void Dispose() { try { Directory.Delete(folder, true); } catch (IOException) { } }

    static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];

    [Theory]
    [InlineData(false, "\n")]
    [InlineData(false, "\r\n")]
    [InlineData(true, "\n")]
    [InlineData(true, "\r\n")]
    public void OpenSaveRoundTripKeepsBytes(bool bom, string newline)
    {
        string text = string.Join(newline, "Version 1.0", "' 😀 ünïcode", "Public Sub Main()", "End Sub", "");
        byte[] bytes = [.. bom ? Bom : [], .. Encoding.UTF8.GetBytes(text)];
        string path = Path.Combine(folder, "a.charscript");
        File.WriteAllBytes(path, bytes);

        var doc = ScriptDocument.Open(path);
        Assert.Equal(text, doc.Text);                // no BOM in the text, line ends unchanged
        Assert.Equal(bom, doc.HasByteOrderMark);
        Assert.False(doc.IsModified);
        Assert.Equal("a.charscript", doc.Title);
        doc.Save();
        Assert.Equal(bytes, File.ReadAllBytes(path));

        string copy = Path.Combine(folder, "b.charscript");
        doc.SaveAs(copy);
        Assert.Equal(bytes, File.ReadAllBytes(copy));
        Assert.Equal(copy, doc.FilePath);
        Assert.Equal("b.charscript", doc.Title);
        Assert.False(File.Exists(copy + ".tmp"));
    }

    [Fact]
    public void ModifiedTrackingAndVersions()
    {
        var doc = ScriptDocument.New("Untitled", "Version 1.0\n");
        Assert.True(doc.IsUntitled);
        Assert.False(doc.IsModified);
        int version = doc.Version;
        var changes = new List<string?>();
        doc.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        doc.Text = "Version 1.0\n' x\n";
        Assert.True(doc.IsModified);
        Assert.Equal(version + 1, doc.Version);
        Assert.Contains(nameof(ScriptDocument.IsModified), changes);

        doc.Text = "Version 1.0\n' x\n";              // unchanged text: no new version
        Assert.Equal(version + 1, doc.Version);

        doc.Text = "Version 1.0\n";                    // back to the saved text
        Assert.False(doc.IsModified);
        Assert.Equal(version + 2, doc.Version);

        doc.Text = "﻿Version 1.0\n";              // a BOM is never part of the text
        Assert.Equal("Version 1.0\n", doc.Text);

        Assert.Throws<InvalidOperationException>(doc.Save);
        string path = Path.Combine(folder, "new.charscript");
        doc.Text = "Version 1.0\n' saved\n";
        doc.SaveAs(path);
        Assert.False(doc.IsModified);
        Assert.False(doc.IsUntitled);
        Assert.Equal(Encoding.UTF8.GetBytes("Version 1.0\n' saved\n"), File.ReadAllBytes(path)); // no BOM for a new file
    }

    [Fact]
    public void SavingIntoAProtectedDirectoryIsRefused()
    {
        var doc = ScriptDocument.New("Untitled", "Version 1.0\n");
        var error = Assert.Throws<InvalidOperationException>(() => doc.SaveAs(ProtectedTestRoot.Inside("x.charscript")));
        Assert.Contains("protected", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(ProtectedTestRoot.Inside("x.charscript")));
    }
}
