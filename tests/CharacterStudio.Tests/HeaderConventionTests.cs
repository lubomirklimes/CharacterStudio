using Xunit;
using CharacterRuntime.Acs;
using CharacterStudio.Core;
using CharacterStudio.Tests.Baseline;

namespace CharacterStudio.Tests;

/// <summary>3A-1 (research F-07, G-01, R1-2): newly authored characters use the corpus-backed header defaults (Style 0x00000110,
/// header word 2); existing projects and imported ACS files keep their values and are only diagnosed.</summary>
public sealed class HeaderConventionTests : IDisposable
{
    static readonly uint[] Palette = [0x00ff00ff, 0x00102030, 0x00c04010];
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-header-" + Guid.NewGuid().ToString("N"));
    public HeaderConventionTests() => Directory.CreateDirectory(root);
    public void Dispose() => Directory.Delete(root, true);

    static ProjectDocument NewCharacter()
    {
        var p = ProjectDocument.CreateCharacter(new("Header", "Header defaults fixture.", 16, 12, Palette, 0));
        var h = new ProjectEditHistory(p.Model); string image = p.AddIndexedImage(h, 4, 3, [1, 2, 1, 2, 0, 2, 1, 1, 1, 2, 2, 2]);
        Assert.True(ProjectLayerEditing.Add(p.Model, h, 0, 0, image, 2, 3)); return p;
    }

    [Fact] public void ConventionCheckMatchesTheObservedCorpusEnvelope()
    {
        Assert.Empty(HeaderConventions.Deviations(0x00000110, 2));
        Assert.Empty(HeaderConventions.Deviations(0x00110220, 2)); // Victor: TTS, balloon, size-to-text, system character
        Assert.Empty(HeaderConventions.Deviations(0x00000210, 2)); // balloon without voice
        Assert.Equal(3, HeaderConventions.Deviations(0, 0).Count); // previous AgentStudio authoring: neither pair bit, word 0
        Assert.Single(HeaderConventions.Deviations(0x00000130, 2)); // both voice bits: only the voice pair deviates
        Assert.Single(HeaderConventions.Deviations(0x00000110, 3));
        Assert.True(HeaderConventions.HasOneBitOfEachStylePair(HeaderConventions.AuthoredStyle));
        Assert.Equal(0x00000110u, HeaderConventions.AuthoredStyle);
    }

    [Fact] public void NewCharactersUseCorpusBackedDefaultsAndCompileThem()
    {
        var bare = ProjectDocument.CreateAuthored(8, 8, Palette, 0);
        Assert.Equal(0x00000110u, bare.Model.Metadata.Style); Assert.Equal(2u, bare.Model.Metadata.UnknownHeader);
        var p = NewCharacter();
        Assert.Equal(0x00000110u, p.Model.Metadata.Style); Assert.Equal(2u, p.Model.Metadata.UnknownHeader);
        Assert.DoesNotContain(ProjectDiagnostics.Analyze(p), d => d.Code == "header-convention");
        Assert.Empty(p.Model.Opaque); // no TTS or balloon block: the style must not claim one (compiler invariant)

        string output = Path.Combine(root, "new.acs"); AcsCompiler.Compile(p, output);
        var c = AcsReader.ReadFile(output);
        Assert.Equal(0x00000110u, c.Style); Assert.Equal(2u, c.UnknownHeader);
        Assert.DoesNotContain(c.RetainedBlocks, b => b.Kind is "tts" or "balloon");
        Assert.True(CompilationComparison.Compare(p, output).Equal);
        // Saved and reopened projects keep the defaults (the manifest carries them; nothing is recomputed).
        string saved = Path.Combine(root, "saved"); p.Save(saved); var reopened = ProjectDocument.Open(saved);
        Assert.Equal(0x00000110u, reopened.Model.Metadata.Style); Assert.Equal(2u, reopened.Model.Metadata.UnknownHeader);
    }

    [Fact] public void ExistingProjectsOutsideTheConventionsAreKeptAndOnlyDiagnosed()
    {
        // A project authored before this change: Style 0, header word 0.
        var p = NewCharacter(); p.Model.Metadata.Style = 0; p.Model.Metadata.UnknownHeader = 0;
        string saved = Path.Combine(root, "old"); p.Save(saved); var old = ProjectDocument.Open(saved);
        Assert.Equal(0u, old.Model.Metadata.Style); Assert.Equal(0u, old.Model.Metadata.UnknownHeader);
        var d = Assert.Single(ProjectDiagnostics.Analyze(old), x => x.Code == "header-convention");
        Assert.Equal(DiagnosticSeverity.RuntimeConcern, d.Severity); Assert.False(d.BlocksCompilation); Assert.Equal("character", d.Target);
        Assert.Contains("header word after Style is 0", d.Message); Assert.Contains("voice pair", d.Message); Assert.Contains("balloon pair", d.Message);

        // Phase 8 (7D F5): Microsoft Agent 6.1 refuses Style 0, so Compile ACS refuses it (style-invalid) instead of migrating it.
        string output = Path.Combine(root, "old.acs"); Assert.ThrowsAny<AcsFormatException>(() => AcsCompiler.Compile(old, output)); Assert.False(File.Exists(output));
        Assert.Contains(ProjectDiagnostics.Analyze(old), x => x.Code == "style-invalid" && x.BlocksCompilation);
        Assert.Equal(0u, old.Model.Metadata.Style); Assert.Equal(0u, old.Model.Metadata.UnknownHeader); // analysis and refusal are read-only
        // A Style outside the conventions that Microsoft Agent accepts (neither voice bit) and header word 0 compile unchanged: no silent migration.
        var valid = NewCharacter(); valid.Model.Metadata.Style = 0x100; valid.Model.Metadata.UnknownHeader = 0;
        string validOutput = Path.Combine(root, "old-valid.acs"); AcsCompiler.Compile(valid, validOutput); var c = AcsReader.ReadFile(validOutput);
        Assert.Equal(0x100u, c.Style); Assert.Equal(0u, c.UnknownHeader);
        // Saving again (e.g. after an unrelated edit) does not migrate either.
        string again = Path.Combine(root, "old-again"); old.Save(again);
        Assert.Equal(0u, ProjectDocument.Open(again).Model.Metadata.Style); Assert.Equal(0u, ProjectDocument.Open(again).Model.Metadata.UnknownHeader);
    }

    [Fact] public void ImportedAcsFilesKeepTheirHeaderValues()
    {
        // Conforming synthetic character (0x110 / 2) and a non-conforming one (Style 0x100: neither voice bit, accepted by Microsoft Agent 6.1;
        // header word 7). Phase 8 (7D F5): the previous AgentStudio default Style 0 can no longer be compiled, so it is not used here.
        string conforming = Path.Combine(root, "synthetic.acs"); File.WriteAllBytes(conforming, SyntheticAcs.Character(clean: true));
        var p = NewCharacter(); p.Model.Metadata.Style = 0x100; p.Model.Metadata.UnknownHeader = 7;
        string nonconforming = Path.Combine(root, "legacy.acs"); AcsCompiler.Compile(p, nonconforming);
        foreach (var (file, style, word) in new[] { (conforming, 0x00000110u, 2u), (nonconforming, 0x100u, 7u) })
        {
            string project = Path.Combine(root, Path.GetFileNameWithoutExtension(file) + "-project"); ProjectStore.Decompile(file, project);
            var imported = ProjectDocument.Open(project);
            Assert.Equal(style, imported.Model.Metadata.Style); Assert.Equal(word, imported.Model.Metadata.UnknownHeader);
            Assert.Equal(style != 0x00000110u, ProjectDiagnostics.Analyze(imported).Any(x => x.Code == "header-convention"));
            string compiled = Path.Combine(root, Path.GetFileNameWithoutExtension(file) + "-compiled.acs"); AcsCompiler.Compile(imported, compiled);
            var c = AcsReader.ReadFile(compiled); Assert.Equal(style, c.Style); Assert.Equal(word, c.UnknownHeader);
            Assert.Equal(AcsReader.ReadFile(file).Style, c.Style);
        }
    }

    [CorpusFact] public void CorpusCharactersAreInsideTheConventionsAndNotDiagnosed()
    {
        string genie = Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!, "Best", "Genie.acs");
        var c = AcsReader.ReadFile(genie); Assert.Empty(HeaderConventions.Deviations(c.Style, c.UnknownHeader));
        string project = Path.Combine(root, "genie"); ProjectStore.Decompile(genie, project);
        var p = ProjectDocument.Open(project); Assert.Equal(c.Style, p.Model.Metadata.Style); Assert.Equal(c.UnknownHeader, p.Model.Metadata.UnknownHeader);
        Assert.DoesNotContain(ProjectDiagnostics.Analyze(p), d => d.Code == "header-convention");
    }
}
