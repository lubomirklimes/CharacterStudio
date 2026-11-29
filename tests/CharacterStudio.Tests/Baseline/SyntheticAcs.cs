using System.IO;
using System.Text;
using CharacterRuntime.Acs;

namespace CharacterStudio.Tests.Baseline;

/// <summary>
/// Writes small, original ACS 2.x characters for the refactoring regression baseline (AR-F0). Every byte is produced here from
/// first principles; no proprietary character data is used. The layout follows AcsReader exactly (header, names, animation table,
/// image and sound indices).
/// </summary>
internal static class SyntheticAcs
{
    internal sealed record SFrame(ushort Ticks, (int Image, short X, short Y)[] Layers, short Sound = -1, short Exit = -1,
        (int Target, int Percent)[]? Branches = null, byte[]? Mouth = null);
    internal sealed record SAnimation(string Name, byte ReturnType, string ReturnName, SFrame[] Frames, byte[]? Tail = null);

    /// <summary>One 14-byte mouth record.</summary>
    internal static byte[] Mouth(int type, int image, short x, short y, byte replace = 0, byte unknown = 0, byte region = 0, short ux = 0, short uy = 0)
    {
        var b = new byte[14]; b[0] = (byte)type; b[1] = replace; BitConverter.TryWriteBytes(b.AsSpan(2), (ushort)image); b[4] = unknown; b[5] = region;
        BitConverter.TryWriteBytes(b.AsSpan(6), x); BitConverter.TryWriteBytes(b.AsSpan(8), y); BitConverter.TryWriteBytes(b.AsSpan(10), ux); BitConverter.TryWriteBytes(b.AsSpan(12), uy);
        return b;
    }

    /// <summary>Top-down visible indices to the bottom-up, 4-byte padded ACS scanline layout.</summary>
    internal static byte[] Padded(int width, int height, byte[] visible, byte pad)
    {
        int stride = (width + 3) & ~3; var data = new byte[stride * height]; data.AsSpan().Fill(pad);
        for (int y = 0; y < height; y++) visible.AsSpan(y * width, width).CopyTo(data.AsSpan((height - 1 - y) * stride));
        return data;
    }

    /// <summary>An image block: flag 1, dimensions, compression flag, payload and an optional auxiliary region suffix.</summary>
    internal static byte[] Image(int width, int height, byte[] visible, byte key, bool compressed, bool region)
    {
        byte[] padded = Padded(width, height, visible, key);
        byte[] payload = compressed ? AcsImageEncoder.Encode(padded) : padded;
        byte[] suffix = region ? AuxiliaryImageRegion.Encode(padded, width, height, key) : [];
        using var s = new MemoryStream(); using var w = new BinaryWriter(s);
        w.Write((byte)1); w.Write((ushort)width); w.Write((ushort)height); w.Write((byte)(compressed ? 1 : 0)); w.Write((uint)payload.Length); w.Write(payload); w.Write(suffix);
        return s.ToArray();
    }

    /// <summary>An image block the native renderer and CharacterStudio cannot decode (empty-image flag).</summary>
    internal static byte[] UndecodableImage() => [0, 4, 0, 4, 0, 0, 0, 0, 0, 0];

    static void Str(BinaryWriter w, string value) { w.Write((uint)value.Length); if (value.Length > 0) { w.Write(Encoding.Unicode.GetBytes(value)); w.Write((ushort)0); } }
    static byte[] Block(Action<BinaryWriter> write) { using var s = new MemoryStream(); using var w = new BinaryWriter(s); write(w); return s.ToArray(); }

    internal static byte[] Build(ushort width, ushort height, byte key, uint[] palette, IReadOnlyList<(string Name, string[] Animations)> states,
        IReadOnlyList<SAnimation> animations, IReadOnlyList<byte[]> images, IReadOnlyList<byte[]> sounds, Guid id)
    {
        byte[] names = Block(w => { w.Write((ushort)1); w.Write((ushort)1033); Str(w, "Baseline"); Str(w, "Synthetic regression character"); Str(w, ""); });
        byte[] header = Block(w =>
        {
            w.Write((ushort)1); w.Write((ushort)2); w.Write(0u); w.Write((uint)names.Length); w.Write(id.ToByteArray());
            w.Write(width); w.Write(height); w.Write(key); w.Write(0x00000110u); w.Write(2u);
            w.Write((uint)palette.Length); foreach (uint c in palette) w.Write(c);
            w.Write((byte)0);
            w.Write((ushort)states.Count);
            foreach (var (name, list) in states) { Str(w, name); w.Write((ushort)list.Length); foreach (string a in list) Str(w, a); }
        });
        byte[] Animation(SAnimation a) => Block(w =>
        {
            Str(w, a.Name.ToUpperInvariant()); w.Write(a.ReturnType); Str(w, a.ReturnName); w.Write((ushort)a.Frames.Length);
            foreach (var f in a.Frames)
            {
                w.Write((ushort)f.Layers.Length);
                foreach (var (image, x, y) in f.Layers) { w.Write((uint)image); w.Write(x); w.Write(y); }
                w.Write(f.Sound); w.Write(f.Ticks); w.Write(f.Exit);
                var branches = f.Branches ?? []; w.Write((byte)branches.Length);
                foreach (var (target, percent) in branches) w.Write((uint)(target & 0xffff) | ((uint)percent << 16));
                var mouth = f.Mouth ?? []; w.Write((byte)(mouth.Length / 14)); w.Write(mouth);
            }
            w.Write(a.Tail ?? []);
        });
        using var file = new MemoryStream(); using var output = new BinaryWriter(file);
        output.Write(0xabcdabc3u); output.Write(new byte[32]);
        (uint Offset, uint Length) Put(byte[] data) { var p = ((uint)file.Position, (uint)data.Length); output.Write(data); return p; }
        var h = Put(header); var n = Put(names);
        var blocks = animations.Select(a => Put(Animation(a))).ToArray();
        var im = images.Select(Put).ToArray(); var so = sounds.Select(Put).ToArray();
        var ai = Put(Block(w => { w.Write((uint)animations.Count); for (int i = 0; i < animations.Count; i++) { Str(w, animations[i].Name); w.Write(blocks[i].Offset); w.Write(blocks[i].Length); } }));
        byte[] Index((uint Offset, uint Length)[] assets) => Block(w => { w.Write((uint)assets.Length); foreach (var item in assets) { w.Write(item.Offset); w.Write(item.Length); w.Write(0u); } });
        var ii = Put(Index(im)); var si = Put(Index(so));
        file.Position = 4; foreach (var loc in new[] { h, ai, ii, si }) { output.Write(loc.Offset); output.Write(loc.Length); }
        file.Position = h.Offset + 4; output.Write(n.Offset);
        return file.ToArray();
    }

    /// <summary>
    /// The baseline character. Canvas 24 × 20, key index 0. It exercises: overlapping layers (native order, layer 0 in front), a hold
    /// (image-less) frame after and before images, clipping, an undecodable image in the middle of a frame, zero durations, compressed and
    /// uncompressed images, an auxiliary region suffix, a palette entry equal to the key color, branches whose first weight is 0, exits
    /// -1/-2/jumps, named and exit returns, states (usable, partially unusable, unknown), PCM / MS ADPCM / IMA ADPCM sounds, mouth overlays
    /// (all seven shapes, Replace Body, duplicate records, reserved flags, an undecodable overlay image) and an animation whose first frame
    /// has no images. <paramref name="clean"/> replaces the records the compiler refuses (duplicates, reserved flags) so that the
    /// decompile → compile path can be captured too.
    /// </summary>
    internal static byte[] Character(bool clean = false)
    {
        const byte key = 0;
        uint[] palette = [0x00ff00ff, 0x00102030, 0x00c04010, 0x0020a040, 0x00e0e0e0, 0x00ff00ff, 0x00000080];
        byte[] Fill(int w, int h, Func<int, int, byte> at) { var v = new byte[w * h]; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) v[y * w + x] = at(x, y); return v; }
        var images = new List<byte[]>
        {
            Image(8, 6, Fill(8, 6, (x, y) => (byte)((x + y) % 3 == 0 ? 0 : 1 + (x % 2))), key, compressed: false, region: false),   // 0 body
            Image(6, 5, Fill(6, 5, (x, y) => (byte)(x == y ? 0 : 3)), key, compressed: true, region: true),                      // 1 compressed + region
            UndecodableImage(),                                                                                                   // 2 undecodable
            Image(5, 3, Fill(5, 3, (x, y) => (byte)(y == 1 ? 4 : 5)), key, compressed: false, region: false),                    // 3 odd width, key-color duplicate (5)
            Image(4, 2, Fill(4, 2, (x, y) => (byte)(y == 0 ? 6 : 2)), key, compressed: true, region: false),                     // 4 mouth A
            Image(4, 3, Fill(4, 3, (x, y) => (byte)((x + y) % 2 == 0 ? 6 : 0)), key, compressed: false, region: false),          // 5 mouth B
            Image(24, 20, Fill(24, 20, (x, y) => (byte)(x < 2 || y < 2 ? 4 : 0)), key, compressed: true, region: false),         // 6 full-canvas frame
        };
        byte[] allMouths = new[] { 0, 1, 2, 3, 4, 5, 6 }.SelectMany(t => Mouth(t, t % 2 == 0 ? 4 : 5, (short)(6 + t), (short)(7 + t % 3), ux: (short)(t * 3), uy: -1)).ToArray();
        byte[] replaceMouths = Mouth(0, 4, 5, 5, replace: 1).Concat(Mouth(1, 5, 9, 4)).Concat(Mouth(2, 2, 3, 3)).ToArray();
        byte[] oddMouths = Mouth(0, 4, 2, 2).Concat(Mouth(0, 5, 3, 3)).Concat(Mouth(1, 4, 1, 1, unknown: 1)).Concat(Mouth(3, 4, 1, 1, region: 1)).Concat(Mouth(4, 4, 1, 1, replace: 2)).ToArray();
        var animations = new List<SAnimation>
        {
            new("Layers", 2, "", [
                new(10, [(0, 2, 2), (1, 4, 3), (6, 0, 0)]),
                new(10, []),
                new(8, [(3, -2, 18), (0, 20, -3)]),
                new(10, [(1, 1, 1), (2, 3, 3), (0, 5, 5)]),
                new(0, [(0, 0, 0)]),
                new(5, [(3, 10, 10)], Exit: -2),
            ]),
            new("Branchy", 1, "", [
                new(4, [(0, 0, 0)], Exit: 3, Branches: [(2, 0), (1, 40)]),
                new(6, [(1, 2, 2)], Exit: -2, Branches: [(0, 50), (2, 25)]),
                new(5, [(3, 4, 4)], Exit: -1, Branches: [(0, 30)]),
                new(3, [(0, 1, 1)], Exit: -1),
            ]),
            new("ExitMinus2", 1, "", [
                new(5, [(0, 0, 0)], Exit: -2),
                new(0, [], Exit: -2, Branches: [(3, 100)]),
                new(5, [(1, 0, 0)], Exit: -1),
                new(5, [(3, 2, 2)], Exit: -1),
            ]),
            new("NamedReturn", 0, "Rest", [
                new(4, [(6, 0, 0)]),
                new(4, [(0, 3, 3)]),
            ]),
            new("Rest", 2, "", [
                new(6, [(0, 2, 2), (6, 0, 0)], Mouth: allMouths),
                new(6, [(6, 0, 0)], Mouth: replaceMouths),
                new(6, [(0, 2, 2)], Mouth: clean ? replaceMouths[..28] : oddMouths),
                new(4, [], Mouth: allMouths),
            ]),
            new("Sounds", 2, "", [
                new(10, [(0, 0, 0)], Sound: 0),
                new(10, [(1, 0, 0)], Sound: 1),
                new(10, [(3, 0, 0)], Sound: 2),
                new(10, [(0, 1, 1)], Sound: 0),
            ]),
            new("Hold", 2, "", [
                new(5, []),
                new(5, [(1, 3, 3)]),
                new(5, []),
                new(0, []),
                new(5, [(0, 0, 0)]),
            ]),
            new("Looping", 2, "", [
                new(3, [(0, 0, 0)]),
                new(3, [(3, 0, 0)], Exit: -1, Branches: [(0, 70)]),
            ]),
        };
        byte[] Repeat(byte[] block, int count) => Enumerable.Range(0, count).SelectMany(i => block.Select((b, j) => j >= 7 ? (byte)(b + i) : b)).ToArray();
        var sounds = new List<byte[]> { Pcm(1200), MsAdpcm(Repeat([0, 16, 0, 100, 0, 50, 0, 0x1F], 400), 8, 4), ImaAdpcm(Repeat([0, 0, 0, 0, 0x07, 0, 0, 0], 120), 8, 9) };
        var states = new List<(string, string[])>
        {
            ("IDLINGLEVEL1", ["Rest"]),
            ("SPEAKING", ["Missing", "Rest", "Layers"]),
            ("SHOWING", ["Hold"]),
            ("GESTURINGDOWN", ["Nothing"]),
        };
        return Build(24, 20, key, palette, states, animations, images, sounds, Guid.Parse("a5b2c3d4-0000-4000-8000-00000000f00d"));
    }

    // Self-contained copies of the WAVE writers of AudioTests and AdpcmTests, so that the App tests can link this file.
    static byte[] Pcm(int samples)
    {
        using var s = new MemoryStream(); using var w = new BinaryWriter(s);
        w.Write("RIFF"u8); w.Write(36 + samples); w.Write("WAVEfmt "u8); w.Write(16); w.Write((ushort)1); w.Write((ushort)1);
        w.Write(8000); w.Write(8000); w.Write((ushort)1); w.Write((ushort)8); w.Write("data"u8); w.Write(samples); w.Write(new byte[samples]); return s.ToArray();
    }
    static byte[] MsAdpcm(byte[] data, int align, int perBlock)
    {
        short[] c = [256, 0, 512, -256, 0, 0, 192, 64, 240, 0, 460, -208, 392, -232];
        using var s = new MemoryStream(); using var w = new BinaryWriter(s);
        int fmt = 18 + 4 + c.Length * 2;
        w.Write("RIFF"u8); w.Write(4 + 8 + fmt + 8 + data.Length + (data.Length & 1)); w.Write("WAVEfmt "u8); w.Write(fmt);
        w.Write((ushort)2); w.Write((ushort)1); w.Write(8000); w.Write(4096); w.Write((ushort)align); w.Write((ushort)4); w.Write((ushort)(4 + c.Length * 2));
        w.Write((ushort)perBlock); w.Write((ushort)(c.Length / 2)); foreach (short v in c) w.Write(v);
        w.Write("data"u8); w.Write(data.Length); w.Write(data); if ((data.Length & 1) != 0) w.Write((byte)0); return s.ToArray();
    }
    static byte[] ImaAdpcm(byte[] data, int align, int perBlock)
    {
        using var s = new MemoryStream(); using var w = new BinaryWriter(s);
        w.Write("RIFF"u8); w.Write(4 + 8 + 20 + 8 + data.Length); w.Write("WAVEfmt "u8); w.Write(20);
        w.Write((ushort)0x11); w.Write((ushort)1); w.Write(8000); w.Write(4055); w.Write((ushort)align); w.Write((ushort)4); w.Write((ushort)2); w.Write((ushort)perBlock);
        w.Write("data"u8); w.Write(data.Length); w.Write(data); return s.ToArray();
    }
}
