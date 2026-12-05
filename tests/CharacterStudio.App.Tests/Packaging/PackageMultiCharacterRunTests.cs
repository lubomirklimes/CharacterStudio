using System.IO;
using System.Text.RegularExpressions;
using CharacterRuntime.Pack;
using CharacterStudio.Core.Packaging;
using Xunit;
using static CharacterStudio.App.Tests.PackageFixtures;

namespace CharacterStudio.App.Tests;

/// <summary>
/// A synthetic package with two characters, two scripts (and a de variant of one), a localized text resource (neutral, en, cs), MP3 and
/// WAV recorded speech and a Parallel block, authored in the Package workspace, deep-validated, built, reopened and run and debugged in
/// the Script workspace: language selection (preview language and CP §9 fallback), breakpoints inside a Parallel branch, the immutable
/// run snapshot, disposal after the run, repeated build and run, closing the package during a run and shutdown.
/// </summary>
public sealed class PackageMultiCharacterRunTests
{
    const int Mp3Frames = 20;

    const string Dialogue = """
        Version 1.0

        Event Said(ByVal Who As String, ByVal Text As String)

        Dim Owl As Character
        Dim Fox As Character

        Public Sub Main()
            Dim clip As Resource
            Dim first As String
            Dim later As String
            Set Owl = LoadCharacter("owl")
            Set Fox = LoadCharacter("fox")
            Set clip = LoadResource("hello-audio")
            first = LoadResString("greeting")
            RaiseEvent Said("owl", first)
            Parallel
            Branch
                Owl.Show
                Owl.Speak first, Audio:=clip
            Branch
                Fox.Show
                Fox.Play "Wave"
                later = LoadResString("greeting")
                RaiseEvent Said("fox", later)
            End Parallel
            Owl.Hide
        End Sub
        """;

    const string Helper = """
        Version 1.0

        Event Done(ByVal Text As String)

        Dim Fox As Character

        Public Sub Main()
            Set Fox = LoadCharacter("fox")
            Fox.Show
            Fox.Speak LoadResString("greeting"), Audio:=LoadResource("chime")
            RaiseEvent Done(LoadResString("greeting"))
        End Sub
        """;

    static string Crlf(string s) => s.ReplaceLineEndings("\r\n") + "\r\n";
    static int LineOf(string text, string contains) => Array.FindIndex(text.Split('\n'), l => l.Contains(contains, StringComparison.Ordinal)) + 1;

    /// <summary>Authors the package in the Package workspace and builds it into <paramref name="output"/>.</summary>
    static async Task Author(Temp temp, string output)
    {
        using var h = new Harness();
        await h.NewAsync();
        h.Packages.AddLanguage("cs");
        h.Packages.AddLanguage("de");
        Assert.Equal(["en", "cs", "de"], h.Packages.PackageLanguages);
        Assert.Equal("owl", h.Packages.AddCharacter(temp.Write("src/owl.acs", Acs(OwlGuid)))!.Id);
        Assert.Equal("fox", h.Packages.AddCharacter(temp.Write("src/fox.acs", Acs(FoxGuid)))!.Id);
        h.Packages.AddResource(temp.Text("src/greeting.txt", "Servus (neutral)"));
        h.Packages.AddResource(temp.Text("src/en/greeting.txt", "Hello"), "en");
        h.Packages.AddResource(temp.Text("src/cs/greeting.txt", "Ahoj"), "cs");
        Assert.Equal(Mp3EstimateMs(Mp3Frames), h.Packages.AddResource(temp.Write("src/hello-audio.mp3", Mp3(Mp3Frames)))!.DurationMs);
        h.Packages.AddResource(temp.Write("src/chime.wav", Wav(300)));
        var dialogue = h.Packages.AddScriptBytes(Utf8(Crlf(Dialogue)), "dialogue", PackageItemOrigin.Editor, null)!;
        h.Packages.AddScriptBytes(Utf8(Crlf(Helper)), "helper", PackageItemOrigin.Editor, null);
        h.Packages.Select(dialogue.Key);
        h.Packages.AddVariantCommand.Execute(null);                                    // the en variant first (the first missing language)
        h.Packages.SelectedNode = h.Packages.Tree[0].Children[1];                      // close the item editor (see PackageWorkspaceItemTests.ItemEditorDoesNotRevertAnExternalEditOfItsItem)
        h.Packages.Edit(c => c.With(c.Scripts.Single(s => s.Id == "dialogue" && s.Language == "en") with { Language = "de" }), "de variant");
        Assert.Contains(h.Packages.Document!.Content.Scripts, s => s.Id == "dialogue" && s.Language == "de");
        h.Packages.Edit(c => c with { Metadata = c.Metadata with { Id = "org.example.duo", Name = PackageText.Plain("Duo") } }, "ids");

        var deep = await h.Packages.ValidateAsync(PackValidationLevel.Deep);
        Assert.True(deep!.Result == PackValidationResult.Valid, string.Join("; ", deep.Diagnostics.Select(d => $"{d.Code} {d.ItemId} {d.Message}")));
        Assert.DoesNotContain(h.Packages.Diagnostics, d => d.IsError);

        h.Packages.SelectedNode = h.Packages.Tree[0].Children[3];
        Assert.Equal(PackageCentreKind.Localization, h.Packages.Centre);
        var greeting = h.Packages.Localization.Single(r => r.Id == "greeting");
        Assert.Equal(["✓", "✓", "✓", "→ neutral"], new[] { "", "en", "cs", "de" }.Select(l => greeting[l]!.Text));
        var row = h.Packages.Localization.Single(r => r.Id == "dialogue" && r.IsScript);
        Assert.Equal(["✓", "→ neutral", "→ neutral", "✓"], new[] { "", "en", "cs", "de" }.Select(l => row[l]!.Text));

        var built = await h.Packages.BuildAsync(output);
        Assert.True(built!.Succeeded, built.Failure);
        Assert.Equal((2, 3, 5), (built.Characters, built.Scripts, built.Resources));
        h.Packages.UnsavedPrompt = _ => Task.FromResult(UnsavedChoice.Discard);
        Assert.True(await h.Packages.CloseAsync());
    }

    static ScriptDocument OpenScript(Harness h, string id, string? language = null)
    {
        var script = h.Packages.Document!.Content.Scripts.Single(s => s.Id == id && s.Language == language);
        var document = h.Packages.OpenScript(script)!;
        Assert.Same(document, h.Scripts.ActiveDocument);
        h.Analyze();
        Assert.Equal("Main", h.Scripts.SelectedEntry);
        return document;
    }

    static void AssertCompleted(Harness h)
    {
        var ended = h.Scripts.Session.Events.All.Last(e => e.Kind == "script-ended");
        Assert.True(ended.Text.Contains("completed", StringComparison.Ordinal), Dump(h.Scripts.Session));
        Assert.Null(h.Scripts.Session.PackageRun!.Pack);                                // the snapshot pack is closed with the run
        h.Frames.Tick(16);
        Assert.Empty(h.Scripts.Stage.Characters);                                       // both characters were unloaded
        Assert.True(h.Scripts.Stage.IsIdle);
    }

    static void AssertSaid(Harness h, string text)
    {
        var raised = Raised(h.Scripts.Session);
        Assert.True(raised.Count == 2, Dump(h.Scripts.Session));
        Assert.Contains("owl", raised[0]); Assert.Contains(text, raised[0]);
        Assert.Contains("fox", raised[1]); Assert.Contains(text, raised[1]);
    }

    [UiFact]
    public async Task TwoCharactersLocalizedResourcesParallelDebuggingAndTheRunSnapshot()
    {
        using var temp = new Temp();
        string output = temp.Path("build", "duo.charpack");
        await Author(temp, output);
        Directory.Delete(temp.Path("src"), true);                                      // the built package is self-contained

        using var h = new Harness();
        Assert.True(await h.Packages.OpenAsync(output), h.Packages.Status);
        Assert.Equal("en", h.Packages.PreviewLanguage);
        Assert.False(h.Scripts.Session.IsActive);
        var document = OpenScript(h, "dialogue");
        Assert.All(h.Scripts.Stage.Bindings.Rows, r => Assert.True(r.ProvidedByPackage));
        Assert.All(h.Scripts.Stage.Bindings.Rows, r => Assert.Equal(ScriptBindingStatus.Bound, r.Status));

        // 1. run with the package's first language: en
        h.Run();
        AssertCompleted(h);
        AssertSaid(h, "Hello");
        var events = Relative(h.Scripts.Session);
        // the Parallel branches start at the same logical time: both Shows are submitted at once
        var shows = events.Where(e => e.Kind == "script-submitted" && e.Text.Contains(" Show", StringComparison.Ordinal)).ToArray();
        Assert.True(shows.Length == 2, Dump(h.Scripts.Session));
        Assert.Equal(shows[0].Time, shows[1].Time);
        // MP3 speech lasts its declared durationMs (CP §8.1)
        var speak = events.Single(e => e.Kind == "script-submitted" && e.Text.Contains("Speak", StringComparison.Ordinal));
        string request = Regex.Match(speak.Text, @"#\d+ Speak").Value;
        var spoken = events.Single(e => e.Kind == "script-request-ended" && e.Text.Contains(request + " ", StringComparison.Ordinal));
        Assert.True(spoken.Time - speak.Time >= Mp3EstimateMs(Mp3Frames), $"{spoken.Time - speak.Time} ms\n{Dump(h.Scripts.Session)}");
        Assert.Contains("completed", spoken.Text);

        // 2. preview language cs: the cs variant is selected
        h.Packages.PreviewLanguage = "cs";
        h.Run();
        AssertCompleted(h);
        AssertSaid(h, "Ahoj");

        // 3. preview language de has no variant: CP §9 step 2 selects the language-neutral variant, as the Localization table's de column shows
        h.Packages.PreviewLanguage = "de";
        h.Run();
        AssertCompleted(h);
        AssertSaid(h, "Servus (neutral)");

        // 4. the de script variant resolves with its own language: no de text, so CP §9 step 2 selects the language-neutral variant
        OpenScript(h, "dialogue", "de");
        h.Run();
        AssertCompleted(h);
        AssertSaid(h, "Servus (neutral)");

        // 5. debugging: a breakpoint inside a Parallel branch suspends; the package edited meanwhile does not change the running snapshot
        h.Packages.PreviewLanguage = "cs";
        h.Scripts.ActiveDocument = document;
        h.Analyze();
        int line = LineOf(document.Text, "Fox.Play \"Wave\"");
        h.Scripts.ToggleBreakpoint(line);
        h.Run(debug: true);
        Assert.True(h.Scripts.Session.IsSuspended, Dump(h.Scripts.Session));
        Assert.Equal(line, h.Scripts.Session.CurrentLine);
        Assert.NotNull(h.Scripts.Session.PackageRun!.Pack);
        Assert.Equal(2, h.Scripts.Stage.Characters.Count);
        Assert.True(h.Scripts.IsReadOnlyBecauseRunning);
        var cs = h.Packages.Document!.Content.Resources.Single(r => r.Id == "greeting" && r.Language == "cs");
        h.Packages.Edit(c => c.With(cs with { Bytes = Utf8("Nazdar") }), "edited while suspended");
        Assert.True(h.Packages.Document.IsModified);
        h.Scripts.Session.Continue();
        h.Pump();
        Assert.False(h.Scripts.Session.IsActive);
        AssertCompleted(h);
        AssertSaid(h, "Ahoj");                                                         // the snapshot of the run start
        h.Scripts.ToggleBreakpoint(line);

        // the next run takes a new snapshot
        h.Run();
        AssertCompleted(h);
        AssertSaid(h, "Nazdar");

        // 6. the second script: WAV speech and the same localized text
        OpenScript(h, "helper");
        h.Run();
        AssertCompleted(h);
        Assert.Contains("Nazdar", Assert.Single(Raised(h.Scripts.Session)));
        var wav = Relative(h.Scripts.Session).Single(e => e.Kind == "script-submitted" && e.Text.Contains("Speak", StringComparison.Ordinal));
        string wavRequest = Regex.Match(wav.Text, @"#\d+ Speak").Value;
        var wavEnded = Relative(h.Scripts.Session).Single(e => e.Kind == "script-request-ended" && e.Text.Contains(wavRequest + " ", StringComparison.Ordinal));
        Assert.True(wavEnded.Time - wav.Time >= 300, Dump(h.Scripts.Session));
        Assert.Contains(h.Scripts.Session.Events.All, e => e.Kind == "session-started" && e.Text.Contains("org.example.duo", StringComparison.Ordinal));
    }

    [UiFact]
    public async Task RepeatedBuildsAndRunsAreConsistentAndClosingDuringARunStopsIt()
    {
        using var temp = new Temp();
        string output = temp.Path("duo.charpack");
        await Author(temp, output);
        string digest = CharacterPackBuilder.Sha256(File.ReadAllBytes(output));

        var h = new Harness();
        try
        {
            Assert.True(await h.Packages.OpenAsync(output));
            for (int i = 0; i < 5; i++)
            {
                var again = await h.Packages.BuildAsync(temp.Path($"again-{i}.charpack"));
                Assert.True(again!.Succeeded, again.Failure);
                Assert.Equal(digest, CharacterPackBuilder.Sha256(File.ReadAllBytes(temp.Path($"again-{i}.charpack"))));
            }
            Assert.Empty(TempFiles(temp.Root));

            OpenScript(h, "dialogue");
            List<(double, string)>? first = null;
            for (int i = 0; i < 5; i++)
            {
                h.Run();
                AssertCompleted(h);
                AssertSaid(h, "Hello");
                var shape = Relative(h.Scripts.Session).Select(e => (e.Time, e.Kind)).ToList();
                if (first is null) first = shape; else Assert.Equal(first, shape);
            }

            // closing the package during a run stops it and closes its documents
            h.Scripts.RunCommand.Execute(null);
            Assert.True(h.Scripts.Session.IsActive);
            h.Frames.Tick(16);
            Assert.True(h.Scripts.Session.IsActive);
            h.Packages.UnsavedPrompt = _ => Task.FromResult(UnsavedChoice.Discard);
            Assert.True(await h.Packages.CloseAsync());
            Assert.False(h.Scripts.Session.IsActive);
            Assert.Empty(h.Scripts.Documents);
            h.Frames.Tick(16);
            Assert.Empty(h.Scripts.Stage.Characters);

            // a debug run suspended when the application shuts down
            Assert.True(await h.Packages.OpenAsync(output));
            var document = OpenScript(h, "dialogue");
            h.Scripts.ToggleBreakpoint(LineOf(document.Text, "Fox.Play \"Wave\""));
            h.Run(debug: true);
            Assert.True(h.Scripts.Session.IsSuspended);
            Assert.True(await h.Packages.RequestCloseAsync());
            Assert.True(await h.Scripts.RequestCloseAsync());
            Assert.False(h.Scripts.Session.IsActive);
        }
        finally
        {
            var error = Record.Exception(h.Dispose);
            Assert.Null(error);
            Assert.Null(Record.Exception(h.Dispose));                                   // disposing twice is harmless
        }
    }

    [UiFact]
    public async Task DisposingBothWorkspacesDuringARunLeavesNoExceptions()
    {
        using var temp = new Temp();
        string output = temp.Path("duo.charpack");
        await Author(temp, output);
        var h = new Harness();
        Assert.True(await h.Packages.OpenAsync(output));
        OpenScript(h, "dialogue");
        h.Scripts.RunCommand.Execute(null);
        h.Frames.Tick(16);
        Assert.True(h.Scripts.Session.IsActive);
        Assert.Null(Record.Exception(h.Dispose));
        Assert.Null(Record.Exception(() => h.Frames.Tick(16)));
        await Task.Delay(600);                                                          // the validation timer is stopped: nothing runs after dispose
    }
}
