using System.Text;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.Tests;

/// <summary>A5/A6 diagnostics on synthetic fixtures with exact expected locations, plus counterexamples that must not be reported.</summary>
public sealed class DiagnosticsTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-a5-" + Guid.NewGuid().ToString("N"));
    public DiagnosticsTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    // 0 transparent · 1 dark outline · 2 skin · 3 white · 4 navy · 5 orange · 6 cream · 7 gray · 8 a second dark (antialias)
    static readonly uint[] Palette = [0x000000, 0x202020, 0xF0A070, 0xFFFFFF, 0x203080, 0xFF6000, 0xFFF4D7, 0x808080, 0x705040];
    const int W = 24, H = 18;
    static int P(int x, int y) => y * W + x;

    /// <summary>A face: skin with a dark 1-px outline, a dark mouth line at y=13 (x 6..17), two dark 7×7 eyes with a white 2×2 highlight.</summary>
    static char[,] Face()
    {
        var a = new char[H, W]; for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) a[y, x] = '.';
        for (int y = 2; y < 16; y++) for (int x = 3; x < 21; x++) a[y, x] = y == 2 || y == 15 || x == 3 || x == 20 ? '1' : '2';
        for (int x = 6; x <= 17; x++) a[13, x] = '1';
        foreach (int ex in new[] { 5, 13 }) { for (int y = 3; y < 10; y++) for (int x = ex; x < ex + 7; x++) a[y, x] = '1'; for (int y = 5; y < 7; y++) for (int x = ex + 2; x < ex + 4; x++) a[y, x] = '3'; }
        return a;
    }
    static string[] Rows(char[,] a) => Enumerable.Range(0, H).Select(y => new string(Enumerable.Range(0, W).Select(x => a[y, x]).ToArray())).ToArray();
    static CanvasRaster Raster(char[,] a)
    {
        var indices = new byte[W * H]; for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) indices[P(x, y)] = a[y, x] == '.' ? (byte)0 : (byte)(a[y, x] - '0');
        return CanvasRaster.FromIndices(W, H, indices, Palette, 0);
    }

    static (ProjectDocument Doc, ProjectEditHistory History) Project(params char[][,] frames) => Project([frames]);
    static (ProjectDocument Doc, ProjectEditHistory History) Project(char[][][,] animations, ushort ticks = 10)
    {
        var doc = ProjectDocument.CreateAuthored(W, H, Palette, 0); var history = new ProjectEditHistory(doc.Model); var images = new Dictionary<string, string>();
        // Images first (through history; identical artwork shares one image, as in decompiled characters), then the frames that use them.
        foreach (var frame in animations.SelectMany(a => a))
        {
            string key = string.Join("|", Rows(frame));
            if (!images.ContainsKey(key)) images[key] = RepairFixture.Image(doc, history, Rows(frame).Select(r => r.Replace('.', '0')).ToArray()); // '0' is transparent too
        }
        for (int a = 0; a < animations.Length; a++)
        {
            if (a > 0) doc.Model.Animations.Add(new() { Name = "Anim" + a, StoredName = "Anim" + a, ReturnType = 2 });
            for (int f = 0; f < animations[a].Length; f++)
            {
                RepairFixture.Frame(doc, a, f, (images[string.Join("|", Rows(animations[a][f]))], 0, 0)); doc.Model.Animations[a].Frames[f].DurationTicks = ticks;
            }
        }
        return (doc, new ProjectEditHistory(doc.Model));
    }

    static DiagnosticRunResult Run(ProjectDocument doc, string profile = DiagnosticCatalog.General, ProjectDiagnosticSettings? settings = null, IReadOnlyList<(int, int)>? targets = null,
        Dictionary<string, (CanvasMask, string)>? regions = null, IReadOnlySet<string>? only = null, IReadOnlyList<DiagnosticSuppression>? suppressions = null)
    {
        var source = new ProjectCanvasRenderer(doc);
        targets ??= Enumerable.Range(0, source.AnimationCount).SelectMany(a => Enumerable.Range(0, source.FrameCount(a)).Select(f => (a, f))).ToArray();
        return DiagnosticRunner.RunAsync(new() { Source = source, Project = doc, Profile = DiagnosticCatalog.Resolve(settings ?? doc.DiagnosticSettings, profile), Targets = targets,
            Regions = regions ?? [], OnlyRules = only, Suppressions = suppressions ?? [] }).GetAwaiter().GetResult();
    }
    static HashSet<string> Only(params string[] rules) => rules.ToHashSet();

    // ------------------------------------------------------------------------------------------ model
    [Fact] public void SeverityAndConfidenceAreIndependentAndMasksAreCompact()
    {
        var mask = MaskRuns.FromPixels(W, [P(3, 4), P(4, 4), P(5, 4), P(9, 9)]);
        Assert.Equal(4, mask.Count); Assert.Equal(new BoundsRect(3, 4, 10, 10), mask.Bounds); Assert.Equal([P(3, 4), P(4, 4), P(5, 4), P(9, 9)], mask.Pixels(W));
        var big = MaskRuns.FromPixels(2048, Enumerable.Range(0, MaskRuns.MaxPixels + 10)); Assert.True(big.Truncated); Assert.Equal(MaskRuns.MaxPixels, big.Count);
        var a = new DiagnosticIssue("spatial.halo", "t", "e", IssueSeverity.Info, IssueConfidence.Low, IssueCategory.Spatial, new(0, 1) { AnimationName = "Idle" }, [], mask, []);
        var b = a with { Severity = IssueSeverity.Error, Confidence = IssueConfidence.Deterministic };
        Assert.Equal(a.Key, b.Key); Assert.True(a.IsHeuristic); Assert.False(b.IsHeuristic);
        Assert.Contains("contrast: 81 (threshold 80)", new DiagnosticMeasure("contrast", 81, 80).ToString());
    }

    // ------------------------------------------------------------------------------------------ spatial
    [Fact] public void BrightPixelsInADarkContourAreFoundWithoutEyeHighlightsOrAntialiasing()
    {
        var face = Face(); face[13, 9] = '3'; face[13, 14] = '6'; face[13, 15] = '6'; // white in the mouth line; a 2-px cream cluster
        face[15, 8] = '8'; face[2, 12] = '8'; // antialias-like mid tones in the outline (not bright enough)
        var result = Run(Project(face).Doc, only: Only("color.contour-contamination"));
        var found = result.Issues.OrderBy(i => i.Location.Bounds.Left).ToArray();
        Assert.Equal(2, found.Length);
        Assert.Equal([P(9, 13)], found[0].Mask!.Pixels(W)); Assert.Equal([P(14, 13), P(15, 13)], found[1].Mask!.Pixels(W));
        Assert.All(found, i => { Assert.Equal(IssueSeverity.Warning, i.Severity); Assert.Equal(IssueConfidence.Medium, i.Confidence); Assert.Contains(RepairMethod.DominantNeighbor, i.Suggestions); });
        // The eye highlights (white inside a dark disk) are not contour contamination; as generic bright outliers they would be.
        var bright = Run(Project(Face()).Doc, only: Only("color.bright-outlier"), profile: DiagnosticCatalog.Strict);
        Assert.Equal(2, bright.Issues.Count); Assert.All(bright.Issues, i => Assert.Equal(IssueConfidence.Low, i.Confidence));
        Assert.Empty(Run(Project(Face()).Doc, only: Only("color.contour-contamination")).Issues);
    }

    [Fact] public void LargeBrightRegionsDarkAndColorOutliersFollowTheirSettings()
    {
        var face = Face(); for (int x = 8; x <= 15; x++) face[13, x] = '3'; // an 8-px white stretch: a feature (teeth), larger than maxCluster
        Assert.Empty(Run(Project(face).Doc, only: Only("color.contour-contamination")).Issues);
        var skin = Face(); skin[11, 12] = '4'; // one dark navy pixel in skin
        Assert.Empty(Run(Project(skin).Doc, only: Only("color.dark-outlier")).Issues); // off in the general profile
        var strict = DiagnosticCatalog.Customize(null, DiagnosticCatalog.Strict, "p1", "Strict, lower support"); strict.Rules.First(r => r.RuleId == "color.dark-outlier").Settings!["support"] = 0.5;
        var dark = Run(Project(skin).Doc, "p1", new() { Profiles = [strict] }, only: Only("color.dark-outlier"));
        Assert.Contains(dark.Issues, i => i.Mask!.Pixels(W).SequenceEqual([P(12, 11)]));
        var navy = Face(); navy[11, 16] = '4'; strict.Rules.First(r => r.RuleId == "color.local-outlier").Settings!["support"] = 0.5;
        Assert.Contains(Run(Project(navy).Doc, "p1", new() { Profiles = [strict] }, only: Only("color.local-outlier")).Issues, i => i.Mask!.Pixels(W).Contains(P(16, 11)));
    }

    [Fact] public void IsolatedPixelsHolesAndResidueAreLocatedExactly()
    {
        var face = Face(); face[0, 0] = '2'; face[17, 23] = '7'; face[1, 22] = '5'; // a speck in the corner, one at the far corner, one close to the artwork
        face[11, 18] = '.'; // a one-pixel hole in the skin
        for (int y = 12; y < 15; y++) for (int x = 8; x < 16; x++) face[y, x] = '.'; // a large enclosed opening (intentional)
        var result = Run(Project(face).Doc, only: Only("spatial.isolated-pixels", "spatial.transparent-holes", "spatial.background-residue"));
        var isolated = result.Issues.Where(i => i.RuleId == "spatial.isolated-pixels").Select(i => i.Mask!.Pixels(W).Single()).Order().ToArray();
        Assert.Equal(new[] { P(0, 0), P(22, 1), P(23, 17) }.Order(), isolated);
        Assert.Equal([P(18, 11)], result.Issues.Single(i => i.RuleId == "spatial.transparent-holes").Mask!.Pixels(W));
        Assert.True(result.Issues.Count(i => i.RuleId == "spatial.background-residue") >= 2); // the border specks
        var near = Face(); near[1, 10] = '5'; // touching distance 1 from the outline: not isolated
        Assert.Empty(Run(Project(near).Doc, only: Only("spatial.isolated-pixels")).Issues);
    }

    [Fact] public void HaloClippingAndEdgeTouchingAreDistinguished()
    {
        var face = Face(); face[2, 9] = '3'; face[2, 10] = '3'; face[2, 11] = '7'; // light, desaturated pixels on the top edge (gray is not lighter)
        var halo = Run(Project(face).Doc, only: Only("spatial.halo")).Issues;
        Assert.Contains(halo, i => i.Mask!.Pixels(W).Contains(P(9, 2)) && i.Mask.Pixels(W).Contains(P(10, 2)));
        // Clipping: a layer image half outside the canvas with opaque pixels there; and a frame that only touches the edge.
        var (doc, history) = Project(Face(), Face());
        var edge = Face(); for (int y = 5; y < 8; y++) edge[y, 0] = '2';
        string wide = RepairFixture.Image(doc, history, "222", "222"), touching = RepairFixture.Image(doc, history, Rows(edge).Select(r => r.Replace('.', '0')).ToArray());
        doc.Model.Animations[0].Frames[0].Layers.Add(new() { ImageId = wide, X = W - 1, Y = 4 }); doc.Model.Animations[0].Frames[1].Layers[0].ImageId = touching;
        var clip = Run(doc, only: Only("spatial.clipping")).Issues;
        var outside = clip.Single(i => i.Location.Frame == 0 && i.Title == "Artwork outside the canvas");
        Assert.Equal(IssueSeverity.Warning, outside.Severity); Assert.Equal(4, (int)outside.Evidence.First(e => e.Name == "opaque pixels outside").Value);
        Assert.Contains(clip, i => i.Location.Frame == 1 && i.Title == "Artwork touches the canvas edge" && i.Severity == IssueSeverity.Info);
    }

    // ------------------------------------------------------------------------------------------ temporal
    [Fact] public void FlickerIsReportedButIntendedBlinksAndMotionAreNot()
    {
        var a = Face(); var b = Face(); b[13, 10] = '5'; b[13, 11] = '5'; var flicker = Run(Project(a, a, b, a, a).Doc, only: Only("temporal.pixel-flicker"));
        var issue = Assert.Single(flicker.Issues); Assert.Equal(2, issue.Location.Frame); Assert.Equal([P(10, 13), P(11, 13)], issue.Mask!.Pixels(W)); Assert.Equal(1, issue.Location.ReferenceFrame);
        // A blink (eyes closed for one frame) in a region declared "may change" is not reported.
        var blink = Face(); for (int y = 5; y < 7; y++) for (int x = 7; x < 9; x++) blink[y, x] = '1';
        var settings = new ProjectDiagnosticSettings { Profiles = [new() { Id = "p1", Name = "Eyes", Regions = [new() { RegionId = "eyes", Mode = "may-change" }] }] };
        var eyes = CanvasMask.FromRectangle(W, H, new(5, 3, 20, 10));
        Assert.NotEmpty(Run(Project(a, a, blink, a, a).Doc, only: Only("temporal.pixel-flicker")).Issues);
        Assert.Empty(Run(Project(a, a, blink, a, a).Doc, "p1", settings, regions: new() { ["eyes"] = (eyes, "Eyes") }, only: Only("temporal.pixel-flicker")).Issues);
        // A long hold is not a transient; large coherent motion through the frame is not judged.
        Assert.Empty(Run(Project([[a, a, b, a, a]], ticks: 50).Doc, only: Only("temporal.pixel-flicker")).Issues);
        var moving = Face(); for (int y = 3; y < 15; y++) for (int x = 4; x < 20; x++) if (moving[y, x] == '2') moving[y, x] = '5';
        moving[13, 10] = '7'; Assert.Empty(Run(Project(a, a, moving, a, a).Doc, only: Only("temporal.pixel-flicker")).Issues);
    }

    [Fact] public void ContourAnomaliesProtrusionAndIndentation()
    {
        var a = Face(); var p = Face(); p[16, 10] = '1'; var n = Face(); n[15, 12] = '.';
        var result = Run(Project(a, p, a, n, a).Doc, only: Only("temporal.contour-anomaly")).Issues.OrderBy(i => i.Location.Frame).ToArray();
        Assert.Equal(2, result.Length); Assert.Contains("protrusion", result[0].Headline); Assert.Equal([P(10, 16)], result[0].Mask!.Pixels(W));
        Assert.Contains("indentation", result[1].Headline); Assert.Equal([P(12, 15)], result[1].Mask!.Pixels(W));
    }

    static char[,] Shift(char[,] s, int dx, int dy, int grow = 0)
    {
        var a = new char[H, W]; for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) a[y, x] = '.';
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { int nx = x + dx, ny = y + dy; if (s[y, x] != '.' && (uint)nx < W && (uint)ny < H) a[ny, nx] = s[y, x]; }
        for (int g = 0; g < grow; g++) for (int x = 3; x < 21; x++) a[1 - g < 0 ? 0 : 1 - g, x] = '1';
        return a;
    }

    [Fact] public void PositionAndScaleJitterAreDetectedButConsistentMotionIsNot()
    {
        var f = Face();
        var jitter = Run(Project(f, f, Shift(f, 3, 0), f, f).Doc, only: Only("temporal.position-jitter")).Issues;
        var j = Assert.Single(jitter); Assert.Equal(2, j.Location.Frame); Assert.Equal((-3, 0), j.SuggestedOffset); Assert.Contains(RepairMethod.Transform, j.Suggestions);
        // A jump with a consistent trajectory (0, -1, -2, -1, 0 rows) is motion, not jitter.
        Assert.Empty(Run(Project(f, Shift(f, 0, -1), Shift(f, 0, -2), Shift(f, 0, -1), f).Doc, only: Only("temporal.position-jitter")).Issues);
        var tall = Shift(f, 0, 0, grow: 2);
        Assert.Single(Run(Project(f, f, tall, f, f).Doc, only: Only("temporal.scale-jitter")).Issues);
        // A sustained expansion (the silhouette grows and stays) is not scale jitter.
        Assert.Empty(Run(Project(f, f, tall, tall, tall).Doc, only: Only("temporal.scale-jitter")).Issues);
    }

    [Fact] public void DuplicateFramesAreInformationalAndExplainTimingAndMetadata()
    {
        var (doc, _) = Project(Face(), Face(), Face());
        doc.Model.Animations[0].Frames[1].DurationTicks = 40; doc.Model.Animations[0].Frames[2].ExitFrame = 0;
        var issue = Assert.Single(Run(doc, only: Only("temporal.duplicate-frames")).Issues);
        Assert.Equal((IssueSeverity.Info, IssueConfidence.Deterministic), (issue.Severity, issue.Confidence)); Assert.Equal([0, 1, 2], issue.Location.Frames);
        Assert.Contains("durations differ", issue.Explanation); Assert.Contains("exit routes", issue.Explanation); Assert.Contains("the same layer images", issue.Explanation);
    }

    // ------------------------------------------------------------------------------------------ regions and sequences
    static ProjectDiagnosticSettings Regions(RegionExpectationData e) => new() { Profiles = [new() { Id = "p1", Name = "Custom", Regions = [e] }] };
    static readonly Dictionary<string, (CanvasMask, string)> Neck = new() { ["neck"] = (CanvasMask.FromRectangle(W, H, new(8, 14, 16, 17)), "Neck") };

    [Fact] public void StaticRegionMismatchesAreExactAndLegitimateMovementElsewhereIsNot()
    {
        var a = Face(); var moved = Face(); moved[4, 6] = '2'; moved[4, 7] = '2'; // the eye changes (outside the neck): legitimate
        var damaged = Face(); damaged[15, 10] = '3'; damaged[15, 11] = '.'; damaged[16, 12] = '1';
        var result = Run(Project(a, moved, damaged).Doc, "p1", Regions(new() { RegionId = "neck", Mode = "static" }), regions: Neck, only: Only("region.static"));
        var issue = Assert.Single(result.Issues);
        Assert.Equal((2, "neck"), (issue.Location.Frame, issue.Location.RegionId)); Assert.Equal(3, (int)issue.Evidence.First(e => e.Name == "changed pixels").Value);
        Assert.Equal([P(10, 15), P(11, 15), P(12, 16)], issue.Mask!.Pixels(W)); Assert.Equal(IssueConfidence.Deterministic, issue.Confidence); Assert.Equal(0, issue.Location.ReferenceFrame);
        // Color-only and silhouette-only modes split the same damage; a tolerance-free "may change" region is never compared.
        var color = Run(Project(a, moved, damaged).Doc, "p1", Regions(new() { RegionId = "neck", Mode = "color" }), regions: Neck, only: Only("region.color"));
        Assert.Equal([P(10, 15)], Assert.Single(color.Issues).Mask!.Pixels(W));
        var alpha = Run(Project(a, moved, damaged).Doc, "p1", Regions(new() { RegionId = "neck", Mode = "silhouette" }), regions: Neck, only: Only("region.silhouette"));
        Assert.Equal([P(11, 15), P(12, 16)], Assert.Single(alpha.Issues).Mask!.Pixels(W));
        // Animation-specific: the expectation for another animation does not apply.
        Assert.Empty(Run(Project(a, moved, damaged).Doc, "p1", Regions(new() { RegionId = "neck", Mode = "static", Animations = ["Wave"] }), regions: Neck, only: Only("region.static")).Issues);
    }

    [Fact] public void RegionFlickerUsesNeighborsAndDurations()
    {
        var a = Face(); var b = Face(); b[15, 9] = '3';
        var result = Run(Project(a, a, b, a).Doc, "p1", Regions(new() { RegionId = "neck", Mode = "static", Reference = new() { Policy = "previous" } }), regions: Neck, only: Only("region.flicker"));
        var issue = Assert.Single(result.Issues); Assert.Equal(2, issue.Location.Frame); Assert.Equal(IssueConfidence.High, issue.Confidence);
        Assert.Empty(Run(Project([[a, a, b, a]], ticks: 60).Doc, "p1", Regions(new() { RegionId = "neck", Mode = "static" }), regions: Neck, only: Only("region.flicker")).Issues);
    }

    [Fact] public void ExpectationsWithMissingRegionsOrChangedReferenceFramesAreReportedNotRebound()
    {
        var (doc, history) = Project(Face(), Face());
        var missing = Run(doc, "p1", Regions(new() { RegionId = "gone", Mode = "static" }), only: Only("region.static"));
        Assert.Contains("no longer exists", Assert.Single(missing.Issues).Explanation);
        var renderer = new ProjectCanvasRenderer(doc); string fingerprint = DiagnosticCatalog.FrameFingerprint(renderer, 0, 1);
        var settings = Regions(new() { RegionId = "neck", Mode = "reference", Reference = new() { Policy = "frame", Animation = "Greet", Frame = 1, Fingerprint = fingerprint } });
        Assert.Empty(Run(doc, "p1", settings, regions: Neck, only: Only("region.reference")).Issues);
        // Replace the reference frame's image: the expectation is reported as invalid instead of silently comparing with other content.
        var edited = Face(); edited[4, 4] = '7'; string other = RepairFixture.Image(doc, history, Rows(edited).Select(r => r.Replace('.', '0')).ToArray()); doc.Model.Animations[0].Frames[1].Layers[0].ImageId = other;
        var changed = Run(doc, "p1", settings, regions: Neck, only: Only("region.reference"));
        Assert.Contains("changed since it was chosen", Assert.Single(changed.Issues).Explanation);
    }

    [Fact] public void StartEndPosesLoopSeamsAndTransitions()
    {
        var f = Face(); var other = Face(); for (int x = 6; x <= 17; x++) other[12, x] = '1'; var near = Face(); near[12, 12] = '1'; var near2 = Face(); near2[12, 12] = '1'; near2[12, 13] = '1';
        var animations = new[] { new[] { f, f, f }, new[] { other, f, near, near2, other }, new[] { f, f } };
        var (doc, _) = Project(animations);
        doc.Model.Animations[1].ReturnType = 0; doc.Model.Animations[1].ReturnName = "Greet";
        var source = new ProjectCanvasRenderer(doc);
        var suggested = Assert.Single(DiagnosticRunner.SuggestTransitions(source)); Assert.Equal(("Anim1", "Greet", 0), (suggested.Animation, suggested.Target!.Animation, suggested.Target.Frame));
        var settings = new ProjectDiagnosticSettings { Profiles = [new() { Id = "p1", Name = "Poses", Sequences =
        [
            new() { Kind = "start-pose", Animation = "Anim1", Target = new() { Policy = "frame", Animation = "Greet", Frame = 0 } },
            new() { Kind = "end-pose", Animation = "Anim2", Target = new() { Policy = "frame", Animation = "Greet", Frame = 0 } },
            new() { Kind = "loop", Animation = "Anim1", FromFrame = 1, ToFrame = 4 },
            suggested,
        ] }] };
        var issues = Run(doc, "p1", settings, only: Only("pose.start", "pose.end", "loop.seam", "transition.continuity")).Issues;
        Assert.Equal(12, (int)issues.Single(i => i.RuleId == "pose.start").Evidence.First(e => e.Name == "changed pixels").Value);
        Assert.DoesNotContain(issues, i => i.RuleId == "pose.end"); // Anim2 ends in Greet's pose
        var seam = issues.Single(i => i.RuleId == "loop.seam"); Assert.Equal(IssueSeverity.Warning, seam.Severity); // 12 px seam vs ~1 px ordinary motion
        Assert.Contains(issues, i => i.RuleId == "transition.continuity" && i.Location.Animation == 1 && i.Location.Frame == 4);
    }

    // ------------------------------------------------------------------------------------------ runner behavior
    [Fact] public async Task AnalysisNeverChangesTheProjectAndSupportsCancellationSuppressionAndGrouping()
    {
        var face = Face(); face[13, 9] = '3'; var (doc, history) = Project(face, face, face, Face());
        string before = System.Text.Json.JsonSerializer.Serialize(doc.Model, ProjectStore.Json); long revision = history.Revision;
        var result = Run(doc, only: Only("color.contour-contamination"));
        var grouped = Assert.Single(result.Issues); Assert.Equal((0, 2), (grouped.Location.Frame, grouped.Location.FrameEnd)); Assert.Equal([0, 1, 2], grouped.Location.Frames);
        Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(doc.Model, ProjectStore.Json)); Assert.Equal(revision, history.Revision); Assert.False(history.IsDirty);
        // Suppression of exactly this finding while its evidence is unchanged; a rule suppression for the animation.
        var exact = new DiagnosticSuppression { RuleId = grouped.RuleId, FindingKey = grouped.Key, Fingerprint = grouped.Fingerprint };
        var suppressed = Run(doc, only: Only("color.contour-contamination"), suppressions: [exact]); Assert.Empty(suppressed.Issues); Assert.Equal(1, suppressed.Suppressed);
        Assert.Single(Run(doc, only: Only("color.contour-contamination"), suppressions: [new() { RuleId = grouped.RuleId, FindingKey = grouped.Key, Fingerprint = "0000" }]).Issues);
        Assert.Empty(Run(doc, only: Only("color.contour-contamination"), suppressions: [new() { RuleId = grouped.RuleId, Animation = "greet" }]).Issues);
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DiagnosticRunner.RunAsync(new() { Source = new ProjectCanvasRenderer(doc), Project = doc, Profile = DiagnosticCatalog.Resolve(null, null), Targets = [(0, 0)] }, null, cancel.Token));
    }

    [Fact] public async Task StructuralValidationIsReusedAndReadOnlyAcsAnalysisMatchesTheProject()
    {
        var face = Face(); face[13, 9] = '3'; face[11, 10] = '.'; var (doc, _) = Project(face, Face());
        doc.Model.Animations[0].Frames[1].Branches = [(50u << 16) | 7]; // a branch to a frame that does not exist (phase 8: informational, its interval continues sequentially)
        Assert.Contains(Run(doc, only: Only("structure.validation")).Issues, i => i.Severity == IssueSeverity.Suggestion && i.Explanation.Contains("does not exist") && i.Explanation.Contains("continues sequentially"));
        doc.Model.Animations[0].Frames[1].Branches = [];
        string acs = Path.Combine(root, "a5.acs"); AcsCompiler.Compile(doc, acs); byte[] hash = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(acs));
        var compiled = AcsDocument.Open(acs); var source = new AcsCanvasRenderer(compiled); var rules = Only("color.contour-contamination", "spatial.transparent-holes", "structure.validation");
        var fromAcs = await DiagnosticRunner.RunAsync(new() { Source = source, Acs = compiled, Profile = DiagnosticCatalog.Resolve(null, null), Targets = [(0, 0), (0, 1)], OnlyRules = rules });
        var fromProject = Run(doc, only: rules, targets: [(0, 0), (0, 1)]);
        Assert.Equal(fromProject.Issues.Where(i => i.Category == IssueCategory.Spatial).Select(i => (i.RuleId, i.Location.Frame, i.Fingerprint)), fromAcs.Issues.Where(i => i.Category == IssueCategory.Spatial).Select(i => (i.RuleId, i.Location.Frame, i.Fingerprint)));
        Assert.Equal(hash, System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(acs))); // never written
    }

    [Fact] public void ProfilesPersistValidateAndAreNeverCompiled()
    {
        var (doc, history) = Project(Face());
        Assert.True(DiagnosticCatalog.Resolve(null, DiagnosticCatalog.General).Enabled("color.contour-contamination"));
        Assert.False(DiagnosticCatalog.Resolve(null, DiagnosticCatalog.General).Enabled("color.dark-outlier"));
        Assert.True(DiagnosticCatalog.Resolve(null, DiagnosticCatalog.Strict).Enabled("color.dark-outlier"));
        var custom = DiagnosticCatalog.Customize(null, DiagnosticCatalog.MostlyStatic, "profile-001", "VecernicekMarkerProfile");
        custom.Regions.Add(new() { RegionId = "region-001", Mode = "static", Animations = ["Greet"], Reference = new() { Policy = "frame", Animation = "Greet", Frame = 0, Fingerprint = "ABCD" } });
        custom.Sequences.Add(new() { Kind = "end-pose", Animation = "Greet", Target = new() { Policy = "frame", Animation = "Greet", Frame = 0 } });
        var settings = new ProjectDiagnosticSettings { ActiveProfileId = "profile-001", Profiles = [custom], Suppressions = [new() { RuleId = "spatial.halo", Animation = "Greet" }] };
        Assert.True(doc.SetDiagnosticSettings(history, settings, "Diagnostic profile")); Assert.True(history.IsDirty);
        var resolved = DiagnosticCatalog.Resolve(doc.DiagnosticSettings, "profile-001"); Assert.Equal(2, resolved.Setting("temporal.position-jitter", "threshold")); // copied from "Mostly static"
        history.Undo(); Assert.Null(doc.DiagnosticSettings); history.Redo(); Assert.NotNull(doc.DiagnosticSettings);
        string saved = Path.Combine(root, "saved"); doc.Save(saved); var reopened = ProjectDocument.Open(saved);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(doc.DiagnosticSettings), System.Text.Json.JsonSerializer.Serialize(reopened.DiagnosticSettings));
        string acs = Path.Combine(root, "profile.acs"); AcsCompiler.Compile(reopened, acs);
        var bytes = File.ReadAllBytes(acs); Assert.DoesNotContain("VecernicekMarkerProfile", Encoding.UTF8.GetString(bytes)); Assert.DoesNotContain("VecernicekMarkerProfile", Encoding.Unicode.GetString(bytes));
        Assert.True(CompilationComparison.Compare(reopened, acs).Equal);
        // Invalid data is refused before history; a project without diagnostics is unchanged when saved.
        var bad = DiagnosticCatalog.Copy(settings); bad.Profiles[0].Rules[0].RuleId = "no.such.rule";
        Assert.ThrowsAny<Exception>(() => reopened.SetDiagnosticSettings(new ProjectEditHistory(reopened.Model), bad, "bad"));
        var builtIn = DiagnosticCatalog.Copy(settings); builtIn.Profiles[0].Id = DiagnosticCatalog.General;
        Assert.ThrowsAny<Exception>(() => reopened.SetDiagnosticSettings(new ProjectEditHistory(reopened.Model), builtIn, "bad"));
        var (plain, _) = Project(Face()); string plainDir = Path.Combine(root, "plain"); plain.Save(plainDir);
        Assert.DoesNotContain("diagnostics", File.ReadAllText(Path.Combine(plainDir, ProjectStore.ManifestName)));
    }

    // ------------------------------------------------------------------------------------------ repairs
    [Fact] public void RepairSuggestionsAffectOnlyTheMaskAndNeverThePalette()
    {
        var face = Face(); face[13, 9] = '3'; face[13, 10] = '6'; face[11, 10] = '.'; var (doc, history) = Project(face, face);
        var issues = Run(doc, only: Only("color.contour-contamination", "spatial.transparent-holes")).Issues;
        var contour = issues.Single(i => i.RuleId == "color.contour-contamination"); var hole = issues.Single(i => i.RuleId == "spatial.transparent-holes");
        var renderer = new ProjectCanvasRenderer(doc); var before = renderer.Render(0, 0).Raster;
        var (dominant, _) = DiagnosticRepair.Propose(renderer, contour, 0, RepairMethod.DominantNeighbor);
        Assert.Equal(1, dominant!.Result.IndexAt(P(9, 13))); Assert.Equal(1, dominant.Result.IndexAt(P(10, 13))); Assert.Equal(2, dominant.ChangedPixels);
        for (int p = 0; p < W * H; p++) if (p != P(9, 13) && p != P(10, 13)) Assert.Equal(before.IndexAt(p), dominant.Result.IndexAt(p));
        var (median, detail) = DiagnosticRepair.Propose(renderer, contour, 0, RepairMethod.MedianNeighbor); Assert.Equal(1, median!.Result.IndexAt(P(9, 13))); Assert.Contains("index 1", detail);
        var (fill, _) = DiagnosticRepair.Propose(renderer, hole, 0, RepairMethod.FillHole); Assert.Equal(2, fill!.Result.IndexAt(P(10, 11)));
        var (selected, _) = DiagnosticRepair.Propose(renderer, contour, 0, RepairMethod.SelectedIndex, 7); Assert.Equal(7, selected!.Result.IndexAt(P(9, 13)));
        var (removed, _) = DiagnosticRepair.Propose(renderer, contour, 0, RepairMethod.Remove); Assert.False(removed!.Result.IsOpaque(P(9, 13)));
        Assert.Null(DiagnosticRepair.Propose(renderer, contour, 0, RepairMethod.ReplaceFromReference).Proposal); // no reference given
        // Both findings of frame 0 and the contour of frame 1 (grouped) in one plan: one Undo step; unrelated frames unchanged.
        var plan = new List<RepairProposal> { DiagnosticRepair.ProposeFrame(renderer, [contour, hole], 0, RepairMethod.NearestNeighbor).Proposal! };
        foreach (int f in DiagnosticRepair.Frames(contour).Where(f => f != 0)) plan.Add(DiagnosticRepair.ProposeFrame(renderer, [contour, hole], f, RepairMethod.NearestNeighbor).Proposal!);
        doc.ApplyCanvasEdit(history, ProjectRegionRepair.Plan(plan), "Repair findings"); Assert.Equal(Palette, doc.Model.Metadata.Palette);
        Assert.Empty(Run(doc, only: Only("color.contour-contamination", "spatial.transparent-holes")).Issues);
        history.Undo(); Assert.Equal(2, Run(doc, only: Only("color.contour-contamination", "spatial.transparent-holes")).Issues.Count);
    }
}
