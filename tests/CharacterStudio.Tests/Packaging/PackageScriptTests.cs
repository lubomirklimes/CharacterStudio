using System.Text.Json;
using CharacterRuntime.Pack;
using CharacterStudio.Core.Packaging;
using Xunit;
using static CharacterStudio.Tests.PackageTestKit;

namespace CharacterStudio.Tests;

/// <summary>Script items: declarations derived from the text or preserved, <c>requires.characterScript</c>, BOM handling (CP §5.4).</summary>
public sealed class PackageScriptTests : PackageTempFolder
{
    [Fact]
    public void DerivedDeclarationsComeFromTheScriptText()
    {
        var script = Script("intro", DialogueScript("x")) with { Entries = ["Stale"], HostCharacters = ["stale"] };
        Assert.True(script.DeriveDeclarations);
        var written = CharacterPackBuilder.Prepare(Simple() with { Characters = [Panda(), Owl()], Scripts = [script] }).Scripts[0];
        Assert.Equal(["Main", "Second"], written.Entries);
        Assert.Empty(written.HostCharacters);
        Assert.Empty(written.HostObjects);

        var host = PackageScripts.Resolve(Script("host", HostScript));
        Assert.Equal(["Main"], host.Entries);
        Assert.Equal(["guide"], host.HostCharacters);
    }

    [Fact]
    public void DeclarationsReportTheSdkFacts()
    {
        var d = PackageScripts.Declarations(Utf8(DialogueScript("x")));
        Assert.NotNull(d);
        Assert.Equal(["Main", "Second"], d.Entries);
        Assert.Equal(["owl", "panda"], d.CharacterIds.Order(StringComparer.Ordinal));
        Assert.Equal(["chime", "greeting", "hello-audio"], d.ResourceIds.Order(StringComparer.Ordinal));
        Assert.Equal("1.0", d.Version);
        Assert.Null(PackageScripts.Declarations(Utf8("Version 1.0\r\nPublic Sub Main(\r\n")));
    }

    [Fact]
    public void ReferencingHelpersFindScriptsById()
    {
        var content = Rich();
        Assert.Equal(3, PackageScripts.ReferencingCharacter(content, "panda").Count);
        Assert.Equal(2, PackageScripts.ReferencingCharacter(content, "owl").Count);
        Assert.Equal(2, PackageScripts.ReferencingResource(content, "greeting").Count);
        Assert.Empty(PackageScripts.ReferencingResource(content, "quiz"));
    }

    [Fact]
    public void PreservedDeclarationsAreWrittenUnchanged()
    {
        var script = Script("intro", MainScript) with { DeriveDeclarations = false, Entries = ["Main"], HostCharacters = ["extra"] };
        var written = CharacterPackBuilder.Prepare(Simple() with { Scripts = [script] }).Scripts[0];
        Assert.Equal(["extra"], written.HostCharacters);
        using var json = JsonDocument.Parse(CharacterPackBuilder.Build(Simple() with { Scripts = [script] }).ManifestJson);
        Assert.Equal("extra", json.RootElement.GetProperty("scripts")[0].GetProperty("hostCharacters")[0].GetString());
    }

    [Fact]
    public void WrongManualEntriesAreScriptEntries()
    {
        var script = Script("intro", MainScript) with { DeriveDeclarations = false, Entries = ["Start"] };
        var content = Simple() with { Scripts = [script] };
        Assert.False(PackageFiles.Validate(content, PackValidationLevel.Structure).HasErrors);
        var v = PackageFiles.Validate(content, PackValidationLevel.Content);
        var d = AssertItemDiagnostic(v, PackCodes.ScriptEntries, script);
        Assert.Equal(PackageDiagnosticSource.Content, d.Source);
    }

    [Fact]
    public void EntriesDifferingOnlyInCaseAreAccepted()
    {
        var script = Script("intro", MainScript) with { DeriveDeclarations = false, Entries = ["MAIN"] };
        AssertValid(Simple() with { Scripts = [script] }, PackValidationLevel.Deep);
    }

    [Fact]
    public void EmptyManualEntriesAreManifestInvalid()
    {
        var script = Script("intro", MainScript) with { DeriveDeclarations = false, Entries = [] };
        var v = PackageFiles.Validate(Simple() with { Scripts = [script] }, PackValidationLevel.Structure);
        AssertItemDiagnostic(v, PackCodes.ManifestInvalid, script);
    }

    [Fact]
    public void HostCharacterMismatchIsScriptRequirementsAtDeep()
    {
        var script = Script("host", HostScript) with { DeriveDeclarations = false, Entries = ["Main"], HostCharacters = [] };
        var content = Simple() with { Scripts = [Script("intro", MainScript), script] };
        Assert.DoesNotContain(PackageFiles.Validate(content, PackValidationLevel.Content).Diagnostics, d => d.Code == PackCodes.ScriptRequirements);
        var v = PackageFiles.Validate(content, PackValidationLevel.Deep);
        var d = AssertItemDiagnostic(v, PackCodes.ScriptRequirements, script);
        Assert.Equal(PackageDiagnosticSource.Deep, d.Source);

        // derived: the requirement is declared and the script is accepted
        var derived = content with { Scripts = [content.Scripts[0], script with { DeriveDeclarations = true }] };
        var ok = PackageFiles.Validate(derived, PackValidationLevel.Deep);
        Assert.False(ok.HasErrors, Describe(ok.Diagnostics));
        Assert.DoesNotContain(ok.Diagnostics, d => d.Code == PackCodes.ScriptRequirements);
    }

    [Fact]
    public void RequiresCharacterScriptIsWrittenAutomatically()
    {
        var content = Simple() with { Metadata = Simple().Metadata with { RequiredScriptVersion = null } };
        var built = CharacterPackBuilder.Build(content);
        Assert.Equal("1.0", built.Written.Metadata.RequiredScriptVersion);
        using (var json = JsonDocument.Parse(built.ManifestJson))
            Assert.Equal("1.0", json.RootElement.GetProperty("requires").GetProperty("characterScript").GetString());
        AssertValid(content, PackValidationLevel.Deep);

        // no scripts and no requirement: no requires member
        var noScripts = content with { Scripts = [] };
        using (var json = JsonDocument.Parse(CharacterPackBuilder.Build(noScripts).ManifestJson))
            Assert.False(json.RootElement.TryGetProperty("requires", out _));
    }

    [Fact]
    public void ScriptVersionAboveRequiresIsReported()
    {
        // requires 0.9 is below the script's Version 1.0 header
        var content = Simple() with { Metadata = Simple().Metadata with { RequiredScriptVersion = "0.9" } };
        var v = PackageFiles.Validate(content, PackValidationLevel.Content);
        Assert.True(v.HasErrors, Describe(v.Diagnostics));
        Assert.Contains(v.Diagnostics, d => d.Code == PackCodes.ScriptVersion && d.Item == content.Scripts[0].Key);
    }

    [Fact]
    public void EncodeTextKeepsOrDropsTheByteOrderMark()
    {
        byte[] bom = PackageScripts.EncodeText("Version 1.0", byteOrderMark: true);
        Assert.Equal([0xEF, 0xBB, 0xBF, (byte)'V'], bom[..4]);
        Assert.True(PackageScripts.HasBom(bom));
        Assert.Equal("Version 1.0", PackageScripts.DecodeText(bom));
        byte[] plain = PackageScripts.EncodeText("﻿Version 1.0");
        Assert.False(PackageScripts.HasBom(plain));
        Assert.Equal((byte)'V', plain[0]);
        // a leading U+FEFF in the text never doubles the mark
        byte[] once = PackageScripts.EncodeText("﻿x", byteOrderMark: true);
        Assert.Equal([0xEF, 0xBB, 0xBF, (byte)'x'], once);
    }

    [Fact]
    public void ScriptBomIsPreservedThroughBuildAndOpen()
    {
        byte[] bytes = PackageScripts.EncodeText(MainScript, byteOrderMark: true);
        var script = new PackageScript { Id = "intro", Bytes = bytes };
        Assert.Equal(MainScript, script.Text);
        var content = Simple() with { Scripts = [script] };
        var built = CharacterPackBuilder.Build(content);
        Assert.Equal(bytes, Entries(built.Bytes)["scripts/intro.charscript"]);
        Assert.Equal(CharacterPackBuilder.Sha256(bytes), built.Entries.Single(e => e.Item == script.Key).Sha256);
        AssertValid(content, PackValidationLevel.Deep);

        string path = Output();
        Assert.True(PackageFiles.Build(content, path).Succeeded);
        var opened = PackageFiles.Open(path).Content!.Scripts[0];
        Assert.True(PackageScripts.HasBom(opened.Bytes.Span));
        Assert.Equal(MainScript, opened.Text);
        Assert.True(opened.DeriveDeclarations);
    }

    [Fact]
    public void SyntaxErrorIsScriptInvalidOnTheScript()
    {
        var script = Script("broken", "Version 1.0\r\nPublic Sub Main(\r\n");
        var content = Simple() with { Scripts = [Script("intro", MainScript), script] };
        // the declarations are not derived from a text that does not parse: entries stay empty and the manifest is refused
        var v = PackageFiles.Validate(content with { Scripts = [content.Scripts[0], script with { DeriveDeclarations = false, Entries = ["Main"] }] }, PackValidationLevel.Content);
        var d = v.Diagnostics.First(d => d.Code == PackCodes.ScriptInvalid);
        Assert.Equal(script.Key, d.Item);
        Assert.True(d.HasSourcePosition);
        Assert.NotNull(d.Detail);
    }

    [Fact]
    public void OpenedScriptsKeepDerivationOnlyWhenDeclarationsMatch()
    {
        var wrong = Script("other", MainScript) with { DeriveDeclarations = false, Entries = ["Start"] };
        var content = Simple() with { Scripts = [Script("intro", MainScript), wrong] };
        string path = Output();
        // Save requires only structure validity: the script-entries problem is allowed in a document
        var saved = PackageFiles.Save(content, path);
        Assert.True(saved.Succeeded, saved.Failure);
        Assert.DoesNotContain(saved.Diagnostics, d => d.IsError);
        // Build refuses it
        Assert.False(PackageFiles.Build(content, Output("release.charpack")).Succeeded);

        var opened = PackageFiles.Open(path).Content!;
        var intro = opened.Scripts.Single(s => s.Id == "intro");
        var other = opened.Scripts.Single(s => s.Id == "other");
        Assert.True(intro.DeriveDeclarations);
        Assert.False(other.DeriveDeclarations);
        Assert.Equal(["Start"], other.Entries);
        AssertItemDiagnostic(PackageFiles.Validate(opened, PackValidationLevel.Content), PackCodes.ScriptEntries, other);
    }
}
