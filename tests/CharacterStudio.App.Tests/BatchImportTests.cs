using System.IO;
using System.Text;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

// Batch import as one Undo step, replacing without duplicates, shared palette, canvas, states and settings persistence.
public sealed class BatchImportTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-batch-" + Guid.NewGuid().ToString("N"));
    readonly string folder;
    public BatchImportTests()
    {
        folder = Path.Combine(root, "gifs"); Directory.CreateDirectory(folder);
        // White background, dark figure with white inside; "Walk" is a wide figure moving right; delays 12 and 9 cs.
        WriteGif("BreatheIdle.gif", 40, 40, 3, 12, (f, x, y) => Figure(x, y, 12, 8, 16, 26));
        WriteGif("WalkRight01.gif", 60, 40, 4, 9, (f, x, y) => Figure(x, y, 8 + f * 2, 16, 34, 16));
        WriteGif("RestPose.gif", 40, 40, 2, 20, (f, x, y) => Figure(x, y, 12, 8, 16, 26, f == 1 ? (byte)3 : (byte)1));
        File.WriteAllBytes(Path.Combine(folder, "Sheet.png"), [0x89, 0x50, 0x4E, 0x47]);
    }
    public void Dispose() => Directory.Delete(root, true);

    // Palette: 0 white background, 1 dark outline, 2 white fur, 3 blue accent.
    static byte Figure(int x, int y, int left, int top, int w, int h, byte outline = 1)
        => x < left || y < top || x >= left + w || y >= top + h ? (byte)0 : x == left || y == top || x == left + w - 1 || y == top + h - 1 ? outline : (byte)2;
    void WriteGif(string name, int w, int h, int frames, int delay, Func<int, int, int, byte> pixel)
    {
        var list = new List<GifEncoder.Frame>();
        for (int f = 0; f < frames; f++) { var p = new byte[w * h]; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) p[y * w + x] = pixel(f, x, y); list.Add(new(p, delay)); }
        using var stream = File.Create(Path.Combine(folder, name)); GifEncoder.Write(stream, w, h, [0x00FCFCFC, 0x00201828, 0x00F4F4F8, 0x002050C0], -1, list, 0);
    }

    async Task<CharacterEditorViewModel> NewCharacter()
    {
        var vm = new CharacterEditorViewModel();
        Assert.True(await vm.CreateCharacterAsync(new("Panda", "", 64, 64, PaletteBuilder.Standard(), 0, "RestPose"), Path.Combine(root, "Panda")), vm.FileStatus);
        return vm;
    }

    [UiFact] public async Task AStateSuggestionForAnExistingStateUsesTheCharactersSpelling()
    {
        // The review showed IDLINGLEVEL1 for a character whose state is IdlingLevel1 (the suggestion merges into that state).
        using var vm = await NewCharacter(); var project = vm.EditableProject!;
        Assert.True(vm.CreateState("IdlingLevel1")); await vm.EditorTask;
        var (sources, _, _) = BatchImportService.Discover(folder);
        var settings = BatchImportService.Reconcile(new BatchImportSettings(), folder, sources, vm.AnimationNames);
        settings.States = BatchImportService.SuggestStates(settings, project);
        Assert.Equal(new[] { ("IdlingLevel1", "BreatheIdle"), ("MOVINGRIGHT", "WalkRight01") }, settings.States.Select(s => (s.State, s.Animation)));
    }

    [UiFact] public async Task BatchImportsReplacesWithoutDuplicatesAndUndoesAsOneStep()
    {
        using var vm = await NewCharacter(); var project = vm.EditableProject!;
        var (sources, errors, images) = BatchImportService.Discover(folder);
        Assert.Empty(errors); Assert.Equal(3, sources.Count); Assert.Single(images); // the PNG is listed, not imported
        var settings = BatchImportService.Reconcile(new BatchImportSettings(), folder, sources, vm.AnimationNames); // fresh settings have no folder yet
        Assert.Equal(new[] { "BreatheIdle", "RestPose", "WalkRight01" }, settings.Files.Select(f => f.Name));
        Assert.True(settings.Cleanup.DarkenEdges); Assert.Equal(1, settings.Cleanup.DefringePasses);
        Assert.Equal("RestPose.gif", settings.MasterFile); // the existing animation's GIF is the default master
        settings.CanvasWidth = 96; settings.CanvasHeight = 80; settings.CharacterHeight = 52; settings.AnchorX = 48; settings.AnchorY = 76;
        settings.States = BatchImportService.SuggestStates(settings, project);
        Assert.Equal(new[] { ("IDLINGLEVEL1", "BreatheIdle"), ("MOVINGRIGHT", "WalkRight01") }, settings.States.Select(s => (s.State, s.Animation)));
        var plan = BatchImportService.Plan(settings, sources, project);
        Assert.Equal(new[] { "New", "Replace", "New" }, plan.Items.Select(i => i.Action));
        Assert.All(plan.Items, i => Assert.False(i.Clipped));
        Assert.Equal(1.0, plan.Quality.ExactShare); // 3 batch colors + the existing image colors fit the rebuilt palette exactly

        var before = (Names: vm.AnimationNames.ToArray(), Palette: project.Model.Metadata.Palette.ToArray(), project.Model.Metadata.Width, States: project.Model.States.Count);
        Assert.True(await vm.ImportAnimationBatchAsync(plan.Request));
        Assert.Equal(new[] { "RestPose", "BreatheIdle", "WalkRight01" }, vm.AnimationNames); // replaced in place, no duplicate
        Assert.Equal(96, project.Model.Metadata.Width); Assert.Equal(80, project.Model.Metadata.Height); Assert.Equal(96 * vm.Zoom, vm.PreviewWidth);
        Assert.Equal(new ushort[] { 9, 9, 9, 9 }, project.Model.Animations[2].Frames.Select(f => f.DurationTicks)); // GIF timing kept
        Assert.Equal(new ushort[] { 20, 20 }, project.Model.Animations[0].Frames.Select(f => f.DurationTicks));
        // Movement kept: the walk's frames are offset by the scaled 2-px steps, not re-centered.
        var walkX = project.Model.Animations[2].Frames.Select(f => (int)f.Layers[0].X).ToArray();
        Assert.True(walkX.Zip(walkX.Skip(1)).All(p => p.Second > p.First));
        Assert.Equal(new[] { "BreatheIdle" }, project.Model.States.Single(s => s.Name == "IDLINGLEVEL1").Animations);
        Assert.NotNull(project.Model.ImportSettings); Assert.True(vm.IsDirty);

        // One Undo restores everything; Redo applies everything again.
        vm.UndoCommand.Execute(null); await vm.EditorTask;
        Assert.Equal(before.Names, vm.AnimationNames); Assert.Equal(before.Palette, project.Model.Metadata.Palette); Assert.Equal(before.Width, project.Model.Metadata.Width);
        Assert.Equal(before.States, project.Model.States.Count); Assert.Null(project.Model.ImportSettings);
        vm.RedoCommand.Execute(null); await vm.EditorTask;
        Assert.Equal(3, vm.AnimationNames.Length); Assert.Equal(96, project.Model.Metadata.Width);

        // Save, reopen and compile: the settings stay in the project only.
        Assert.True(await vm.SaveAsync());
        var reopened = ProjectDocument.Open(Path.Combine(root, "Panda"));
        var stored = BatchImportSettings.FromJson(reopened.Model.ImportSettings)!;
        Assert.Equal(folder, stored.SourceFolder); Assert.Equal(52, stored.CharacterHeight);
        string acs = Path.Combine(root, "Panda.acs"); AcsCompiler.Compile(reopened, acs);
        var bytes = File.ReadAllBytes(acs);
        Assert.DoesNotContain("SourceFolder", Encoding.ASCII.GetString(bytes)); Assert.DoesNotContain("SourceFolder", Encoding.Unicode.GetString(bytes));
        var character = AcsDocument.Open(acs).Character;
        Assert.Equal(new[] { "RestPose", "BreatheIdle", "WalkRight01" }, character.Animations.Select(a => a.Name));
        Assert.Equal((ushort)96, character.Width);
        // Reopening the dialog reuses the stored choices for files that are still there.
        Assert.Equal(52, BatchImportService.Reconcile(stored, folder, sources, reopened.Model.Animations.Select(a => a.Name).ToList()).CharacterHeight);
    }

    [UiFact] public async Task ConflictsDuplicatesAndExistingStatesAreHandledExplicitly()
    {
        using var vm = await NewCharacter(); var project = vm.EditableProject!;
        var (sources, _, _) = BatchImportService.Discover(folder);
        var settings = BatchImportService.Reconcile(null, folder, sources, vm.AnimationNames);
        settings.Files.Single(f => f.Name == "RestPose").Replace = false;
        Assert.Throws<InvalidOperationException>(() => BatchImportService.Plan(settings, sources, project)); // name exists, Replace off
        settings.Files.Single(f => f.Name == "RestPose").Name = "BreatheIdle";
        Assert.Throws<InvalidOperationException>(() => BatchImportService.Plan(settings, sources, project)); // duplicate in batch
        settings.Files.Single(f => f.File == "RestPose.gif").Include = false;

        // Existing state mappings are kept unless the user chooses to replace them.
        project.Model.States.Add(new ProjectState { Name = "MOVINGRIGHT", Animations = ["RestPose"] });
        settings.States = [new() { State = "MOVINGRIGHT", Animation = "WalkRight01", Apply = true }, new() { State = "IDLINGLEVEL1", Animation = "BreatheIdle", Apply = false }];
        var plan = BatchImportService.Plan(settings, sources, project);
        Assert.Equal(new[] { "RestPose", "WalkRight01" }, plan.Request.States!.Single(s => s.Name == "MOVINGRIGHT").Animations);
        Assert.DoesNotContain(plan.Request.States!, s => s.Name == "IDLINGLEVEL1");
        settings.ReplaceStates = true;
        Assert.Equal(new[] { "WalkRight01" }, BatchImportService.Plan(settings, sources, project).Request.States!.Single(s => s.Name == "MOVINGRIGHT").Animations);
        // Keeping the current palette maps colors to the nearest existing entries and reports the loss.
        settings.Palette = PaletteStrategy.KeepCurrent;
        var kept = BatchImportService.Plan(settings, sources, project);
        Assert.Null(kept.Request.Palette); Assert.True(kept.Quality.ExactShare < 1);
    }
}
