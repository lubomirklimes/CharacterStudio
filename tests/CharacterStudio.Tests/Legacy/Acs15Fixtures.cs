using System.Buffers.Binary;
using System.IO;
using System.Text;
using CharacterRuntime.Acs;

namespace CharacterStudio.Tests.Legacy;

/// <summary>
/// Test infrastructure (phase L0): writes small, original ACS 1.5 characters from explicit field lists. Every byte is produced here from
/// the research layout (docs/research/acs15/Acs15DecodedContentSpecification.md) and the published MS-CFB structure; no corpus or
/// third-party character data is used. The LZ payloads use the existing <see cref="AcsImageEncoder"/>. Not production code: the runtime
/// never writes ACS 1.5.
/// </summary>
internal static class Acs15Fixtures
{
    // ---------------------------------------------------------------- decoded content model (explicit fields)
    internal sealed record LMouth(byte Shape, short X, short Y, short W, short H, byte[] Visible, byte Flag = 0, bool Empty = false);
    internal sealed record LFrame(ushort Image, ushort Duration, short Sound = -1, (ushort Target, ushort Percent)[]? Branches = null,
        LMouth[]? Mouths = null, ushort Word6 = 0, ushort Word8 = 0);
    /// <param name="Images">Top-down visible indices of full frames (width × height of the character).</param>
    internal sealed record LAnimation(string Name, string ReturnName, byte[][] Images, LFrame[] Frames, byte[][]? Sounds = null,
        uint? Checksum = null, Func<byte[], byte[]>? DamageDecoded = null, Func<byte[], byte[]>? DamageEncoded = null, byte EnvelopeFlag = 1,
        uint? StreamChecksum = null, byte ImageFlag = 0);
    internal sealed record LTts(Guid Engine, Guid Mode, int Speed, short Pitch);
    internal sealed record LBalloon(byte Lines, byte PerLine, uint Fore, uint Back, uint Border, string Font, int FontHeight, ushort Weight, byte[] Tail);
    internal sealed record LCharacter(ushort Minor, string Name, string Description, ushort Width, ushort Height, byte Transparent, uint Style,
        LTts? Tts, LBalloon? Balloon, uint[] Palette, (string Name, string[] Members)[] States, LAnimation[] Animations, Guid Id, string Extra = "");

    // ---------------------------------------------------------------- primitives
    static void Str(BinaryWriter w, string value) { w.Write((uint)value.Length); w.Write(Encoding.Unicode.GetBytes(value)); } // no terminator (1.5)
    static byte[] Block(Action<BinaryWriter> write) { using var s = new MemoryStream(); using var w = new BinaryWriter(s); write(w); w.Flush(); return s.ToArray(); }

    /// <summary>Top-down visible indices → bottom-up rows padded to 4 bytes (padding filled with <paramref name="pad"/>).</summary>
    internal static byte[] Padded(int width, int height, byte[] visible, byte pad)
    {
        int stride = (width + 3) & ~3; var data = new byte[stride * height]; data.AsSpan().Fill(pad);
        for (int y = 0; y < height; y++) visible.AsSpan(y * width, width).CopyTo(data.AsSpan((height - 1 - y) * stride));
        return data;
    }
    /// <summary>The uncompressed canonical RGNDATA of the non-transparent pixels (via the verified ACS region builder).</summary>
    internal static byte[] Region(byte[] padded, int width, int height, byte key)
    {
        byte[] suffix = AuxiliaryImageRegion.Encode(padded, width, height, key);
        int expanded = BinaryPrimitives.ReadInt32LittleEndian(suffix.AsSpan(4));
        return ImageCompression.Decode(suffix[8..], expanded);
    }
    internal static byte[] Fill(int w, int h, Func<int, int, byte> at) { var v = new byte[w * h]; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) v[y * w + x] = at(x, y); return v; }

    /// <summary>A minimal 8-bit mono PCM RIFF/WAVE file.</summary>
    internal static byte[] Wave(int samples, int rate = 11025, byte seed = 0, bool oddPad = false)
    {
        var pcm = new byte[samples]; for (int i = 0; i < samples; i++) pcm[i] = (byte)(128 + (int)(60 * Math.Sin((i + seed) * 0.3)));
        return Block(w =>
        {
            int data = samples + (samples % 2 == 1 && !oddPad ? 1 : 0);
            w.Write("RIFF"u8); w.Write(4 + 8 + 16 + 8 + data); w.Write("WAVE"u8);
            w.Write("fmt "u8); w.Write(16); w.Write((ushort)1); w.Write((ushort)1); w.Write(rate); w.Write(rate); w.Write((ushort)1); w.Write((ushort)8);
            w.Write("data"u8); w.Write(samples); w.Write(pcm); if (samples % 2 == 1 && !oddPad) w.Write((byte)0);
        });
    }

    // ---------------------------------------------------------------- decoded payloads
    internal static byte[] HeaderPayload(LCharacter c, IReadOnlyList<uint> checksums) => Block(w =>
    {
        w.Write((uint)(0x00010000 | c.Minor));
        w.Write((ushort)c.Animations.Length);
        for (int i = 0; i < c.Animations.Length; i++) { var a = c.Animations[i]; Str(w, a.Name); Str(w, $"anim{i + 1}.aaf"); Str(w, a.ReturnName); w.Write(checksums[i]); }
        w.Write(c.Id.ToByteArray()); Str(w, c.Name); Str(w, c.Description); Str(w, c.Extra);
        w.Write(c.Width); w.Write(c.Height); w.Write(c.Transparent); w.Write(c.Style);
        if ((c.Style & 0x20) != 0) { var t = c.Tts!; w.Write(t.Engine.ToByteArray()); w.Write(t.Mode.ToByteArray()); w.Write(t.Speed); w.Write(t.Pitch); }
        if ((c.Style & 0x200) != 0)
        {
            var b = c.Balloon!; w.Write(b.Lines); w.Write(b.PerLine); w.Write(b.Fore); w.Write(b.Back); w.Write(b.Border); Str(w, b.Font); w.Write(b.FontHeight); w.Write(b.Weight); w.Write(b.Tail);
        }
        w.Write((uint)c.Palette.Length); foreach (uint p in c.Palette) w.Write(p);
        w.Write((ushort)c.States.Length);
        foreach (var (name, members) in c.States) { Str(w, name); w.Write((ushort)members.Length); foreach (string m in members) Str(w, m); }
    });

    internal static byte[] AnimationPayload(LCharacter c, LAnimation a) => Block(w =>
    {
        var sounds = a.Sounds ?? [];
        w.Write((ushort)sounds.Length); foreach (var s in sounds) { w.Write((uint)s.Length); w.Write(s); }
        w.Write((ushort)a.Images.Length);
        foreach (var visible in a.Images)
        {
            byte[] padded = Padded(c.Width, c.Height, visible, c.Transparent), region = Region(padded, c.Width, c.Height, c.Transparent);
            w.Write((uint)padded.Length); w.Write(a.ImageFlag); w.Write(padded); w.Write((uint)region.Length); w.Write(region);
        }
        w.Write((ushort)a.Frames.Length);
        foreach (var f in a.Frames)
        {
            w.Write(f.Image); w.Write(f.Sound); w.Write(f.Duration); w.Write(f.Word6); w.Write(f.Word8);
            var branches = f.Branches ?? []; w.Write((byte)branches.Length); foreach (var (t, p) in branches) w.Write((uint)t | (uint)p << 16);
            var mouths = f.Mouths ?? []; w.Write((byte)mouths.Length);
            foreach (var m in mouths)
            {
                w.Write(m.Shape);
                if (m.Empty) { w.Write(0u); continue; }
                byte[] padded = Padded(m.W, m.H, m.Visible, c.Transparent);
                w.Write((uint)padded.Length); w.Write(m.Flag); w.Write(m.X); w.Write(m.Y); w.Write(m.W); w.Write(m.H); w.Write(padded);
            }
        }
    });

    /// <summary>The compound-file streams of a character: char.acf and anim1..N.aaf with their envelopes.</summary>
    internal static List<(string Name, byte[] Data)> Streams(LCharacter c)
    {
        var checksums = c.Animations.Select((a, i) => a.Checksum ?? (0x5EED0000u + (uint)i * 0x1111u)).ToArray();
        var streams = new List<(string, byte[])>();
        byte[] header = HeaderPayload(c, checksums), encodedHeader = AcsImageEncoder.Encode(header);
        streams.Add(("char.acf", Block(w => { w.Write(0xABCDABC1u); w.Write((uint)header.Length); w.Write((uint)encodedHeader.Length); w.Write(encodedHeader); })));
        for (int i = 0; i < c.Animations.Length; i++)
        {
            var a = c.Animations[i];
            byte[] payload = AnimationPayload(c, a);
            uint declared = (uint)payload.Length;
            if (a.DamageDecoded != null) payload = a.DamageDecoded(payload);
            byte[] encoded = AcsImageEncoder.Encode(payload);
            if (a.DamageEncoded != null) encoded = a.DamageEncoded(encoded);
            uint version = 0x00010000u | c.Minor;
            streams.Add(($"anim{i + 1}.aaf", Block(w => { w.Write(version); w.Write(a.StreamChecksum ?? checksums[i]); w.Write(a.EnvelopeFlag); w.Write(a.DamageDecoded != null ? (uint)payload.Length : declared); w.Write((uint)encoded.Length); w.Write(encoded); })));
        }
        return streams;
    }

    internal static readonly Guid RootClsid = new("BB64DF2F-88E4-11D0-9E87-00C04FD7081F");
    internal static byte[] File(LCharacter c, int cfbVersion = 3, int extraFatSectors = 0) => CfbWriter.Write(Streams(c), cfbVersion, RootClsid, extraFatSectors);

    // ---------------------------------------------------------------- the fixture catalog
    static readonly uint[] Palette16 = [0x00FF00FF, 0x00000000, 0x00800000, 0x00008000, 0x00808000, 0x00000080, 0x00800080, 0x00008080,
        0x00C0C0C0, 0x00808080, 0x00FF0000, 0x0000FF00, 0x00FFFF00, 0x000000FF, 0x00FF00FF, 0x00FFFFFF];
    static uint[] Palette256() => Enumerable.Range(0, 256).Select(i => (uint)((i * 37 & 255) << 16 | (i * 91 & 255) << 8 | (i * 13 & 255))).ToArray();

    /// <summary>1.31 with TTS and balloon (4-byte tail), 256 colours, 22 × 18 frames (padded rows): sounds, an image shared by two
    /// animations and duplicated within one, a blank frame, branches, inline mouths (7 shapes, one per frame of Speak), an empty mouth record,
    /// a zero-frame animation, explicit return names (including one to a missing animation), states.</summary>
    internal static LCharacter Full131()
    {
        const ushort W = 22, H = 18; const byte key = 7;
        byte[] Body(int shift) => Fill(W, H, (x, y) => (byte)(((x - 11) * (x - 11) + (y - 9) * (y - 9) < 60 + shift * 3) ? (byte)(20 + (x + y + shift) % 30) : key));
        byte[] Mouth(int shape) => Fill(6, 3, (x, y) => (byte)((y == 1 || shape == 0) ? 200 + shape : (x + shape) % 2 == 0 ? key : 210));
        LMouth[] Mouths(bool withEmpty) => Enumerable.Range(0, 7).Select(s => s == 6 && withEmpty ? new LMouth(6, 0, 0, 0, 0, [], Empty: true)
            : new LMouth((byte)s, 8, 11, 6, 3, Mouth(s))).ToArray();
        var shared = Body(0);
        return new(31, "Fixture131", "Synthetic ACS 1.5 fixture (TTS + balloon)", W, H, key, 0x00010220,
            new(new Guid("1B6BF831-9299-101B-8A19-265D428C60FF"), new Guid("1B6BF831-9299-101B-8A19-265D428C6003"), -1, 120),
            new(2, 28, 0x00000000, 0x00E1FFFF, 0x00000000, "MS Sans Serif", -13, 400, [0, 0, 1, 0]), Palette256(),
            [("Showing", ["Show"]), ("Speaking", ["Speak"]), ("Idling", ["Idle", "Wave", "Missing"])],
            [
                new("Show", "", [shared, Body(1)], [new(0, 10), new(1, 10), new(0, 12, Sound: 0)], [Wave(301, seed: 1)]),
                new("Speak", "", [Body(2)], [new(0, 10, Mouths: Mouths(false)), new(0, 10, Mouths: Mouths(true))]),
                new("Idle", "IdleReturn", [shared, shared, Body(3)], [new(0, 10, Branches: [(2, 40), (0, 30)]), new(1, 10), new(2, 15, Sound: 1), new(0, 10)], [Wave(120, seed: 2), Wave(301, seed: 1)]),
                new("IdleReturn", "", [Body(4)], [new(0, 8)]),
                new("Wave", "Missing", [Body(5)], [new(0, 10), new(0xFFFF, 10)]),
                new("Hide", "", [Body(6)], [new(0, 10), new(0xFFFF, 10)]),
                new("Empty", "", [], []),
            ], new Guid("0F1E2D3C-4B5A-6978-8796-A5B4C3D2E1F0"));
    }

    /// <summary>1.30 with TTS and balloon (3-byte tail) and Style bit 0x1000.</summary>
    internal static LCharacter Legacy130()
    {
        const ushort W = 16, H = 16; const byte key = 0;
        byte[] Body(int k) => Fill(W, H, (x, y) => (byte)(x >= 3 + k && x < 13 && y >= 2 && y < 14 ? 1 + (x + k) % 12 : key));
        return new(30, "Fixture130", "Synthetic ACS 1.30 fixture", W, H, key, 0x00001220,
            new(new Guid("1B6BF831-9299-101B-8A19-265D428C60FF"), new Guid("1B6BF831-9299-101B-8A19-265D428C6001"), 140, -1),
            new(3, 30, 0x00102030, 0x00FFFFFF, 0x00405060, "Arial", -12, 700, [0, 0, 0]), Palette16,
            [("Showing", ["Show"]), ("Hiding", ["Hide"])],
            [new("Show", "", [Body(0), Body(1)], [new(0, 10), new(1, 10)]), new("Hide", "", [Body(1)], [new(0, 10), new(0xFFFF, 10)])],
            new Guid("11111111-2222-3333-4444-555555555555"));
    }

    /// <summary>1.31 without TTS and balloon (Style 0x110, the EARLREV shape), 16 colours, width a multiple of 4.</summary>
    internal static LCharacter Plain131()
    {
        const ushort W = 12, H = 10; const byte key = 15;
        byte[] Body(int k) => Fill(W, H, (x, y) => (byte)((x + y + k) % 5 == 0 ? key : (x * y + k) % 14));
        return new(31, "Plain", "", W, H, key, 0x00000110, null, null, Palette16, [("Showing", ["Appear"])],
            [new("Appear", "", [Body(0)], [new(0, 10)]), new("Blink", "", [Body(1), Body(2)], [new(0, 5), new(1, 5), new(0, 5)])],
            new Guid("99999999-8888-7777-6666-555555555555"));
    }

    /// <summary>1.31 with damaged and unusual streams: an LZ back-reference before the start of output, an early end marker, malformed
    /// decoded content, a checksum mismatch, non-zero unknown frame words, a non-zero overlay flag, an envelope flag other than 1, a
    /// state and a return that name damaged animations.</summary>
    internal static LCharacter Damaged131()
    {
        const ushort W = 8, H = 8; const byte key = 0;
        byte[] Body(int k) => Fill(W, H, (x, y) => (byte)(x == y || x + k == 7 ? 1 + k % 15 : key));
        // Bits after the leading 0 byte: 1 (match), 0 (6-bit distance) = distance 1 at output position 0 → back-reference before start.
        static byte[] BackReference(byte[] e) { var b = (byte[])e.Clone(); b[1] = 0b0000_0011; return b; }
        // Replace the stream with a literal and the 20-bit end marker while output is still expected.
        static byte[] EarlyEnd(byte[] e)
        {
            var bits = new List<int>(); void Put(int v, int n) { for (int i = 0; i < n; i++) bits.Add(v >> i & 1); }
            Put(0, 1); Put(0x41, 8); Put(0xF, 4); Put(0xFFFFF, 20);
            var bytes = new List<byte> { 0 }; for (int i = 0; i < bits.Count; i += 8) { int v = 0; for (int j = 0; j < 8; j++) v |= (i + j < bits.Count ? bits[i + j] : 1) << j; bytes.Add((byte)v); }
            bytes.AddRange(Enumerable.Repeat((byte)0xFF, 6)); return bytes.ToArray();
        }
        // Declares an image size that is not a full frame.
        static byte[] Malformed(byte[] d) { var b = (byte[])d.Clone(); int at = 2 + 2; BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at), 0x0A0A0A0A); return b; }
        return new(31, "Damaged", "Synthetic damaged-stream fixture", W, H, key, 0x00000110, null, null, Palette16,
            [("Showing", ["Show"]), ("Moving", ["Move", "Broken"])],
            [
                new("Show", "", [Body(0)], [new(0, 10)], DamageEncoded: BackReference),
                new("Move", "MoveReturn", [Body(1)], [new(0, 10, Word6: 3, Word8: 1, Mouths: [new LMouth(0, 1, 1, 3, 2, Fill(3, 2, (x, y) => 2), Flag: 1)])]),
                new("MoveReturn", "", [Body(2)], [new(0, 10)], DamageEncoded: EarlyEnd),
                new("Broken", "", [Body(3)], [new(0, 10)], DamageDecoded: Malformed),
                new("Checked", "", [Body(4)], [new(0, 10)], StreamChecksum: 0xDEADBEEF),
                new("Flagged", "", [Body(5)], [new(0, 10)], EnvelopeFlag: 0),
                new("Fine", "", [Body(6)], [new(0, 10), new(0, 10)]),
            ], new Guid("ABABABAB-CDCD-EFEF-0101-232323232323"));
    }

    /// <summary>Every fixture file with its name: the base characters (CFB v3) plus a CFB version-4 file and a file whose FAT is listed
    /// through a chained DIFAT sector.</summary>
    internal static IEnumerable<(string Name, byte[] Bytes)> All()
    {
        yield return ("fixture131.acs", File(Full131()));
        yield return ("fixture130.acs", File(Legacy130()));
        yield return ("plain131.acs", File(Plain131()));
        yield return ("damaged131.acs", File(Damaged131()));
        yield return ("fixture131-cfb4.acs", File(Full131(), cfbVersion: 4));
        yield return ("fixture131-difat.acs", File(Full131(), extraFatSectors: 120));
    }
}

/// <summary>
/// Minimal MS-CFB writer for test fixtures (versions 3 and 4): root storage, root streams (mini stream for streams below 4,096 bytes),
/// optional nested storage, FAT, mini FAT, directory and DIFAT. <c>extraFatSectors</c> adds FAT sectors that cover no file sector, so that
/// more than 109 FAT sectors exist and the DIFAT continues in a chained DIFAT sector (a structure absent from the legacy corpus).
/// </summary>
internal static class CfbWriter
{
    const uint EndOfChain = 0xFFFFFFFE, Free = 0xFFFFFFFF, FatSect = 0xFFFFFFFD, DifSect = 0xFFFFFFFC, NoStream = 0xFFFFFFFF;

    internal sealed record Nested(string Storage, (string Name, byte[] Data)[] Streams);

    internal static byte[] Write(IReadOnlyList<(string Name, byte[] Data)> streams, int version = 3, Guid? rootClsid = null, int extraFatSectors = 0, Nested? nested = null)
    {
        int ss = version == 4 ? 4096 : 512, perSector = ss / 4;
        // Directory entries: 0 root, root streams, optional storage and its streams.
        var entries = new List<(string Name, byte Type, byte[]? Data)> { ("Root Entry", 5, null) };
        entries.AddRange(streams.Select(s => (s.Name, (byte)2, (byte[]?)s.Data)));
        int storageIndex = -1;
        if (nested != null) { storageIndex = entries.Count; entries.Add((nested.Storage, 1, null)); entries.AddRange(nested.Streams.Select(s => (s.Name, (byte)2, (byte[]?)s.Data))); }
        // Mini stream
        using var mini = new MemoryStream(); var miniFat = new List<uint>(); var start = new uint[entries.Count]; var size = new long[entries.Count];
        for (int i = 1; i < entries.Count; i++)
        {
            var data = entries[i].Data; if (data == null) { start[i] = EndOfChain; continue; }
            size[i] = data.Length;
            if (data.Length >= 4096 || data.Length == 0) { if (data.Length == 0) start[i] = EndOfChain; continue; }
            start[i] = (uint)miniFat.Count; int n = (data.Length + 63) / 64;
            for (int k = 0; k < n; k++) miniFat.Add(k == n - 1 ? EndOfChain : (uint)(miniFat.Count + 1));
            mini.Write(data); mini.Write(new byte[n * 64 - data.Length]);
        }
        byte[] miniBytes = mini.ToArray();
        // Sector plan
        var sectors = new List<byte[]>(); var fat = new List<uint>();
        uint Chain(byte[] data)
        {
            if (data.Length == 0) return EndOfChain;
            int n = (data.Length + ss - 1) / ss; uint first = (uint)sectors.Count;
            for (int k = 0; k < n; k++)
            {
                var s = new byte[ss]; data.AsSpan(k * ss, Math.Min(ss, data.Length - k * ss)).CopyTo(s); sectors.Add(s);
                fat.Add(k == n - 1 ? EndOfChain : (uint)sectors.Count);
            }
            return first;
        }
        for (int i = 1; i < entries.Count; i++) if (entries[i].Data is { Length: >= 4096 } d) start[i] = Chain(d);
        uint miniStart = Chain(miniBytes);
        byte[] miniFatBytes = new byte[miniFat.Count * 4]; for (int i = 0; i < miniFat.Count; i++) BinaryPrimitives.WriteUInt32LittleEndian(miniFatBytes.AsSpan(i * 4), miniFat[i]);
        if (miniFatBytes.Length % ss != 0) { var padded = new byte[(miniFatBytes.Length + ss - 1) / ss * ss]; padded.AsSpan().Fill(0xFF); miniFatBytes.CopyTo(padded, 0); miniFatBytes = padded; }
        uint miniFatStart = Chain(miniFatBytes); int miniFatSectors = miniFatBytes.Length / ss;
        // Directory (root tree: sorted siblings as a balanced binary tree; storage child tree likewise)
        byte[] directory = new byte[(entries.Count * 128 + ss - 1) / ss * ss];
        var left = Enumerable.Repeat(NoStream, entries.Count).ToArray(); var right = (uint[])left.Clone(); var child = (uint[])left.Clone();
        uint Tree(List<int> ids)
        {
            if (ids.Count == 0) return NoStream;
            ids.Sort((a, b) => entries[a].Name.Length != entries[b].Name.Length ? entries[a].Name.Length.CompareTo(entries[b].Name.Length)
                : string.CompareOrdinal(entries[a].Name.ToUpperInvariant(), entries[b].Name.ToUpperInvariant()));
            uint Build(int lo, int hi) { if (lo > hi) return NoStream; int mid = (lo + hi) / 2; int id = ids[mid]; left[id] = Build(lo, mid - 1); right[id] = Build(mid + 1, hi); return (uint)id; }
            return Build(0, ids.Count - 1);
        }
        var rootChildren = Enumerable.Range(1, streams.Count).ToList(); if (storageIndex > 0) rootChildren.Add(storageIndex);
        child[0] = Tree(rootChildren);
        if (storageIndex > 0) child[storageIndex] = Tree(Enumerable.Range(storageIndex + 1, nested!.Streams.Length).ToList());
        for (int i = 0; i < directory.Length / 128; i++)
        {
            var e = directory.AsSpan(i * 128, 128);
            BinaryPrimitives.WriteUInt32LittleEndian(e[68..], NoStream); BinaryPrimitives.WriteUInt32LittleEndian(e[72..], NoStream); BinaryPrimitives.WriteUInt32LittleEndian(e[76..], NoStream);
            if (i >= entries.Count) continue;
            byte[] name = Encoding.Unicode.GetBytes(entries[i].Name); name.CopyTo(e); BinaryPrimitives.WriteUInt16LittleEndian(e[64..], (ushort)(name.Length + 2));
            e[66] = entries[i].Type; e[67] = 1;
            BinaryPrimitives.WriteUInt32LittleEndian(e[68..], left[i]); BinaryPrimitives.WriteUInt32LittleEndian(e[72..], right[i]); BinaryPrimitives.WriteUInt32LittleEndian(e[76..], child[i]);
            if (i == 0) { (rootClsid ?? Guid.Empty).ToByteArray().CopyTo(e[80..]); BinaryPrimitives.WriteUInt32LittleEndian(e[116..], miniStart); BinaryPrimitives.WriteUInt64LittleEndian(e[120..], (ulong)miniBytes.Length); }
            else { BinaryPrimitives.WriteUInt32LittleEndian(e[116..], entries[i].Type == 1 ? 0 : start[i]); BinaryPrimitives.WriteUInt64LittleEndian(e[120..], (ulong)size[i]); }
        }
        uint directoryStart = Chain(directory); int directorySectors = directory.Length / ss;
        // FAT and DIFAT sectors
        int dataSectors = sectors.Count, fatSectors = 0, difatSectors = 0;
        while (true)
        {
            int total = dataSectors + fatSectors + difatSectors;
            int needFat = Math.Max((total + perSector - 1) / perSector, 1) + extraFatSectors;
            int needDifat = needFat > 109 ? (needFat - 109 + perSector - 2) / (perSector - 1) : 0;
            if (needFat == fatSectors && needDifat == difatSectors) break;
            fatSectors = needFat; difatSectors = needDifat;
        }
        uint fatStart = (uint)sectors.Count;
        for (int i = 0; i < fatSectors; i++) { sectors.Add(new byte[ss]); fat.Add(FatSect); }
        uint difatStart = (uint)sectors.Count;
        for (int i = 0; i < difatSectors; i++) { sectors.Add(new byte[ss]); fat.Add(DifSect); }
        var fatAll = new uint[fatSectors * perSector]; Array.Fill(fatAll, Free); fat.CopyTo(fatAll);
        for (int i = 0; i < fatSectors; i++) for (int j = 0; j < perSector; j++) BinaryPrimitives.WriteUInt32LittleEndian(sectors[(int)fatStart + i].AsSpan(j * 4), fatAll[i * perSector + j]);
        var fatIds = Enumerable.Range(0, fatSectors).Select(i => fatStart + (uint)i).ToArray();
        for (int d = 0; d < difatSectors; d++)
        {
            var s = sectors[(int)difatStart + d]; s.AsSpan().Fill(0xFF);
            for (int j = 0; j < perSector - 1; j++) { int k = 109 + d * (perSector - 1) + j; if (k < fatIds.Length) BinaryPrimitives.WriteUInt32LittleEndian(s.AsSpan(j * 4), fatIds[k]); }
            BinaryPrimitives.WriteUInt32LittleEndian(s.AsSpan((perSector - 1) * 4), d == difatSectors - 1 ? EndOfChain : difatStart + (uint)d + 1);
        }
        // Header
        var header = new byte[ss];
        new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(header, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(24), 0x3E); BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(26), (ushort)version);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(28), 0xFFFE); BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(30), (ushort)(version == 4 ? 12 : 9));
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(32), 6);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(40), version == 4 ? (uint)directorySectors : 0);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(44), (uint)fatSectors);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(48), directoryStart);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(56), 4096);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(60), miniFat.Count == 0 ? EndOfChain : miniFatStart);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(64), (uint)(miniFat.Count == 0 ? 0 : miniFatSectors));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(68), difatSectors == 0 ? EndOfChain : difatStart);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(72), (uint)difatSectors);
        for (int i = 0; i < 109; i++) BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(76 + i * 4), i < fatIds.Length ? fatIds[i] : Free);
        using var output = new MemoryStream(); output.Write(header); foreach (var s in sectors) output.Write(s);
        return output.ToArray();
    }
}
