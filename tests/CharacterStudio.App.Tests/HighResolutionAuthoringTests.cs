using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

/// <summary>End-to-end 512 × 512 authoring through the view model and the real windows: GIF import (single, batch, New Character
/// suggestion), explicit palette files, large-image pixel editing with Undo/Redo, save/reopen, compile and read-back.</summary>
public sealed class HighResolutionAuthoringTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-hires-" + Guid.NewGuid().ToString("N"));
    public HighResolutionAuthoringTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    /// <summary>256 distinct colors, index 0 black and used as the transparent key (the production GIF palette layout).</summary>
    static readonly uint[] Palette = Enumerable.Range(0, 256).Select(i => (uint)(i << 16 | (255 - i) << 8 | (i * 7 & 255))).Select((c, i) => i == 0 ? 0u : c).ToArray();

    // ---- A raw GIF writer (literal LZW codes) so frame offsets, disposal and transparency are explicit. ----
    sealed record RawImage(int Left, int Top, int Width, int Height, byte[] Indices, int Disposal = 1, int Transparent = 0, int Delay = 10);
    static byte[] Gif(int width, int height, uint[] palette, params RawImage[] images)
    {
        var s = new MemoryStream(); var w = new BinaryWriter(s);
        w.Write("GIF89a"u8.ToArray()); w.Write((ushort)width); w.Write((ushort)height);
        int bits = 1; while ((1 << bits) < palette.Length) bits++;
        w.Write((byte)(0x80 | (bits - 1))); w.Write((byte)0); w.Write((byte)0);
        for (int i = 0; i < 1 << bits; i++) { uint c = i < palette.Length ? palette[i] : 0; w.Write((byte)(c >> 16)); w.Write((byte)(c >> 8)); w.Write((byte)c); }
        w.Write((byte)0x21); w.Write((byte)0xFF); w.Write((byte)11); w.Write("NETSCAPE2.0"u8.ToArray()); w.Write((byte)3); w.Write((byte)1); w.Write((ushort)0); w.Write((byte)0);
        foreach (var image in images)
        {
            w.Write((byte)0x21); w.Write((byte)0xF9); w.Write((byte)4); w.Write((byte)(image.Disposal << 2 | (image.Transparent >= 0 ? 1 : 0)));
            w.Write((ushort)image.Delay); w.Write((byte)Math.Max(0, image.Transparent)); w.Write((byte)0);
            w.Write((byte)0x2C); w.Write((ushort)image.Left); w.Write((ushort)image.Top); w.Write((ushort)image.Width); w.Write((ushort)image.Height); w.Write((byte)0);
            int min = Math.Max(2, bits); w.Write((byte)min);
            var codes = new List<int>(); int clear = 1 << min; codes.Add(clear); int sinceClear = 0;
            foreach (byte p in image.Indices) { if (sinceClear == clear - 2) { codes.Add(clear); sinceClear = 0; } codes.Add(p); sinceClear++; }
            codes.Add(clear + 1);
            var bytes = new List<byte>(); int buffer = 0, count = 0;
            foreach (int code in codes) { buffer |= code << count; count += min + 1; while (count >= 8) { bytes.Add((byte)buffer); buffer >>= 8; count -= 8; } }
            if (count > 0) bytes.Add((byte)buffer);
            for (int at = 0; at < bytes.Count; at += 255) { int n = Math.Min(255, bytes.Count - at); w.Write((byte)n); w.Write(bytes.GetRange(at, n).ToArray()); }
            w.Write((byte)0);
        }
        w.Write((byte)0x3B); return s.ToArray();
    }
    static byte[] Rect(int width, int height, Func<int, int, byte> pixel) { var p = new byte[width * height]; for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) p[y * width + x] = pixel(x, y); return p; }

    /// <summary>A 512 × 512 transparent character GIF: a body at (200..311, 100..459), then a 40 × 30 hand drawn at offset (300, 50) and
    /// restored to background (disposal 2), then a one-pixel frame at (0, 0) shown for "zero" delay. Delays 120, 70, 0/1 cs.</summary>
    static byte[] CharacterGif(int dx = 0)
    {
        var body = Rect(512, 512, (x, y) => x >= 200 + dx && x < 312 + dx && y >= 100 && y < 460 ? (byte)(1 + (x + y) % 200) : (byte)0);
        var hand = Rect(40, 30, (x, y) => (x + y) % 5 == 0 ? (byte)0 : (byte)(201 + x % 50));
        return Gif(512, 512, Palette, new RawImage(0, 0, 512, 512, body, Delay: 12), new RawImage(300, 50, 40, 30, hand, Disposal: 2, Delay: 7), new RawImage(0, 0, 1, 1, [5], Delay: 0));
    }
    async Task<(CharacterEditorViewModel Vm, string Path)> Character512(string name = "Big")
    {
        string path = Path.Combine(root, name); var vm = new CharacterEditorViewModel();
        Assert.True(await vm.CreateCharacterAsync(new(name, "", 512, 512, Palette, 0, "Rest"), path));
        vm.SelectedAnimationIndex = 0; await vm.SelectionTask; return (vm, path);
    }
    static void AssertSameComposite(RgbaBitmap expected, RgbaBitmap actual)
    {
        Assert.Equal((expected.Width, expected.Height), (actual.Width, actual.Height));
        byte[] e = expected.ToArray(), a = actual.ToArray();
        for (int i = 0; i < e.Length; i += 4)
        {
            Assert.True((e[i + 3] >= 128) == (a[i + 3] >= 128), $"Transparency differs at pixel {i / 4 % expected.Width},{i / 4 / expected.Width}.");
            if (e[i + 3] >= 128) Assert.True(e.AsSpan(i, 3).SequenceEqual(a.AsSpan(i, 3)), $"Color differs at pixel {i / 4 % expected.Width},{i / 4 / expected.Width}.");
        }
    }

    [UiFact] public async Task Gif512ImportKeepsPlacementTimingTransparencyAndPaletteThenCompiles()
    {
        var gif = GifDecoder.Decode(CharacterGif());
        var (vm, path) = await Character512(); using var _ = vm;
        var plan = vm.PlanGifImport(gif, new());
        Assert.Equal(0, plan.ApproximatePixels); Assert.Equal(0, plan.MaxColorError);
        Assert.Contains(plan.Report, r => r.StartsWith("Placement: the 512×512 GIF area is drawn 1:1 at 0,0 on the 512×512 canvas"));
        Assert.DoesNotContain(plan.Report, r => r.StartsWith("Size:"));
        Assert.Equal(new ushort[] { 12, 7, 10 }, plan.Frames.Select(f => f.DurationTicks)); // 0 cs → 100 ms like browsers
        // Frames store their visible bounds at canvas offsets: body; body + hand; body + corner pixel (hand area restored).
        Assert.Equal((200, 100, 112, 360), (plan.Frames[0].X, plan.Frames[0].Y, plan.Frames[0].Width, plan.Frames[0].Height));
        Assert.Equal((200, 50, 140, 410), ((int)plan.Frames[1].X, (int)plan.Frames[1].Y, plan.Frames[1].Width, plan.Frames[1].Height));
        Assert.Equal((0, 0, 312, 460), ((int)plan.Frames[2].X, (int)plan.Frames[2].Y, plan.Frames[2].Width, plan.Frames[2].Height));
        for (int f = 0; f < 3; f++) AssertSameComposite(gif.Frames[f].Image, plan.Preview[f]);
        // Exact palette: the body's indices are the GIF's own indices (no duplicate colors in this palette).
        Assert.Equal((byte)(1 + (200 + 100) % 200), plan.Frames[0].Visible[0]);
        Assert.Equal(0, await vm.ImportGifAsync(plan, null)); Assert.Equal(3, vm.FrameRows.Length);
        Assert.True(await vm.SaveAsync());

        using var reopened = new CharacterEditorViewModel(); await reopened.OpenProjectAsync(path);
        Assert.Equal((512, 512), (reopened.LoadedCharacter!.Width, reopened.LoadedCharacter.Height));
        string acs = Path.Combine(root, "Big.acs"); AcsCompiler.Compile(ProjectDocument.Open(path), acs);
        var compiled = AcsDocument.Open(acs); Assert.Equal(Palette, compiled.Character.Palette.Take(256)); Assert.Equal(0, compiled.Character.TransparentIndex);
        var decoded = compiled.DecodeAnimation(0); Assert.Equal(new[] { 120, 70, 100 }, decoded.DurationsMs);
        for (int f = 0; f < 3; f++) AssertSameComposite(gif.Frames[f].Image, decoded.Frames[f]);
    }

    [UiFact] public async Task GifImportAtTheAuthoringLimitAndSmallCharactersKeepWorking()
    {
        // A 2048 × 2048 canvas takes a 512 × 512 GIF without scaling, centered.
        string big = Path.Combine(root, "Huge"); using (var vm = new CharacterEditorViewModel())
        {
            Assert.True(await vm.CreateCharacterAsync(new("Huge", "", 2048, 2048, Palette, 0, "Rest"), big)); vm.SelectedAnimationIndex = 0; await vm.SelectionTask;
            var plan = vm.PlanGifImport(GifDecoder.Decode(CharacterGif()), new());
            Assert.Contains(plan.Report, r => r.Contains("drawn 1:1 at 768,768 on the 2048×2048 canvas")); Assert.Equal((short)968, plan.Frames[0].X);
        }
        // A 64 × 64 character still scales a larger GIF down to fit (existing behavior, reported).
        string small = Path.Combine(root, "Small"); using (var vm = new CharacterEditorViewModel())
        {
            Assert.True(await vm.CreateCharacterAsync(new("Small", "", 64, 64, Palette, 0, "Rest"), small)); vm.SelectedAnimationIndex = 0; await vm.SelectionTask;
            var plan = vm.PlanGifImport(GifDecoder.Decode(CharacterGif()), new());
            Assert.Contains(plan.Report, r => r.StartsWith("Size: scaled from 512×512 to 64×64")); Assert.All(plan.Frames, f => Assert.True(f.Width <= 64 && f.Height <= 64));
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => ProjectDocument.CreateCharacter(new("Over", "", 2049, 512, Palette, 0)));
    }

    [UiFact] public void NewCharacterSuggestionNoLongerScales512AndOffersTheFullCanvas()
    {
        var gif = GifDecoder.Decode(CharacterGif());
        var suggestion = CharacterEditorViewModel.SuggestCharacter(gif, transparentBackground: false);
        Assert.Equal(1.0, suggestion.Scale); Assert.Equal((512, 512), (suggestion.GifWidth, suggestion.GifHeight));
        Assert.Equal((0, 0, 342, 462), (suggestion.ContentLeft, suggestion.ContentTop, suggestion.ContentWidth, suggestion.ContentHeight));
        Assert.Equal((342, 462), (suggestion.Width, suggestion.Height));
        // Above the limit the suggestion still scales down, keeping the aspect ratio.
        var wide = GifDecoder.Decode(Gif(3000, 100, [0, 0xFFFFFF], new RawImage(0, 0, 3000, 100, Enumerable.Repeat((byte)1, 300000).ToArray(), Transparent: -1)));
        var scaled = CharacterEditorViewModel.SuggestCharacter(wide, false); Assert.Equal(2048, scaled.Width); Assert.True(scaled.Scale < 1);
    }

    [UiFact] public void NewCharacterWizardImportsPaletteFileAndKeepsTheFullGifCanvas() => RunSta(async () =>
    {
        string palettePath = Path.Combine(root, "GIFPalette.json");
        File.WriteAllText(palettePath, "{\"transparent_index\": 0, \"palette_scope\": \"one global table\", \"rgb_entries\": ["
            + string.Join(",", Palette.Select(c => $"[{c >> 16 & 255},{c >> 8 & 255},{c & 255}]")) + "]}");
        string gifPath = Path.Combine(root, "Idle.gif"); File.WriteAllBytes(gifPath, CharacterGif());
        var wizard = new NewCharacterWindow(root);
        Assert.True(wizard.LoadPaletteFile(palettePath));
        Assert.Equal(Palette, wizard.ImportedPalette!.Entries);
        var full = (CheckBox)wizard.FindName("FullCanvasOption"); full.IsChecked = true;
        await wizard.LoadGifAsync(gifPath);
        // An explicit palette is not replaced by the GIF's colors.
        Assert.True(((RadioButton)wizard.FindName("FilePaletteOption")).IsChecked);
        Assert.Equal(("512", "512"), (((TextBox)wizard.FindName("WidthInput")).Text, ((TextBox)wizard.FindName("HeightInput")).Text));
        Assert.Contains("256 entries from GIFPalette.json", ((TextBlock)wizard.FindName("PaletteText")).Text);
        var creation = Creation(wizard); Assert.NotNull(creation);
        Assert.Equal(Palette, creation!.Palette); Assert.Equal(0, creation.TransparentIndex); Assert.Equal((512, 512), (creation.Width, creation.Height));
        // An explicit transparent index other than the file's is kept.
        ((TextBox)wizard.FindName("KeyInput")).Text = "17"; Assert.Equal(17, Creation(wizard)!.TransparentIndex);
        // A bad file is reported and keeps the previous palette.
        string bad = Path.Combine(root, "bad.gpl"); File.WriteAllText(bad, "GIMP Palette\n1 2 300\n");
        Assert.False(wizard.LoadPaletteFile(bad)); Assert.Contains("0..255", ((TextBlock)wizard.FindName("ErrorText")).Text); Assert.Equal(Palette, Creation(wizard)!.Palette);
        wizard.Close();
    });
    static CharacterCreation? Creation(NewCharacterWindow wizard)
    {
        var method = typeof(NewCharacterWindow).GetMethod("Error", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var args = new object?[] { null }; var error = (string?)method.Invoke(wizard, args);
        Assert.True(error == null || error.Contains("destination") || error.Contains("exists"), error); return (CharacterCreation?)args[0];
    }

    [UiFact] public async Task BatchImportKeepsSizePlacementAndPaletteAt512()
    {
        string folder = Path.Combine(root, "gifs"); Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "Idle.gif"), CharacterGif());
        File.WriteAllBytes(Path.Combine(folder, "Wave.gif"), CharacterGif(dx: 30));
        var (vm, path) = await Character512(); using var _ = vm; var project = vm.EditableProject!;
        var (sources, errors, _) = BatchImportService.Discover(folder); Assert.Empty(errors); Assert.Equal(2, sources.Count);
        var meta = project.Model.Metadata;
        Assert.Equal((true, true), BatchImportService.SuggestSourceDefaults(sources, meta.Width, meta.Height, meta.Palette, meta.TransparentIndex));
        Assert.Equal((false, false), BatchImportService.SuggestSourceDefaults(sources, 256, 256, meta.Palette, meta.TransparentIndex));
        var settings = BatchImportService.Reconcile(null, folder, sources, vm.AnimationNames.ToList());
        settings.CanvasWidth = 512; settings.CanvasHeight = 512; settings.KeepSourceScale = true; settings.Palette = PaletteStrategy.KeepCurrent;
        var plan = BatchImportService.Plan(settings, sources, project);
        Assert.Equal(Palette, plan.Palette); Assert.All(plan.Items, i => Assert.Equal(new AnimationTransform(1, 0, 0), i.Transform));
        Assert.All(plan.Items, i => Assert.False(i.Clipped)); Assert.All(plan.Mapping.Values, m => Assert.Equal(0, m.ApproximatePixels));
        var wave = plan.Request.Items.Single(i => i.Name == "Wave"); Assert.Equal((short)230, wave.Frames[0].X); Assert.Equal(new ushort[] { 12, 7, 10 }, wave.Frames.Select(f => f.DurationTicks));
        Assert.True(await vm.ImportAnimationBatchAsync(plan.Request)); Assert.Contains("Wave", vm.AnimationNames);
        Assert.True(await vm.SaveAsync());
        string acs = Path.Combine(root, "Batch.acs"); AcsCompiler.Compile(ProjectDocument.Open(path), acs);
        var compiled = AcsDocument.Open(acs); Assert.Equal((ushort)512, compiled.Character.Width);
        var gif = GifDecoder.Decode(CharacterGif(dx: 30)); int index = compiled.Character.Animations.ToList().FindIndex(a => a.Name == "Wave");
        var decoded = compiled.DecodeAnimation(index); for (int f = 0; f < 3; f++) AssertSameComposite(gif.Frames[f].Image, decoded.Frames[f]);
        // A per-file offset still moves the artwork 1:1.
        settings.Files.Single(f => f.Name == "Wave").OffsetX = -5; settings.Files.Single(f => f.Name == "Wave").Replace = true;
        var moved = BatchImportService.Plan(settings, sources, vm.EditableProject!);
        Assert.Equal(new AnimationTransform(1, -5, 0), moved.Items.Single(i => i.Settings.Name == "Wave").Transform);
        // A second group from another folder keeps the character-level choices (canvas, keep-source, palette).
        string next = Path.Combine(root, "gifs-next"); Directory.CreateDirectory(next); File.WriteAllBytes(Path.Combine(next, "Happy.gif"), CharacterGif(dx: -20));
        var (nextSources, _, _) = BatchImportService.Discover(next);
        var nextSettings = BatchImportService.Reconcile(BatchImportSettings.FromJson(settings.ToJson()), next, nextSources, vm.AnimationNames.ToList());
        Assert.Equal((512, 512, true, PaletteStrategy.KeepCurrent), (nextSettings.CanvasWidth, nextSettings.CanvasHeight, nextSettings.KeepSourceScale, nextSettings.Palette));
        Assert.Equal(["Happy"], nextSettings.Files.Select(f => f.Name)); Assert.Equal(next, nextSettings.SourceFolder);
        // The scaling workflow (KeepSourceScale off) still normalizes to the master as before.
        settings.KeepSourceScale = false; settings.CharacterHeight = 180; settings.Files.Single(f => f.Name == "Wave").OffsetX = 0;
        var scaled = BatchImportService.Plan(settings, sources, vm.EditableProject!); Assert.All(scaled.Items, i => Assert.Equal(0.5, i.Transform.Scale, 3));
    }

    [UiFact] public void BatchWindowProposesKeepingSourceGeometryForCanvasSizedGifs() => RunSta(async () =>
    {
        string folder = Path.Combine(root, "gifs2"); Directory.CreateDirectory(folder); File.WriteAllBytes(Path.Combine(folder, "Idle.gif"), CharacterGif());
        var (vm, _) = await Character512("Window"); using var _vm = vm;
        var window = new BatchImportWindow(vm); await window.LoadFolderAsync(folder);
        Assert.True(((CheckBox)window.FindName("KeepSourceOption")).IsChecked);
        Assert.Equal("512", ((TextBox)window.FindName("CanvasWInput")).Text); Assert.True(((RadioButton)window.FindName("KeepPaletteOption")).IsChecked);
        Assert.False(((TextBox)window.FindName("HeightInput")).IsEnabled);
        window.Close();
        // GIFs on a solid background are not taken as drawn for this canvas, but the first-use canvas stays the character's 512 × 512.
        string opaque = Path.Combine(root, "gifs3"); Directory.CreateDirectory(opaque);
        File.WriteAllBytes(Path.Combine(opaque, "Box.gif"), Gif(300, 300, Palette, new RawImage(0, 0, 300, 300, Rect(300, 300, (x, y) => x > 100 && x < 200 ? (byte)9 : (byte)3), Transparent: -1)));
        var second = new BatchImportWindow(vm); await second.LoadFolderAsync(opaque);
        Assert.False(((CheckBox)second.FindName("KeepSourceOption")).IsChecked); Assert.True(((TextBox)second.FindName("HeightInput")).IsEnabled);
        Assert.Equal(("512", "512"), (((TextBox)second.FindName("CanvasWInput")).Text, ((TextBox)second.FindName("CanvasHInput")).Text));
        second.Close();
    });

    [UiFact] public async Task LargeImagePixelEditingSelectionClipboardUndoRedoAndPersistence()
    {
        var (vm, path) = await Character512("Pixels"); using var _ = vm;
        var gif = GifDecoder.Decode(Gif(512, 512, Palette, new RawImage(0, 0, 512, 512, Rect(512, 512, (x, y) => (byte)(y < 2 ? 0 : 1 + (x * 3 + y) % 250)), Delay: 10)));
        Assert.Equal(0, await vm.ImportGifAsync(vm.PlanGifImport(gif, new()), null));
        vm.SelectedFrameIndex = 0; await vm.SelectionTask; vm.SelectedLayerIndex = 0;
        Assert.True(vm.CanOpenPixelEditor, vm.PixelEditorHint);
        var session = vm.CreatePixelEditorSession()!; Assert.Equal((512, 510), (session.Width, session.Height)); // visible bounds: rows 0..1 are transparent
        var draft = new PixelEditDraft(session); var original = draft.Pixels;
        // Pencil line across the whole image, then a fill on a uniform area.
        Assert.True(await draft.ApplyAsync(IndexedPixelOperations.Line(draft.Pixels, 512, 510, 0, 509, 511, 0, 9)));
        Assert.True(await draft.ApplyAsync(IndexedPixelOperations.Rectangle(draft.Pixels, 512, 510, 400, 400, 511, 509, 4, true)));
        Assert.True(await draft.ApplyAsync(IndexedPixelOperations.FloodFill(draft.Pixels, 512, 510, 450, 450, 8)));
        Assert.Equal(8, draft.Pixels[509 * 512 + 511]);
        // Select the bottom-right corner, copy, paste partly outside the top-right corner, apply.
        draft.Select(new PixelRect(500, 498, 12, 12)); Assert.True(draft.Copy()); Assert.True(draft.BeginPaste());
        draft.PlacePending(506, -4); Assert.Equal(new PixelRect(506, -4, 12, 12), draft.PendingBounds); Assert.True(await draft.CommitPendingAsync());
        Assert.Equal(new PixelRect(506, 0, 6, 8), draft.Selection); Assert.Equal(8, draft.Pixels[0 * 512 + 511]);
        // Cut and move inside the image.
        draft.Select(new PixelRect(10, 300, 20, 20)); var moved = IndexedPixelOperations.Copy(draft.Pixels, 512, 510, new PixelRect(10, 300, 20, 20));
        Assert.True(draft.BeginMove()); draft.PlacePending(480, 480); Assert.True(await draft.CommitPendingAsync());
        Assert.Equal(moved, IndexedPixelOperations.Copy(draft.Pixels, 512, 510, new PixelRect(480, 480, 20, 20)));
        Assert.All(IndexedPixelOperations.Copy(draft.Pixels, 512, 510, new PixelRect(10, 300, 20, 20)), b => Assert.Equal(0, b));
        var edited = draft.Pixels;
        // Global Undo walks back each edit; Redo restores them.
        for (int i = 0; i < 5; i++) Assert.True(await draft.NavigateAsync(false));
        Assert.Equal(original, draft.Pixels);
        for (int i = 0; i < 5; i++) Assert.True(await draft.NavigateAsync(true));
        Assert.Equal(edited, draft.Pixels);
        Assert.True(await vm.SaveAsync());
        using var reopened = new CharacterEditorViewModel(); await reopened.OpenProjectAsync(path);
        reopened.SelectedAnimationIndex = 0; await reopened.SelectionTask; reopened.SelectedFrameIndex = 0; await reopened.SelectionTask; reopened.SelectedLayerIndex = 0;
        Assert.Equal(edited, reopened.CreatePixelEditorSession()!.ReadPixels());
        string acs = Path.Combine(root, "Pixels.acs"); AcsCompiler.Compile(ProjectDocument.Open(path), acs);
        var frame = AcsDocument.Open(acs).DecodeAnimation(0).Frames[0].ToArray(); uint c = Palette[8];
        Assert.Equal(new byte[] { (byte)(c >> 16), (byte)(c >> 8), (byte)c, 255 }, frame.AsSpan(((2 + 509) * 512 + 511) * 4, 4).ToArray());
    }

    [UiFact] public void PixelEditorWindowOpensLargeImagesWithBoundedZoomAndPartialRepaint() => RunSta(() =>
    {
        foreach (int side in new[] { 512, 2048 })
        {
            var pixels = new byte[side * side]; for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)(i % 7);
            var session = new PixelEditorSession("large", side, side, Palette, 0, () => pixels.ToArray(), p => { pixels = p.ToArray(); return Task.FromResult(true); }, _ => Task.CompletedTask, _ => false, () => "");
            var started = System.Diagnostics.Stopwatch.StartNew();
            var window = new PixelEditorWindow(session);
            Assert.True(started.Elapsed < TimeSpan.FromSeconds(10), started.Elapsed.ToString());
            var zooms = ((ComboBox)window.FindName("ZoomPicker")).ItemsSource.Cast<int>().ToArray();
            Assert.All(zooms, z => Assert.True(z == 1 || side * z <= PixelEditorWindow.MaxSurfaceSide)); Assert.Equal(side == 512 ? 32 : 8, zooms.Max());
            var image = (System.Windows.Controls.Image)window.FindName("PixelImage"); var bitmap = Assert.IsType<WriteableBitmap>(image.Source);
            Assert.Equal((side, side), (bitmap.PixelWidth, bitmap.PixelHeight));
            ((CheckBox)window.FindName("GridToggle")).IsChecked = true; ((ComboBox)window.FindName("ZoomPicker")).SelectedItem = 8;
            Assert.Single(((Canvas)window.FindName("Overlay")).Children); // one tiled grid rectangle, not one line per pixel
            Assert.Same(bitmap, image.Source); // zooming repaints the same bitmap
            window.Close();
        }
        return Task.CompletedTask;
    });

    static void RunSta(Func<Task> test)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.InvokeAsync(async () => { try { await test(); } catch (Exception ex) { error = ex; } finally { frame.Continue = false; } });
            Dispatcher.PushFrame(frame); Dispatcher.CurrentDispatcher.InvokeShutdown();
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); Assert.True(thread.Join(TimeSpan.FromSeconds(120)), "STA test timed out.");
        if (error != null) throw new Xunit.Sdk.XunitException(error.ToString());
    }
}
