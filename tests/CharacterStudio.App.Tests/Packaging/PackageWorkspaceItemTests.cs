using System.IO;
using CharacterRuntime.Pack;
using CharacterStudio.Core.Packaging;
using Xunit;
using static CharacterStudio.App.Tests.PackageFixtures;

namespace CharacterStudio.App.Tests;

/// <summary>Characters, resources and localization in the Package workspace: add, remove with references, rename, GUID declaration,
/// replace, text editing, durations, languages, variants and the localization table.</summary>
public sealed class PackageWorkspaceItemTests
{
    const string UsesOwl = "Version 1.0\r\n\r\nDim O As Character\r\n\r\nPublic Sub Main()\r\n    Set O = LoadCharacter(\"owl\")\r\n    O.Show\r\nEnd Sub\r\n";

    [UiFact]
    public async Task CharacterAddRemoveWithReferencesAsksAndNeverRewritesScripts()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await h.NewAsync();
        string acs = temp.Write("owl.acs", Acs(OwlGuid));
        byte[] original = File.ReadAllBytes(acs);
        var owl = h.Packages.AddCharacter(acs)!;
        Assert.Equal("owl", owl.Id);
        Assert.Equal(OwlGuid.ToString("D"), owl.Guid);
        Assert.Equal(PackageItemOrigin.File, owl.Origin);
        Assert.Equal("owl", h.Packages.Document!.Content.Metadata.DefaultCharacter);   // the first character becomes the default
        Assert.Equal(original, File.ReadAllBytes(acs));                                 // the source is only read
        Assert.Equal(PackageCentreKind.Character, h.Packages.Centre);
        Assert.Null(h.Packages.AddCharacter(temp.Text("broken.acs", "nope")));
        Assert.Contains("broken", h.Packages.Status);
        var second = h.Packages.AddCharacter(acs)!;
        Assert.Equal("owl-2", second.Id);                                               // ids stay unique

        var script = h.Packages.AddScriptBytes(Utf8(UsesOwl), "intro", PackageItemOrigin.Editor, null)!;
        h.Packages.Select(owl.Key);
        h.ConfirmAnswer = false;
        h.Packages.RemoveCommand.Execute(null);
        await Until(() => h.Confirms.Count == 1);
        Assert.Contains("intro", h.Confirms[0]);
        Assert.Contains("LoadCharacter(\"owl\")", h.Confirms[0]);
        Assert.Contains("defaultCharacter", h.Confirms[0]);
        Assert.Equal(2, h.Packages.Document.Content.Characters.Count);                 // No: nothing removed

        h.ConfirmAnswer = true;
        h.Packages.RemoveCommand.Execute(null);
        await Until(() => h.Packages.Document.Content.Characters.Count == 1);
        Assert.Equal(UsesOwl, h.Packages.Document.Content.Scripts.Single().Text);       // the script is never rewritten
        Assert.Null(h.Packages.Document.Content.Metadata.DefaultCharacter);             // the member naming it is cleared
        Assert.Equal(PackageNodeKind.Characters, h.Packages.SelectedNode!.Kind);
        Assert.Equal(script.Key, h.Packages.Document.Content.Scripts.Single().Key);

        // a character no script uses is removed without a question
        h.Packages.Select(second.Key);
        h.Packages.RemoveCommand.Execute(null);
        await Until(() => h.Packages.Document.Content.Characters.Count == 0);
        Assert.Equal(2, h.Confirms.Count);
    }

    /// <summary>The metadata editor is open after New (the package node is selected). Adding a character sets defaultCharacter (and a
    /// script defaultScript); the selection then moves to the new item, which commits the metadata editor's drafts — taken before the add —
    /// over the package metadata.</summary>
    [UiFact]
    public async Task MetadataEditorDoesNotRevertDefaultsSetByAnAdd()
    {
        using var temp = new Temp();
        using var h = new Harness();
        Assert.True(await h.Packages.NewAsync());
        Assert.IsType<PackageMetadataEditor>(h.Packages.Editor);
        h.Packages.AddCharacter(temp.Write("owl.acs", Acs(OwlGuid)));
        Assert.Equal("owl", h.Packages.Document!.Content.Metadata.DefaultCharacter);
        h.Packages.Select(null);
        h.Packages.AddScriptBytes(Utf8(UsesOwl), "intro", PackageItemOrigin.Editor, null);
        Assert.Equal("intro", h.Packages.Document.Content.Metadata.DefaultScript);
    }

    /// <summary>An item editor is open (the item is selected) and the item is changed by another edit (here the language of a script
    /// variant, as the localization or a programmatic edit does); selecting another node commits the editor's drafts, taken before that
    /// edit, over the item.</summary>
    [UiFact]
    public async Task ItemEditorDoesNotRevertAnExternalEditOfItsItem()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await h.NewAsync();
        h.Packages.AddLanguage("de");
        h.Packages.AddCharacter(temp.Write("owl.acs", Acs(OwlGuid)));
        var script = h.Packages.AddScriptBytes(Utf8(UsesOwl), "intro", PackageItemOrigin.Editor, null)!;
        Assert.IsType<PackageScriptEditor>(h.Packages.Editor);
        h.Packages.Edit(c => c.With(c.Scripts.Single() with { Language = "de" }), "external");
        h.Packages.SelectedNode = h.Packages.Tree[0].Children[0];
        Assert.Equal("de", ((PackageScript)h.Packages.Document!.Content.Find(script.Key)!).Language);

        var text = h.Packages.AddResource(temp.Text("greeting.txt", "Hello"))!;
        Assert.IsType<PackageResourceEditor>(h.Packages.Editor);
        h.Packages.Edit(c => c.With(c.Resources.Single() with { Bytes = Utf8("Changed elsewhere") }), "external");
        h.Packages.SelectedNode = h.Packages.Tree[0].Children[0];
        Assert.Equal("Changed elsewhere", System.Text.Encoding.UTF8.GetString(h.Packages.Document.Content.Find(text.Key)!.Bytes.Span));
    }

    [UiFact]
    public async Task CharacterRenameAsksRevertsOnNoAndTheDefaultCharacterFollows()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await h.NewAsync();
        var owl = h.Packages.AddCharacter(temp.Write("owl.acs", Acs(OwlGuid)))!;
        h.Packages.AddScriptBytes(Utf8(UsesOwl), "intro", PackageItemOrigin.Editor, null);
        h.Packages.Select(owl.Key);
        var editor = Assert.IsType<PackageCharacterEditor>(h.Packages.Editor);
        Assert.Equal("intro", editor.ReferencedBy);
        Assert.Contains("animations", editor.Summary);

        editor.Id = "Owl Bad";
        Assert.NotEqual("", editor.IdHint);
        editor.Id = "sage";
        Assert.Equal("", editor.IdHint);
        h.ConfirmAnswer = false;
        editor.Commit();
        Assert.Single(h.Confirms);
        Assert.Contains("intro", h.Confirms[0]);
        Assert.Equal("owl", editor.Id);                                                 // the draft is reverted
        Assert.Equal("owl", h.Packages.Document!.Content.Characters[0].Id);

        h.ConfirmAnswer = true;
        editor.Id = "sage";
        editor.Commit();
        var c = h.Packages.Document.Content;
        Assert.Equal("sage", c.Characters[0].Id);
        Assert.Equal(owl.Key, c.Characters[0].Key);
        Assert.Equal("sage", c.Metadata.DefaultCharacter);                              // defaultCharacter follows
        Assert.Equal(UsesOwl, c.Scripts[0].Text);                                       // the script is not changed
        Assert.Contains(h.Packages.Tree[0].Children[0].Children, n => n.Title == "sage");
        // the script now misses the character: content validation reports it
        var v = await h.Packages.ValidateAsync(PackValidationLevel.Deep);
        Assert.True(v!.HasErrors, string.Join("; ", v.Diagnostics.Select(d => d.Code)));
    }

    [UiFact]
    public async Task CharacterGuidDeclaredMismatchedUseAcsGuidAndUndeclared()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await h.NewAsync();
        var owl = h.Packages.AddCharacter(temp.Write("owl.acs", Acs(OwlGuid)))!;
        h.Packages.Select(owl.Key);
        var editor = Assert.IsType<PackageCharacterEditor>(h.Packages.Editor);
        Assert.True(editor.DeclareGuid);
        Assert.Equal(OwlGuid.ToString("D"), editor.AcsGuid);
        Assert.False(editor.GuidMismatch);
        Assert.Equal(PackValidationResult.Valid, (await h.Packages.ValidateAsync(PackValidationLevel.Content))!.Result);

        // a declared GUID that differs from the ACS (kept as written; validation reports the mismatch)
        string other = FoxGuid.ToString("D");
        h.Packages.Edit(c => c.With(c.Characters[0] with { Guid = other }), "guid");
        h.Packages.Select(null); h.Packages.Select(owl.Key);
        editor = Assert.IsType<PackageCharacterEditor>(h.Packages.Editor);
        Assert.True(editor.GuidMismatch);
        Assert.Equal(other, editor.ManifestGuid);
        var v = await h.Packages.ValidateAsync(PackValidationLevel.Content);
        Assert.True(v!.HasErrors);
        Assert.Contains(v.Diagnostics, d => d.Code == PackCodes.CharacterMismatch);

        Assert.True(h.Packages.UseAcsGuidCommand.CanExecute(null));
        h.Packages.UseAcsGuidCommand.Execute(null);
        Assert.False(editor.GuidMismatch);
        Assert.Equal(OwlGuid.ToString("D"), h.Packages.Document!.Content.Characters[0].Guid);
        Assert.Equal(PackValidationResult.Valid, (await h.Packages.ValidateAsync(PackValidationLevel.Content))!.Result);

        editor.DeclareGuid = false;                                                     // a choice commits at once
        Assert.Null(h.Packages.Document.Content.Characters[0].Guid);
        editor.DeclareGuid = true;
        Assert.Equal(OwlGuid.ToString("D"), h.Packages.Document.Content.Characters[0].Guid);
    }

    [UiFact]
    public async Task ResourcesOfEveryKindReplaceTextEditingAndMp3Duration()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await h.NewAsync();
        h.Packages.AddCharacter(temp.Write("owl.acs", Acs(OwlGuid)));
        var text = h.Packages.AddResource(temp.Text("greeting.txt", "Hello"))!;
        var wav = h.Packages.AddResource(temp.Write("chime.wav", Wav(200)))!;
        var mp3 = h.Packages.AddResource(temp.Write("hello-audio.mp3", Mp3(20)))!;
        var png = h.Packages.AddResource(temp.Write("preview.png", Png()))!;
        Assert.Equal(("greeting", "text/plain"), (text.Id, text.Type));
        Assert.Equal(("chime", "audio/wav"), (wav.Id, wav.Type));
        Assert.Equal(("hello-audio", "audio/mpeg"), (mp3.Id, mp3.Type));
        Assert.Equal(("preview", "image/png"), (png.Id, png.Type));
        Assert.Equal(Mp3EstimateMs(20), mp3.DurationMs);                                // the frame-walk estimate
        Assert.Null(wav.DurationMs);
        Assert.Null(h.Packages.AddResource(temp.Text("page.html", "<p>")));              // not a CP §8 type
        Assert.Contains("page.html", h.Packages.Status);
        Assert.Equal(PackValidationResult.Valid, (await h.Packages.ValidateAsync(PackValidationLevel.Deep))!.Result);

        // replace with the same type: bytes change, id stays
        Assert.True(h.Packages.Replace(h.Packages.Document!.Content.Find(wav.Key)!, temp.Write("other.wav", Wav(400))));
        var replaced = (PackageResource)h.Packages.Document.Content.Find(wav.Key)!;
        Assert.Equal("chime", replaced.Id);
        Assert.Equal(Wav(400), replaced.Bytes.ToArray());
        // a different type is refused
        int revision = h.Packages.Document.Revision;
        Assert.False(h.Packages.Replace(replaced, temp.Write("x.png", Png(1))));
        Assert.Contains("audio/wav", h.Packages.Status);
        Assert.Equal(revision, h.Packages.Document.Revision);
        Assert.Equal(Wav(400), ((PackageResource)h.Packages.Document.Content.Find(wav.Key)!).Bytes.ToArray());

        // text editing in the resource editor
        h.Packages.Select(text.Key);
        var editor = Assert.IsType<PackageResourceEditor>(h.Packages.Editor);
        Assert.True(editor.IsText);
        Assert.Equal("Hello", editor.Text);
        editor.Text = "Hello, world — příliš";
        Assert.Equal("Hello", ((PackageResource)h.Packages.Document.Content.Find(text.Key)!).Bytes.ToArray() is var b ? System.Text.Encoding.UTF8.GetString(b) : "");
        editor.Commit();
        var edited = (PackageResource)h.Packages.Document.Content.Find(text.Key)!;
        Assert.Equal("Hello, world — příliš", System.Text.Encoding.UTF8.GetString(edited.Bytes.Span));
        Assert.Equal(PackageItemOrigin.Editor, edited.Origin);

        // durationMs of the MP3: a hint for invalid drafts, the estimate on request
        h.Packages.Select(mp3.Key);
        var audio = Assert.IsType<PackageResourceEditor>(h.Packages.Editor);
        Assert.True(audio.IsMpeg);
        audio.DurationMs = "0";
        Assert.NotEqual("", audio.DurationHint);
        audio.DurationMs = "900";
        Assert.Equal("", audio.DurationHint);
        audio.Commit();
        Assert.Equal(900, ((PackageResource)h.Packages.Document.Content.Find(mp3.Key)!).DurationMs);
        Assert.True(h.Packages.UseEstimatedDurationCommand.CanExecute(null));
        h.Packages.UseEstimatedDurationCommand.Execute(null);
        Assert.Equal(Mp3EstimateMs(20), ((PackageResource)h.Packages.Document.Content.Find(mp3.Key)!).DurationMs);
    }

    [UiFact]
    public async Task LanguagesVariantsAndTheLocalizationTable()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await h.NewAsync();
        Assert.Equal(["en"], h.Packages.PackageLanguages);
        h.Packages.AddLanguage("cs");
        h.Packages.AddLanguage("cs");                                                   // already listed
        h.Packages.AddLanguage("not a tag");
        Assert.Equal(["en", "cs"], h.Packages.Document!.Content.Metadata.Languages);

        h.Packages.AddCharacter(temp.Write("owl.acs", Acs(OwlGuid)));
        var neutral = h.Packages.AddResource(temp.Text("greeting.txt", "Hello (neutral)"))!;
        h.Packages.AddResource(temp.Text("cs/greeting.txt", "Ahoj"), "cs");
        var english = h.Packages.AddResource(temp.Text("en/farewell.txt", "Bye"), "en")!;

        h.Packages.RefreshLocalization();
        Assert.True(!h.Packages.LocalizationSummary.Contains("unavailable"), h.Packages.LocalizationSummary);
        Assert.Equal(["", "en", "cs"], h.Packages.LocalizationColumns);
        var greeting = h.Packages.Localization.Single(r => r.Id == "greeting");
        Assert.Equal("✓", greeting[""]!.Text);
        Assert.Equal("→ neutral", greeting["en"]!.Text);
        Assert.Equal("✓", greeting["cs"]!.Text);
        var farewell = h.Packages.Localization.Single(r => r.Id == "farewell");
        Assert.False(farewell[""]!.Present);
        Assert.Equal("✓", farewell["en"]!.Text);
        Assert.Equal("→ en", farewell["cs"]!.Text);                                       // CP §9 step 3: the first package language
        Assert.Contains("missing translation", h.Packages.LocalizationSummary);

        // a variant from a localization cell (a copy of the effective variant)
        h.Packages.AddVariant(farewell, "cs");
        var variant = h.Packages.Document.Content.Resources.Single(r => r.Id == "farewell" && r.Language == "cs");
        Assert.Equal(english.Bytes.ToArray(), variant.Bytes.ToArray());
        Assert.Equal(PackageItemOrigin.Editor, variant.Origin);
        h.Packages.RefreshLocalization();
        Assert.Equal("✓", h.Packages.Localization.Single(r => r.Id == "farewell")["cs"]!.Text);

        // the selected item's next missing language (AddVariantCommand)
        h.Packages.Select(neutral.Key);
        h.Packages.AddVariantCommand.Execute(null);
        Assert.Contains(h.Packages.Document.Content.Resources, r => r.Id == "greeting" && r.Language == "en");

        // the preference order: move up; a run prefers only the preview language (the SDK falls back by CP §9 steps 2 and 3)
        h.Packages.MoveLanguageEarlierCommand.Execute("cs");
        Assert.Equal(["cs", "en"], h.Packages.Document.Content.Metadata.Languages);
        h.Packages.PreviewLanguage = "en";
        Assert.Equal(["en"], h.Packages.PreviewLanguages(h.Packages.Document.Content));
        h.Packages.PreviewLanguage = "de";
        Assert.Equal(["de"], h.Packages.PreviewLanguages(h.Packages.Document.Content));
        h.Packages.PreviewLanguage = "";
        Assert.Equal(["cs", "en"], h.Packages.PreviewLanguages(h.Packages.Document.Content));

        // removing a language with variants asks and removes them
        h.ConfirmAnswer = false;
        await h.Packages.RemoveLanguageAsync("cs");
        Assert.Single(h.Confirms);
        Assert.Contains("cs", h.Packages.Document.Content.Metadata.Languages!);
        h.ConfirmAnswer = true;
        h.Packages.PreviewLanguage = "cs";
        await h.Packages.RemoveLanguageAsync("cs");
        Assert.Equal(["en"], h.Packages.Document.Content.Metadata.Languages);
        Assert.DoesNotContain(h.Packages.Document.Content.Resources, r => r.Language == "cs");
        Assert.Equal("en", h.Packages.PreviewLanguage);                                   // the preview follows
        // the last language removed: the package has no languages member (und)
        await h.Packages.RemoveLanguageAsync("en");
        Assert.Null(h.Packages.Document.Content.Metadata.Languages);
        Assert.Equal(["und"], h.Packages.PackageLanguages);
    }
}
