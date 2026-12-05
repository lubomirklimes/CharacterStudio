using System.Text;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterStudio.Core.Packaging;

/// <summary>What the ACS reader reports about a character's bytes (CP §5.3: the ACS file is authoritative).</summary>
public sealed record PackageCharacterInfo(CharacterFormat Format, string Guid, string Name, string Description, int Width, int Height,
    IReadOnlyList<string> Animations, IReadOnlyList<string> States, IReadOnlyList<string> Languages, ICharacterSource Source);

/// <summary>What CharacterStudio can tell about a resource's bytes (informational; the SDK's content checks are authoritative).</summary>
public sealed record PackageResourceInfo(string Summary, int? DurationMs, string? Problem);

/// <summary>Helpers for character and resource items: reading ACS metadata with the runtime's readers, ACS snapshots of an editable
/// project (the existing compiler), media types (CP §8) and audio durations.</summary>
public static class PackageAssets
{
    /// <summary>The media types CharacterPack 1.0 defines (CP §8).</summary>
    public static IReadOnlyList<string> MediaTypes { get; } = ["image/png", "image/jpeg", "audio/wav", "audio/mpeg", "text/plain", "text/markdown", "application/json"];

    /// <summary>The media type for a file extension, or null when CP §8 has none.</summary>
    public static string? MediaTypeFor(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".wav" => "audio/wav",
        ".mp3" => "audio/mpeg",
        ".txt" => "text/plain",
        ".md" or ".markdown" => "text/markdown",
        ".json" => "application/json",
        _ => null,
    };

    public static bool IsText(string mediaType) => mediaType is "text/plain" or "text/markdown" or "application/json";
    public static bool IsAudio(string mediaType) => mediaType is "audio/wav" or "audio/mpeg";
    public static bool IsImage(string mediaType) => mediaType is "image/png" or "image/jpeg";

    /// <summary>Opens character bytes with the runtime's readers (ACS 2.x or ACS 1.5 by signature).</summary>
    public static PackageCharacterInfo DescribeCharacter(ReadOnlyMemory<byte> bytes, string sourceName)
    {
        var format = CharacterFile.Detect(bytes.Span);
        var source = CharacterFile.Open(bytes.Span, sourceName);
        var c = source.Character;
        var name = c.Names.FirstOrDefault();
        return new PackageCharacterInfo(format, c.Id.ToString("D"), name?.Name ?? "", name?.Description ?? "", c.Width, c.Height,
            [.. c.Animations.Select(a => a.Name)], [.. c.States.Keys], [.. c.Names.Select(n => LanguageName(n.Language)).Where(n => n.Length > 0).Distinct()], source);
    }

    /// <summary>Reads character bytes; null with the reader's message when they are not a character.</summary>
    public static PackageCharacterInfo? TryDescribeCharacter(ReadOnlyMemory<byte> bytes, string sourceName, out string? problem)
    {
        try { problem = null; return DescribeCharacter(bytes, sourceName); }
        catch (Exception ex) when (ex is AcsFormatException or InvalidDataException or ArgumentException or NotSupportedException or IOException)
        { problem = ex.Message; return null; }
    }

    static string LanguageName(ushort lcid)
    {
        try { return lcid == 0 ? "" : System.Globalization.CultureInfo.GetCultureInfo(lcid).Name; }
        catch (System.Globalization.CultureNotFoundException) { return ""; }
    }

    /// <summary>
    /// An ACS snapshot of an editable character project: the existing compiler writes a new ACS 2.1 file into a private temporary folder,
    /// the bytes are read and the folder is removed. The project itself and its files are not changed.
    /// </summary>
    public static byte[] CompileSnapshot(ProjectDocument project, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        string folder = Path.Combine(Path.GetTempPath(), "CharacterStudio", "pack-snapshot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var result = AcsCompiler.Compile(project, Path.Combine(folder, "character.acs"), cancellation);
            return File.ReadAllBytes(result.Output);
        }
        finally { try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    /// <summary>A short description of resource bytes for the properties panel, the duration of audio, and an obvious problem (a file
    /// that is not of its declared type). The SDK content checks of validation remain authoritative.</summary>
    public static PackageResourceInfo DescribeResource(string mediaType, ReadOnlySpan<byte> bytes)
    {
        string size = FormatSize(bytes.Length);
        switch (mediaType)
        {
            case "audio/wav":
                try
                {
                    var wave = WaveAudio.Read(bytes);
                    return new($"WAVE, {wave.SampleRate} Hz, {wave.DurationMs:0} ms, {size}", (int)Math.Round(wave.DurationMs), null);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { return new($"WAVE, {size}", null, "The runtime's WAVE decoder cannot read the data: " + ex.Message); }
            case "audio/mpeg":
                return EstimateMp3(bytes, out var estimate, out var walk) is { } problem
                    ? new($"MPEG audio, {size}", null, problem)
                    : new($"MPEG Layer III, {walk.SampleRate} Hz, {walk.Frames} frames, about {estimate} ms, {size}", (int)Math.Min(estimate, int.MaxValue), null);
            case "image/png" when bytes.Length >= 24 && bytes.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]):
                return new($"PNG {ReadBigEndian(bytes[16..])} × {ReadBigEndian(bytes[20..])}, {size}", null, null);
            case "image/png":
                return new($"PNG, {size}", null, "The data does not start with the PNG signature.");
            case "image/jpeg":
                return new($"JPEG, {size}", null, bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? null : "The data does not start with the JPEG SOI marker.");
            default:
                bool utf8 = System.Text.Unicode.Utf8.IsValid(bytes);
                return new(utf8 ? $"{CountLines(bytes)} line(s), {size}" : size, null, utf8 ? null : "The text is not valid UTF-8.");
        }
    }

    static int CountLines(ReadOnlySpan<byte> bytes) => bytes.Length == 0 ? 0 : bytes.Count((byte)'\n') + (bytes[^1] == '\n' ? 0 : 1);
    static uint ReadBigEndian(ReadOnlySpan<byte> b) => (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
    public static string FormatSize(long bytes) => bytes < 1024 ? $"{bytes} B" : bytes < 1024 * 1024 ? $"{bytes / 1024.0:0.#} KiB" : $"{bytes / (1024.0 * 1024):0.##} MiB";

    readonly record struct Mp3Walk(int Frames, int SamplesPerFrame, int SampleRate);

    /// <summary>
    /// A suggested <c>durationMs</c> for an MP3 recording: the frame-walk estimate of CP §8.1 (⌊frames × samplesPerFrame × 1000 ÷
    /// sampleRate⌋, from the runtime's public MPEG frame-header reader). It is a default the author can change; the declared value is
    /// what the runtime uses, and deep validation warns when it differs from the estimate.
    /// </summary>
    public static int? SuggestMp3Duration(ReadOnlySpan<byte> bytes) => EstimateMp3(bytes, out var ms, out _) is null && ms is >= 1 and <= 600_000 ? (int)ms : null;

    static string? EstimateMp3(ReadOnlySpan<byte> bytes, out long estimateMs, out Mp3Walk walk)
    {
        estimateMs = 0; walk = default;
        int p = 0;
        if (bytes.StartsWith("ID3"u8))
        {
            // CP §8: ID3v2 versions 2–4 with a synchsafe size
            if (bytes.Length < 10 || bytes[3] is < 2 or > 4 || bytes[4] == 0xFF || (bytes[6] | bytes[7] | bytes[8] | bytes[9]) >= 0x80) return "The ID3v2 tag is malformed.";
            p = 10 + (bytes[6] << 21 | bytes[7] << 14 | bytes[8] << 7 | bytes[9]) + (bytes[3] == 4 && (bytes[5] & 0x10) != 0 ? 10 : 0);
            if (p > bytes.Length) return "The ID3v2 tag is malformed.";
        }
        int end = bytes.Length, tag = end - 128 >= p && bytes[(end - 128)..].StartsWith("TAG"u8) ? end - 128 : -1;
        if (Mp3Header(bytes[p..]) is not { } first) return "No MPEG-1/2 Layer III frame header at the start of the audio.";
        int frames = 0;
        while (p != end && p != tag)
        {
            if (Mp3Header(bytes[p..]) is not { } h || h.Version != first.Version || h.SampleRate != first.SampleRate || (long)p + h.Length > end)
                return $"The MPEG frames do not continue to the end of the data (offset {p}).";
            p += h.Length; frames++;
        }
        walk = new Mp3Walk(frames, first.SamplesPerFrame, first.SampleRate);
        estimateMs = (long)frames * first.SamplesPerFrame * 1000 / first.SampleRate;
        return null;
    }

    /// <summary>An MPEG-1/2 Layer III frame header whose emphasis is not the reserved value 2 (CP §8).</summary>
    static MpegAudioFrames.Header? Mp3Header(ReadOnlySpan<byte> bytes)
        => MpegAudioFrames.TryHeader(bytes) is { Version: 1 or 2 } h && bytes.Length >= 4 && (bytes[3] & 3) != 2 ? h : null;

    /// <summary>Text resource bytes (UTF-8 without a byte-order mark, as typed).</summary>
    public static byte[] EncodeText(string text) => new UTF8Encoding(false).GetBytes(text);
    public static string DecodeText(ReadOnlySpan<byte> bytes) => PackageScripts.DecodeText(bytes);
}
