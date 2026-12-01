using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CharacterStudio.App;
using Xunit;
using Xunit.Sdk;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

/// <summary>Runs only when <see cref="Variable"/> names a folder with the real Panda GIF collection; skipped otherwise.</summary>
[XunitTestCaseDiscoverer("CharacterStudio.App.Tests.UiFactDiscoverer", "CharacterStudio.App.Tests")]
public sealed class PandaAssetsFactAttribute : FactAttribute
{
    public const string Variable = "AGENTSTUDIO_PANDA_SPRITES";
    public static string Folder => Environment.GetEnvironmentVariable(Variable) ?? "";
    public PandaAssetsFactAttribute() { if (Folder.Length == 0 || !Directory.Exists(Folder)) Skip = $"Set {Variable} to the Panda GIF collection folder."; }
}

public sealed class PandaBatchAssetTests
{
    [PandaAssetsFact] public void RealPandaCollectionPlansConsistentlyWithoutClippingOrHalos()
    {
        var (sources, errors, images) = BatchImportService.Discover(PandaAssetsFactAttribute.Folder);
        Assert.Empty(errors); Assert.Equal(32, sources.Count); Assert.Equal(3, images.Count);
        var project = ProjectDocument.CreateCharacter(new("Panda", "", 256, 256, PaletteBuilder.Standard(), 0, "EatingBamboo"));
        var settings = BatchImportService.Reconcile(null, PandaAssetsFactAttribute.Folder, sources, project.Model.Animations.Select(a => a.Name).ToList());
        settings.MasterFile = "BreatheIdle.gif";
        var plan = BatchImportService.Plan(settings, sources, project);
        string report = string.Join(Environment.NewLine, plan.Items.Select(i =>
            $"{i.Settings.Name,-16} {i.Reference,-13} scale {i.Transform.Scale:0.000} union {i.Transform.Map(i.Source.Metrics.Union)} halo {plan.Mapping[i].HaloPixels,5} removed {i.Source.Cleanup.Removed,8} defringed {i.Source.Cleanup.Defringed,6} | {string.Join("; ", i.Warnings)}"));
        string output = Path.Combine(Path.GetTempPath(), "agentstudio-panda-batch");
        Directory.CreateDirectory(output); File.WriteAllText(Path.Combine(output, "plan.txt"), plan.Quality + Environment.NewLine + report);
        SaveSheet(plan, Path.Combine(output, "reference-frames-black.png"), 0xFF000000);
        // Defaults: nothing clipped, timing exact, one palette of at most 256 entries, and almost no pale rim pixels.
        Assert.InRange(plan.Palette.Length, 2, 256);
        Assert.All(plan.Items, i => Assert.False(i.Clipped, i.Settings.Name));
        for (int n = 0; n < plan.Items.Count; n++)
            Assert.Equal(plan.Items[n].Source.Gif.Frames.Select(f => GifTiming.ToTicks(f.DelayCentiseconds, GifTiming.BrowserMinimumCentiseconds)), plan.Request.Items[n].Frames.Select(f => f.DurationTicks));
        int rim = plan.Mapping.Values.Sum(m => m.HaloPixels);
        settings.Cleanup = settings.Cleanup with { DefringePasses = 0, DarkenEdges = false }; settings.PreserveOutline = false;
        int raw = BatchImportService.Plan(settings, sources, project).Mapping.Values.Sum(m => m.HaloPixels);
        File.AppendAllText(Path.Combine(output, "plan.txt"), $"{Environment.NewLine}Rim pixels: {rim} with defaults, {raw} without defringe/darken/outline");
        Assert.True(rim * 50 < raw, $"rim {rim} vs {raw}");
    }

    /// <summary>Reference frame of every planned animation on one background, with the ground line, for visual review.</summary>
    internal static void SaveSheet(BatchPlan plan, string path, uint background)
    {
        int columns = 8, w = plan.Items[0].Rendered[0].Width, h = plan.Items[0].Rendered[0].Height, rows = (plan.Items.Count + columns - 1) / columns;
        var pixels = new byte[columns * w * rows * h * 4];
        for (int i = 0; i < pixels.Length; i += 4) { pixels[i] = (byte)background; pixels[i + 1] = (byte)(background >> 8); pixels[i + 2] = (byte)(background >> 16); pixels[i + 3] = 255; }
        for (int n = 0; n < plan.Items.Count; n++)
        {
            var item = plan.Items[n]; var frame = item.Rendered[Math.Clamp(item.Settings.ReferenceFrame, 0, item.Rendered.Count - 1)].ToArray();
            int ox = n % columns * w, oy = n / columns * h;
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                int s = (y * w + x) * 4, d = ((oy + y) * columns * w + ox + x) * 4;
                if (frame[s + 3] >= 128) { pixels[d] = frame[s + 2]; pixels[d + 1] = frame[s + 1]; pixels[d + 2] = frame[s]; }
                else if (y == 250 || x == 0) { pixels[d] = 0x60; pixels[d + 1] = 0x60; pixels[d + 2] = 0xC0; }
            }
        }
        var bitmap = BitmapSource.Create(columns * w, rows * h, 96, 96, PixelFormats.Bgra32, null, pixels, columns * w * 4);
        using var stream = File.Create(path); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); encoder.Save(stream);
    }
}
