using System.Text.Json;
using CharacterRuntime.Acs;
using CharacterStudio.Core;
using CharacterStudio.Tests.Baseline;
using Xunit;

namespace CharacterStudio.Tests.Legacy;

/// <summary>Phase 5G: the mouth anchor inspection measures stored anchor words against the geometric center of the mouth rectangle, through
/// the existing diagnostics runner, without changing any data and without persisting anything.</summary>
public sealed class MouthAnchorDiagnosticsTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-anchor-" + Guid.NewGuid().ToString("N"));
    public MouthAnchorDiagnosticsTests() => Directory.CreateDirectory(root);
    public void Dispose() => Directory.Delete(root, true);

    static Task<DiagnosticRunResult> Run(IFrameCanvasSource source, ProjectDocument? project, AcsDocument? acs, bool include, IReadOnlyList<(int, int)> targets)
        => DiagnosticRunner.RunAsync(new() { Source = source, Project = project, Acs = acs, Profile = DiagnosticCatalog.Resolve(project?.DiagnosticSettings, null), Targets = targets, IncludeMouthAnchors = include });

    [Fact]
    public async Task AnchorsAreMeasuredOnlyWhenAskedAndNothingChanges()
    {
        string acs = Path.Combine(root, "baseline.acs"); File.WriteAllBytes(acs, SyntheticAcs.Character(clean: true));
        string dir = Path.Combine(root, "project"); ProjectStore.Decompile(acs, dir);
        var p = ProjectDocument.Open(dir);
        string before = JsonSerializer.Serialize(p.Model, ProjectStore.Json), manifest = ProjectStore.Hash(File.ReadAllBytes(Path.Combine(dir, ProjectStore.ManifestName)));
        var character = p.ToPlaybackCharacter();
        var targets = character.Animations.SelectMany((a, i) => Enumerable.Range(0, a.Frames.Length).Select(f => (i, f))).ToArray();
        var renderer = new ProjectCanvasRenderer(p);
        Assert.DoesNotContain((await Run(renderer, p, null, false, targets)).Issues, i => i.RuleId == "mouth.anchor"); // off in every built-in profile
        Assert.False(DiagnosticCatalog.Resolve(null, DiagnosticCatalog.Strict).Enabled("mouth.anchor"));
        var result = await Run(renderer, p, null, true, targets);
        var anchors = result.Issues.Where(i => i.RuleId == "mouth.anchor").ToArray();
        Assert.NotEmpty(anchors);
        Assert.All(anchors, i => { Assert.Equal(IssueSeverity.Info, i.Severity); Assert.Equal(2, i.Markers.Count); Assert.Contains("geometric estimate, not the correct ACS anchor", i.Explanation); });
        // The frame whose records store anchors 0,-1 … 18,-1 (one per shape): inconsistent between shapes.
        Assert.Contains(anchors, i => i.Explanation.Contains("differs between the frame's mouth shapes"));
        // Direct measurement agrees with the finding: union of opaque overlay pixels and its center.
        var frames = MouthAnchorDiagnostics.Measure(character, targets, img => (p.Model.Images[(int)img].Width, p.Model.Images[(int)img].Height), (a, f, s) => MouthAnchorDiagnostics.OpaqueBounds(renderer, a, f, s));
        var first = frames.First();
        var finding = anchors.First(i => i.Location.Animation == first.Animation && (i.Location.Frame == first.Frame || i.Location.Frames.Contains(first.Frame)));
        Assert.Equal(first.MouthRectangle, finding.Location.Bounds);
        Assert.Equal((first.Stored.X, first.Stored.Y), finding.Location.Pixel);
        Assert.Equal(first.CenterX, finding.Markers.Single(m => m.Kind == "estimate").X);
        // Nothing was written or changed.
        Assert.Equal(before, JsonSerializer.Serialize(p.Model, ProjectStore.Json));
        Assert.Equal(manifest, ProjectStore.Hash(File.ReadAllBytes(Path.Combine(dir, ProjectStore.ManifestName))));
        Assert.Null(p.Model.Diagnostics);
        // The read-only ACS path measures the same.
        var doc = AcsDocument.Open(acs);
        var fromAcs = (await Run(new AcsCanvasRenderer(doc), null, doc, true, targets)).Issues.Where(i => i.RuleId == "mouth.anchor").Select(i => i.Headline);
        Assert.Equal(anchors.Select(i => i.Headline), fromAcs);
    }

    [Fact]
    public async Task ConvertedLegacyMouthsReportTheZeroDefaultAndCompilationKeepsIt()
    {
        string legacy = Path.Combine(root, "fixture131.acs"); File.WriteAllBytes(legacy, Acs15Fixtures.File(Acs15Fixtures.Full131()));
        string dir = Path.Combine(root, "legacy"); ProjectStore.Decompile(legacy, dir); var p = ProjectDocument.Open(dir);
        var targets = new[] { (1, 0), (1, 1) };
        var anchors = (await Run(new ProjectCanvasRenderer(p), p, null, true, targets)).Issues.Where(i => i.RuleId == "mouth.anchor").ToArray();
        Assert.Equal(2, anchors.Length); // frame 1 has six shapes, frame 0 seven: different measurements, not grouped
        Assert.All(anchors, i => Assert.Contains("zero (0,0)", i.Explanation));
        // Mouth edits never recompute anchors; compilation keeps them.
        var history = new ProjectEditHistory(p.Model); Assert.True(p.OffsetMouthOverlays(history, 1, 0, 2, 1));
        string output = Path.Combine(root, "out.acs"); AcsCompiler.Compile(p, output);
        Assert.All(AcsReader.ReadFile(output).Animations[1].Frames.SelectMany(f => MouthOverlayRecords.Read(f.MouthOverlayBytes)), r => Assert.Equal((0, 0), ((int)r.UnknownX, (int)r.UnknownY)));
    }

    [CorpusFact]
    public void CorpusAnchorsLieNearTheGeometricEstimateWithoutClaimingTheirMeaning()
    {
        string corpus = Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        foreach (var (file, near) in new[] { ("Best/Genie.acs", 3.0), ("Best/Merlin.acs", 3.0) })
        {
            var doc = AcsDocument.Open(Path.Combine(corpus, file)); var renderer = new AcsCanvasRenderer(doc);
            var targets = doc.Character.Animations.SelectMany((a, i) => Enumerable.Range(0, a.Frames.Length).Where(f => a.Frames[f].MouthOverlayBytes.Length > 0).Select(f => (i, f))).ToArray();
            var frames = MouthAnchorDiagnostics.Measure(doc.Character, targets, i => { var x = doc.DecodeIndexedImage(i); return (x.Width, x.Height); }, (a, f, s) => MouthAnchorDiagnostics.OpaqueBounds(renderer, a, f, s));
            var stored = frames.Where(m => !m.Zero).ToArray();
            Assert.NotEmpty(stored);
            Assert.All(stored, m => Assert.True(m.Consistent, $"{file} {m.AnimationName} {m.Frame}"));
            Assert.All(stored, m => Assert.True(Math.Abs(m.DeltaX) <= near && Math.Abs(m.DeltaY) <= near, $"{file} {m.AnimationName} {m.Frame}: Δ {m.DeltaX},{m.DeltaY}"));
        }
    }
}
