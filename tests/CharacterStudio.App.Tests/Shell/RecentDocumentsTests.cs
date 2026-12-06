using System.IO;
using Xunit;

namespace CharacterStudio.App.Tests;

/// <summary>The application's recent documents: one list for every editor, persisted, deduplicated, migrated from the former lists.</summary>
public sealed class RecentDocumentsTests
{
    [Fact]
    public void TheStartListShowsTheFiveMostRecentDocumentsOfAllEditors()
    {
        using var kit = new ShellTestKit();
        var store = new RecentDocumentsStore(kit.Path("recent.json"));
        string[] files = ["a.acs", "b.charscript", "c.charpack", "d.charscript", "e.acs", "f.charpack", "g.charscript"];
        var start = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < files.Length; i++) store.Add(kit.Write(files[i], "x"), "", start.AddMinutes(i));
        var top = store.Top();
        Assert.Equal(RecentDocumentsStore.StartListSize, top.Count);
        Assert.Equal(["g.charscript", "f.charpack", "e.acs", "d.charscript", "c.charpack"], top.Select(r => r.FileName));
        Assert.Equal([DocumentKind.Script, DocumentKind.Package, DocumentKind.Character, DocumentKind.Script, DocumentKind.Package], top.Select(r => r.Kind));
        Assert.Equal(files.Length, new RecentDocumentsStore(kit.Path("recent.json")).Items.Count);            // persisted
    }

    [Fact]
    public void ARecentEntryIsAnnouncedByItsTitleNotItsTypeName()
    {
        using var kit = new ShellTestKit();
        string file = kit.Write("Guide.charscript", "x");
        var item = new RecentDocumentItem(new RecentDocument(file, DocumentKind.Script, "", DateTime.UtcNow), DateTime.Now);
        Assert.Equal(item.AutomationName, item.ToString());
        Assert.StartsWith(item.Title + ",", item.ToString());
        Assert.DoesNotContain(nameof(RecentDocumentItem), item.ToString());
    }

    [Fact]
    public void ADiagnosticsFindingIsAnnouncedByItsTextNotItsTypeName()
    {
        var issue = new CharacterStudio.Core.DiagnosticIssue("edge-halo", "Edge halo", "Explanation", CharacterStudio.Core.IssueSeverity.Warning,
            CharacterStudio.Core.IssueConfidence.Deterministic, default, new CharacterStudio.Core.DiagnosticLocation(0, 1) { AnimationName = "Wave" }, [], null, []);
        var row = new FindingRow(issue);
        Assert.Equal($"{row.Line1}: Edge halo", row.ToString());
    }

    [Fact]
    public void EquivalentWindowsPathsAreOneEntryAndTheLatestUseWins()
    {
        using var kit = new ShellTestKit();
        string file = kit.Write(Path.Combine("folder", "Guide.charscript"), "x");
        var store = new RecentDocumentsStore(null);
        store.Add(file);
        store.Add(file.ToUpperInvariant());
        store.Add(Path.Combine(kit.Root, "folder", "..", "folder", "guide.CHARSCRIPT"));
        store.Add(file.Replace(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var only = Assert.Single(store.Items);
        Assert.True(DocumentKinds.SamePath(file, only.Path));
        Assert.Equal(DocumentKind.Script, only.Kind);
    }

    [Fact]
    public void ProjectsAreRecordedByTheirManifestAndUnsupportedOrTemporaryFilesAreIgnored()
    {
        using var kit = new ShellTestKit();
        string manifest = kit.Write(Path.Combine("Owl", "agentstudio.project.json"), "{}");
        var store = new RecentDocumentsStore(null);
        store.Add(manifest, "Owl");
        store.Add(kit.Write("notes.txt", "x"));
        store.Add(Path.Combine(Path.GetTempPath(), "CharacterStudio", "package-characters", "abc", "owl.acs"));
        var project = Assert.Single(store.Items);
        Assert.Equal((DocumentKind.Project, "Owl", "Project"), (project.Kind, project.FileName, project.KindLabel));
        Assert.Equal(EditorKind.Character, project.Editor);
    }

    [Fact]
    public void MissingFilesAreReportedAndCanBeRemoved()
    {
        using var kit = new ShellTestKit();
        string kept = kit.Write("kept.acs", "x"), gone = kit.Write("gone.charpack", "x");
        var store = new RecentDocumentsStore(kit.Path("recent.json"));
        store.Add(gone); store.Add(kept);
        File.Delete(gone);
        Assert.Equal([true, false], store.Items.Select(r => r.Exists));
        store.Remove(kept.ToUpperInvariant());
        Assert.Equal([gone], store.Items.Select(r => r.Path));
        Assert.Equal(1, store.RemoveMissing());
        Assert.Empty(new RecentDocumentsStore(kit.Path("recent.json")).Items);
    }

    [Fact]
    public void AMissingOrDamagedListGivesAnEmptyListAndTheFormerListsAreMergedOnce()
    {
        using var kit = new ShellTestKit();
        File.WriteAllText(kit.Path("damaged.json"), "{ damaged");
        Assert.Empty(new RecentDocumentsStore(kit.Path("damaged.json")).Items);

        string acs = kit.Write("owl.acs", "x"), script = kit.Write("intro.charscript", "x"), package = kit.Write("demo.charpack", "x");
        string legacy = kit.Path("recent-files.json");
        File.WriteAllText(legacy, $$"""[{"Path":{{System.Text.Json.JsonSerializer.Serialize(acs)}},"IsProject":false,"Name":"Owl","LastUsedUtc":"2026-11-30T10:00:00Z"}]""");
        var scripts = new ScriptSettingsStore(null);
        scripts.Remember(script); scripts.RememberPackage(package);
        var store = new RecentDocumentsStore(kit.Path("recent-documents.json"), [legacy], () => scripts.Current);
        Assert.Equal([acs, package, script], store.Items.Select(r => r.Path));
        Assert.Equal("Earlier", store.Items[1].WhenText(DateTime.Now));                                    // the former script/package lists kept no times
        Assert.False(File.Exists(kit.Path("recent-documents.json")));                                     // nothing is written until something changes
        store.Add(script);
        Assert.Equal([script, acs, package], new RecentDocumentsStore(kit.Path("recent-documents.json"), [legacy], () => new ScriptSettings()).Items.Select(r => r.Path));
    }

    [Fact]
    public void TimesReadAsTodayYesterdayOrADate()
    {
        var now = new DateTime(2026, 12, 5, 15, 0, 0, DateTimeKind.Local);
        RecentDocument At(DateTime local) => new(@"C:\x.acs", DocumentKind.Character, "", local.ToUniversalTime());
        Assert.StartsWith("Today ", At(now.AddHours(-1)).WhenText(now));
        Assert.StartsWith("Yesterday ", At(now.AddDays(-1)).WhenText(now));
        Assert.StartsWith("Dec 2, 2026 ", At(now.AddDays(-3)).WhenText(now));
    }
}
