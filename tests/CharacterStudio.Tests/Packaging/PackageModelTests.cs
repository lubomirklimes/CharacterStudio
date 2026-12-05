using System.Text.Json;
using CharacterRuntime.Pack;
using CharacterRuntime.Script;
using CharacterStudio.Core.Packaging;
using Xunit;
using static CharacterStudio.Tests.PackageTestKit;

namespace CharacterStudio.Tests;

/// <summary>The authoring model (<see cref="PackageContent"/>), package metadata and character items.</summary>
public sealed class PackageModelTests : PackageTempFolder
{
    // ───────────────────────── model ─────────────────────────

    [Fact]
    public void NewHasDocumentedDefaults()
    {
        var c = PackageContent.New();
        Assert.Equal("1.0", c.Metadata.FormatVersion);
        Assert.Equal("org.example.new-package", c.Metadata.Id);
        Assert.Equal("1.0.0", c.Metadata.Version);
        Assert.False(c.Metadata.Name.IsLocalized);
        Assert.Equal("New package", c.Metadata.Name.Text);
        Assert.Equal(["en"], c.Metadata.Languages!);
        Assert.Equal(PackageScripts.SupportedVersionText, c.Metadata.RequiredScriptVersion);
        Assert.Equal("1.0", PackageScripts.SupportedVersionText);
        Assert.Empty(c.Characters); Assert.Empty(c.Scripts); Assert.Empty(c.Resources);
        Assert.False(c.WriteEmptyScripts); Assert.False(c.WriteEmptyResources);
        Assert.Null(c.Metadata.Description); Assert.Null(c.Metadata.Authors); Assert.Null(c.Metadata.License);

        var custom = PackageContent.New("org.test.x", "X", "cs");
        Assert.Equal("org.test.x", custom.Metadata.Id);
        Assert.Equal(["cs"], custom.Metadata.Languages!);
    }

    [Fact]
    public void NewPackageWithoutItemsIsEmptyPackageAndOneCharacterMakesItValid()
    {
        var v = PackageFiles.Validate(PackageContent.New(), PackValidationLevel.Structure);
        Assert.Contains(v.Diagnostics, d => d.Code == PackCodes.EmptyPackage && d.Item is null);
        AssertValid(PackageContent.New() with { Characters = [Panda()] }, PackValidationLevel.Deep);
    }

    [Fact]
    public void WithAddsReplacesByKeyAndWithoutRemoves()
    {
        var panda = Panda();
        var owl = Owl();
        var script = Script("intro", MainScript);
        var res = Resource("note", "text/plain", Utf8("x"));
        var c = PackageContent.New().With(panda).With(owl).With(script).With(res);
        Assert.Equal([panda, owl], c.Characters);
        Assert.Equal([script], c.Scripts);
        Assert.Equal([res], c.Resources);
        Assert.Equal(4, c.Items.Count());
        Assert.Same(owl, c.Find(owl.Key));
        Assert.Null(c.Find(Guid.NewGuid()));

        // replacing keeps the key and the position
        var renamed = panda with { Id = "bear" };
        Assert.Equal(panda.Key, renamed.Key);
        var replaced = c.With(renamed);
        Assert.Equal(["bear", "owl"], replaced.Characters.Select(x => x.Id));
        Assert.Same(c.Scripts, replaced.Scripts);
        Assert.Equal("panda", c.Characters[0].Id);   // immutable: the original is unchanged

        var removed = replaced.Without(panda.Key).Without(res.Key);
        Assert.Equal(["owl"], removed.Characters.Select(x => x.Id));
        Assert.Empty(removed.Resources);
        Assert.Single(removed.Scripts);
        Assert.Equal(removed.Items.Count(), removed.Without(Guid.NewGuid()).Items.Count());
    }

    [Fact]
    public void ItemsHaveDistinctKeysAndKinds()
    {
        PackageItem[] items = [Panda(), Script("intro", MainScript), Resource("r", "text/plain", Utf8("x"))];
        Assert.Equal(["character", "script", "resource"], items.Select(i => i.Kind));
        Assert.Equal(3, items.Select(i => i.Key).Distinct().Count());
        Assert.All(items, i => Assert.Equal(PackageItemOrigin.Editor, i.Origin));
        Assert.All(items, i => Assert.Null(i.Path));
    }

    // ───────────────────────── metadata ─────────────────────────

    [Fact]
    public void PackageTextForms()
    {
        var plain = PackageText.Plain("Hi");
        Assert.False(plain.IsLocalized);
        Assert.Equal("Hi", plain.Display);
        Assert.Equal("Hi", plain.For("cs"));
        var loc = PackageText.Localized([new("en", "Hi"), new("cs", "Ahoj")]);
        Assert.True(loc.IsLocalized);
        Assert.Equal("Hi", loc.Display);
        Assert.Equal("Ahoj", loc.For("CS"));
        Assert.Null(loc.For("de"));
        Assert.True(loc.ContentEquals(PackageText.Localized([new("en", "Hi"), new("cs", "Ahoj")])));
        Assert.False(loc.ContentEquals(PackageText.Localized([new("cs", "Ahoj"), new("en", "Hi")])));
        Assert.False(loc.ContentEquals(null));
    }

    [Fact]
    public void LocalizedTextBothFormsRoundTrip()
    {
        var content = Simple() with
        {
            Metadata = Simple().Metadata with
            {
                Languages = ["en", "cs"],
                Name = PackageText.Localized([new("en", "Name"), new("cs", "Jméno")]),
                Description = PackageText.Plain("Plain description"),
            },
        };
        var built = CharacterPackBuilder.Build(content);
        using (var json = JsonDocument.Parse(built.ManifestJson))
        {
            Assert.Equal(JsonValueKind.Object, json.RootElement.GetProperty("name").ValueKind);
            Assert.Equal(["en", "cs"], json.RootElement.GetProperty("name").EnumerateObject().Select(p => p.Name));
            Assert.Equal(JsonValueKind.String, json.RootElement.GetProperty("description").ValueKind);
        }
        var opened = SaveAndOpen(content);
        Assert.True(opened.Metadata.Name.IsLocalized);
        Assert.True(opened.Metadata.Name.ContentEquals(content.Metadata.Name));
        Assert.False(opened.Metadata.Description!.IsLocalized);
        Assert.Equal("Plain description", opened.Metadata.Description.Text);
    }

    [Fact]
    public void LocalizedTextWithoutThePackagesFirstLanguageIsManifestInvalid()
    {
        var content = Simple() with
        {
            Metadata = Simple().Metadata with { Languages = ["en", "cs"], Name = PackageText.Localized([new("cs", "Jméno")]) },
        };
        var v = PackageFiles.Validate(content, PackValidationLevel.Structure);
        var d = Assert.Single(v.Diagnostics, d => d.IsError);
        Assert.Equal(PackCodes.ManifestInvalid, d.Code);
        Assert.StartsWith("/name", d.Location);
        Assert.Null(d.Item);
    }

    [Fact]
    public void AuthorsLicenseAndCopyrightRoundTrip()
    {
        var content = Simple() with
        {
            Metadata = Simple().Metadata with
            {
                Authors = [new PackageAuthor("Ann", "https://ann.example", "ann@example.org"), new PackageAuthor("Bob")],
                License = "CC-BY-4.0", Copyright = "(c) 2026",
            },
        };
        var built = CharacterPackBuilder.Build(content);
        using (var json = JsonDocument.Parse(built.ManifestJson))
        {
            var authors = json.RootElement.GetProperty("authors").EnumerateArray().ToArray();
            Assert.Equal(["name", "url", "email"], authors[0].EnumerateObject().Select(p => p.Name));
            Assert.Equal(["name"], authors[1].EnumerateObject().Select(p => p.Name));
        }
        var m = SaveAndOpen(content).Metadata;
        Assert.Equal(content.Metadata.Authors, m.Authors!);
        Assert.Equal("CC-BY-4.0", m.License);
        Assert.Equal("(c) 2026", m.Copyright);
    }

    [Fact]
    public void AbsentOptionalMembersStayAbsent()
    {
        var content = Simple() with { Metadata = Simple().Metadata with { Languages = null } };
        var built = CharacterPackBuilder.Build(content);
        using (var json = JsonDocument.Parse(built.ManifestJson))
        {
            foreach (string member in new[] { "languages", "description", "authors", "copyright", "license", "licenseText", "preview", "icon", "defaultCharacter", "defaultScript", "resources" })
                Assert.False(json.RootElement.TryGetProperty(member, out _), member);
        }
        Assert.Equal(["und"], content.Metadata.EffectiveLanguages);
        var m = SaveAndOpen(content).Metadata;
        Assert.Null(m.Languages);
        Assert.Null(m.Authors);
        Assert.Null(m.Description);
        Assert.Equal(["und"], m.EffectiveLanguages);
        using var pack = CharacterPack.Open(built.Bytes).Pack!;
        Assert.Equal(["und"], pack.Manifest.Languages);
    }

    [Fact]
    public void DeclaredLanguagesAndEmptyListsArePreserved()
    {
        var content = Simple() with { Metadata = Simple().Metadata with { Languages = ["en", "cs"], Authors = [] }, WriteEmptyResources = true };
        var opened = SaveAndOpen(content);
        Assert.Equal(["en", "cs"], opened.Metadata.Languages!);
        Assert.NotNull(opened.Metadata.Authors);
        Assert.Empty(opened.Metadata.Authors);
        Assert.True(opened.WriteEmptyResources);
        Assert.False(opened.WriteEmptyScripts);
        using var json = JsonDocument.Parse(CharacterPackBuilder.Build(opened).ManifestJson);
        Assert.Equal(0, json.RootElement.GetProperty("resources").GetArrayLength());
        Assert.Equal(0, json.RootElement.GetProperty("authors").GetArrayLength());
    }

    [Fact]
    public void EmptyLanguagesListIsManifestInvalid()
    {
        var content = Simple() with { Metadata = Simple().Metadata with { Languages = [] } };
        var v = PackageFiles.Validate(content, PackValidationLevel.Structure);
        Assert.Contains(v.Diagnostics, d => d.Code == PackCodes.ManifestInvalid && d.Location.StartsWith("/languages", StringComparison.Ordinal));
        // the model's effective languages treat an empty list like an absent one
        Assert.Equal(["und"], content.Metadata.EffectiveLanguages);
    }

    // ───────────────────────── characters ─────────────────────────

    [Fact]
    public void CharacterAddAndRemoveChangeTheManifest()
    {
        var owl = Owl();
        var content = Simple().With(owl);
        Assert.Equal(["panda", "owl"], CharacterPackBuilder.Build(content).Written.Characters.Select(c => c.Id));
        AssertValid(content, PackValidationLevel.Deep);
        var removed = content.Without(owl.Key);
        using var json = JsonDocument.Parse(CharacterPackBuilder.Build(removed).ManifestJson);
        Assert.Equal(["panda"], json.RootElement.GetProperty("characters").EnumerateArray().Select(c => c.GetProperty("id").GetString()));
        Assert.DoesNotContain(CharacterPackBuilder.Build(removed).Entries, e => e.Path == "characters/owl.acs");
    }

    [Fact]
    public void CharacterGuidPresentOrAbsent()
    {
        var withGuid = Simple();
        using (var json = JsonDocument.Parse(CharacterPackBuilder.Build(withGuid).ManifestJson))
            Assert.Equal(GuidText(PandaGuid), json.RootElement.GetProperty("characters")[0].GetProperty("guid").GetString());
        AssertValid(withGuid, PackValidationLevel.Content);

        var without = withGuid with { Characters = [withGuid.Characters[0] with { Guid = null }] };
        using (var json = JsonDocument.Parse(CharacterPackBuilder.Build(without).ManifestJson))
            Assert.False(json.RootElement.GetProperty("characters")[0].TryGetProperty("guid", out _));
        AssertValid(without, PackValidationLevel.Deep);
        Assert.Null(SaveAndOpen(without).Characters[0].Guid);
    }

    [Fact]
    public void CharacterGuidMismatchIsReportedOnTheCharacter()
    {
        var panda = Panda() with { Guid = GuidText(OwlGuid) };
        var content = Simple() with { Characters = [panda] };
        Assert.False(PackageFiles.Validate(content, PackValidationLevel.Structure).HasErrors);
        var v = PackageFiles.Validate(content, PackValidationLevel.Content);
        var d = AssertItemDiagnostic(v, PackCodes.CharacterMismatch, panda);
        Assert.Equal(PackageDiagnosticSource.Content, d.Source);
        Assert.Equal(PackValidationResult.Invalid, v.Result);
    }

    [Fact]
    public void UppercaseGuidIsManifestInvalid()
    {
        var panda = Panda() with { Guid = GuidText(PandaGuid).ToUpperInvariant() };
        var v = PackageFiles.Validate(Simple() with { Characters = [panda] }, PackValidationLevel.Structure);
        AssertItemDiagnostic(v, PackCodes.ManifestInvalid, panda);
    }

    [Fact]
    public void DescribeCharacterReadsTheAcs()
    {
        var info = PackageAssets.DescribeCharacter(PandaAcs(), "panda.acs");
        Assert.Equal(GuidText(PandaGuid), info.Guid);
        Assert.Equal("Baseline", info.Name);
        Assert.Equal("Synthetic regression character", info.Description);
        Assert.Equal(16, info.Width); Assert.Equal(16, info.Height);
        Assert.Equal(["Wave", "Happy", "RestPose"], info.Animations);
        Assert.Contains(info.States, s => string.Equals(s, "Showing", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(info.States, s => string.Equals(s, "Hiding", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(["en-US"], info.Languages);

        var owl = PackageAssets.DescribeCharacter(OwlAcs(), "owl.acs");
        Assert.Equal(GuidText(OwlGuid), owl.Guid);
        Assert.Equal(["Wave", "Hoot"], owl.Animations);

        Assert.Null(PackageAssets.TryDescribeCharacter(Utf8("not an acs file at all"), "x.acs", out string? problem));
        Assert.False(string.IsNullOrEmpty(problem));
        Assert.NotNull(PackageAssets.TryDescribeCharacter(ProjectFixture.Create(), "fixture.acs", out _));
    }

    [Fact]
    public void CharacterWithoutBytesIsAnAuthoringError()
    {
        var empty = Panda() with { Bytes = ReadOnlyMemory<byte>.Empty };
        var d = Assert.Single(PackageValidation.Authoring(Simple() with { Characters = [empty] }));
        Assert.Equal("empty-entry", d.Code);
        Assert.Equal(empty.Key, d.Item);
    }

    [Fact]
    public void BrokenCharacterBytesAreCharacterInvalid()
    {
        var broken = Panda() with { Bytes = Utf8("not an ACS file") };
        var v = PackageFiles.Validate(Simple() with { Characters = [broken] }, PackValidationLevel.Content);
        AssertItemDiagnostic(v, PackCodes.CharacterInvalid, broken);
    }

    [Fact]
    public void ScriptFixturesParse()
    {
        foreach (string text in new[] { MainScript, HostScript, MissingCharacterScript, DialogueScript("x"), PackageScripts.Template })
        {
            var parsed = CharacterScript.Parse(text);
            Assert.NotNull(parsed.Tree);
            Assert.False(parsed.Tree!.HasErrors, text);
        }
    }

    PackageContent SaveAndOpen(PackageContent content)
    {
        string path = Output("roundtrip-" + Guid.NewGuid().ToString("N")[..6] + ".charpack");
        var saved = PackageFiles.Save(content, path);
        Assert.True(saved.Succeeded, saved.Failure + "\n" + Describe(saved.Diagnostics));
        var opened = PackageFiles.Open(path);
        Assert.True(opened.Succeeded, opened.Error?.ToString());
        Assert.Empty(opened.Notes);
        Assert.Null(opened.ReadOnlyReason);
        return opened.Content!;
    }
}
