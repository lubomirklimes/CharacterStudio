using System.IO;
using CharacterRuntime.Pack;
using CharacterStudio.Core.Packaging;
using Xunit;
using static CharacterStudio.App.Tests.PackageFixtures;

namespace CharacterStudio.App.Tests;

/// <summary>Identity and references of package items in the Package workspace (CP §5.3–§5.5, §6.2, §6.3): renames keep the manifest
/// members consistent and ask whether all language variants follow, collisions of (id, language) and mixed media types are refused before
/// anything changes, generated ids account for every variant, and removing an item clears every member that names it.</summary>
public sealed class PackageIdentityWorkspaceTests
{
    const string UsesGreeting = "Version 1.0\r\n\r\nPublic Sub Main()\r\n    Dim s As String\r\n    s = LoadResString(\"greeting\")\r\nEnd Sub\r\n";
    const string Plain = "Version 1.0\r\n\r\nPublic Sub Main()\r\nEnd Sub\r\n";

    static PackageContent C(Harness h) => h.Packages.Document!.Content;

    /// <summary>App.C §4 item 1 (C-1): renaming the default script keeps <c>defaultScript</c>; open documents of the package (also those that
    /// are not active in the Script editor) show the new id.</summary>
    [UiFact]
    public async Task ScriptRenameKeepsDefaultScriptAndRetitlesEveryOpenDocument()
    {
        using var h = new Harness();
        await h.NewAsync();
        var intro = h.Packages.AddScriptBytes(Utf8(Plain), "intro", PackageItemOrigin.Editor, null)!;
        var outro = h.Packages.AddScriptBytes(Utf8(Plain), "outro", PackageItemOrigin.Editor, null)!;
        Assert.Equal("intro", C(h).Metadata.DefaultScript);
        var introDocument = h.Packages.OpenScript(intro)!;
        h.Packages.OpenScript(outro);                                                    // intro's document is no longer active
        Assert.NotSame(introDocument, h.Scripts.ActiveDocument);

        h.Packages.Select(intro.Key);
        var editor = Assert.IsType<PackageScriptEditor>(h.Packages.Editor);
        editor.Id = "welcome";
        editor.Commit();
        Assert.Equal("welcome", C(h).Scripts.Single(s => s.Key == intro.Key).Id);
        Assert.Equal("welcome", C(h).Metadata.DefaultScript);                            // defaultScript follows
        Assert.Contains("defaultScript follows", h.Packages.Status);
        Assert.StartsWith("welcome", introDocument.Title);
        Assert.Empty(h.Asks);                                                             // one variant: nothing to ask
        var v = await h.Packages.ValidateAsync(PackValidationLevel.Structure);
        Assert.DoesNotContain(v!.Diagnostics, d => d.Code == PackCodes.UnknownId);
    }

    static async Task<(PackageResource Neutral, PackageResource Czech, PackageResource License)> ImagePackage(Harness h, Temp temp)
    {
        await h.NewAsync();
        h.Packages.AddLanguage("cs");
        h.Packages.AddCharacter(temp.Write("owl.acs", Acs(OwlGuid)));
        var neutral = h.Packages.AddResource(temp.Write("picture.png", Png()))!;
        var czech = h.Packages.AddResource(temp.Write("cs/picture.png", Png(10)), "cs")!;
        var license = h.Packages.AddResource(temp.Text("license.txt", "MIT"))!;
        Assert.Equal(("picture", "picture", "license"), (neutral.Id, czech.Id, license.Id));
        h.Packages.Edit(c => c.With(c.Characters[0] with { Preview = "picture", Icon = "picture" }) with
        {
            Metadata = c.Metadata with { Preview = "picture", Icon = "picture", LicenseText = "license" },
        }, "references");
        return (neutral, czech, license);
    }

    /// <summary>App.C §4 item 2 (C-1): renaming a resource keeps preview, icon, licenseText and a character's preview and icon; with
    /// several language variants the author chooses all variants (Yes), only this one (No) or nothing (Cancel).</summary>
    [UiFact]
    public async Task ResourceRenameAsksAboutVariantsAndManifestReferencesFollowTheLogicalId()
    {
        using var temp = new Temp();
        using var h = new Harness();
        var (neutral, czech, license) = await ImagePackage(h, temp);

        // Cancel: nothing changes, the draft is restored
        h.Packages.Select(neutral.Key);
        var editor = Assert.IsType<PackageResourceEditor>(h.Packages.Editor);
        int revision = h.Packages.Document!.Revision;
        h.AskAnswer = null;
        editor.Id = "cover";
        editor.Commit();
        Assert.Single(h.Asks);
        Assert.Contains("2 language variants (neutral, cs)", h.Asks[0]);
        Assert.Equal(revision, h.Packages.Document.Revision);
        Assert.Equal("picture", editor.Id);

        // Yes: every variant is renamed and every member naming the id follows
        h.AskAnswer = true;
        editor.Id = "cover";
        editor.Commit();
        var c = C(h);
        Assert.All(c.Resources.Where(r => r.Key == neutral.Key || r.Key == czech.Key), r => Assert.Equal("cover", r.Id));
        Assert.Equal(("cover", "cover", "license"), (c.Metadata.Preview, c.Metadata.Icon, c.Metadata.LicenseText));
        Assert.Equal(("cover", "cover"), (c.Characters[0].Preview, c.Characters[0].Icon));
        Assert.Contains("all 2 variants renamed", h.Packages.Status);
        Assert.Equal(revision + 1, h.Packages.Document.Revision);                         // one edit

        // license text resource: one variant, licenseText follows without a question
        h.Packages.Select(license.Key);
        var licenseEditor = Assert.IsType<PackageResourceEditor>(h.Packages.Editor);
        licenseEditor.Id = "terms";
        licenseEditor.Commit();
        Assert.Equal("terms", C(h).Metadata.LicenseText);
        Assert.Equal(2, h.Asks.Count);

        // No: only the cs variant becomes a variant of the new id; the references keep the logical id that still exists
        h.Packages.Select(czech.Key);
        var czechEditor = Assert.IsType<PackageResourceEditor>(h.Packages.Editor);
        h.AskAnswer = false;
        czechEditor.Id = "cover-cs";
        czechEditor.Commit();
        c = C(h);
        Assert.Equal("cover-cs", c.Resources.Single(r => r.Key == czech.Key).Id);
        Assert.Equal("cover", c.Resources.Single(r => r.Key == neutral.Key).Id);
        Assert.Equal("cover", c.Metadata.Preview);
        Assert.Equal("cover", c.Characters[0].Icon);
        Assert.Contains("only the cs variant", h.Packages.Status);
        var v = await h.Packages.ValidateAsync(PackValidationLevel.Structure);
        Assert.True(v!.Result == PackValidationResult.Valid, string.Join("; ", v.Diagnostics.Select(d => d.Code + " " + d.Message)));
    }

    /// <summary>App.C §4 items 7 and 8 (C-4): a rename or a language change that would duplicate an (id, language) variant, or mix media
    /// types in one resource id, is refused before anything changes and the editor's draft is restored.</summary>
    [UiFact]
    public async Task CollidingRenamesAndLanguageChangesAreRefusedWithoutAnyChange()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await h.NewAsync();
        h.Packages.AddLanguage("cs");
        var owl = h.Packages.AddCharacter(temp.Write("owl.acs", Acs(OwlGuid)))!;
        h.Packages.AddCharacter(temp.Write("fox.acs", Acs(FoxGuid)));
        var greeting = h.Packages.AddResource(temp.Text("greeting.txt", "Hello"))!;
        var greetingCs = h.Packages.AddResource(temp.Text("cs/greeting.txt", "Ahoj"), "cs")!;
        var farewell = h.Packages.AddResource(temp.Text("farewell.txt", "Bye"))!;
        var chime = h.Packages.AddResource(temp.Write("chime.wav", Wav(100)))!;
        Assert.Equal("greeting", greetingCs.Id);
        int revision = h.Packages.Document!.Revision;

        // the language combo box: greeting already has a cs variant
        h.Packages.Select(greeting.Key);
        var editor = Assert.IsType<PackageResourceEditor>(h.Packages.Editor);
        editor.Language = "cs";
        Assert.Equal("", editor.Language);                                                 // restored
        Assert.Contains("already has a cs variant", h.Packages.Status);
        Assert.Equal(revision, h.Packages.Document.Revision);
        Assert.Null(C(h).Resources.Single(r => r.Key == greeting.Key).Language);

        // the same refusal through a bound combo box: the control shows the restored (neutral) value, not the refused one
        var combo = new System.Windows.Controls.ComboBox { DataContext = editor };
        SelectorResync.SetIsEnabled(combo, true);                                          // as in PackagePropertyTemplates.xaml
        combo.SetBinding(System.Windows.Controls.ItemsControl.ItemsSourceProperty, new System.Windows.Data.Binding(nameof(PackageResourceEditor.Languages)));
        combo.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedItemProperty, new System.Windows.Data.Binding(nameof(PackageResourceEditor.Language)));
        var window = new System.Windows.Window { Content = combo, ShowActivated = false, WindowStyle = System.Windows.WindowStyle.None, Width = 200, Height = 60, Left = -10000 };
        window.Show();
        try
        {
            static void Settle()
            {
                var frame = new System.Windows.Threading.DispatcherFrame();
                _ = System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(() => frame.Continue = false, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                System.Windows.Threading.Dispatcher.PushFrame(frame);
            }
            Assert.Equal("", combo.SelectedItem);
            // choose the item as a user does: open the drop-down and select its item container (the path a click or UI Automation takes)
            combo.IsDropDownOpen = true; Settle();
            var item = Assert.IsType<System.Windows.Controls.ComboBoxItem>(combo.ItemContainerGenerator.ContainerFromItem("cs"));
            item.IsSelected = true;
            combo.IsDropDownOpen = false; Settle();
            Assert.Equal("", editor.Language);
            Assert.Equal("", combo.SelectedItem);
            Assert.Equal(0, combo.SelectedIndex);
        }
        finally { window.Close(); }
        Assert.Equal(revision, h.Packages.Document.Revision);

        // a rename onto an id that has a variant in the same language
        h.Packages.Select(farewell.Key);
        editor = Assert.IsType<PackageResourceEditor>(h.Packages.Editor);
        editor.Id = "greeting";
        editor.Commit();
        Assert.Equal("farewell", editor.Id);
        Assert.Contains("Not renamed", h.Packages.Status);
        Assert.Contains("two language-neutral variants", h.Packages.Status);
        Assert.Equal(revision, h.Packages.Document.Revision);

        // a rename onto a resource id of another media type (CP §5.5), even when the language is free
        h.Packages.Select(chime.Key);
        editor = Assert.IsType<PackageResourceEditor>(h.Packages.Editor);
        h.Packages.Edit(c => c.With(c.Resources.Single(r => r.Key == chime.Key) with { Language = "cs" }), "chime in cs");
        h.Packages.Select(null); h.Packages.Select(chime.Key);
        editor = Assert.IsType<PackageResourceEditor>(h.Packages.Editor);
        revision = h.Packages.Document.Revision;
        editor.Id = "farewell";
        editor.Commit();
        Assert.Contains("media types", h.Packages.Status);
        Assert.Equal("chime", C(h).Resources.Single(r => r.Key == chime.Key).Id);
        Assert.Equal(revision, h.Packages.Document.Revision);

        // a character rename onto another character's id
        h.Packages.Select(owl.Key);
        var characterEditor = Assert.IsType<PackageCharacterEditor>(h.Packages.Editor);
        characterEditor.Id = "fox";
        characterEditor.Commit();
        Assert.Equal("owl", characterEditor.Id);
        Assert.Contains("two characters have the id \"fox\"", h.Packages.Status);
        Assert.Equal(revision, h.Packages.Document.Revision);

        // a script variant moved onto a language its id already has
        var intro = h.Packages.AddScriptBytes(Utf8(Plain), "intro", PackageItemOrigin.Editor, null)!;
        h.Packages.Select(intro.Key);
        h.Packages.AddVariantCommand.Execute(null);                                       // intro (en)
        h.Packages.Select(intro.Key);
        var scriptEditor = Assert.IsType<PackageScriptEditor>(h.Packages.Editor);
        revision = h.Packages.Document.Revision;
        scriptEditor.Language = "en";
        Assert.Equal("", scriptEditor.Language);
        Assert.Equal(revision, h.Packages.Document.Revision);
        scriptEditor.Language = "cs";                                                      // a free language is accepted
        Assert.Equal("cs", C(h).Scripts.Single(s => s.Key == intro.Key).Language);

        // a generic edit that would introduce a duplicate is refused as a whole
        revision = h.Packages.Document.Revision;
        Assert.False(h.Packages.Edit(c => c.With(c.Resources.Single(r => r.Key == farewell.Key) with { Id = "greeting", Language = "CS" }), "duplicate"));
        Assert.Equal(revision, h.Packages.Document.Revision);
        Assert.Contains("two cs variants", h.Packages.Status, StringComparison.OrdinalIgnoreCase);   // language tags compare ignoring case
    }

    /// <summary>App.C §4 item 7 (C-4): a generated id is unique among every variant of the kind, so adding a file never joins (or
    /// conflicts with) an id that only has variants in other languages.</summary>
    [UiFact]
    public async Task GeneratedIdsAccountForEveryLanguageVariant()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await h.NewAsync();
        h.Packages.AddLanguage("cs");
        var greetingCs = h.Packages.AddResource(temp.Text("cs/greeting.txt", "Ahoj"), "cs")!;
        Assert.Equal(("greeting", "cs"), (greetingCs.Id, greetingCs.Language));
        var audio = h.Packages.AddResource(temp.Write("greeting.mp3", Mp3(20)))!;
        Assert.Equal("greeting-2", audio.Id);                                             // not a neutral variant of another type
        var english = h.Packages.AddResource(temp.Write("en/greeting.mp3", Mp3(20)), "en")!;
        Assert.Equal("greeting-2", english.Id);                                           // joins the id of its own type as the en variant
        Assert.Equal("en", english.Language);
        Assert.Null(h.Packages.AddResource(temp.Text("de/x.txt", "Hallo"), "de"));        // not a package language
        Assert.Contains("not a package language", h.Packages.Status);

        h.Packages.Edit(c => c.With(new PackageResource { Id = "text", Language = "cs", Type = "text/plain", Bytes = Utf8("") }), "text (cs)");
        h.Packages.NewTextResourceCommand.Execute(null);
        Assert.Contains(C(h).Resources, r => r.Id == "text-2" && r.Language is null);

        var intro = h.Packages.AddScriptBytes(Utf8(Plain), "intro", PackageItemOrigin.Editor, null)!;
        h.Packages.Edit(c => c.With(c.Scripts.Single() with { Language = "cs" }), "intro (cs)");
        var second = h.Packages.AddScriptBytes(Utf8(Plain), "intro", PackageItemOrigin.Editor, null)!;
        Assert.Equal("intro-2", second.Id);
        Assert.Equal("intro", intro.Id);
        Assert.Empty(PackageIdentity.Problems(C(h)));
    }

    /// <summary>App.C §4 item 3 (C-1): removing the last variant of an image clears the package preview and icon and a character's preview
    /// and icon, after a question that names them; removing one variant of several keeps them.</summary>
    [UiFact]
    public async Task RemovingAnImageClearsPackageAndCharacterReferencesOnlyWithItsLastVariant()
    {
        using var temp = new Temp();
        using var h = new Harness();
        var (neutral, czech, _) = await ImagePackage(h, temp);

        h.Packages.Select(czech.Key);                                                     // one of two variants: nothing to clear
        h.Packages.RemoveCommand.Execute(null);
        await Until(() => C(h).Resources.All(r => r.Key != czech.Key));
        Assert.Empty(h.Confirms);
        Assert.Equal("picture", C(h).Characters[0].Preview);

        h.Packages.Select(neutral.Key);
        h.ConfirmAnswer = false;
        h.Packages.RemoveCommand.Execute(null);
        await Until(() => h.Confirms.Count == 1);
        Assert.Contains("preview, icon, preview of character owl, icon of character owl", h.Confirms[0]);
        Assert.Contains(C(h).Resources, r => r.Key == neutral.Key);                        // No: nothing removed

        h.ConfirmAnswer = true;
        h.Packages.RemoveCommand.Execute(null);
        await Until(() => C(h).Resources.All(r => r.Key != neutral.Key));
        var c = C(h);
        Assert.Equal((null, null), (c.Metadata.Preview, c.Metadata.Icon));
        Assert.Equal((null, null), (c.Characters[0].Preview, c.Characters[0].Icon));
        Assert.Equal("license", c.Metadata.LicenseText);
        var v = await h.Packages.ValidateAsync(PackValidationLevel.Structure);
        Assert.True(v!.Result == PackValidationResult.Valid, string.Join("; ", v.Diagnostics.Select(d => d.Code + " " + d.Message)));
    }

    /// <summary>App.C §4 item 12: removing a language lists the variants and the translations that go, removes them in one edit after
    /// confirmation, turns a text left without translations into one string, warns when localized texts would miss the new first language,
    /// and Cancel changes nothing.</summary>
    [UiFact]
    public async Task RemovingALanguageRemovesItsTranslationsAfterAListedConfirmation()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await h.NewAsync();
        h.Packages.AddLanguage("cs");
        h.Packages.AddLanguage("de");
        var intro = h.Packages.AddScriptBytes(Utf8(Plain), "intro", PackageItemOrigin.Editor, null)!;
        h.Packages.Edit(c => c.With(c.Scripts[0] with { Title = PackageText.Localized([new("en", "Intro"), new("cs", "Úvod")]) }) with
        {
            Metadata = c.Metadata with
            {
                Name = PackageText.Localized([new("en", "Owl"), new("cs", "Sova"), new("de", "Eule")]),
                Description = PackageText.Localized([new("en", "A bird"), new("cs", "Pták")]),
            },
        }, "translations");
        var greetingCs = h.Packages.AddResource(temp.Text("cs/greeting.txt", "Ahoj"), "cs")!;
        h.Packages.Edit(c => c with { Metadata = c.Metadata with { LicenseText = "greeting" } }, "license");
        int revision = h.Packages.Document!.Revision;

        h.ConfirmAnswer = false;
        Assert.False(await h.Packages.RemoveLanguageAsync("cs"));
        Assert.Single(h.Confirms);
        string question = h.Confirms[0];
        Assert.Contains("resource greeting", question);
        Assert.Contains("package name, package description, title of script intro", question);
        Assert.Contains("licenseText", question);
        Assert.Equal(revision, h.Packages.Document.Revision);                              // No: nothing changed

        h.ConfirmAnswer = true;
        Assert.True(await h.Packages.RemoveLanguageAsync("cs"));
        Assert.Equal(revision + 1, h.Packages.Document.Revision);                          // one edit
        var c = C(h);
        Assert.Equal(["en", "de"], c.Metadata.Languages);
        Assert.Equal(["en", "de"], c.Metadata.Name.Translations.Select(t => t.Key));
        Assert.Equal(["en"], c.Metadata.Description!.Translations.Select(t => t.Key));
        Assert.DoesNotContain(c.Resources, r => r.Key == greetingCs.Key);
        Assert.Null(c.Metadata.LicenseText);                                                // named a removed id
        Assert.Equal(["en"], c.Scripts.Single(s => s.Key == intro.Key).Title!.Translations.Select(t => t.Key));

        // the first language goes: a text with no other translation becomes one string, one without the new first language is a warning
        h.Packages.AddLanguage("fr");
        h.Packages.Edit(c => c with
        {
            Metadata = c.Metadata with { Description = PackageText.Localized([new("en", "A bird")]), Name = PackageText.Localized([new("en", "Owl"), new("fr", "Hibou")]) },
        }, "en only");
        h.Confirms.Clear();
        Assert.True(await h.Packages.RemoveLanguageAsync("en"));
        Assert.Contains("one text for every language", h.Confirms[0]);
        Assert.Contains("title of script intro", h.Confirms[0]);
        Assert.Contains("Warning: de becomes the first language, but package name has no de translation", h.Confirms[0]);
        c = C(h);
        Assert.Equal(PackageText.Plain("A bird"), c.Metadata.Description);
        Assert.Equal(PackageText.Plain("Intro"), c.Scripts[0].Title);
        Assert.Equal(["fr"], c.Metadata.Name.Translations.Select(t => t.Key));
        // the warning was right: the SDK reports the name without the first language
        var v = await h.Packages.ValidateAsync(PackValidationLevel.Structure);
        Assert.Contains(v!.Diagnostics, d => d.IsError && d.Code == PackCodes.ManifestInvalid);
    }

    /// <summary>Removing a language closes the Script editor documents of the removed script variants (a cancelled close keeps everything).</summary>
    [UiFact]
    public async Task RemovingALanguageClosesTheDocumentsOfItsScriptVariants()
    {
        using var h = new Harness();
        await h.NewAsync();
        h.Packages.AddLanguage("cs");
        var intro = h.Packages.AddScriptBytes(Utf8(Plain), "intro", PackageItemOrigin.Editor, null)!;
        h.Packages.Select(intro.Key);
        h.Packages.AddVariantCommand.Execute(null);
        h.Packages.AddVariantCommand.Execute(null);
        var czech = C(h).Scripts.Single(s => s.Language == "cs");
        var neutralDocument = h.Packages.OpenScript(intro)!;
        var czechDocument = h.Packages.OpenScript(czech)!;
        czechDocument.Text = Plain + "' edited\r\n";
        h.Scripts.UnsavedPrompt = _ => Task.FromResult(UnsavedChoice.Cancel);
        int revision = h.Packages.Document!.Revision;

        Assert.False(await h.Packages.RemoveLanguageAsync("cs"));
        Assert.Equal(revision, h.Packages.Document.Revision);
        Assert.Contains(czechDocument, h.Scripts.Documents);
        Assert.True(czechDocument.Package!.IsAlive);

        h.Scripts.UnsavedPrompt = _ => Task.FromResult(UnsavedChoice.Discard);
        Assert.True(await h.Packages.RemoveLanguageAsync("cs"));
        Assert.DoesNotContain(czechDocument, h.Scripts.Documents);
        Assert.False(czechDocument.Package!.IsAlive);
        Assert.Contains(neutralDocument, h.Scripts.Documents);
    }

    /// <summary>C-5 / App.C §4 item 4: Move earlier and Move later move a language exactly one place; the ends are disabled; making a
    /// language first when localized texts lack it asks first.</summary>
    [UiFact]
    public async Task MoveEarlierAndLaterReorderTheLanguagesOnePlaceAtATime()
    {
        using var h = new Harness();
        await h.NewAsync();
        h.Packages.AddLanguage("cs");
        h.Packages.AddLanguage("de");
        Assert.False(h.Packages.MoveLanguageEarlierCommand.CanExecute("en"));
        Assert.False(h.Packages.MoveLanguageLaterCommand.CanExecute("de"));
        Assert.True(h.Packages.MoveLanguageEarlierCommand.CanExecute("de"));

        h.Packages.MoveLanguageEarlierCommand.Execute("de");
        Assert.Equal(["en", "de", "cs"], C(h).Metadata.Languages);
        h.Packages.MoveLanguageLaterCommand.Execute("de");
        Assert.Equal(["en", "cs", "de"], C(h).Metadata.Languages);
        Assert.Contains("the last language", h.Packages.Status);

        // the first language changes and the localized name has no cs translation: asked; No keeps the order
        h.Packages.Edit(c => c with { Metadata = c.Metadata with { Name = PackageText.Localized([new("en", "Owl")]) } }, "localized");
        h.ConfirmAnswer = false;
        Assert.False(h.Packages.MoveLanguage("en", +1));
        Assert.Contains("package name", h.Confirms.Single());
        Assert.Equal(["en", "cs", "de"], C(h).Metadata.Languages);
        h.ConfirmAnswer = true;
        Assert.True(h.Packages.MoveLanguage("en", +1));
        Assert.Equal(["cs", "en", "de"], C(h).Metadata.Languages);
        Assert.Contains("preference order: cs, en, de", h.Packages.Status);
    }

    /// <summary>App.C §4 item 13: Play is disabled for an MP3 without durationMs (and explains itself when invoked).</summary>
    [UiFact]
    public async Task PlayNeedsTheDurationOfAnMp3()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await h.NewAsync();
        var mp3 = h.Packages.AddResource(temp.Write("speech.mp3", Mp3(20)))!;
        var wav = h.Packages.AddResource(temp.Write("chime.wav", Wav(100)))!;
        var text = h.Packages.AddResource(temp.Text("note.txt", "x"))!;
        h.Packages.Select(mp3.Key);
        Assert.True(h.Packages.PlayAudioCommand.CanExecute(null));
        h.Packages.Edit(c => c.With((PackageResource)c.Find(mp3.Key)! with { DurationMs = null }), "no duration");
        Assert.False(h.Packages.PlayAudioCommand.CanExecute(null));
        h.Packages.Select(wav.Key);
        Assert.True(h.Packages.PlayAudioCommand.CanExecute(null));
        h.Packages.Select(text.Key);
        Assert.False(h.Packages.PlayAudioCommand.CanExecute(null));
    }

    /// <summary>V5: list items and localized fields have meaningful accessible names (not type names).</summary>
    [UiFact]
    public async Task AccessibleNamesOfLocalizationRowsDiagnosticsAndLocalizedFields()
    {
        using var temp = new Temp();
        using var h = new Harness();
        Assert.True(await h.Packages.NewAsync());
        var metadata = Assert.IsType<PackageMetadataEditor>(h.Packages.Editor);
        Assert.Equal("Package name", metadata.Name.Label);
        Assert.Equal("Package description", metadata.Description.Label);
        Assert.Equal("Package name (en)", metadata.Name.Entries[0].AutomationName);

        h.Packages.AddResource(temp.Text("greeting.txt", "Hello"));
        h.Packages.RefreshLocalization();
        Assert.Equal("greeting, resource text/plain", h.Packages.Localization.Single().ToString());
        var row = new PackageDiagnosticRow(new PackageDiagnostic(PackageDiagnosticSource.Structure, PackSeverity.Error, "unknown-id", "No such id.", "/preview"), true);
        Assert.Equal("Error unknown-id, package: No such id. (outdated)", row.ToString());
    }
}

