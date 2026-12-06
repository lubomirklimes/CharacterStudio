using CharacterStudio.Tests.Baseline;

namespace CharacterStudio.Tests;

/// <summary>
/// A small original ACS 2.x character written at test time for the ACS command tests: canvas 16 × 16, animations "Wave" (3 frames:
/// 100, 200 and 300 ms), "Greet" (2 frames) and "Speak" (1 frame with one mouth overlay record per shape), and the state "Showing".
/// </summary>
internal static class CliAcsFixture
{
    public static readonly Guid Id = Guid.Parse("5c1e0a9d-3b7f-4e21-9d4c-7a8b6e5f4d3c");

    public static byte[] Character()
    {
        const byte key = 0;
        uint[] palette = [0x00ff00ff, 0x00102030, 0x00c04010, 0x0020a040];
        byte[] body = [.. Enumerable.Range(0, 64).Select(i => (byte)(i % 5 == 0 ? 0 : 1 + i % 3))];
        byte[] mouth = [3, 3, 3, 3];
        var images = new[]
        {
            SyntheticAcs.Image(8, 8, body, key, compressed: false, region: false),
            SyntheticAcs.Image(2, 2, mouth, key, compressed: false, region: false),
        };
        static SyntheticAcs.SFrame Frame(ushort ticks, byte[]? mouths = null) => new(ticks, [(0, 4, 4)], Mouth: mouths);
        byte[] everyShape = [.. Enumerable.Range(0, 7).SelectMany(shape => SyntheticAcs.Mouth(shape, 1, 6, 9))];
        var animations = new List<SyntheticAcs.SAnimation>
        {
            new("Wave", 2, "", [Frame(10), Frame(20), Frame(30)]),
            new("Greet", 2, "", [Frame(10), Frame(10)]),
            new("Speak", 2, "", [Frame(10, everyShape)]),
        };
        return SyntheticAcs.Build(16, 16, key, palette, [("Showing", ["Wave"])], animations, images, [], Id);
    }

    /// <summary>Writes the character to <paramref name="path"/> (folders created) and returns the path.</summary>
    public static string Write(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Character());
        return path;
    }
}
