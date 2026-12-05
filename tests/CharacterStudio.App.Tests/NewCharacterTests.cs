using System.IO;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

// New character creation, editable identity, GIF-based authoring, compilation and reopening.
public sealed class NewCharacterTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-new-character-" + Guid.NewGuid().ToString("N"));
    public NewCharacterTests() => Directory.CreateDirectory(root);
    public void Dispose() => Directory.Delete(root, true);

    // A 40×30 GIF on a white background: a black ring (white inside) moving one pixel per frame, 220 ms per frame.
    static byte[] RingGif()
    {
        uint[] palette = [0x00FFFFFF, 0x00000000, 0x0030A040];
        var frames = new List<GifEncoder.Frame>();
        for (int f = 0; f < 3; f++)
        {
            var indices = new byte[40 * 30];
            for (int y = 8; y < 22; y++) for (int x = 10 + f; x < 24 + f; x++)
                indices[y * 40 + x] = (byte)(y is 8 or 21 || x == 10 + f || x == 23 + f ? 1 : y == 15 ? 2 : 0);
            frames.Add(new(indices, 22));
        }
        using var stream = new MemoryStream(); GifEncoder.Write(stream, 40, 30, palette, -1, frames, 0); return stream.ToArray();
    }

    [UiFact] public void PaletteBuilderKeepsExactColorsAndAnUnusedKeyAtIndexZero()
    {
        var standard = PaletteBuilder.Standard(); Assert.Equal(256, standard.Length); Assert.Equal(0x00FF00FFu, standard[0]); Assert.Equal(256, standard.Distinct().Count());
        var image = new RgbaBitmap(2, 1, [255, 0, 255, 255, 10, 20, 30, 255]);
        var palette = PaletteBuilder.FromImages([image]);
        Assert.Equal(3, palette.Length); Assert.NotEqual(0x00FF00FFu, palette[0]); Assert.Contains(0x00FF00FFu, palette); Assert.Contains(0x000A141Eu, palette);
        // More than 255 colors are reduced to 255 plus the key.
        var many = new byte[300 * 4]; for (int i = 0; i < 300; i++) { many[i * 4] = (byte)i; many[i * 4 + 1] = (byte)(i / 2); many[i * 4 + 2] = 7; many[i * 4 + 3] = 255; }
        Assert.Equal(256, PaletteBuilder.FromImages([new RgbaBitmap(300, 1, many)]).Length);
    }

    [UiFact] public void CreateCharacterSetsIdentityAndFirstAnimationAndValidates()
    {
        var document = ProjectDocument.CreateCharacter(new("Panda", "Eats bamboo.", 64, 48, PaletteBuilder.Standard(), 0, "EatingBamboo"));
        Assert.Equal(("Panda", "Eats bamboo."), document.CharacterInfo);
        Assert.Equal("EatingBamboo", Assert.Single(document.Model.Animations).Name);
        Assert.Equal(64, document.Model.Metadata.Width); Assert.Equal(48, document.Model.Metadata.Height);
        Assert.Throws<ArgumentException>(() => ProjectDocument.CreateCharacter(new(" Panda", "", 64, 48, PaletteBuilder.Standard(), 0)));
        Assert.Throws<ArgumentException>(() => ProjectDocument.CreateCharacter(new("Panda", "", 64, 48, [0, 1], 5)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ProjectDocument.CreateCharacter(new("Panda", "", 2049, 48, PaletteBuilder.Standard(), 0)));
        // 512 × 512 production characters are authorable; the former 256 limit was an CharacterStudio restriction, not an ACS one.
        Assert.Equal(512, ProjectDocument.CreateCharacter(new("Big", "", 512, 512, PaletteBuilder.Standard(), 0)).Model.Metadata.Width);
    }

    [UiFact] public async Task NewCharacterFromGifSavesEditsCompilesAndReopens()
    {
        var gif = GifDecoder.Decode(RingGif());
        var suggestion = CharacterEditorViewModel.SuggestCharacter(gif, transparentBackground: true);
        // Visible ring 14×14 (+2 margin each side, clamped) – no scaling needed, and its 3 colors (white inside kept) plus a key.
        Assert.Equal(1.0, suggestion.Scale); Assert.Equal(20, suggestion.Width); Assert.Equal(18, suggestion.Height);
        Assert.Equal(4, suggestion.Palette.Length); Assert.Contains(0x00FFFFFFu, suggestion.Palette);

        string directory = Path.Combine(root, "Panda");
        using var vm = new CharacterEditorViewModel();
        Assert.True(await vm.CreateCharacterAsync(new("Panda", "Test panda.", suggestion.Width, suggestion.Height, suggestion.Palette, 0, "EatingBamboo"), directory));
        Assert.True(vm.IsProject); Assert.False(vm.IsDirty); Assert.Equal(new[] { "EatingBamboo" }, vm.AnimationNames);
        Assert.Equal("Panda", vm.CharacterNameDraft); Assert.Contains("Created character Panda", vm.FileStatus);
        Assert.False(await vm.CreateCharacterAsync(new("Other", "", 8, 8, PaletteBuilder.Standard(), 0), directory)); // folder exists

        // Replace the first animation's empty frame with the GIF, cropped to its visible content.
        vm.SelectedAnimationIndex = 0; await vm.SelectionTask;
        var plan = vm.PlanGifImport(gif, new(TransparentBackground: true, CropToContent: true));
        Assert.Equal(0, plan.ApproximatePixels); Assert.Contains(plan.Report, r => r.StartsWith("Content: used the visible"));
        Assert.Equal(0, await vm.ImportGifAsync(plan, null));
        Assert.Equal(3, vm.FrameRows.Length); Assert.All(vm.FrameRows, r => Assert.Equal(22, r.Ticks));
        // Enclosed white stays opaque: the ring's interior is part of the frame image.
        Assert.Contains(plan.Frames[0].Visible, i => suggestion.Palette[i] == 0x00FFFFFF);

        // Name and description are one Undo step each.
        vm.CharacterNameDraft = "Panda Bear"; vm.CharacterDescriptionDraft = "Eats bamboo.";
        Assert.True(vm.CommitCharacterInfo()); Assert.Equal("Panda Bear", vm.LoadedCharacter!.Names[0].Name);
        vm.CharacterNameDraft = ""; Assert.False(vm.CommitCharacterInfo()); Assert.NotEmpty(vm.CharacterInfoError); vm.RevertCharacterInfo();
        vm.UndoCommand.Execute(null); await vm.EditorTask; Assert.Equal("Panda", vm.LoadedCharacter!.Names[0].Name); Assert.Equal("Panda", vm.CharacterNameDraft);
        vm.RedoCommand.Execute(null); await vm.EditorTask; Assert.Equal("Panda Bear", vm.CharacterNameDraft);
        Assert.True(await vm.SaveAsync()); Assert.False(vm.IsDirty);

        // Reopen and compile: metadata, palette, frames and timing survive.
        using var reopened = new CharacterEditorViewModel(); await reopened.OpenProjectAsync(directory);
        Assert.Equal("Panda Bear", reopened.CharacterNameDraft); Assert.Equal("Eats bamboo.", reopened.CharacterDescriptionDraft);
        string acs = Path.Combine(root, "Panda.acs"); AcsCompiler.Compile(ProjectDocument.Open(directory), acs);
        var compiled = AcsDocument.Open(acs).Character;
        Assert.Equal("Panda Bear", compiled.Names[0].Name); Assert.Equal("Eats bamboo.", compiled.Names[0].Description);
        Assert.Equal(suggestion.Palette, compiled.Palette.Take(suggestion.Palette.Length)); Assert.Equal(0, compiled.TransparentIndex);
        Assert.Equal((ushort)20, compiled.Width); Assert.Equal((ushort)18, compiled.Height);
        var animation = Assert.Single(compiled.Animations); Assert.Equal("EatingBamboo", animation.Name);
        Assert.Equal(new ushort[] { 22, 22, 22 }, animation.Frames.Select(f => f.DurationTicks));
        // The ring only moves, so the three frames share one image at different offsets.
        Assert.Single(compiled.Images); Assert.Equal(3, animation.Frames.Select(f => f.Layers[0].X).Distinct().Count());
    }
}
