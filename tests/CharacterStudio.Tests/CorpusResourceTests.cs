using System.Security.Cryptography;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using Xunit;

namespace CharacterStudio.Tests;

/// <summary>Resource handling on the audit characters (corpus-gated): lazy per-frame composition is pixel-identical to the bulk whole-animation
/// decode for every frame and every mouth frame, and identical layer sets are composed once.</summary>
public sealed class CorpusResourceTests
{
    static string H(RgbaBitmap b) => Convert.ToHexString(SHA256.HashData(b.Pixels));

    [CorpusFact]
    public void LazyCompositionEqualsTheBulkDecodeOnTheAuditCharacters()
    {
        string root = Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        foreach (string name in new[] { "Genie.acs", "Merlin.acs", "Victor.acs", "G-Shrek Update.acs" })
        {
            var source = new AcsCharacterSource(AcsDocument.Open(Path.Combine(root, "Best", name)));
            using var resources = new CharacterResources(source, new ResourceBudget(ImageCacheBytes: 8L * 1024 * 1024, FrameCacheBytes: 8L * 1024 * 1024));
            int mouths = 0;
            for (int a = 0; a < source.Character.Animations.Length; a++)
            {
                var bulk = source.DecodeAnimation(a); var lazy = resources.OpenAnimation(a);
                Assert.Equal(bulk.Warnings, lazy.Warnings);
                for (int f = 0; f < bulk.Frames.Count; f++) Assert.True(H(bulk.Frames[f]) == H(lazy.Frames[f]), $"{name} {bulk.Name} frame {f}");
                var frames = source.Character.Animations[a].Frames;
                for (int f = 0; f < frames.Length && mouths < 200; f++)
                {
                    if (frames[f].MouthOverlayBytes.Length == 0) continue;
                    foreach (var shape in Enum.GetValues<MouthShape>())
                    {
                        string Outcome(Func<RgbaBitmap> c) { try { return H(c()); } catch (NotSupportedException ex) { return ex.Message; } }
                        Assert.Equal(Outcome(() => source.DecodeMouthFrame(a, f, shape).Bitmap), Outcome(() => resources.ComposeMouthFrame(a, f, shape)));
                    }
                    mouths++;
                }
            }
        }
    }

    [CorpusFact]
    public void GShrekUpdateComposesEachDistinctLayerSetOnce()
    {
        string root = Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        var source = new AcsCharacterSource(AcsDocument.Open(Path.Combine(root, "Best", "G-Shrek Update.acs")));
        using var resources = new CharacterResources(source, new ResourceBudget(ImageCacheBytes: 64L * 1024 * 1024, FrameCacheBytes: 64L * 1024 * 1024));
        var c = source.Character; int frames = 0;
        for (int a = 0; a < c.Animations.Length; a++) for (int f = 0; f < c.Animations[a].Frames.Length; f++) { resources.ComposeFrame(a, f); frames++; }
        var distinct = c.Animations.SelectMany(a => a.Frames).Select(f => string.Join(";", f.Layers.Select(l => $"{l.Image}@{l.X},{l.Y}"))).Distinct().Count();
        var stats = resources.Statistics;
        Assert.Equal(1591, frames); Assert.Equal(225, distinct);
        Assert.Equal(distinct, stats.Compositions); Assert.Equal(frames - distinct, stats.Frames.Hits);
        Assert.Equal(224, stats.ImageDecodes); // every referenced image decoded once for the whole character
        Assert.True(stats.Frames.Bytes <= 225L * 200 * 200 * 4);
    }
}
