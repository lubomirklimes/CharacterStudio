using System.Security.Cryptography;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;
using CharacterStudio.Tests.Baseline;
using Xunit;

namespace CharacterStudio.Tests;

/// <summary>
/// AR-F6: the behavioral differences between existing preview paths that the refactoring deliberately preserved (one runtime behavior
/// policy is deferred to the correctness phase; see docs/architecture/DeferredIssues.md). Each test pins today's behavior of every caller.
/// </summary>
public sealed class PreviewDivergenceTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-divergence-" + Guid.NewGuid().ToString("N"));
    public PreviewDivergenceTests() => Directory.CreateDirectory(root);
    public void Dispose() => Directory.Delete(root, true);
    static string H(RgbaBitmap b) => Convert.ToHexString(SHA256.HashData(b.ToArray()));

    (AcsDocument Acs, ProjectDocument Project) Open()
    {
        string acs = Path.Combine(root, "Baseline.acs"), project = Path.Combine(root, "project");
        File.WriteAllBytes(acs, SyntheticAcs.Character());
        ProjectStore.Decompile(acs, project);
        return (AcsDocument.Open(acs), ProjectDocument.Open(project));
    }

    [Fact]
    public void AcsAndProjectCompositionGiveTheSamePixelsButKeepTheirOwnWarningsAndLimits()
    {
        var (acs, project) = Open();
        for (int a = 0; a < acs.Character.Animations.Length; a++)
        {
            var x = acs.DecodeAnimation(a); var p = project.DecodeAnimation(a);
            Assert.Equal(x.Frames.Select(H), p.Frames.Select(H));
            Assert.Equal(x.DurationsMs, p.DurationsMs);
        }
        // DI-COMPOSE-WARNINGS: the ACS path reports which rules are not executed; the project path reports project validation warnings.
        int layers = Array.FindIndex(acs.Character.Animations, a => a.Name == "Layers");
        Assert.Contains(acs.DecodeAnimation(layers).Warnings, w => w.StartsWith("Image 2 cannot be decoded"));
        Assert.DoesNotContain(project.DecodeAnimation(layers).Warnings, w => w.StartsWith("Image 2 cannot be decoded"));
        // DI-COMPOSE-LIMITS: the ACS path honours DecodeLimits; the project path keeps its fixed 128 MiB preview budgets.
        var tight = AcsDocument.Open(Path.Combine(root, "Baseline.acs"), new DecodeLimits(MaxAnimationBytes: 3 * 24 * 20 * 4));
        Assert.Equal("animation-limit", Assert.Throws<AcsFormatException>(() => tight.DecodeAnimation(layers)).Code);
        Assert.Equal(6, project.DecodeAnimation(layers).Frames.Count);
    }

    /// <summary>3B-3: every mouth path draws exactly when the one rule (<see cref="MouthEligibility.Check"/>) says it can; only the
    /// presentation of a refusal differs.</summary>
    [Fact]
    public void AllMouthPathsDrawExactlyWhenTheSharedRuleAllowsIt()
    {
        var (acs, project) = Open(); var acsCanvas = new AcsCanvasRenderer(acs); int checkedShapes = 0;
        bool Draws(Action a) { try { a(); return true; } catch (NotSupportedException) { return false; } }
        for (int a = 0; a < acs.Character.Animations.Length; a++)
            for (int f = 0; f < acs.Character.Animations[a].Frames.Length; f++)
            {
                var frame = acs.Character.Animations[a].Frames[f];
                var records = MouthOverlayRecords.Read(frame.MouthOverlayBytes);
                foreach (var shape in Enum.GetValues<MouthShape>())
                {
                    bool rule = MouthEligibility.Check(records, shape, frame.Layers.Length).CanDraw; checkedShapes++;
                    Assert.Equal(rule, Draws(() => acs.DecodeMouthFrame(a, f, shape)));
                    Assert.Equal(rule, Draws(() => project.DecodeMouthFrame(a, f, shape)));
                    Assert.Equal(rule, Draws(() => acsCanvas.RenderMouth(a, f, shape, false)));
                }
            }
        Assert.True(checkedShapes > 100);
        // Facts of the rule on frame 3 of Rest (duplicate Closed, reserved flags on Wide1/Wide3/Wide4).
        int rest = Array.FindIndex(acs.Character.Animations, x => x.Name == "Rest");
        var odd = MouthOverlayRecords.Read(acs.Character.Animations[rest].Frames[2].MouthOverlayBytes);
        Assert.Equal(2, MouthEligibility.Check(odd, MouthShape.Closed, 1).Matches);
        Assert.True(MouthEligibility.Check(odd, MouthShape.Wide1, 1).ReservedFlags);
        Assert.Equal(0, MouthEligibility.Check(odd, MouthShape.Narrow, 1).Matches);
        Assert.False(MouthEligibility.Check(odd, MouthShape.Wide2, 0).CanDraw); // no layers
        Assert.False(MouthEligibility.Check([], (MouthShape)9, 1).ShapeDefined);
    }

    [Fact]
    public async Task HoldFramesRepeatThePreviousImageInPreviewsAndAreBlankInRequestPlayback()
    {
        var (acs, _) = Open();
        int hold = Array.FindIndex(acs.Character.Animations, a => a.Name == "Hold");
        var composed = acs.DecodeAnimation(hold);
        // DI-HOLD-FRAMES: previews (sequential and branch diagnostic) show the previous composed frame for an image-less frame ...
        Assert.Same(composed.Frames[1], composed.Frames[2]);
        // ... while request playback presents nothing for a positive-duration image-less frame.
        var source = new AcsCharacterSource(acs);
        using var audio = new AgentAudio(() => throw new InvalidOperationException(), false, () => source.Character);
        var agent = Agent.Rgba(source, audio);
        Assert.True(await agent.PrepareFramesAsync([hold], () => true, CancellationToken.None));
        Assert.True(agent.TryPresent(new AnimationEvent(0, 1, "frame", hold, 2), out var shown));
        Assert.Null(shown);
        Assert.True(agent.TryPresent(new AnimationEvent(0, 1, "frame", hold, 1), out shown));
        Assert.Equal(H(composed.Frames[1]), H(shown!));
    }

    [Fact]
    public void BranchEligibilityIsTheSameWhenTheFirstWeightIsZero()
    {
        // DI-BRANCH-FIRST-ZERO, resolved in phase 3B-4: frame 0 has branches (target 3, 0 %) and (target 2, 100 %).
        // Before: the branch/exit diagnostic sampled when ANY weight was positive and always jumped to frame 2 (visited 0, 2, 3).
        // Phase 3B-4 made both follow one rule (then: the first-weight gate, frames in order). Phase 8 replaced the gate by the verified
        // Microsoft Agent 6.1 rule (7C N4, 7D A1): no gate, the draw passes the 0 % record → both jump to frame 2, still identically.
        BranchFrame[] frames = [new(10, -1, [new(3, 0), new(2, 100)]), new(10, -1, []), new(10, -1, []), new(10, -1, [])];
        var timeline = new BranchTimeline(frames);
        var visited = timeline.Play(0).Concat(Enumerable.Range(1, 100).SelectMany(t => timeline.Update(t))).Select(e => e.FrameIndex).ToArray();
        Assert.Equal([0, 2, 3], visited);
        var scheduler = new AnimationScheduler([new PlaybackAnimation("A", 2, "", frames)]);
        scheduler.Request("A", 0); scheduler.Update(100);
        Assert.Equal([0, 2, 3], scheduler.DrainEvents().Where(e => e.Kind == "frame").Select(e => e.FrameIndex));
    }

    [Fact]
    public void MouthPreviewPathsShareOneEligibilityRuleButKeepTheirMessages()
    {
        var (acs, project) = Open();
        int rest = Array.FindIndex(acs.Character.Animations, a => a.Name == "Rest");
        // Frame 2 of Rest has duplicate Closed records and reserved flags: every path refuses, each with its own wording.
        Assert.Equal("Missing, duplicate or excessive mouth shape records.", Assert.Throws<NotSupportedException>(() => acs.DecodeMouthFrame(rest, 2, MouthShape.Closed)).Message);
        Assert.Equal("Project mouth preview uses the same bounded color-key contract as ACS.", Assert.Throws<NotSupportedException>(() => project.DecodeMouthFrame(rest, 2, MouthShape.Closed)).Message);
        Assert.Equal("Frame 3 has duplicate or excessive mouth records.", Assert.Throws<NotSupportedException>(() => new AcsCanvasRenderer(acs).RenderMouth(rest, 2, MouthShape.Closed, false)).Message);
        // Wide1 on frame 2 sets the reserved unknown byte; Wide3 the region flag; Wide4 Replace Body 2.
        var records = MouthOverlayRecords.Read(acs.Character.Animations[rest].Frames[2].MouthOverlayBytes);
        Assert.All(records.Where(r => r.Type is 1 or 3 or 4), r => Assert.False(MouthEligibility.IsRenderable(r)));
        Assert.All(records.Where(r => r.Type == 0), r => Assert.True(MouthEligibility.IsRenderable(r)));
        // An image-less frame: the ACS path throws NotSupportedException before reading records, as before.
        Assert.Equal("Mouth preview needs a frame with at least one image layer.", Assert.Throws<NotSupportedException>(() => acs.DecodeMouthFrame(rest, 3, MouthShape.Closed)).Message);
    }
}
