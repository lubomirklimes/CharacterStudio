using System.Buffers.Binary;
using CharacterRuntime.Acs;
using CharacterStudio.Core;
using Xunit;

namespace CharacterStudio.Tests;

/// <summary>3B-2 (DI-INDEX-READER): the ACS decoder (<see cref="AcsDocument"/>) and decompile (<see cref="ProjectStore"/>) share the
/// low-level image-record parsing (<c>ImageRecordFormat</c>) but keep their own resource limits, error codes and messages. The
/// expected outcomes were captured from the separate implementations before they were consolidated (malformed-file handling unchanged).</summary>
public sealed class ImageRecordParsingTests
{
    static readonly uint[] Palette = [0x000000, 0xff0000, 0x00ff00, 0x0000ff];
    static byte[] Record(byte flag, int width, int height, byte compression, uint? declared, byte[] payload, byte[]? suffix = null, int? truncate = null)
    {
        var r = new byte[10 + payload.Length + (suffix?.Length ?? 0)];
        r[0] = flag; BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(1), (ushort)width); BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(3), (ushort)height);
        r[5] = compression; BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(6), declared ?? (uint)payload.Length);
        payload.CopyTo(r, 10); suffix?.CopyTo(r, 10 + payload.Length);
        return truncate is int n ? r[..n] : r;
    }
    static byte[] Raw(int w, int h, byte value = 1) => Enumerable.Repeat(value, ((w + 3) & ~3) * h).ToArray();
    static readonly byte[] Lz = AcsImageEncoder.Encode(Raw(3, 2, 2));
    static readonly byte[] Region = new byte[8]; // empty auxiliary region envelope (packed 0, expanded 0)

    public static TheoryData<string, byte[], string, string> Cases => new()
    {
        // name, record, ACS outcome, decompile outcome
        { "valid raw", Record(1, 3, 2, 0, null, Raw(3, 2)), "ok 3x2", "ok 3x2 " + Sum(Raw(3, 2)) },
        { "valid lz", Record(1, 3, 2, 1, null, Lz), "ok 3x2", "ok 3x2 " + Sum(Raw(3, 2, 2)) },
        { "valid raw + empty region", Record(1, 3, 2, 0, null, Raw(3, 2), Region), "ok 3x2", "ok 3x2 " + Sum(Raw(3, 2)) },
        { "truncated header", Record(1, 3, 2, 0, null, Raw(3, 2), truncate: 9), "image-bounds: Image header is truncated.", "image-bounds: Truncated source image record." },
        { "flag 0", Record(0, 3, 2, 0, null, Raw(3, 2)), "unsupported-image: Unsupported/empty image flag 0.", "unsupported-image: Decompile requires supported flag-1 raw/LZ indexed images; source is unchanged." },
        { "flag 2", Record(2, 3, 2, 0, null, Raw(3, 2)), "unsupported-image: Unsupported/empty image flag 2.", "unsupported-image: Decompile requires supported flag-1 raw/LZ indexed images; source is unchanged." },
        { "compression 2", Record(1, 3, 2, 2, null, Raw(3, 2)), "unsupported-image: Unknown compression flag 2.", "unsupported-image: Decompile requires supported flag-1 raw/LZ indexed images; source is unchanged." },
        { "zero width", Record(1, 0, 2, 0, null, []), "image-limit: Dimensions 0x2 exceed decode policy or are empty.", "project-limit: Image dimensions exceed project policy." },
        { "too wide", Record(1, 3000, 1, 0, null, []), "image-limit: Dimensions 3000x1 exceed decode policy or are empty.", "project-limit: Image dimensions exceed project policy." },
        { "payload beyond block", Record(1, 3, 2, 0, 99, Raw(3, 2)), "image-bounds: Image payload exceeds its declared asset block.", "image-bounds: Image payload exceeds block." },
        { "raw length mismatch", Record(1, 3, 2, 0, null, Raw(3, 1)), "image-length: Uncompressed scanlines do not match padded dimensions.", "image-length: Wrong padded index length." },
        { "corrupt lz", Record(1, 3, 2, 1, null, [0, 1, 2, 3, 4]), "compression: Missing compressed stream header/trailer.", "compression: Missing compressed stream header/trailer." },
        { "bad region envelope", Record(1, 3, 2, 0, null, Raw(3, 2), [1, 2, 3]), "unsupported-region: Unrecognized auxiliary region envelope.", "ok 3x2 " + Sum(Raw(3, 2)) },
    };
    static string Sum(byte[] b) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(b))[..12];

    static string Acs(byte[] record)
    {
        try { var bitmap = AcsDocument.DecodeImageRecord(record, Palette, 0); return $"ok {bitmap.Width}x{bitmap.Height}"; }
        catch (AcsFormatException ex) { return ex.Code + ": " + ex.Message; }
    }
    static string Decompile(byte[] record)
    {
        try { var (w, h, indices) = ProjectStore.ReadIndices(record, new()); return $"ok {w}x{h} {Sum(indices)}"; }
        catch (AcsFormatException ex) { return ex.Code + ": " + ex.Message; }
    }

    [Theory] [MemberData(nameof(Cases))]
    public void BothCallersKeepTheirOutcomesOverTheSharedParser(string name, byte[] record, string acs, string decompile)
    {
        Assert.True(Acs(record) == acs, $"{name}: ACS {Acs(record)}");
        Assert.True(Decompile(record) == decompile, $"{name}: decompile {Decompile(record)}");
    }

    [CorpusFact] public void RealCharactersDecodeIdenticalIndicesThroughBothCallers()
    {
        string root = Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!; int images = 0;
        foreach (string name in new[] { "Genie.acs", "Merlin.acs", "Victor.acs", "G-Shrek Update.acs" })
        {
            string path = Path.Combine(root, "Best", name); var document = AcsDocument.Open(path); byte[] file = File.ReadAllBytes(path);
            for (uint i = 0; i < document.Character.Images.Length; i++, images++)
            {
                var block = document.Character.Images[i].Block; byte[] record = file.AsSpan((int)block.Offset, (int)block.Size).ToArray();
                var (w, h, padded) = ProjectStore.ReadIndices(record, new());
                var (width, height, visible) = document.DecodeImageIndices(i);
                Assert.Equal((width, height), ((int)w, (int)h));
                int stride = (w + 3) & ~3;
                for (int y = 0; y < h; y++) Assert.True(padded.AsSpan((h - 1 - y) * stride, w).SequenceEqual(visible.AsSpan(y * w, w)), $"{name} image {i} row {y}");
            }
        }
        Assert.True(images > 1000);
    }

    [Fact] public void UndecodableRecordsBecomeTheSamePlaceholdersAndKeepTheirReason()
    {
        // Decompile writes a transparent placeholder and keeps the original bytes elsewhere; the reason text is persisted in the manifest.
        var (w, h, indices, reason) = ProjectStore.ReadOrPlaceholder(Record(1, 3, 2, 1, null, [0, 1, 2, 3, 4]), 4, 0, new());
        Assert.Equal((3, 2), ((int)w, (int)h)); Assert.All(indices, b => Assert.Equal(0, b)); Assert.Equal(8, indices.Length);
        Assert.Equal("compression: Missing compressed stream header/trailer.", reason);
        // A limit failure is not "undecodable": decompile refuses instead of writing a placeholder (caller-specific classification).
        Assert.Throws<AcsFormatException>(() => ProjectStore.ReadOrPlaceholder(Record(1, 3000, 1, 0, null, []), 4, 0, new()));
    }
}
