using CharacterStudio.Core.Packaging;
using Xunit;
using static CharacterStudio.App.Tests.PackageFixtures;

namespace CharacterStudio.App.Tests;

/// <summary>
/// The preview language of the Package workspace is the host's language preference (CharacterPack.md §9): a run of a language-neutral
/// script resolves <c>LoadResString</c> with only that language preferred, so the SDK falls back to the language-neutral variant (step 2)
/// and then to the first package language (step 3) — the variant the Localization table's column for that language shows. Checked on the
/// resolver of the run snapshot (<see cref="PackageScriptLink.CreateRun"/>) and by running the script.
/// </summary>
public sealed class PackageLanguageSelectionTests
{
    const string Greeter = """
        Version 1.0

        Event Said(ByVal Text As String)

        Public Sub Main()
            RaiseEvent Said(LoadResString("greeting"))
        End Sub
        """;

    static string Crlf(string s) => s.ReplaceLineEndings("\r\n") + "\r\n";

    /// <summary>A new package with <paramref name="languages"/> (in order), one character, the language-neutral greeter script and the
    /// "greeting" variants given as (language or null, text); the greeter is open in the Script workspace.</summary>
    static async Task<ScriptDocument> Author(Harness h, Temp temp, string[] languages, params (string? Language, string Text)[] greetings)
    {
        await h.NewAsync();
        h.Packages.Edit(c => c with { Metadata = c.Metadata with { Languages = languages } }, "languages");
        Assert.Equal(languages, h.Packages.PackageLanguages);
        Assert.NotNull(h.Packages.AddCharacter(temp.Write("src/owl.acs", Acs(OwlGuid))));
        foreach (var (language, text) in greetings)
            Assert.NotNull(h.Packages.AddResource(temp.Text($"src/{language ?? "neutral"}/greeting.txt", text), language));
        var script = h.Packages.AddScriptBytes(Utf8(Crlf(Greeter)), "greeter", PackageItemOrigin.Editor, null)!;
        h.Packages.SelectedNode = h.Packages.Tree[0].Children[0];
        var document = h.Packages.OpenScript(h.Packages.Document!.Content.Scripts.Single(s => s.Key == script.Key))!;
        h.Analyze();
        return document;
    }

    /// <summary>The language of the "greeting" variant the run snapshot's resolver selects (null: language-neutral).</summary>
    static string? Resolved(ScriptDocument document)
    {
        var link = Assert.IsType<PackageScriptLink>(document.Package);
        using var run = link.CreateRun(document.Text, out var problem);
        Assert.True(run is not null, problem);
        Assert.True(run.Open(out var openProblem), openProblem);
        var resource = run.Script!.Resolver!.Resources!("greeting");
        Assert.NotNull(resource);
        return resource.Language;
    }

    /// <summary>The Localization table cell of "greeting" in <paramref name="column"/>: the language it shows as selected.</summary>
    static string? TableSelection(Harness h, string column)
    {
        h.Packages.RefreshLocalization();
        var cell = h.Packages.Localization.Single(r => r.Id == "greeting" && !r.IsScript)[column]!;
        if (cell.Present) return column;
        Assert.True(cell.Text.StartsWith("→ ", StringComparison.Ordinal), $"\"{cell.Text}\": {h.Packages.LocalizationSummary}");
        string selected = cell.Text[2..];
        return selected == "neutral" ? null : selected;
    }

    static string Said(Harness h)
    {
        h.Run();
        var ended = h.Scripts.Session.Events.All.Last(e => e.Kind == "script-ended");
        Assert.True(ended.Text.Contains("completed", StringComparison.Ordinal), Dump(h.Scripts.Session));
        return Assert.Single(Raised(h.Scripts.Session));
    }

    [UiFact]
    public async Task NeutralAndCsVariantsPreviewEnSelectsNeutralAndPreviewCsSelectsCs()
    {
        using var temp = new Temp();
        using var h = new Harness();
        var document = await Author(h, temp, ["en", "cs"], (null, "Hello (neutral)"), ("cs", "Ahoj"));

        h.Packages.PreviewLanguage = "en";
        Assert.Equal(["en"], h.Packages.PreviewLanguages(h.Packages.Document!.Content));
        Assert.Null(TableSelection(h, "en"));                                         // "→ neutral"
        Assert.Null(Resolved(document));
        Assert.Contains("Hello (neutral)", Said(h));

        h.Packages.PreviewLanguage = "cs";
        Assert.Equal("cs", TableSelection(h, "cs"));
        Assert.Equal("cs", Resolved(document));
        Assert.Contains("Ahoj", Said(h));
    }

    [UiFact]
    public async Task ExplicitEnAndCsVariantsAreSelectedByThePreviewLanguage()
    {
        using var temp = new Temp();
        using var h = new Harness();
        var document = await Author(h, temp, ["en", "cs"], (null, "Neutral"), ("en", "Hello"), ("cs", "Ahoj"));

        h.Packages.PreviewLanguage = "en";
        Assert.Equal("en", Resolved(document));
        Assert.Contains("Hello", Said(h));
        h.Packages.PreviewLanguage = "cs";
        Assert.Equal("cs", Resolved(document));
        Assert.Contains("Ahoj", Said(h));
    }

    [UiFact]
    public async Task ARegionalPreviewLanguageFallsBackToItsPrimaryLanguageVariant()
    {
        using var temp = new Temp();
        using var h = new Harness();
        // a variant's language must be listed in the package's languages: de-CH comes first but has no variant of its own, de comes after en
        var document = await Author(h, temp, ["de-CH", "en", "de"], (null, "Neutral"), ("de", "Hallo"), ("en", "Hello"));

        h.Packages.PreviewLanguage = "de-CH";
        Assert.Equal(["de-CH"], h.Packages.PreviewLanguages(h.Packages.Document!.Content));
        Assert.Equal("de", TableSelection(h, "de-CH"));                               // RFC 4647 lookup: de-CH → de
        Assert.Equal("de", Resolved(document));
        Assert.Contains("Hallo", Said(h));
    }

    [UiFact]
    public async Task WithoutANeutralOrMatchingVariantTheFirstPackageLanguageIsSelected()
    {
        using var temp = new Temp();
        using var h = new Harness();
        var document = await Author(h, temp, ["en", "cs", "de"], ("cs", "Ahoj"), ("en", "Hello"));

        h.Packages.PreviewLanguage = "de";
        Assert.Equal("en", TableSelection(h, "de"));                                  // CP §9 step 3
        Assert.Equal("en", Resolved(document));
        Assert.Contains("Hello", Said(h));
    }

    [UiFact]
    public async Task RepeatedRunsFollowTheChangingPreviewLanguageAndAgreeWithTheTable()
    {
        using var temp = new Temp();
        using var h = new Harness();
        var document = await Author(h, temp, ["en", "cs", "de"], (null, "Neutral"), ("cs", "Ahoj"));
        var expected = new Dictionary<string, (string? Language, string Text)>
        {
            ["en"] = (null, "Neutral"), ["cs"] = ("cs", "Ahoj"), ["de"] = (null, "Neutral"),
        };
        for (int round = 0; round < 2; round++)
            foreach (string preview in new[] { "cs", "en", "de", "cs", "en" })
            {
                h.Packages.PreviewLanguage = preview;
                var (language, text) = expected[preview];
                Assert.Equal(language, TableSelection(h, preview));
                Assert.Equal(language, Resolved(document));
                Assert.Contains(text, Said(h));
            }
    }

    [UiFact]
    public async Task TheTableAgreesWithTheRunResolverInEveryColumn()
    {
        using var temp = new Temp();
        using var h = new Harness();
        var document = await Author(h, temp, ["en", "cs", "de", "fr"], (null, "Neutral"), ("cs", "Ahoj"), ("de", "Hallo"));
        foreach (string column in h.Packages.PackageLanguages)
        {
            h.Packages.PreviewLanguage = column;
            Assert.Equal(TableSelection(h, column), Resolved(document));
        }
    }
}
