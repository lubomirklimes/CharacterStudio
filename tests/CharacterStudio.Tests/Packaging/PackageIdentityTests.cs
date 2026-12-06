using CharacterStudio.Core.Packaging;
using Xunit;

namespace CharacterStudio.Tests.Packaging;

/// <summary>The identity rules of package items (CP §5.3–§5.5, §6.2) and the manifest references and localized texts they keep consistent.</summary>
public sealed class PackageIdentityTests
{
    static readonly byte[] Bytes = [1];

    static PackageResource Resource(string id, string? language = null, string type = "text/plain") => new() { Id = id, Language = language, Type = type, Bytes = Bytes };
    static PackageScript Script(string id, string? language = null) => new() { Id = id, Language = language, Bytes = Bytes };
    static PackageCharacter Character(string id) => new() { Id = id, Bytes = Bytes };

    static PackageContent Content(params PackageItem[] items) => new()
    {
        Metadata = new PackageMetadata { Id = "org.example.p", Version = "1.0.0", Name = PackageText.Plain("P"), Languages = ["en", "cs"] },
        Characters = [.. items.OfType<PackageCharacter>()],
        Scripts = [.. items.OfType<PackageScript>()],
        Resources = [.. items.OfType<PackageResource>()],
    };

    [Fact]
    public void ProblemsAreDuplicateVariantsIgnoringLanguageCaseAndMixedResourceTypes()
    {
        Assert.Empty(PackageIdentity.Problems(Content(Resource("a"), Resource("a", "cs"), Script("a"), Script("a", "en"), Character("a"))));
        Assert.Single(PackageIdentity.Problems(Content(Resource("a", "cs"), Resource("a", "CS"))));        // tags compare ignoring ASCII case
        Assert.Single(PackageIdentity.Problems(Content(Script("a"), Script("a"))));                          // two language-neutral variants
        Assert.Single(PackageIdentity.Problems(Content(Character("owl"), Character("owl"))));
        Assert.Contains("media types", Assert.Single(PackageIdentity.Problems(Content(Resource("a"), Resource("a", "cs", "image/png")))));
        // only what an edit introduces counts
        var before = Content(Script("a"), Script("a"));
        Assert.Empty(PackageIdentity.IntroducedProblems(before, before with { Resources = [Resource("b")] }));
        Assert.Single(PackageIdentity.IntroducedProblems(before, before with { Resources = [Resource("b"), Resource("b")] }));
    }

    [Fact]
    public void SameLanguageTreatsNullAsLanguageNeutralAndIgnoresCase()
    {
        Assert.True(PackageIdentity.SameLanguage(null, null));
        Assert.True(PackageIdentity.SameLanguage("de-CH", "DE-ch"));
        Assert.False(PackageIdentity.SameLanguage(null, "en"));
        Assert.False(PackageIdentity.SameLanguage("de", "de-CH"));                                        // variants are exact tags (§9 lookup is for hosts)
    }

    [Fact]
    public void ReferencesFollowARenameAndDanglingOnesAreClearedForEveryMember()
    {
        var content = Content(Character("owl"), Script("intro"), Resource("pic", null, "image/png"), Resource("pic", "cs", "image/png"), Resource("license"));
        content = content.With(content.Characters[0] with { Preview = "pic", Icon = "pic" }) with
        {
            Metadata = content.Metadata with { DefaultCharacter = "owl", DefaultScript = "intro", Preview = "pic", Icon = "pic", LicenseText = "license" },
        };
        Assert.Equal(["preview", "icon", "preview of character owl", "icon of character owl"], PackageIdentity.ReferencesTo(content, PackageKind.Resource, "pic").Select(r => r.Member));
        var renamed = PackageIdentity.RetargetReferences(content, PackageKind.Resource, "pic", "cover");
        Assert.Equal(("cover", "cover", "license"), (renamed.Metadata.Preview, renamed.Metadata.Icon, renamed.Metadata.LicenseText));
        Assert.Equal(("cover", "cover"), (renamed.Characters[0].Preview, renamed.Characters[0].Icon));
        Assert.Equal("intro", PackageIdentity.RetargetReferences(content, PackageKind.Resource, "intro", "x").Metadata.DefaultScript);   // kinds are separate id spaces

        // one of two variants removed: nothing dangles; the last one removed: every member naming it is cleared
        var oneLeft = content.Without(content.Resources[1].Key);
        Assert.Same(oneLeft, PackageIdentity.ClearDanglingReferences(content, oneLeft, out var none));
        Assert.Empty(none);
        var noPicture = oneLeft.Without(content.Resources[0].Key).Without(content.Scripts[0].Key);
        var cleared = PackageIdentity.ClearDanglingReferences(content, noPicture, out var members);
        Assert.Equal(["defaultScript", "preview", "icon", "preview of character owl", "icon of character owl"], members);
        Assert.Equal((null, null, null), (cleared.Metadata.Preview, cleared.Metadata.Icon, cleared.Metadata.DefaultScript));
        Assert.Equal(("owl", "license"), (cleared.Metadata.DefaultCharacter, cleared.Metadata.LicenseText));
        Assert.Null(cleared.Characters[0].Icon);
    }

    [Fact]
    public void TranslationsOfALanguageAreRemovedAndALastTranslationBecomesOneString()
    {
        var content = Content(Script("intro", "en") with { Title = PackageText.Localized([new("cs", "Úvod")]) }) with { };
        content = content with
        {
            Metadata = content.Metadata with
            {
                Name = PackageText.Localized([new("en", "Owl"), new("CS", "Sova")]),
                Description = PackageText.Plain("Same in every language"),
            },
        };
        var next = PackageIdentity.WithoutTranslations(content, "cs", out var removed, out var collapsed);
        Assert.Equal(["package name", "title of script intro (en)"], removed);
        Assert.Equal(["title of script intro (en)"], collapsed);
        Assert.Equal([new KeyValuePair<string, string>("en", "Owl")], next.Metadata.Name.Translations);
        Assert.Equal(PackageText.Plain("Úvod"), next.Scripts[0].Title);
        Assert.Equal(PackageText.Plain("Same in every language"), next.Metadata.Description);     // a string is not a translation
        Assert.Equal(["title of script intro (en)"], PackageIdentity.MissingTranslation(content, "en"));
        Assert.Empty(PackageIdentity.MissingTranslation(next, "en"));
    }
}
