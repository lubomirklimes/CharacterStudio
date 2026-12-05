using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using CharacterRuntime.Pack;
using CharacterStudio.Core.Packaging;
using CharacterStudio.Tests.Baseline;
using Xunit;

namespace CharacterStudio.Tests;

/// <summary>
/// Synthetic fixtures for the CharacterPack authoring tests: small original ACS characters (through <see cref="SyntheticAcs"/>), media
/// bytes for every CP §8 type, CharacterScript texts and a raw ZIP central-directory reader. No proprietary data.
/// </summary>
internal static class PackageTestKit
{
    public static readonly Guid PandaGuid = Guid.Parse("0a1b2c3d-4e5f-4a6b-8c7d-0e1f2a3b4c5d");
    public static readonly Guid OwlGuid = Guid.Parse("f1e2d3c4-b5a6-4978-8a9b-0c1d2e3f4a5b");

    /// <summary>An ACS 2.x character with one 4 × 4 image, the given animations (one frame each) and states.</summary>
    public static byte[] Acs(Guid id, string[] animations, (string Name, string[] Animations)[] states)
    {
        const byte key = 0;
        uint[] palette = [0x00ff00ff, 0x00102030, 0x00c04010, 0x0020a040];
        byte[] visible = [.. Enumerable.Range(0, 16).Select(i => (byte)(i % 4 == 0 ? 0 : 1 + i % 3))];
        var image = SyntheticAcs.Image(4, 4, visible, key, compressed: false, region: false);
        var list = animations.Select(a => new SyntheticAcs.SAnimation(a, 2, "", [new SyntheticAcs.SFrame(10, [(0, 0, 0)])])).ToList();
        return SyntheticAcs.Build(16, 16, key, palette, states, list, [image], [], id);
    }

    public static byte[] PandaAcs() => Acs(PandaGuid, ["Wave", "Happy", "RestPose"], [("Showing", ["Wave"]), ("Hiding", ["Happy"])]);
    public static byte[] OwlAcs() => Acs(OwlGuid, ["Wave", "Hoot"], [("Showing", ["Hoot"]), ("Hiding", ["Wave"])]);

    public static string GuidText(Guid g) => g.ToString("D");

    public static PackageCharacter Panda(string id = "panda") => new() { Id = id, Bytes = PandaAcs(), Guid = GuidText(PandaGuid) };
    public static PackageCharacter Owl(string id = "owl") => new() { Id = id, Bytes = OwlAcs(), Guid = GuidText(OwlGuid) };

    // ───────────────────────── scripts ─────────────────────────

    public const string MainScript = "Version 1.0\r\n\r\nDim P As Character\r\n\r\nPublic Sub Main()\r\n    Set P = LoadCharacter(\"panda\")\r\n    P.Show\r\n    P.Play \"Wave\"\r\nEnd Sub\r\n";

    public const string HostScript = "Version 1.0\r\n\r\nDim G As Character\r\n\r\nPublic Sub Main()\r\n    Set G = HostCharacter(\"guide\")\r\n    G.Show\r\n    G.Speak \"Hello\"\r\nEnd Sub\r\n";

    public const string MissingCharacterScript = "Version 1.0\r\n\r\nDim P As Character\r\n\r\nPublic Sub Main()\r\n    Set P = LoadCharacter(\"nope\")\r\n    P.Show\r\nEnd Sub\r\n";

    /// <summary>A script using two characters, a string resource, recorded MP3 and WAV speech and Parallel.</summary>
    public static string DialogueScript(string greetingWord) => $"""
        Version 1.0
        ' {greetingWord}

        Dim P As Character
        Dim O As Character

        Public Sub Main()
            Dim clip As Resource
            Dim wav As Resource
            Dim text As String
            Set P = LoadCharacter("panda")
            Set O = LoadCharacter("owl")
            Set clip = LoadResource("hello-audio")
            Set wav = LoadResource("chime")
            text = LoadResString("greeting")
            P.Show
            O.Show
            P.Speak text, Audio:=clip
            O.Speak "Hoo", Audio:=wav
            Parallel
            Branch
                P.Play "Happy"
            Branch
                O.Play "Hoot"
            End Parallel
        End Sub

        Public Sub Second()
            Set P = LoadCharacter("panda")
            P.Play "Wave"
        End Sub
        """.ReplaceLineEndings("\r\n");

    public static PackageScript Script(string id, string text, string? language = null) => new() { Id = id, Language = language, Bytes = Utf8(text) };

    // ───────────────────────── media ─────────────────────────

    public static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);

    /// <summary>A valid 1 × 1 RGBA PNG (signature, IHDR, IDAT, IEND with correct CRCs).</summary>
    public static byte[] Png(byte red = 200)
    {
        using var s = new MemoryStream();
        s.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        void Chunk(string type, byte[] data)
        {
            Span<byte> len = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(len, (uint)data.Length); s.Write(len);
            byte[] typed = [.. Encoding.ASCII.GetBytes(type), .. data];
            s.Write(typed);
            Span<byte> crc = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(typed)); s.Write(crc);
        }
        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr, 1); BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4), 1);
        ihdr[8] = 8; ihdr[9] = 6;
        Chunk("IHDR", ihdr);
        using (var raw = new MemoryStream())
        {
            using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true)) z.Write([0, red, 10, 20, 255]);
            Chunk("IDAT", raw.ToArray());
        }
        Chunk("IEND", []);
        return s.ToArray();
    }

    static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint c = 0xFFFFFFFF;
        foreach (byte b in data)
        {
            c ^= b;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        }
        return ~c;
    }

    /// <summary>SOI, an APP0/JFIF segment and EOI: enough for the CP §8 content check (SOI marker FF D8 FF).</summary>
    public static byte[] Jpeg() => [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0, 0xFF, 0xD9];

    /// <summary>A PCM RIFF/WAVE file: mono, <paramref name="rate"/> Hz, <paramref name="bits"/> bits, <paramref name="samples"/> samples.</summary>
    public static byte[] Wav(int samples = 800, int rate = 8000, int bits = 8)
    {
        int block = bits / 8, data = samples * block;
        using var s = new MemoryStream(); using var w = new BinaryWriter(s);
        w.Write("RIFF"u8); w.Write(36 + data); w.Write("WAVEfmt "u8); w.Write(16); w.Write((ushort)1); w.Write((ushort)1);
        w.Write(rate); w.Write(rate * block); w.Write((ushort)block); w.Write((ushort)bits);
        w.Write("data"u8); w.Write(data);
        for (int i = 0; i < samples; i++) { if (bits == 8) w.Write((byte)(128 + (i % 16) - 8)); else w.Write((short)((i % 32 - 16) * 100)); }
        return s.ToArray();
    }

    /// <summary><paramref name="frames"/> MPEG-1 Layer III frames, 128 kbps, 44.1 kHz, no padding (417 bytes each, zero payload).</summary>
    public static byte[] Mp3(int frames = 20)
    {
        var bytes = new byte[417 * frames];
        for (int i = 0; i < frames; i++) { bytes[i * 417] = 0xFF; bytes[i * 417 + 1] = 0xFB; bytes[i * 417 + 2] = 0x90; bytes[i * 417 + 3] = 0x00; }
        return bytes;
    }

    /// <summary>⌊frames × 1152 × 1000 ÷ 44100⌋ (CP §8.1).</summary>
    public static int Mp3EstimateMs(int frames) => (int)((long)frames * 1152 * 1000 / 44100);

    public static PackageResource Resource(string id, string type, byte[] bytes, string? language = null, int? durationMs = null)
        => new() { Id = id, Type = type, Bytes = bytes, Language = language, DurationMs = durationMs };

    /// <summary>Valid bytes for each media type of CP §8.</summary>
    public static byte[] ValidBytes(string type) => type switch
    {
        "image/png" => Png(),
        "image/jpeg" => Jpeg(),
        "audio/wav" => Wav(),
        "audio/mpeg" => Mp3(),
        "text/plain" => Utf8("Plain text, příliš žluťoučký kůň.\n"),
        "text/markdown" => Utf8("# Title\n\nSome *markdown*.\n"),
        "application/json" => Utf8("{\"questions\":[{\"q\":\"2+2\",\"a\":4}]}"),
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    // ───────────────────────── packages ─────────────────────────

    /// <summary>One character and one script: valid at every level.</summary>
    public static PackageContent Simple(string id = "org.example.simple")
        => PackageContent.New(id, "Simple") with { Characters = [Panda()], Scripts = [Script("intro", MainScript)] };

    /// <summary>
    /// A rich package: two characters, three script variants of two ids, every media type, a localized string resource (en, cs, de-CH and
    /// neutral), every optional metadata member.
    /// </summary>
    public static PackageContent Rich()
    {
        int mp3Ms = Mp3EstimateMs(20);
        return new PackageContent
        {
            Metadata = new PackageMetadata
            {
                Id = "org.example.rich-pack",
                Version = "2.1.0-beta.1+build.7",
                Name = PackageText.Localized([new("en", "Rich pack"), new("cs", "Bohatý balíček"), new("de-CH", "Reiches Paket")]),
                Description = PackageText.Plain("A package that uses every member."),
                Authors = [new PackageAuthor("Example Studio", "https://example.org", "studio@example.org"), new PackageAuthor("Solo Author")],
                Copyright = "Copyright 2026 Example Studio",
                License = "MIT OR Apache-2.0",
                LicenseText = "license",
                Languages = ["en", "cs", "de-CH"],
                Preview = "preview",
                Icon = "icon",
                DefaultCharacter = "panda",
                DefaultScript = "dialogue",
                RequiredScriptVersion = "1.0",
            },
            Characters =
            [
                Panda() with
                {
                    Name = PackageText.Localized([new("en", "Panda"), new("cs", "Panda CZ")]),
                    Description = PackageText.Plain("A friendly panda."),
                    Languages = ["en", "cs"], Preview = "preview", Icon = "icon",
                },
                Owl() with { Name = PackageText.Plain("Owl") },
            ],
            Scripts =
            [
                Script("dialogue", DialogueScript("English"), "en") with { Title = PackageText.Localized([new("en", "Dialogue"), new("cs", "Dialog")]) },
                Script("dialogue", DialogueScript("Čeština"), "cs") with { Title = PackageText.Plain("Dialog") },
                Script("intro", MainScript),
            ],
            Resources =
            [
                Resource("preview", "image/png", Png()) with { Description = PackageText.Plain("Preview image") },
                Resource("icon", "image/jpeg", Jpeg()),
                Resource("chime", "audio/wav", Wav()),
                Resource("hello-audio", "audio/mpeg", Mp3(), durationMs: mp3Ms),
                Resource("license", "text/markdown", ValidBytes("text/markdown")),
                Resource("quiz", "application/json", ValidBytes("application/json")),
                Resource("greeting", "text/plain", Utf8("Hello")),
                Resource("greeting", "text/plain", Utf8("Ahoj"), "cs"),
                Resource("greeting", "text/plain", Utf8("Grüezi"), "de-CH") with { Description = PackageText.Localized([new("en", "Swiss greeting"), new("de-CH", "Grüezi")]) },
            ],
        };
    }

    // ───────────────────────── archives ─────────────────────────

    /// <summary>One central directory record of a ZIP archive (APPNOTE 4.3.12).</summary>
    public sealed record CentralRecord(string Name, ushort Flags, ushort Method, ushort Time, ushort Date, uint CompressedSize, uint Size, ushort ExtraLength, uint ExternalAttributes);

    public static IReadOnlyList<CentralRecord> CentralDirectory(byte[] zip)
    {
        int end = zip.Length - 22;
        Assert.Equal(0x06054b50u, BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(end)));
        int count = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(end + 10));
        int p = (int)BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(end + 16));
        var list = new List<CentralRecord>();
        for (int i = 0; i < count; i++)
        {
            var r = zip.AsSpan(p);
            Assert.Equal(0x02014b50u, BinaryPrimitives.ReadUInt32LittleEndian(r));
            int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(r[28..]), extra = BinaryPrimitives.ReadUInt16LittleEndian(r[30..]), comment = BinaryPrimitives.ReadUInt16LittleEndian(r[32..]);
            list.Add(new CentralRecord(Encoding.ASCII.GetString(r.Slice(46, nameLength)), BinaryPrimitives.ReadUInt16LittleEndian(r[8..]),
                BinaryPrimitives.ReadUInt16LittleEndian(r[10..]), BinaryPrimitives.ReadUInt16LittleEndian(r[12..]), BinaryPrimitives.ReadUInt16LittleEndian(r[14..]),
                BinaryPrimitives.ReadUInt32LittleEndian(r[20..]), BinaryPrimitives.ReadUInt32LittleEndian(r[24..]), (ushort)extra, BinaryPrimitives.ReadUInt32LittleEndian(r[38..])));
            p += 46 + nameLength + extra + comment;
        }
        return list;
    }

    /// <summary>Every entry's bytes, read with <see cref="ZipArchive"/>.</summary>
    public static Dictionary<string, byte[]> Entries(byte[] zip)
    {
        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var e in archive.Entries)
        {
            using var s = e.Open(); using var m = new MemoryStream(); s.CopyTo(m); result[e.FullName] = m.ToArray();
        }
        return result;
    }

    /// <summary>A new archive written with <see cref="ZipArchive"/> from (path, bytes) pairs, in the given order.</summary>
    public static byte[] Zip(IEnumerable<(string Path, byte[] Bytes)> entries)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, bytes) in entries)
            {
                var e = zip.CreateEntry(path, CompressionLevel.Optimal);
                using var o = e.Open(); o.Write(bytes);
            }
        return stream.ToArray();
    }

    public static string Describe(IEnumerable<PackageDiagnostic> diagnostics) => string.Join("\n", diagnostics.Select(d => $"{d.Source} {d.Severity} {d.Code} at '{d.Location}' item={d.ItemKind}:{d.ItemId}: {d.Message}"));

    public static PackageValidation AssertValid(PackageContent content, PackValidationLevel level, PackValidationResult expected = PackValidationResult.Valid)
    {
        var v = PackageFiles.Validate(content, level);
        Assert.False(v.HasErrors, Describe(v.Diagnostics));
        Assert.Equal(expected, v.Result);
        return v;
    }

    /// <summary>The single diagnostic with <paramref name="code"/>, asserting that it belongs to <paramref name="item"/>.</summary>
    public static PackageDiagnostic AssertItemDiagnostic(PackageValidation v, string code, PackageItem item)
    {
        var matches = v.Diagnostics.Where(d => d.Code == code).ToArray();
        Assert.True(matches.Length > 0, $"No {code}:\n" + Describe(v.Diagnostics));
        var d = Assert.Single(matches);
        Assert.Equal(item.Key, d.Item);
        Assert.Equal(item.Kind, d.ItemKind);
        Assert.Equal(item.Id, d.ItemId);
        return d;
    }
}

/// <summary>A temporary folder per test class instance, deleted in Dispose.</summary>
public abstract class PackageTempFolder : IDisposable
{
    protected readonly string Temp = Path.Combine(Path.GetTempPath(), "cs-pack-tests-" + Guid.NewGuid().ToString("N"));
    protected PackageTempFolder() => Directory.CreateDirectory(Temp);
    public void Dispose()
    {
        try { Directory.Delete(Temp, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        GC.SuppressFinalize(this);
    }
    protected string Output(string name = "out.charpack") => Path.Combine(Temp, name);
    protected string[] FilesInTemp() => [.. Directory.GetFiles(Temp).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];
}
