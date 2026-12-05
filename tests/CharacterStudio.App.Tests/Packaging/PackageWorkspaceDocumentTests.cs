using System.IO;
using CharacterStudio.Core.Packaging;
using Xunit;
using static CharacterStudio.App.Tests.PackageFixtures;

namespace CharacterStudio.App.Tests;

/// <summary>The package document lifecycle (New, Save, Save As, reopen, Close with the unsaved question, read-only packages, recent
/// packages) and the metadata editor.</summary>
public sealed class PackageWorkspaceDocumentTests
{
    const string Main = "Version 1.0\r\n\r\nDim O As Character\r\n\r\nPublic Sub Main()\r\n    Set O = LoadCharacter(\"owl\")\r\n    O.Show\r\n    O.Play \"Wave\"\r\nEnd Sub\r\n";

    static PackageContent Sample(Harness h, Temp temp)
    {
        Assert.NotNull(h.Packages.AddCharacter(temp.Write("owl.acs", Acs(OwlGuid))));
        Assert.NotNull(h.Packages.AddScriptBytes(Utf8(Main), "intro", PackageItemOrigin.Editor, null));
        Assert.NotNull(h.Packages.AddResource(temp.Text("greeting.txt", "Hello")));
        return h.Packages.Document!.Content;
    }

    static string Digest(PackageContent content) => CharacterPackBuilder.Sha256(CharacterPackBuilder.Build(content).Bytes);

    [UiFact]
    public async Task NewPackageIsModifiedSavesAndReopensWithTheSameContent()
    {
        using var temp = new Temp();
        string path = temp.Path("first.charpack");
        string digest;
        using (var h = new Harness())
        {
            Assert.False(h.Packages.HasDocument);
            Assert.True(await h.Packages.NewAsync());
            Assert.True(h.Packages.Document!.IsUntitled);
            Assert.True(h.Packages.Document.IsModified);
            Assert.EndsWith(" *", h.Packages.Title);
            var content = Sample(h, temp);
            digest = Digest(content);

            h.SavePath = path;                                   // an untitled package asks for the path
            Assert.True(await h.Packages.SaveAsync(saveAs: false), h.Packages.Status);
            Assert.True(File.Exists(path));
            Assert.False(h.Packages.Document.IsModified);
            Assert.Equal("first.charpack", h.Packages.Title);
            Assert.Equal(Path.GetFullPath(path), h.Packages.Document.FilePath);
            Assert.Empty(TempFiles(temp.Root));
        }
        using (var h = new Harness())
        {
            Assert.True(await h.Packages.OpenAsync(path), h.Packages.Status);
            Assert.False(h.Packages.Document!.IsModified);
            Assert.False(h.Packages.Document.IsReadOnly);
            var c = h.Packages.Document.Content;
            Assert.Equal(["owl"], c.Characters.Select(x => x.Id));
            Assert.Equal(["intro"], c.Scripts.Select(x => x.Id));
            Assert.Equal(["greeting"], c.Resources.Select(x => x.Id));
            Assert.Equal(Main, c.Scripts[0].Text);
            Assert.Equal(digest, Digest(c));                     // byte-identical package content
            Assert.False(h.Scripts.Session.IsActive);            // opening never runs a script
        }
    }

    [UiFact]
    public async Task SaveAsWritesANewFileAndTheDocumentFollowsIt()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await h.Packages.NewAsync();
        Sample(h, temp);
        h.SavePath = temp.Path("a.charpack");
        Assert.True(await h.Packages.SaveAsync(false));
        h.Packages.AddLanguage("cs");
        Assert.True(h.Packages.Document!.IsModified);
        h.SavePath = temp.Path("sub", "b.charpack");
        Assert.True(await h.Packages.SaveAsync(saveAs: true));
        Assert.Equal(Path.GetFullPath(temp.Path("sub", "b.charpack")), h.Packages.Document.FilePath);
        Assert.False(h.Packages.Document.IsModified);
        Assert.Equal(["en"], PackageFiles.Open(temp.Path("a.charpack")).Content!.Metadata.Languages);       // the old file is unchanged
        Assert.Equal(["en", "cs"], PackageFiles.Open(temp.Path("sub", "b.charpack")).Content!.Metadata.Languages);
        // Save As cancelled: nothing happens
        h.SavePath = null;
        Assert.False(await h.Packages.SaveAsync(saveAs: true));
    }

    [UiFact]
    public async Task CloseAsksAboutUnsavedChangesCancelDiscardAndSave()
    {
        using var temp = new Temp();
        using var h = new Harness();
        var answers = new Queue<UnsavedChoice>([UnsavedChoice.Cancel, UnsavedChoice.Discard]);
        var asked = new List<string>();
        h.Packages.UnsavedPrompt = t => { asked.Add(t); return Task.FromResult(answers.Dequeue()); };

        await h.Packages.NewAsync();
        Sample(h, temp);
        Assert.False(await h.Packages.CloseAsync());             // Cancel keeps the package
        Assert.True(h.Packages.HasDocument);
        Assert.True(await h.Packages.CloseAsync());              // Discard closes it, nothing written
        Assert.False(h.Packages.HasDocument);
        Assert.Equal("", h.Packages.Title);
        Assert.Empty(h.Packages.Tree);
        Assert.Equal(2, asked.Count);
        Assert.Empty(Directory.GetFiles(temp.Root, "*.charpack"));

        // Save: the package is written and closed
        await h.Packages.NewAsync();
        Sample(h, temp);
        string path = temp.Path("saved.charpack");
        h.SavePath = path;
        h.Packages.UnsavedPrompt = _ => Task.FromResult(UnsavedChoice.Save);
        Assert.True(await h.Packages.CloseAsync());
        Assert.False(h.Packages.HasDocument);
        Assert.True(PackageFiles.Open(path).Succeeded);

        // Save whose path dialog is cancelled: the close is cancelled too
        await h.Packages.NewAsync();
        h.SavePath = null;
        Assert.False(await h.Packages.CloseAsync());
        Assert.True(h.Packages.HasDocument);

        // an unmodified package closes without a question
        h.Packages.UnsavedPrompt = _ => Task.FromResult(UnsavedChoice.Discard);
        Assert.True(await h.Packages.OpenAsync(path));
        int count = asked.Count;
        h.Packages.UnsavedPrompt = t => { asked.Add(t); return Task.FromResult(UnsavedChoice.Cancel); };
        Assert.True(await h.Packages.CloseAsync());
        Assert.Equal(count, asked.Count);
    }

    [UiFact]
    public async Task NewerMinorFormatOpensReadOnlyAndCannotBeSavedOrEdited()
    {
        using var temp = new Temp();
        var content = PackageContent.New() with { Characters = [new PackageCharacter { Id = "owl", Bytes = Acs(OwlGuid) }] };
        content = content with { Metadata = content.Metadata with { FormatVersion = "1.1" } };
        string path = temp.Write("newer.charpack", CharacterPackBuilder.Build(content).Bytes);
        byte[] before = File.ReadAllBytes(path);
        using var h = new Harness();
        Assert.True(await h.Packages.OpenAsync(path), h.Packages.Status);
        var doc = h.Packages.Document!;
        Assert.True(doc.IsReadOnly);
        Assert.Contains("1.1", doc.ReadOnlyReason);
        Assert.Contains("(read-only)", h.Packages.Title);
        Assert.False(h.Packages.SaveCommand.CanExecute(null));
        Assert.False(h.Packages.SaveAsCommand.CanExecute(null));
        Assert.False(h.Packages.AddCharacterFileCommand.CanExecute(null));
        h.SavePath = temp.Path("copy.charpack");
        Assert.False(await h.Packages.SaveAsync(saveAs: true));
        Assert.False(File.Exists(temp.Path("copy.charpack")));
        Assert.Null(h.Packages.AddResource(temp.Text("x.txt", "x")));
        h.Packages.AddLanguage("cs");
        Assert.Equal(0, doc.Revision);
        Assert.Equal(before, File.ReadAllBytes(path));
        // it can still be validated
        Assert.NotNull(await h.Packages.ValidateAsync(CharacterRuntime.Pack.PackValidationLevel.Structure));
    }

    [UiFact]
    public async Task RecentPackagesAreRememberedInTheSettingsFile()
    {
        using var temp = new Temp();
        string settingsFile = temp.Path("settings", "script-workspace.json");
        string a = temp.Path("a.charpack"), b = temp.Path("b.charpack");
        using (var h = new Harness(new ScriptSettingsStore(settingsFile)))
        {
            await h.Packages.NewAsync(); Sample(h, temp);
            h.SavePath = a; Assert.True(await h.Packages.SaveAsync(false));
            h.SavePath = b; Assert.True(await h.Packages.SaveAsync(true));
            Assert.Equal([Path.GetFullPath(b), Path.GetFullPath(a)], h.Packages.RecentPackages);
            Assert.True(await h.Packages.CloseAsync());
            Assert.True(await h.Packages.OpenAsync(a));
            Assert.Equal(Path.GetFullPath(a), h.Packages.RecentPackages[0]);
        }
        var reloaded = new ScriptSettingsStore(settingsFile);
        Assert.Equal([Path.GetFullPath(a), Path.GetFullPath(b)], reloaded.Current.RecentPackages);
        using (var h = new Harness(reloaded))
        {
            Assert.True(h.Packages.OpenRecentCommand.CanExecute(a));
            h.Packages.OpenRecentCommand.Execute(b);
            await Until(() => h.Packages.Document?.FilePath == Path.GetFullPath(b));
        }
    }

    [UiFact]
    public async Task OpeningAFileThatIsNotAPackageFailsWithAReason()
    {
        using var temp = new Temp();
        using var h = new Harness();
        string bad = temp.Text("bad.charpack", "not a zip");
        Assert.False(await h.Packages.OpenAsync(bad));
        Assert.False(h.Packages.HasDocument);
        Assert.Contains("bad.charpack", h.Packages.Status);
    }

    [UiFact]
    public async Task MetadataEditorShowsHintsAndCommitsDrafts()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await h.Packages.NewAsync();
        Sample(h, temp);
        h.Packages.Select(null);
        Assert.Equal(PackageCentreKind.Metadata, h.Packages.Centre);
        var editor = Assert.IsType<PackageMetadataEditor>(h.Packages.Editor);
        Assert.Equal("", editor.IdHint);
        Assert.Equal("", editor.VersionHint);
        Assert.Equal(["", "owl"], editor.CharacterIds);
        Assert.Equal(["", "greeting"], editor.TextResources);

        editor.Id = "Not An Id";
        Assert.NotEqual("", editor.IdHint);
        editor.Version = "1.x";
        Assert.NotEqual("", editor.VersionHint);
        editor.RequiredScriptVersion = "one";
        Assert.NotEqual("", editor.RequiredHint);
        Assert.Equal("org.example.new-package", h.Packages.Document!.Content.Metadata.Id);   // drafts are not committed yet

        editor.Id = "org.example.tests";
        editor.Version = "2.0.0-beta.1";
        editor.RequiredScriptVersion = "1.0";
        editor.Name.Plain = "Test package";
        editor.Copyright = "© 2026 Tests";
        Assert.Equal("", editor.IdHint + editor.VersionHint + editor.RequiredHint);
        int revision = h.Packages.Document.Revision;
        editor.Commit();
        var m = h.Packages.Document.Content.Metadata;
        Assert.Equal("org.example.tests", m.Id);
        Assert.Equal("2.0.0-beta.1", m.Version);
        Assert.Equal("Test package", m.Name.Display);
        Assert.Equal("© 2026 Tests", m.Copyright);
        Assert.Equal(revision + 1, h.Packages.Document.Revision);
        editor.Commit();                                                                   // no change: no edit
        Assert.Equal(revision + 1, h.Packages.Document.Revision);
        Assert.Contains("Test package", h.Packages.Tree[0].Title);
        Assert.Contains("org.example.tests", h.Packages.Tree[0].Title + " " + h.Packages.Tree[0].Detail);

        editor.LicenseText = "greeting";                                                   // a choice commits at once
        Assert.Equal("greeting", h.Packages.Document.Content.Metadata.LicenseText);

        // localized name (object form with the package's first language)
        h.Packages.AddLanguage("cs");
        h.Packages.Select(h.Packages.Document.Content.Characters[0].Key);
        h.Packages.Select(null);
        editor = Assert.IsType<PackageMetadataEditor>(h.Packages.Editor);
        editor.Name.IsLocalized = true;
        editor.Name.Entries.Single(e => e.Language == "cs").Text = "Testovací balíček";
        editor.Commit();
        var name = h.Packages.Document.Content.Metadata.Name;
        Assert.True(name.IsLocalized);
        Assert.Equal("Test package", name.For("en"));
        Assert.Equal("Testovací balíček", name.For("cs"));

        // an invalid id committed is reported by validation (the SDK is the authority)
        editor.Id = "Bad Id"; editor.Commit();
        var v = await h.Packages.ValidateAsync(CharacterRuntime.Pack.PackValidationLevel.Structure);
        Assert.True(v!.HasErrors);
    }
}
