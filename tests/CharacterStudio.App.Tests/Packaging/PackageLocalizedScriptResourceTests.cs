using System.Text.RegularExpressions;
using CharacterRuntime.Pack;
using CharacterStudio.Core.Packaging;
using Xunit;
using static CharacterStudio.App.Tests.PackageFixtures;

namespace CharacterStudio.App.Tests;

/// <summary>
/// Language variants of a package script (CharacterPack.md §9, "Scripts from a package", CharacterRuntime 1.1.0): a script in language L
/// resolves its resources with [L] only — an exact or primary-language match, then the language-neutral variant, then the package
/// languages — whatever the preview language is; a language-neutral script uses the preview language as the host preference. Checked for
/// text and MP3 resources (the logical speech duration follows the selected variant's durationMs) on the run snapshot's resolver, on what
/// the Script editor's analysis sees (the package context), on the Localization table, by Deep validation and by real runs.
/// </summary>
public sealed class PackageLocalizedScriptResourceTests
{
    const string Greeter = """
        Version 1.0

        Event Said(ByVal Text As String)

        Dim Owl As Character

        Public Sub Main()
            Set Owl = LoadCharacter("owl")
            Owl.Show
            RaiseEvent Said(LoadResString("greeting"))
            Owl.Speak "voice", Audio:=LoadResource("voice")
        End Sub
        """;

    static string Crlf(string s) => s.ReplaceLineEndings("\r\n") + "\r\n";

    /// <summary>A new package with <paramref name="languages"/>, one character, "greeting" text and "voice" MP3 variants given as
    /// (language or null, text, MP3 frames), and the greeter script in each of <paramref name="scriptLanguages"/> (null: language-neutral).</summary>
    static async Task Author(Harness h, Temp temp, string[] languages, string?[] scriptLanguages, params (string? Language, string Text, int Frames)[] variants)
    {
        await h.NewAsync();
        h.Packages.Edit(c => c with { Metadata = c.Metadata with { Id = "org.example.greeter", Languages = languages } }, "languages");
        Assert.NotNull(h.Packages.AddCharacter(temp.Write("src/owl.acs", Acs(OwlGuid))));
        foreach (var (language, text, frames) in variants)
        {
            string folder = language ?? "neutral";
            Assert.NotNull(h.Packages.AddResource(temp.Text($"src/{folder}/greeting.txt", text), language));
            Assert.Equal(Mp3EstimateMs(frames), h.Packages.AddResource(temp.Write($"src/{folder}/voice.mp3", Mp3(frames)), language)!.DurationMs);
        }
        var first = h.Packages.AddScriptBytes(Utf8(Crlf(Greeter)), "greeter", PackageItemOrigin.Editor, null)!;
        h.Packages.SelectedNode = h.Packages.Tree[0].Children[3];
        foreach (string? language in scriptLanguages.Skip(1))
            h.Packages.Edit(c => c.With(first with { Key = Guid.NewGuid(), Language = language, Path = null }), $"greeter {language}");
        if (scriptLanguages[0] is { } l0)
            h.Packages.Edit(c => c.With(c.Scripts.Single(s => s.Key == first.Key) with { Language = l0 }), $"greeter {l0}");
        Assert.Equal(scriptLanguages.Order(), h.Packages.Document!.Content.Scripts.Select(s => s.Language).Order());

        var deep = await h.Packages.ValidateAsync(PackValidationLevel.Deep);
        Assert.True(deep!.Result != PackValidationResult.Invalid, string.Join("; ", deep.Diagnostics.Select(d => $"{d.Code} {d.ItemId} {d.Message}")));
        Assert.DoesNotContain(deep.Diagnostics, d => d.Severity == PackSeverity.Error);
    }

    static ScriptDocument Open(Harness h, string? language)
    {
        var script = h.Packages.Document!.Content.Scripts.Single(s => s.Id == "greeter" && s.Language == language);
        var document = h.Packages.OpenScript(script)!;
        h.Analyze();
        return document;
    }

    /// <summary>The (language, durationMs) of the "greeting" and "voice" variants the run snapshot's resolver selects.</summary>
    static ((string? Language, int? Ms) Greeting, (string? Language, int? Ms) Voice) Resolved(ScriptDocument document)
    {
        var link = Assert.IsType<PackageScriptLink>(document.Package);
        using var run = link.CreateRun(document.Text, out var problem);
        Assert.True(run is not null, problem);
        Assert.True(run.Open(out var openProblem), openProblem);
        var greeting = run.Script!.Resolver!.Resources!("greeting");
        var voice = run.Script!.Resolver!.Resources!("voice");
        Assert.NotNull(greeting); Assert.NotNull(voice);
        return ((greeting.Language, greeting.DurationMs), (voice.Language, voice.DurationMs));
    }

    /// <summary>The variant of <paramref name="id"/> the Script editor's analysis sees for the open document (the package context).</summary>
    static string? Analyzed(ScriptDocument document, string id)
    {
        var link = Assert.IsType<PackageScriptLink>(document.Package);
        var visible = link.Context().Resources.Where(r => r.Id == id).ToArray();
        return Assert.Single(visible).Language;
    }

    static string? TableSelection(Harness h, string id, string column)
    {
        h.Packages.RefreshLocalization();
        var cell = h.Packages.Localization.Single(r => r.Id == id && !r.IsScript)[column]!;
        if (cell.Present) return column;
        Assert.StartsWith("→ ", cell.Text);
        string selected = cell.Text[2..];
        return selected == "neutral" ? null : selected;
    }

    /// <summary>Runs the active document: the raised greeting and the logical duration of the MP3 speech.</summary>
    static (string Said, double SpeechMs) Run(Harness h)
    {
        h.Run();
        var ended = h.Scripts.Session.Events.All.Last(e => e.Kind == "script-ended");
        Assert.True(ended.Text.Contains("completed", StringComparison.Ordinal), Dump(h.Scripts.Session));
        var events = Relative(h.Scripts.Session);
        var speak = events.Single(e => e.Kind == "script-submitted" && e.Text.Contains("Speak", StringComparison.Ordinal));
        string request = Regex.Match(speak.Text, @"#\d+ Speak").Value;
        var spoken = events.Single(e => e.Kind == "script-request-ended" && e.Text.Contains(request + " ", StringComparison.Ordinal));
        return (Assert.Single(Raised(h.Scripts.Session)), spoken.Time - speak.Time);
    }

    static void AssertRun(Harness h, string text, int frames)
    {
        var (said, ms) = Run(h);
        Assert.Contains(text, said);
        // the speech lasts the selected variant's durationMs (CP §8.1); a longer variant would end later
        Assert.True(ms >= Mp3EstimateMs(frames) && ms < Mp3EstimateMs(frames) + 200, $"{ms} ms for {frames} frames\n{Dump(h.Scripts.Session)}");
    }

    [UiFact]
    public async Task AScriptInLanguageLIgnoresThePreviewLanguage_ExactMatchAndNeutralFallback()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await Author(h, temp, ["en", "cs", "de"], [null, "cs", "de"], (null, "Neutral", 10), ("en", "Hello", 20), ("cs", "Ahoj", 30));

        var cs = Open(h, "cs");
        var de = Open(h, "de");
        foreach (string preview in new[] { "en", "cs", "de", "en" })
        {
            h.Packages.PreviewLanguage = preview;
            // cs: exact match, whatever the preview language
            h.Scripts.ActiveDocument = cs; h.Analyze();
            Assert.Equal((("cs", (int?)null), ("cs", Mp3EstimateMs(30))), Resolved(cs));
            Assert.Equal("cs", Analyzed(cs, "greeting"));
            Assert.Equal("cs", TableSelection(h, "greeting", "cs"));
            AssertRun(h, "Ahoj", 30);
            // de: no de variant → the language-neutral variant, never the en variant of the preview language (the 1.0.0 behavior)
            h.Scripts.ActiveDocument = de; h.Analyze();
            Assert.Equal(((null, (int?)null), (null, Mp3EstimateMs(10))), Resolved(de));
            Assert.Null(Analyzed(de, "voice"));
            Assert.Null(TableSelection(h, "voice", "de"));
            AssertRun(h, "Neutral", 10);
        }
    }

    [UiFact]
    public async Task ALanguageNeutralScriptFollowsThePreviewLanguageInRepeatedRuns()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await Author(h, temp, ["en", "cs", "de"], [null, "cs"], (null, "Neutral", 10), ("en", "Hello", 20), ("cs", "Ahoj", 30));
        var neutral = Open(h, null);
        var expected = new Dictionary<string, (string? Language, string Text, int Frames)>
        {
            ["en"] = ("en", "Hello", 20), ["cs"] = ("cs", "Ahoj", 30), ["de"] = (null, "Neutral", 10),
        };
        foreach (string preview in new[] { "cs", "en", "de", "cs", "de", "en" })
        {
            h.Packages.PreviewLanguage = preview;
            var (language, text, frames) = expected[preview];
            Assert.Equal(language, TableSelection(h, "greeting", preview));
            Assert.Equal(language, TableSelection(h, "voice", preview));
            Assert.Equal(language, Resolved(neutral).Voice.Language);
            AssertRun(h, text, frames);
        }
    }

    [UiFact]
    public async Task ARegionalScriptLanguageUsesItsPrimaryLanguageVariant()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await Author(h, temp, ["en", "cs-CZ", "cs"], [null, "cs-CZ"], (null, "Neutral", 10), ("en", "Hello", 20), ("cs", "Ahoj", 30));
        var regional = Open(h, "cs-CZ");
        foreach (string preview in new[] { "en", "cs" })
        {
            h.Packages.PreviewLanguage = preview;
            Assert.Equal("cs", Resolved(regional).Greeting.Language);                     // RFC 4647 lookup: cs-CZ → cs
            Assert.Equal("cs", Analyzed(regional, "greeting"));
            Assert.Equal("cs", TableSelection(h, "greeting", "cs-CZ"));
            AssertRun(h, "Ahoj", 30);
        }
    }

    [UiFact]
    public async Task WithoutAMatchingOrNeutralVariantTheFirstPackageLanguageIsUsed()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await Author(h, temp, ["de", "en", "cs"], [null, "cs"], ("de", "Hallo", 30), ("en", "Hello", 20));
        var cs = Open(h, "cs");
        foreach (string preview in new[] { "en", "cs", "de" })
        {
            h.Packages.PreviewLanguage = preview;
            Assert.Equal((("de", (int?)null), ("de", Mp3EstimateMs(30))), Resolved(cs)); // CP §9: package languages, not the preview language en
            Assert.Equal("de", Analyzed(cs, "voice"));
            Assert.Equal("de", TableSelection(h, "voice", "cs"));
            AssertRun(h, "Hallo", 30);
        }
    }
}
