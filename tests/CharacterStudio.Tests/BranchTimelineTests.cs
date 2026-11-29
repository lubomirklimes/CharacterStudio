using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

public class BranchTimelineTests
{
    sealed class FixedRandom(int value) : IRandomSource
    {
        public int Calls;
        public int NextPercent() { Calls++; return value; }
    }
    static BranchFrame F(int ms = 10, int exit = -1, params WeightedBranch[] branches) => new(ms, exit, branches);
    [Theory]
    [InlineData(-2)] [InlineData(-1)] [InlineData(0)]
    public void NormalPlaybackDoesNotInterpretKnownExitFields(int exit)
    {
        var t = new BranchTimeline([F(10, exit), F(0, -2)]);
        t.Play(0); Assert.Equal(1, Assert.Single(t.Update(10)).FrameIndex);
        Assert.Equal(BranchTermination.Completed, t.Termination);
    }
    [Theory]
    [InlineData(-1, false)] [InlineData(-2, true)]
    public void ExitPathDistinguishesStopFromContinuation(int exit, bool continues)
    {
        var t = new BranchTimeline([F(10, 1), F(0, exit), F(10)]);
        t.Play(0); t.RequestExit(); var entries = t.Update(10);
        Assert.Equal(continues ? new[] { 1, 2 } : new[] { 1 }, entries.Select(e => e.FrameIndex));
        Assert.Equal(continues ? BranchTermination.None : BranchTermination.Completed, t.Termination);
        t.Update(20); Assert.Equal(BranchTermination.Completed, t.Termination);
    }
    [Theory]
    // Phase 8 (7C N4 "branches during exit playback", 7D A2): -2 on an exit path samples the branches with the ordinary rule, backward
    // and onto the same frame included (formerly only a first, certain, forward branch was followed without a draw).
    [InlineData(100, 3, 3)] [InlineData(99, 3, 3)] [InlineData(100, 0, 0)] [InlineData(100, 1, 1)]
    public void ContinuingExitSamplesBranchesInAnyDirection(int percent, int target, int expected)
    {
        var rng = new FixedRandom(0);
        var t = new BranchTimeline([F(10, 1), F(10, -2, new WeightedBranch(target, percent)), F(10), F(10)], () => rng);
        t.Play(0); t.RequestExit(); t.Update(20);
        Assert.Equal(expected, t.FrameIndex); Assert.Equal(1, rng.Calls);
    }
    [Fact] public void ExitContinuationWalksEveryRecordCumulatively()
    {
        var t = new BranchTimeline([F(10, 1), F(10, -2, new WeightedBranch(0, 0), new WeightedBranch(3, 100)), F(), F()]);
        t.Play(0); t.RequestExit(); t.Update(20); Assert.Equal(3, t.FrameIndex);
    }
    [Fact] public void ContinuingExitCanPauseAndCancelWithoutTraversingFurther()
    {
        var t = new BranchTimeline([F(10, 1), F(10, -2), F()]);
        t.Play(0); t.RequestExit(); t.Pause(10); Assert.Empty(t.Update(100)); Assert.Equal(1, t.FrameIndex);
        t.Play(100); Assert.Empty(t.Update(109)); t.Cancel(); Assert.Empty(t.Update(1000));
        Assert.Equal(BranchTermination.Cancelled, t.Termination);
    }
    [Fact] public void ExitEdgeLoopRemainsBounded()
    {
        var timed = new BranchTimeline([F(1, 0)], maxTransitionsPerUpdate: 8);
        timed.Play(0); timed.RequestExit(); timed.Update(100);
        Assert.Equal(BranchTermination.TransitionLimit, timed.Termination);
    }
    [Fact] public void AbsoluteDeadlinesCatchUpWithoutDriftAndRetainFinalDuration()
    {
        var t = new BranchTimeline([F(10), F(20), F(30)]);
        Assert.Single(t.Play(100)); Assert.Empty(t.Update(109));
        Assert.Equal(new[] { new FrameEntry(1, 10, "sequential"), new FrameEntry(2, 30, "sequential") }, t.Update(155));
        Assert.Equal(PlaybackState.Playing, t.State); t.Update(160);
        Assert.Equal(BranchTermination.Completed, t.Termination); Assert.Equal(60, t.ElapsedMs);
    }
    [Theory]
    [InlineData(0, 1)] [InlineData(19, 1)] [InlineData(20, 2)] [InlineData(49, 2)] [InlineData(50, 3)] [InlineData(59, 3)] [InlineData(60, 1)] [InlineData(99, 1)]
    public void CumulativeWeightsHaveExactBoundariesAndSequentialRemainder(int sample, int target)
    {
        var rng = new FixedRandom(sample);
        var t = new BranchTimeline([F(10, -1, new WeightedBranch(1, 20), new WeightedBranch(2, 30), new WeightedBranch(3, 10)), F(100), F(100), F(100)], () => rng);
        t.Play(0); Assert.Single(t.Update(10)); Assert.Equal(target, t.FrameIndex); Assert.Equal(1, rng.Calls);
    }
    [Fact] public void ZeroProbabilityNeverBranchesButConsumesOneSample()
    {
        // Phase 8 (7C N4, 7D A1): no first-weight gate; a frame with records draws once even when every record is 0 %.
        var rng = new FixedRandom(0); var t = new BranchTimeline([F(10, -1, new WeightedBranch(0, 0)), F()], () => rng);
        t.Play(0); t.Update(10); Assert.Equal(1, t.FrameIndex); Assert.Equal(1, rng.Calls);
    }
    [Fact] public void PauseResumeAndRepeatedUpdatesDoNotConsumeExtraSamples()
    {
        var rng = new FixedRandom(90); var t = new BranchTimeline([F(10, -1, new WeightedBranch(0, 50)), F(20)], () => rng);
        t.Play(100); t.Pause(105); t.Update(5000); t.Play(5000); t.Update(5004); Assert.Equal(0, rng.Calls);
        t.Update(5005); t.Update(5005); Assert.Equal(1, rng.Calls); Assert.Equal(10, t.FrameStartMs);
    }
    [Fact] public void ExitLeavesFromTheShownFrameAndOverridesProbability()
    {
        // Phase 8 (7C N5, 7D A14): a requested exit leaves from the frame shown at the next deadline, like a stopped request. Exit -1 there
        // ends the path at once (formerly the diagnostic kept playing normally until a frame with an exit target).
        var rng = new FixedRandom(0);
        var ends = new BranchTimeline([F(10, -1, new WeightedBranch(1, 100)), F(10, 3, new WeightedBranch(0, 100)), F(), F()], () => rng);
        ends.Play(0); ends.RequestExit(); Assert.Empty(ends.Update(20)); Assert.Equal(BranchTermination.Completed, ends.Termination); Assert.Equal(0, rng.Calls);
        // An exit target overrides the frame's branches (no draw).
        var t = new BranchTimeline([F(10, -1, new WeightedBranch(1, 100)), F(10, 3, new WeightedBranch(0, 100)), F(), F()], () => rng);
        t.Play(0); t.Update(10); t.RequestExit(); var entries = t.Update(20);
        Assert.Equal(new[] { 3 }, entries.Select(e => e.FrameIndex)); Assert.Equal("exit", entries[0].Cause); Assert.Equal(1, rng.Calls);
        t.Update(30); Assert.Equal(BranchTermination.Completed, t.Termination);
    }
    [Fact] public void ZeroDurationControlFramesExecuteWithoutArtificialMillisecondFloor()
    {
        var t = new BranchTimeline([F(0), F(0), F(10), F(0)]);
        Assert.Equal(new[] { 0, 1, 2 }, t.Play(50).Select(e => e.FrameIndex));
        Assert.All(t.Update(60), e => Assert.Equal(10, e.DeadlineMs)); Assert.Equal(BranchTermination.Completed, t.Termination);
    }
    [Fact] public void ZeroDurationCycleStopsAtPerUpdateLimit()
    {
        var t = new BranchTimeline([F(0, -1, new WeightedBranch(0, 100))], maxTransitionsPerUpdate: 8);
        Assert.Equal(9, t.Play(0).Count); Assert.Equal(BranchTermination.TransitionLimit, t.Termination);
    }
    [Fact] public void PositiveDurationCycleStopsAtTotalLimitEvenWithSmallUpdates()
    {
        var t = new BranchTimeline([F(1, -1, new WeightedBranch(0, 100))], maxTotalTransitions: 3);
        t.Play(0); for (int i = 1; i <= 4; i++) t.Update(i);
        Assert.Equal(BranchTermination.TotalLimit, t.Termination);
    }
    [Fact] public void CancellationNeverExecutesAnExitOrAdditionalBranch()
    {
        var rng = new FixedRandom(0); var t = new BranchTimeline([F(10, 1, new WeightedBranch(0, 100)), F()], () => rng);
        t.Play(0); t.Cancel(); Assert.Empty(t.Update(100)); Assert.Equal(0, rng.Calls);
        Assert.Equal(BranchTermination.Cancelled, t.Termination); Assert.Equal(0, t.FrameIndex);
    }
    [Fact] public void SameSeedReplayAndCatchUpProduceIdenticalTracesAndOtherSeedsHaveCoverage()
    {
        int[] Trace(int seed, bool coarse)
        {
            var t = new BranchTimeline([F(1, -1, new WeightedBranch(0, 50)), F(1, -1, new WeightedBranch(0, 100))], () => new AgentRandom(seed));
            int[] Run() { var entries = t.Play(0).ToList(); for (int n = coarse ? 100 : 1; n <= 100; n += coarse ? 100 : 1) entries.AddRange(t.Update(n)); return entries.Select(e => e.FrameIndex).ToArray(); }
            var first = Run(); t.Cancel(); Assert.Equal(first, Run()); return first;
        }
        Assert.Equal(Trace(7, false), Trace(7, true));
        Assert.True(Enumerable.Range(1, 10).Select(s => string.Join(',', Trace(s, true))).Distinct().Count() > 1);
    }
    [Fact] public void ModelIsDetachedFromMutableInput()
    {
        var b = new[] { new WeightedBranch(0, 100) }; var input = new[] { F(10, -1, b), F() };
        var t = new BranchTimeline(input); b[0] = new(1, 100); input[0] = F(); t.Play(0); t.Update(10); Assert.Equal(0, t.FrameIndex);
    }
    [Fact] public void EmptyAnimationEndsWithoutFrameEvents()
    { var t = new BranchTimeline([]); Assert.Empty(t.Play(0)); Assert.Equal(BranchTermination.Completed, t.Termination); }
    // Phase 8 (7C N4/N5, 7D A3/A4): out-of-range targets, records above 100 %, sums above 100 % and exit values below -2 are accepted.
    // An out-of-range branch keeps its interval and continues sequentially; < -2 ends an exit path like -1.
    [Theory]
    [InlineData(-1, 10)] [InlineData(2, 100)] [InlineData(0, 101)]
    public void OutOfRangeTargetsAndLargeProbabilitiesAreAcceptedAndContinueSequentially(int target, int percent)
    {
        var rng = new FixedRandom(5);
        var t = new BranchTimeline([F(10, -1, new WeightedBranch(target, percent)), F(10)], () => rng);
        t.Play(0); t.Update(10); Assert.Equal(target == 0 ? 0 : 1, t.FrameIndex); Assert.Equal(1, rng.Calls);
    }
    [Fact] public void NegativeProbabilityAndDurationAreRejected()
    {
        Assert.Throws<ArgumentException>(() => new BranchTimeline([F(10, -1, new WeightedBranch(0, -1))]));
        Assert.Throws<ArgumentException>(() => new BranchTimeline([F(-1)]));
    }
    [Fact] public void ExcessTotalWeightIsWalkedAndExitsBelowMinusTwoEndThePath()
    {
        var rng = new FixedRandom(70); // 60 % → frame 0; the second record gets only the remaining 40 % → frame 1 for sample 70
        var excess = new BranchTimeline([F(10, -1, new WeightedBranch(0, 60), new WeightedBranch(1, 70)), F(10)], () => rng);
        excess.Play(0); excess.Update(10); Assert.Equal(1, excess.FrameIndex);
        var normal = new BranchTimeline([F(10, -3)]); normal.Play(0); normal.Update(10);
        Assert.Equal(BranchTermination.Completed, normal.Termination);
        var exit = new BranchTimeline([F(10, 1), F(10, -3), F(10)]); exit.Play(0); exit.RequestExit(); exit.Update(20);
        Assert.Equal(BranchTermination.Completed, exit.Termination); Assert.Equal(1, exit.FrameIndex);
    }
    [Fact] public void NonfiniteClockIsRejectedAndBackwardsClockDoesNotReversePlayback()
    {
        var t = new BranchTimeline([F(), F(30)]); Assert.Throws<ArgumentOutOfRangeException>(() => t.Play(double.NaN));
        t.Play(0); t.Update(15); t.Update(5); Assert.Equal(15, t.ElapsedMs); Assert.Equal(1, t.FrameIndex);
    }
    static byte[] Fixture(uint packed, short exit = -1)
    {
        using var s = new MemoryStream(); using var w = new BinaryWriter(s);
        w.Write(ReaderTests.Minimal());
        void Name(string v) { w.Write((uint)v.Length); w.Write(System.Text.Encoding.Unicode.GetBytes(v)); w.Write((ushort)0); }
        uint index = (uint)s.Position; w.Write(1u); Name("A"); long locator = s.Position; w.Write(0u); w.Write(0u);
        uint body = (uint)s.Position; Name("A"); w.Write((byte)1); w.Write(0u); w.Write((ushort)2);
        for (int i = 0; i < 2; i++)
        {
            w.Write((ushort)0); w.Write((short)-1); w.Write((ushort)1); w.Write(i == 0 ? exit : (short)-1);
            w.Write((byte)(i == 0 ? 1 : 0)); if (i == 0) w.Write(packed); w.Write((byte)0);
        }
        uint end = (uint)s.Position; s.Position = locator; w.Write(body); w.Write(end - body);
        s.Position = 12; w.Write(index); w.Write(body - index); return s.ToArray();
    }
    [Fact] public void SyntheticAcsRetainsPackedBytesAndExitThenExecutesDiagnostic()
    {
        var a = Assert.Single(AcsReader.Read(Fixture((100u << 16) | 0, 1)).Animations);
        Assert.Equal(100u << 16, a.Frames[0].Branches[0]); Assert.Equal(1, a.Frames[0].ExitFrame);
        var t = AcsBranchPlayback.Create(a); t.Play(0); t.Update(10); Assert.Equal(0, t.FrameIndex);
        t.RequestExit(); t.Update(20); Assert.Equal(1, t.FrameIndex);
    }
    [Fact] public void SignedMinusTwoExitSurvivesBinaryParsingSeparatelyFromSound()
    {
        var a = Assert.Single(AcsReader.Read(Fixture(0, -2)).Animations);
        Assert.Equal(-2, a.Frames[0].ExitFrame); Assert.Equal(-1, a.Frames[0].Sound);
        var t = AcsBranchPlayback.Create(a); t.Play(0); t.Update(20);
        Assert.Equal(BranchTermination.Completed, t.Termination);
    }
    [CorpusFact] public void GenieAndMerlinExitEdgesReachTerminalEmptyControlFrame()
    {
        string root = Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        foreach (string file in new[] { "Genie.acs", "Merlin.acs" })
        {
            var a = AcsReader.ReadFile(Path.Combine(root, "Best", file)).Animations.Single(a => a.Name == "Greet");
            Assert.Equal(14, a.Frames[0].ExitFrame); Assert.Equal(0, a.Frames[1].ExitFrame);
            Assert.Equal(-2, a.Frames[14].ExitFrame); Assert.Empty(a.Frames[14].Layers); Assert.Equal(0, a.Frames[14].DurationTicks);
            var t = AcsBranchPlayback.Create(a, 17); var entries = t.Play(0).Concat(t.Update(100)).ToList();
            t.RequestExit(); entries.AddRange(t.Update(1000));
            // Source edges 1 -> 0 -> 14, then -2 falls past the physical end.
            Assert.Equal(new[] { 0, 1, 0, 14 }, entries.Select(e => e.FrameIndex));
            Assert.Equal(BranchTermination.Completed, t.Termination);
        }
    }
    [CorpusFact] public void SantaInteriorMinusTwoContinuesThroughVisibleReturnFrames()
    {
        string root = Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        var a = AcsReader.ReadFile(Path.Combine(root, "Characters", "Santa.acs")).Animations.Single(a => a.Name == "Greet");
        Assert.Equal(-2, a.Frames[1].ExitFrame); Assert.Single(a.Frames[1].Layers);
        Assert.Equal(1, a.Frames[26].ExitFrame); Assert.Equal(27u, a.Frames[9].Branches[0] & 65535);
        Assert.Equal(100u, a.Frames[9].Branches[0] >> 16);
        var t = AcsBranchPlayback.Create(a); var entries = t.Play(0).Concat(t.Update(100)).ToList();
        t.RequestExit(); entries.AddRange(t.Update(5000));
        // Normal 0 -> 10..26; explicit edge 26 -> 1; -2 continues 1..9;
        // the 100 % branch of frame 9 (sampled like any branch since phase 8, 7D A2) skips to terminal control frame 27.
        Assert.Equal(new[] { 0 }.Concat(Enumerable.Range(10, 17)).Concat(Enumerable.Range(1, 9)).Append(27), entries.Select(e => e.FrameIndex));
        Assert.Equal("exit-branch", entries.Last().Cause);
        Assert.Equal(BranchTermination.Completed, t.Termination);
    }
    [Fact] public void SyntheticInvalidReferencesRemainRawAndExecuteNatively()
    {
        var a = Assert.Single(AcsReader.Read(Fixture((101u << 16) | 99)).Animations);
        // Phase 8: invalid references stay raw and execute like Microsoft Agent 6.1 (target 99 out of range → sequential, 7D A4); a named
        // return no longer refuses the single-animation diagnostic (the return belongs to the next request).
        Assert.Equal((101u << 16) | 99, a.Frames[0].Branches[0]);
        var played = AcsBranchPlayback.Create(a); played.Play(0); played.Update(100); Assert.Equal(BranchTermination.Completed, played.Termination);
        _ = AcsBranchPlayback.Create(a with { ReturnType = 0, ReturnName = "Return" });
        Assert.Throws<NotSupportedException>(() => AcsBranchPlayback.Create(a with { ReturnType = 7 }));
    }
    [CorpusFact] public void RealNamedAnimationsHaveRepeatableBoundedTraces()
    {
        string root = Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        foreach (string file in new[] { "Genie.acs", "Merlin.acs" })
        {
            var c = AcsReader.ReadFile(Path.Combine(root, "Best", file));
            foreach (string name in new[] { "Greet", "Alert", "Blink" })
            {
                var a = c.Animations.Single(a => a.Name == name);
                FrameEntry[] Run()
                {
                    var t = AcsBranchPlayback.Create(a, 17); var entries = t.Play(0).Concat(t.Update(100)).ToList();
                    t.RequestExit(); entries.AddRange(t.Update(30_000));
                    Assert.Equal(BranchTermination.Completed, t.Termination);
                    Assert.All(entries, e => Assert.InRange(e.FrameIndex, 0, a.Frames.Length - 1)); return entries.ToArray();
                }
                Assert.Equal(Run(), Run()); // Self-consistency, deliberately not an independent runtime oracle.
            }
        }
    }
}
