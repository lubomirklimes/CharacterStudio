using System.Security.Cryptography;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;
using CharacterStudio.Tests.Baseline;
using Xunit;

namespace CharacterStudio.Tests;

/// <summary>Phase 4 (MEM-7): editable-project resources — the same lazy composition as the ACS path, resident blobs shared without copies,
/// and invalidation by content revision so no edit (pixels, palette, layers, mouth overlays, structure, Undo/Redo) can show stale frames.</summary>
public sealed class ProjectResourceTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-resources-" + Guid.NewGuid().ToString("N"));
    public ProjectResourceTests() => Directory.CreateDirectory(root);
    public void Dispose() => Directory.Delete(root, true);
    static string H(RgbaBitmap b) => Convert.ToHexString(SHA256.HashData(b.ToArray()))[..16];

    (AcsDocument Acs, ProjectCharacterSource Project) Open()
    {
        string acs = Path.Combine(root, "Baseline.acs"), project = Path.Combine(root, "project");
        File.WriteAllBytes(acs, SyntheticAcs.Character());
        ProjectStore.Decompile(acs, project);
        return (AcsDocument.Open(acs), new ProjectCharacterSource(ProjectDocument.Open(project), project));
    }
    static int Index(ICharacterSource s, string name) => Array.FindIndex(s.Character.Animations, a => a.Name == name);

    [Fact]
    public void ProjectFramesAreComposedLazilyWithTheSamePixelsAndWarningsAsItsBulkDecodeAndTheAcs()
    {
        var (acs, project) = Open(); using var resources = new CharacterResources(project);
        for (int a = 0; a < project.Character.Animations.Length; a++)
        {
            var bulk = project.DecodeAnimation(a); var lazy = resources.OpenAnimation(a);
            Assert.Equal(bulk.Frames.Select(H), lazy.Frames.Select(H));
            Assert.Equal(acs.DecodeAnimation(a).Frames.Select(H), lazy.Frames.Select(H));
            Assert.Equal(bulk.Warnings, lazy.Warnings); Assert.Equal(bulk.DurationsMs, lazy.DurationsMs);
        }
        int rest = Index(project, "Rest");
        foreach (var shape in Enum.GetValues<MouthShape>())
        {
            string Outcome(Func<RgbaBitmap> f) { try { return H(f()); } catch (NotSupportedException ex) { return ex.Message; } }
            for (int f = 0; f < 3; f++) Assert.Equal(Outcome(() => project.DecodeMouthFrame(rest, f, shape).Bitmap), Outcome(() => resources.ComposeMouthFrame(rest, f, shape)));
        }
        // Resident index blobs are shared, never copied into the image cache.
        var stats = resources.Statistics; Assert.Equal(0, stats.Images.Bytes); Assert.True(stats.ImageDecodes > 0);
        Assert.True(project.Content.ReadImage(0)!.IsShared);
    }

    [Fact]
    public void EveryKindOfEditPublishesANewRevisionAndNoStaleFrameIsShown()
    {
        var (_, project) = Open(); using var resources = new CharacterResources(project);
        var doc = project.Project; ProjectEditHistory history;
        int layers = Index(project, "Layers"), rest = Index(project, "Rest");
        string Frame(int a, int f) => H(resources.ComposeFrame(a, f));
        string Expected(int a, int f) => H(doc.DecodeAnimation(a).Frames[f]);
        string original = Frame(layers, 0); var g0 = resources.Generation;
        // Pixel edit (copy-on-write blob replacement).
        string imageId = doc.Model.Images[0].Id;
        doc.SetIndexedPixel(imageId, 1, 0, 4);
        Assert.Equal(original, Frame(layers, 0)); // not yet published: the editor refreshes after applying an edit
        project.RefreshCharacter();
        Assert.NotEqual(original, Frame(layers, 0)); Assert.Equal(Expected(layers, 0), Frame(layers, 0)); Assert.True(resources.Generation > g0);
        // Palette edit (edits outside a history start a new history session, as the editor does).
        history = new(doc.Model);
        string beforePalette = Frame(layers, 0);
        Assert.True(doc.SetPaletteColors(history, new Dictionary<int, uint> { [1] = 0x00123456 })); project.RefreshCharacter();
        Assert.NotEqual(beforePalette, Frame(layers, 0)); Assert.Equal(Expected(layers, 0), Frame(layers, 0));
        // Layer position change, then Undo and Redo.
        string beforeMove = Frame(layers, 0);
        Assert.True(ProjectLayerEditing.SetPlacement(doc.Model, history, layers, 0, 0, doc.Model.Animations[layers].Frames[0].Layers[0].ImageId, 7, 7)); project.RefreshCharacter();
        string moved = Frame(layers, 0); Assert.NotEqual(beforeMove, moved); Assert.Equal(Expected(layers, 0), moved);
        history.Undo(); project.RefreshCharacter(); Assert.Equal(beforeMove, Frame(layers, 0));
        history.Redo(); project.RefreshCharacter(); Assert.Equal(moved, Frame(layers, 0));
        // Mouth overlay edit.
        string beforeMouth = H(resources.ComposeMouthFrame(rest, 0, (MouthShape)0));
        doc.SetMouthOverlay(rest, 0, (MouthShape)0, doc.Model.Images[3].Id, 1, 1, false); project.RefreshCharacter();
        string afterMouth = H(resources.ComposeMouthFrame(rest, 0, (MouthShape)0));
        Assert.NotEqual(beforeMouth, afterMouth); Assert.Equal(H(doc.DecodeMouthFrame(rest, 0, (MouthShape)0).Bitmap), afterMouth);
        history = new(doc.Model);
        // Structural edit: frame deletion changes the lazily opened animation.
        var frames = doc.Model.Animations[layers].Frames; var removed = frames[1];
        Assert.True(history.ApplyMutation(layers, -1, "Delete frame", () => frames.RemoveAt(1), () => frames.Insert(1, removed), structureChanged: true));
        project.RefreshCharacter();
        var opened = resources.OpenAnimation(layers);
        Assert.Equal(doc.DecodeAnimation(layers).Frames.Select(H), opened.Frames.Select(H));
        // An animation opened before an edit keeps its own revision's pixels.
        var stale = resources.OpenAnimation(layers); string kept = H(stale.Frames[0]);
        doc.SetIndexedPixel(imageId, 2, 0, 3); project.RefreshCharacter();
        Assert.Equal(kept, H(stale.Frames[0])); Assert.Equal(Expected(layers, 0), Frame(layers, 0));
    }

    [Fact]
    public void EditsThatChangeNoImageKeepTheCachesAndPixelEditsDoNot()
    {
        var (_, project) = Open(); using var resources = new CharacterResources(project);
        var doc = project.Project; var history = new ProjectEditHistory(doc.Model); int layers = Index(project, "Layers");
        var before = resources.ComposeFrame(layers, 0); long g = resources.Generation;
        // A duration edit publishes a new revision that draws every image identically: same generation, same bitmap instance.
        Assert.True(history.SetDuration(layers, 0, 33)); project.RefreshCharacter();
        Assert.Equal(g, resources.Generation); Assert.Same(before, resources.ComposeFrame(layers, 0));
        Assert.Equal(330, resources.OpenAnimation(layers).DurationsMs[0]); // the metadata (and its check) is the new revision's
        Assert.Equal(1, resources.Statistics.RevisionsKeepingCaches);
        // A pixel edit stores a new blob: new generation, new pixels.
        doc.SetIndexedPixel(doc.Model.Images[0].Id, 0, 1, 4); project.RefreshCharacter();
        Assert.True(resources.Generation > g); Assert.Equal(H(doc.DecodeAnimation(layers).Frames[0]), H(resources.ComposeFrame(layers, 0)));
    }

    [Fact]
    public void RepeatedEditAndPlaybackCyclesDoNotAccumulateResources()
    {
        var (_, project) = Open(); var budget = new ResourceBudget(FrameCacheBytes: 6 * 24 * 20 * 4);
        using var resources = new CharacterResources(project, budget);
        using var presenter = new FramePresenter<RgbaBitmap>(resources, b => b, new PresentationBudget(FrameBytes: 3 * 24 * 20 * 4, Lookahead: 0));
        var doc = project.Project; string imageId = doc.Model.Images[0].Id;
        for (int cycle = 0; cycle < 60; cycle++)
        {
            doc.SetIndexedPixel(imageId, cycle % 8, 1, (byte)(1 + cycle % 5)); project.RefreshCharacter();
            for (int a = 0; a < project.Character.Animations.Length; a++)
                for (int f = 0; f < project.Character.Animations[a].Frames.Length; f++)
                    Assert.Equal(H(doc.DecodeAnimation(a).Frames[resources.SequentialSource(a, f)]), H(presenter.Frame(a, resources.SequentialSource(a, f))));
            var s = resources.Statistics;
            Assert.True(s.Frames.Bytes <= budget.FrameCacheBytes); Assert.True(presenter.Statistics.Frames.Bytes <= 3 * 24 * 20 * 4);
        }
        Assert.True(resources.Statistics.Generations >= 60);
    }
}
