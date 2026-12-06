using CharacterRuntime.Pack;
using CharacterStudio.Core.Packaging;
using Xunit;
using static CharacterStudio.Tests.PackageTestKit;

namespace CharacterStudio.Tests;

/// <summary>Authoring checks, SDK diagnostics mapped to items, references (CP §6.2, §6.3, §10.3) and archive paths (CP §3, §6.1).</summary>
public sealed class PackageValidationTests : PackageTempFolder
{
    // ───────────────────────── identifiers ─────────────────────────

    [Theory]
    [InlineData("Panda")]
    [InlineData("1panda")]
    [InlineData("pan_da")]
    [InlineData("pan.da")]
    [InlineData("")]
    [InlineData("-panda")]
    [InlineData("panda/../x")]
    [InlineData("a2345678901234567890123456789012345678901234567890123456789012345")]   // 65 characters
    public void InvalidItemIdBlocksSaveAndBuildAndNothingIsWritten(string id)
    {
        Assert.False(PackageValidation.IsValidId(id));
        var res = Resource(id, "text/plain", Utf8("x"));
        var content = Simple().With(res);
        var d = Assert.Single(PackageValidation.Authoring(content));
        Assert.Equal("invalid-id", d.Code);
        Assert.Equal(PackageDiagnosticSource.Authoring, d.Source);
        Assert.Equal(res.Key, d.Item);
        Assert.Equal("resource", d.ItemKind);

        var v = PackageFiles.Validate(content, PackValidationLevel.Deep);
        Assert.Null(v.Result);   // the SDK did not run
        Assert.Equal("invalid-id", Assert.Single(v.Diagnostics).Code);

        string output = Output();
        var saved = PackageFiles.Save(content, output);
        Assert.False(saved.Succeeded);
        Assert.Contains(saved.Diagnostics, x => x.Code == "invalid-id" && x.Item == res.Key);
        var built = PackageFiles.Build(content, output);
        Assert.False(built.Succeeded);
        Assert.Empty(FilesInTemp());
    }

    [Theory]
    [InlineData("a")]
    [InlineData("panda-2")]
    [InlineData("a23456789012345678901234567890123456789012345678901234567890")]   // 60 characters: "docs/<id>.txt" still fits a 64-character segment
    public void ValidIdForms(string id)
    {
        Assert.True(PackageValidation.IsValidId(id));
        AssertValid(Simple().With(Resource(id, "text/plain", Utf8("x"))), PackValidationLevel.Deep);
    }

    [Fact]
    public void IdLengthLimitIs64()
    {
        Assert.True(PackageValidation.IsValidId("a" + new string('b', 63)));
        Assert.False(PackageValidation.IsValidId("a" + new string('b', 64)));
    }

    /// <summary>
    /// A valid id of up to 64 characters (CP §6.2) gives a derived path whose last segment is longer than the 64 characters a segment may
    /// have (CP §6.1): "scripts/&lt;id&gt;.charscript" exceeds it from 54 characters, "docs/&lt;id&gt;.txt" from 61. The builder writes it and
    /// the SDK refuses the archive (invalid-path on the item), so Save and Build fail for a valid authoring state.
    /// </summary>
    [Theory]
    [InlineData(54, "script")]
    [InlineData(64, "script")]
    [InlineData(61, "resource")]
    [InlineData(64, "character")]
    public void LongValidIdGivesAValidDerivedPath(int length, string kind)
    {
        string id = "a" + new string('b', length - 1);
        Assert.True(PackageValidation.IsValidId(id));
        var content = kind switch
        {
            "script" => Simple().With(Script(id, MainScript)),
            "resource" => Simple().With(Resource(id, "text/plain", Utf8("x"))),
            _ => Simple() with { Characters = [Panda(id)], Scripts = [] },
        };
        var written = CharacterPackBuilder.Prepare(content);
        Assert.All(written.Items, i => Assert.All(i.Path!.Split('/'), s => Assert.True(s.Length <= 64, i.Path)));
        AssertValid(content, PackValidationLevel.Structure);
        Assert.True(PackageFiles.Save(content, Output()).Succeeded);
    }

    [Fact]
    public void InvalidCharacterAndScriptIdsAreReportedOnEachItem()
    {
        var c = Panda("Panda");
        var s = Script("Intro", MainScript);
        var list = PackageValidation.Authoring(Simple() with { Characters = [c], Scripts = [s] });
        Assert.Equal(2, list.Count);
        Assert.Contains(list, d => d.Item == c.Key && d.ItemKind == "character" && d.Code == "invalid-id");
        Assert.Contains(list, d => d.Item == s.Key && d.ItemKind == "script" && d.Code == "invalid-id");
    }

    [Theory]
    [InlineData("Org.Example")]
    [InlineData("org..example")]
    [InlineData("org.example.")]
    public void InvalidPackageIdIsManifestInvalidAndSaveWritesNothing(string id)
    {
        Assert.False(PackageValidation.IsValidPackageId(id));
        var content = Simple(id);
        var v = PackageFiles.Validate(content, PackValidationLevel.Structure);
        var d = Assert.Single(v.Diagnostics, d => d.IsError);
        Assert.Equal(PackCodes.ManifestInvalid, d.Code);
        Assert.Equal("/id", d.Location);
        Assert.False(PackageFiles.Save(content, Output()).Succeeded);
        Assert.Empty(FilesInTemp());
    }

    [Theory]
    [InlineData("1.0", false)]
    [InlineData("01.0.0", false)]
    [InlineData("1.0.0-rc.1+b5", true)]
    public void VersionForm(string version, bool valid)
    {
        Assert.Equal(valid, PackageValidation.IsValidVersion(version));
        var v = PackageFiles.Validate(Simple() with { Metadata = Simple().Metadata with { Version = version } }, PackValidationLevel.Structure);
        Assert.Equal(!valid, v.Diagnostics.Any(d => d.Code == PackCodes.ManifestInvalid && d.Location == "/version"));
    }

    // ───────────────────────── references ─────────────────────────

    [Theory]
    [InlineData("defaultCharacter")]
    [InlineData("defaultScript")]
    [InlineData("preview")]
    [InlineData("icon")]
    [InlineData("licenseText")]
    public void UnknownPackageReferenceIsUnknownId(string member)
    {
        var m = Simple().Metadata;
        m = member switch
        {
            "defaultCharacter" => m with { DefaultCharacter = "nope" },
            "defaultScript" => m with { DefaultScript = "nope" },
            "preview" => m with { Preview = "nope" },
            "icon" => m with { Icon = "nope" },
            _ => m with { LicenseText = "nope" },
        };
        var v = PackageFiles.Validate(Simple() with { Metadata = m }, PackValidationLevel.Structure);
        var d = Assert.Single(v.Diagnostics, d => d.IsError);
        Assert.Equal(PackCodes.UnknownId, d.Code);
        Assert.Equal("/" + member, d.Location);
        Assert.Null(d.Item);
        Assert.Equal(PackageDiagnosticSource.Structure, d.Source);
    }

    [Fact]
    public void ReferenceToTheWrongTypeIsInvalidReference()
    {
        var content = Simple().With(Resource("notes", "text/plain", Utf8("x")));
        var v = PackageFiles.Validate(content with { Metadata = content.Metadata with { Preview = "notes" } }, PackValidationLevel.Structure);
        Assert.Contains(v.Diagnostics, d => d.Code == PackCodes.InvalidReference && d.Location == "/preview");
    }

    [Fact]
    public void UnknownCharacterPreviewIsReportedOnTheCharacter()
    {
        var panda = Panda() with { Preview = "nope" };
        var v = PackageFiles.Validate(Simple() with { Characters = [panda] }, PackValidationLevel.Structure);
        var d = AssertItemDiagnostic(v, PackCodes.UnknownId, panda);
        Assert.Equal("/characters/0/preview", d.Location);
    }

    [Fact]
    public void LoadCharacterOfAnUnknownIdIsScriptReferenceAtDeep()
    {
        var script = Script("broken", MissingCharacterScript);
        var content = Simple().With(script);
        AssertValid(content, PackValidationLevel.Content);
        var v = PackageFiles.Validate(content, PackValidationLevel.Deep);
        Assert.Equal(PackValidationResult.Invalid, v.Result);
        var d = AssertItemDiagnostic(v, PackCodes.ScriptReference, script);
        Assert.Equal(PackageDiagnosticSource.Deep, d.Source);
        Assert.True(d.HasSourcePosition);
        Assert.Equal(6, d.Line);
    }

    [Fact]
    public void LoadResourceOfAnUnknownIdIsScriptReference()
    {
        var script = Script("speaker", "Version 1.0\r\nPublic Sub Main()\r\n    Dim t As String\r\n    t = LoadResString(\"nope\")\r\nEnd Sub\r\n");
        var v = PackageFiles.Validate(Simple().With(script), PackValidationLevel.Deep);
        AssertItemDiagnostic(v, PackCodes.ScriptReference, script);
    }

    [Fact]
    public void UnknownAnimationIsScriptInvalidAtDeep()
    {
        var script = Script("dance", MainScript.Replace("\"Wave\"", "\"Dance\"", StringComparison.Ordinal));
        var content = Simple() with { Scripts = [script] };
        AssertValid(content, PackValidationLevel.Content);
        var v = PackageFiles.Validate(content, PackValidationLevel.Deep);
        var d = AssertItemDiagnostic(v, PackCodes.ScriptInvalid, script);
        Assert.Equal("unknown-animation", d.Detail);
    }

    [Fact]
    public void RemovingAReferencedCharacterBreaksTheScript()
    {
        var content = Simple();
        Assert.Single(PackageScripts.ReferencingCharacter(content, "panda"));
        var v = PackageFiles.Validate(content.Without(content.Characters[0].Key), PackValidationLevel.Deep);
        AssertItemDiagnostic(v, PackCodes.ScriptReference, content.Scripts[0]);
    }

    // ───────────────────────── archive paths ─────────────────────────

    [Fact]
    public void DerivedPathsFollowTheRecommendedLayout()
    {
        Assert.Equal("characters/panda.acs", CharacterPackBuilder.DerivePath(Panda()));
        Assert.Equal("scripts/intro.charscript", CharacterPackBuilder.DerivePath(Script("intro", MainScript)));
        Assert.Equal("scripts/pt-br/intro.charscript", CharacterPackBuilder.DerivePath(Script("intro", MainScript, "pt-BR")));
        Assert.Equal("audio/zh-hant-tw/x.wav", CharacterPackBuilder.DerivePath(Resource("x", "audio/wav", [], "zh-Hant-TW")));
        Assert.Equal("images/en/x.jpg", CharacterPackBuilder.DerivePath(Resource("x", "image/jpeg", [], "en")));
    }

    [Fact]
    public void EveryWrittenPathIsAValidLowercasePath()
    {
        var written = CharacterPackBuilder.Prepare(Rich());
        foreach (var item in written.Items)
        {
            Assert.NotNull(item.Path);
            Assert.Equal(item.Path!.ToLowerInvariant(), item.Path);
            Assert.Matches("^[a-z0-9_-]([a-z0-9._-]{0,62}[a-z0-9_-])?(/[a-z0-9_-]([a-z0-9._-]{0,62}[a-z0-9_-])?){0,7}$", item.Path);
            Assert.True(item.Path.Length <= 200);
        }
        Assert.Equal(written.Items.Count(), written.Items.Select(i => i.Path).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void KeptPathIsWrittenUnchanged()
    {
        var res = Resource("notes", "text/plain", Utf8("x")) with { Path = "misc/custom_notes.text" };
        var content = Simple().With(res);
        var built = CharacterPackBuilder.Build(content);
        Assert.Contains(built.Entries, e => e.Path == "misc/custom_notes.text" && e.Item == res.Key);
        AssertValid(content, PackValidationLevel.Deep);
        string path = Output();
        Assert.True(PackageFiles.Build(content, path).Succeeded);
        var opened = PackageFiles.Open(path).Content!;
        Assert.Equal("misc/custom_notes.text", opened.Resources.Single().Path);
        Assert.Equal("characters/panda.acs", opened.Characters.Single().Path);
    }

    [Fact]
    public void DerivedPathCollidingWithAKeptPathGetsASuffix()
    {
        var kept = Resource("other", "text/plain", Utf8("kept")) with { Path = "docs/readme.txt" };
        var fresh = Resource("readme", "text/plain", Utf8("fresh"));
        var fresh2 = Resource("readme", "text/plain", Utf8("fresh cs"), "cs");
        var keptScript = Script("other", MainScript) with { Path = "scripts/intro.charscript" };
        var content = Simple() with { Metadata = Simple().Metadata with { Languages = ["en", "cs"] } };
        content = content.With(fresh).With(kept).With(fresh2).With(keptScript);
        var written = CharacterPackBuilder.Prepare(content);
        Assert.Equal("docs/readme-2.txt", written.Resources.Single(r => r.Key == fresh.Key).Path);
        Assert.Equal("docs/readme.txt", written.Resources.Single(r => r.Key == kept.Key).Path);
        Assert.Equal("docs/cs/readme.txt", written.Resources.Single(r => r.Key == fresh2.Key).Path);
        Assert.Equal("scripts/intro-2.charscript", written.Scripts.Single(s => s.Id == "intro").Path);
        Assert.Equal("scripts/intro.charscript", written.Scripts.Single(s => s.Id == "other").Path);
        AssertValid(content, PackValidationLevel.Deep);
    }

    [Fact]
    public void TwoDerivedPathsCollidingGetIncreasingSuffixes()
    {
        var a = Resource("x", "text/plain", Utf8("a")) with { Path = "docs/y.txt" };
        var b = Resource("y", "text/plain", Utf8("b"));
        var c = Resource("y-2", "text/plain", Utf8("c"));
        var written = CharacterPackBuilder.Prepare(Simple().With(a).With(b).With(c));
        Assert.Equal(["docs/y.txt", "docs/y-2.txt", "docs/y-2-2.txt"], written.Resources.Select(r => r.Path));
        AssertValid(Simple().With(a).With(b).With(c), PackValidationLevel.Content);
    }

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("docs/../evil.txt")]
    [InlineData("Docs/Readme.txt")]
    [InlineData("/abs.txt")]
    [InlineData("docs\\x.txt")]
    [InlineData("con.txt")]
    [InlineData("docs/.hidden")]
    [InlineData("signatures/sig.txt")]
    [InlineData("characterpack.json")]
    public void UnsafeKeptPathIsRefusedOnTheItemAndNotWritten(string path)
    {
        var res = Resource("notes", "text/plain", Utf8("x")) with { Path = path };
        var content = Simple().With(res);
        var v = PackageFiles.Validate(content, PackValidationLevel.Structure);
        Assert.True(v.HasErrors, path);
        Assert.Contains(v.Diagnostics, d => d.IsError && d.Item == res.Key);
        Assert.False(PackageFiles.Save(content, Output()).Succeeded);
        Assert.False(PackageFiles.Build(content, Output()).Succeeded);
        Assert.Empty(FilesInTemp());
    }

    [Fact]
    public void EmptyKeptPathIsAnAuthoringError()
    {
        var res = Resource("notes", "text/plain", Utf8("x")) with { Path = "" };
        var d = Assert.Single(PackageValidation.Authoring(Simple().With(res)));
        Assert.Equal("invalid-path", d.Code);
        Assert.Equal(res.Key, d.Item);
    }

    [Fact]
    public void DuplicateKeptPathIsDuplicatePathOrEntry()
    {
        var a = Resource("a", "text/plain", Utf8("a")) with { Path = "docs/same.txt" };
        var b = Resource("b", "text/plain", Utf8("b")) with { Path = "docs/same.txt" };
        var v = PackageFiles.Validate(Simple().With(a).With(b), PackValidationLevel.Structure);
        Assert.True(v.HasErrors);
        Assert.Contains(v.Diagnostics, d => d.Code is PackCodes.DuplicatePath or PackCodes.DuplicateEntry);
    }

    // ───────────────────────── validation results ─────────────────────────

    [Fact]
    public void ValidationReportsDigestAndSizeOfTheInMemoryBuild()
    {
        var content = Simple();
        var v = AssertValid(content, PackValidationLevel.Structure);
        var built = CharacterPackBuilder.Build(content);
        Assert.True(v.Size > 0);
        // validation builds a stored-only archive in memory: other bytes, the same entries and the same digest
        var stored = CharacterPackBuilder.Build(content, storeOnly: true);
        Assert.Equal(stored.Bytes.LongLength, v.Size);
        Assert.All(CentralDirectory(stored.Bytes), r => Assert.Equal(0, r.Method));
        Assert.All(stored.Entries, e => Assert.False(e.Deflated));
        Assert.Equal(built.ManifestJson, stored.ManifestJson);
        Assert.Equal(built.Entries.Select(e => (e.Path, e.Sha256)), stored.Entries.Select(e => (e.Path, e.Sha256)));
        using var pack = CharacterPack.Open(built.Bytes).Pack!;
        Assert.Equal(pack.Digest, v.Digest);
        Assert.Equal(PackValidationLevel.Structure, v.Level);
        Assert.Equal(0, v.Errors);
    }

    [Fact]
    public void HostCharacterScriptIsValidUncheckedOrValid()
    {
        // a host character's animation names cannot be checked: the result is at worst valid-unchecked, never invalid
        var content = Simple().With(Script("host", HostScript));
        var v = PackageFiles.Validate(content, PackValidationLevel.Deep);
        Assert.False(v.HasErrors, Describe(v.Diagnostics));
        Assert.NotEqual(PackValidationResult.Invalid, v.Result);
    }

    const string HostObjectScript = """
        Version 1.0
        Dim Editor As CodeEditor
        Public Sub Main()
            Set Editor = HostObject("editor")
            Editor.ShowHint "Hello"
        End Sub
        """;

    [Fact]
    public void CharacterScriptWarningsFromDeepValidationAreDeepDiagnostics()
    {
        // The CharacterScript warning unchecked-member is found by the deep script check (an interface without description); it
        // used to be labelled Structure in the Package editor's Level column and in pack-validate --json ("check").
        var content = Simple().With(Script("hint", HostObjectScript));
        var deep = PackageFiles.Validate(content, PackValidationLevel.Deep);
        var warning = Assert.Single(deep.Diagnostics, d => d.Code == "unchecked-member");
        Assert.Equal(PackageDiagnosticSource.Deep, warning.Source);
        Assert.Equal(PackSeverity.Warning, warning.Severity);
        Assert.True(warning.Line > 0);
        Assert.Equal(PackValidationResult.ValidUnchecked, deep.Result);
        Assert.DoesNotContain(deep.Diagnostics, d => d.Source == PackageDiagnosticSource.Structure);
    }

    [Fact]
    public void PassedThroughScriptWarningsBelongToTheScriptCheckOfTheValidatedLevel()
    {
        // CP §15 / PackDiagnostic: a passed-through CharacterScript warning carries the CharacterScript code as Code and Detail.
        var passed = new PackDiagnostic("unchecked-name", PackSeverity.Warning, "scripts/a.charscript", "CharacterScript warning", "unchecked-name", 3, 5);
        Assert.Equal(PackageDiagnosticSource.Content, PackageValidation.SourceOf(passed, PackValidationLevel.Content));
        Assert.Equal(PackageDiagnosticSource.Deep, PackageValidation.SourceOf(passed, PackValidationLevel.Deep));
        // Pack codes keep their own levels; a detail that differs from the code (script-invalid, character-invalid) is not a pass-through.
        var invalid = new PackDiagnostic(PackCodes.ScriptInvalid, PackSeverity.Error, "scripts/a.charscript", "x", "type-mismatch", 3, 5);
        Assert.Equal(PackageDiagnosticSource.Deep, PackageValidation.SourceOf(invalid, PackValidationLevel.Deep));
        Assert.Equal(PackageDiagnosticSource.Content, PackageValidation.SourceOf(invalid, PackValidationLevel.Content));
        var structural = new PackDiagnostic("manifest-invalid", PackSeverity.Error, "/id", "x");
        Assert.Equal(PackageDiagnosticSource.Structure, PackageValidation.SourceOf(structural, PackValidationLevel.Deep));
    }
}
