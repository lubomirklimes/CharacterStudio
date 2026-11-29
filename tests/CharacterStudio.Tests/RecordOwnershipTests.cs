using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;
using CharacterStudio.Tests.Baseline;
using Xunit;

namespace CharacterStudio.Tests;

/// <summary>3B-1 (DI-MUTABLE-RECORDS): mutable arrays reachable from the public inspection model cannot silently change a document's
/// decoding or a runtime snapshot, and the project adapter neither shares arrays with the editable model nor follows later edits.</summary>
public sealed class RecordOwnershipTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-ownership-" + Guid.NewGuid().ToString("N"));
    public RecordOwnershipTests() => Directory.CreateDirectory(root);
    public void Dispose() => Directory.Delete(root, true);

    [Fact] public void ChangingTheInspectionModelDoesNotChangeTheDocumentsDecoding()
    {
        var document = AcsDocument.Open(SyntheticAcs.Character(), "synthetic");
        byte[] image = document.DecodeImage(0).ToArray(), indices = document.DecodeImageIndices(1).Visible, sound = document.ReadSound(0).ToArray();
        byte[] frame = document.DecodeAnimation(0).Frames[0].ToArray();
        // A careless consumer writes into the model's arrays: other colors, another key, image 0 pointing at image 2's (undecodable) record.
        var c = document.Character;
        for (int i = 0; i < c.Palette.Length; i++) c.Palette[i] = 0x00123456;
        c.Images[0] = c.Images[2]; c.Images[1] = new Asset(new Locator(0, 10), 0); c.Sounds[0] = c.Sounds[1];
        Assert.Equal(image, document.DecodeImage(0).ToArray());
        Assert.Equal(indices, document.DecodeImageIndices(1).Visible);
        Assert.Equal(sound, document.ReadSound(0).ToArray());
        Assert.Equal(frame, document.DecodeAnimation(0).Frames[0].ToArray());
    }

    [Fact] public void RuntimeSnapshotsDoNotFollowLaterChangesToTheRecords()
    {
        var c = AcsReader.Read(SyntheticAcs.Character());
        int branchy = Array.FindIndex(c.Animations, a => a.Name == "Branchy");
        string Trace(AnimationScheduler s) { s.Request("Branchy", 0); s.Update(500); return string.Join(",", s.DrainEvents().Select(e => $"{e.Kind}{e.FrameIndex}")); }
        string Walk(BranchTimeline t) => string.Join(",", t.Play(0).Concat(t.Update(1000)).Select(e => e.FrameIndex));
        var scheduler = AcsScheduler.Create(c); var timeline = AcsBranchPlayback.Create(c.Animations[branchy]);
        string expected = Trace(AcsScheduler.Create(c)), expectedWalk = Walk(AcsBranchPlayback.Create(c.Animations[branchy]));
        var frames = c.Animations[branchy].Frames;
        frames[0].Branches[0] = 0x00640003; frames[1].Branches[0] = 0; c.Animations[branchy] = c.Animations[branchy] with { Frames = [] };
        Assert.Equal(expected, Trace(scheduler));
        Assert.Equal(expectedWalk, Walk(timeline));
        var catalog = new StateCatalog(c.States, c.Animations.Select(a => a.Name));
        string speaking = c.States.Keys.First(k => k.Equals("SPEAKING", StringComparison.OrdinalIgnoreCase));
        string before = catalog.Select(speaking).AnimationName!; c.States[speaking][1] = "Hold"; c.States[speaking][2] = "Hold";
        Assert.Equal(before, catalog.Select(speaking).AnimationName);
    }

    [Fact] public void ProjectPlaybackCharacterIsADetachedSnapshot()
    {
        string acs = Path.Combine(root, "a.acs"), dir = Path.Combine(root, "p"); File.WriteAllBytes(acs, SyntheticAcs.Character(clean: true));
        ProjectStore.Decompile(acs, dir); var project = ProjectDocument.Open(dir); var history = new ProjectEditHistory(project.Model);
        int branchy = project.Model.Animations.FindIndex(a => a.Name == "Branchy"), rest = project.Model.Animations.FindIndex(a => a.Name == "Rest");
        var snapshot = project.ToPlaybackCharacter();
        // Writing into the snapshot's arrays leaves the editable model unchanged.
        snapshot.Palette[1] = 0; snapshot.Animations[branchy].Frames[0].Branches[0] = 0; snapshot.Animations[rest].Frames[0].MouthOverlayBytes[0] = 99;
        Assert.NotEqual(0u, project.Model.Metadata.Palette[1]); Assert.NotEqual(0u, project.Model.Animations[branchy].Frames[0].Branches[0]);
        Assert.NotEqual(99, project.Model.Animations[rest].Frames[0].MouthRecords[0]);
        // Editing the project afterwards leaves an existing snapshot unchanged (a refresh creates a new one).
        var fresh = project.ToPlaybackCharacter(); ushort ticks = fresh.Animations[branchy].Frames[0].DurationTicks;
        history.SetDuration(branchy, 0, (ushort)(ticks + 7));
        Assert.Equal(ticks, fresh.Animations[branchy].Frames[0].DurationTicks);
        Assert.Equal(ticks + 7, project.ToPlaybackCharacter().Animations[branchy].Frames[0].DurationTicks);
    }

    [Fact] public void BitmapsCopyOnConstructionAndExportAndExposeOnlyReadOnlyViews()
    {
        byte[] source = [1, 2, 3, 4]; var bitmap = new RgbaBitmap(1, 1, source); source[0] = 9;
        Assert.Equal(1, bitmap.Pixels[0]);
        byte[] copy = bitmap.ToArray(); copy[0] = 7; Assert.Equal(1, bitmap.Pixels[0]);
        var target = new byte[4]; bitmap.CopyTo(target); target[0] = 5; Assert.Equal(1, bitmap.Pixels[0]);
        Assert.Throws<ArgumentException>(() => RgbaBitmap.Adopt(2, 1, new byte[4]));
    }
}
