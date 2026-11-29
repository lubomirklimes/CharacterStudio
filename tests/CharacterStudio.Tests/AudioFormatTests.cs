using System.Buffers.Binary;
using System.Security.Cryptography;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

/// <summary>Phase 5D: A-law, µ-law, IEEE float and MPEG Layer-3 sound records (docs/architecture/AdditionalAudioFormatsVerification.md).</summary>
public sealed class AudioFormatTests
{
    /// <summary>A RIFF/WAVE envelope with the given format chunk body, optional fact chunk and data.</summary>
    internal static byte[] Wave(byte[] fmt, byte[] data, uint? fact = null, bool factAfterData = false)
    {
        using var s = new MemoryStream(); using var w = new BinaryWriter(s);
        w.Write("RIFF"u8); w.Write(0); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(fmt.Length); w.Write(fmt); if (fmt.Length % 2 == 1) w.Write((byte)0);
        void Fact() { if (fact is uint f) { w.Write("fact"u8); w.Write(4); w.Write(f); } }
        if (!factAfterData) Fact();
        w.Write("data"u8); w.Write(data.Length); w.Write(data); if (data.Length % 2 == 1) w.Write((byte)0);
        if (factAfterData) Fact();
        var bytes = s.ToArray(); BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), (uint)(bytes.Length - 8)); return bytes;
    }
    internal static byte[] Format(int tag, int channels, int rate, int bits, int align, int byteRate, int? cbSize = 0, byte[]? extra = null)
    {
        using var s = new MemoryStream(); using var w = new BinaryWriter(s);
        w.Write((ushort)tag); w.Write((ushort)channels); w.Write(rate); w.Write(byteRate); w.Write((ushort)align); w.Write((ushort)bits);
        if (cbSize is int cb) { w.Write((ushort)cb); if (extra != null) w.Write(extra); }
        return s.ToArray();
    }
    static short[] Pcm(WaveAudio clip)
    {
        var b = clip.ToArray(); Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(b, 0, 4)); Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(20)));
        var s = new short[(b.Length - 44) / 2]; for (int i = 0; i < s.Length; i++) s[i] = BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(44 + i * 2)); return s;
    }

    // ---- G.711 ----

    [Fact] public void G711TablesEqualTheReferenceDecoder()
    {
        // SHA-256 of the 256-entry 16-bit little-endian expansion tables produced by CPython audioop.ulaw2lin / alaw2lin (an independent C
        // implementation of the CCITT reference), computed with Python 3.12.4.
        var u = new byte[512]; var a = new byte[512];
        for (int i = 0; i < 256; i++) { BinaryPrimitives.WriteInt16LittleEndian(u.AsSpan(i * 2), WaveCodecs.MuLawToPcm((byte)i)); BinaryPrimitives.WriteInt16LittleEndian(a.AsSpan(i * 2), WaveCodecs.ALawToPcm((byte)i)); }
        Assert.Equal("3DAB54339E520BB2C924826E3B72A917A2B612E9FD12FC867500F1D983A75827", Convert.ToHexString(SHA256.HashData(u)));
        Assert.Equal("E04788D110E58FF8C70C93B8480190D973E3B67876B6119ABBAEC766CC75C174", Convert.ToHexString(SHA256.HashData(a)));
        // Spot values of the G.711 segment tables (µ-law ±32124 extremes, 0xFF/0x7F silence; A-law 0xD5/0x55 = ±8, ±32256 extremes).
        Assert.Equal(-32124, WaveCodecs.MuLawToPcm(0x00)); Assert.Equal(32124, WaveCodecs.MuLawToPcm(0x80)); Assert.Equal(0, WaveCodecs.MuLawToPcm(0xFF)); Assert.Equal(0, WaveCodecs.MuLawToPcm(0x7F));
        Assert.Equal(8, WaveCodecs.ALawToPcm(0xD5)); Assert.Equal(-8, WaveCodecs.ALawToPcm(0x55)); Assert.Equal(-32256, WaveCodecs.ALawToPcm(0x2A)); Assert.Equal(32256, WaveCodecs.ALawToPcm(0xAA));
    }

    [Theory]
    [InlineData(7, 1, 8000)] [InlineData(7, 2, 11025)] [InlineData(6, 1, 8000)] [InlineData(6, 2, 22050)] [InlineData(7, 1, 44100)]
    public void G711SoundsDecodeToPcmWithExactLengthAndDuration(int tag, int channels, int rate)
    {
        int frames = rate / 10; var data = new byte[frames * channels]; for (int i = 0; i < data.Length; i++) data[i] = (byte)(i * 37);
        var clip = WaveAudio.Read(Wave(Format(tag, channels, rate, 8, channels, rate * channels), data, (uint)frames));
        Assert.Equal(tag, clip.SourceCodec); Assert.True(clip.IsDecoded); Assert.Equal(WavePlayableFormat.PcmWave, clip.PlayableFormat); Assert.Equal(".wav", clip.FileExtension);
        Assert.Equal(channels, clip.Channels); Assert.Equal(rate, clip.SampleRate); Assert.Equal(16, clip.BitsPerSample); Assert.Equal(frames * 1000.0 / rate, clip.DurationMs, 6);
        var pcm = Pcm(clip); Assert.Equal(data.Length, pcm.Length);
        for (int i = 0; i < data.Length; i++) Assert.Equal(tag == 7 ? WaveCodecs.MuLawToPcm(data[i]) : WaveCodecs.ALawToPcm(data[i]), pcm[i]);
        Assert.Equal(tag == 7 ? "µ-law" : "A-law", clip.CodecName);
    }

    [Fact] public void G711FactLimitsTheLengthAndMalformedFormatsAreRefused()
    {
        var data = new byte[800];
        Assert.Equal(50, WaveAudio.Read(Wave(Format(7, 1, 8000, 8, 1, 8000), data, 400)).DurationMs, 6);
        Assert.Equal(50, WaveAudio.Read(Wave(Format(7, 1, 8000, 8, 1, 8000), data, 400, factAfterData: true)).DurationMs, 6); // Will.acs order
        Assert.Equal(100, WaveAudio.Read(Wave(Format(7, 1, 8000, 8, 1, 8000), data, 9999)).DurationMs, 6); // a larger fact never extends the data
        Assert.Equal(100, WaveAudio.Read(Wave(Format(7, 1, 8000, 8, 1, 8000, cbSize: null), data)).DurationMs, 6); // 16-byte fmt
        foreach (var fmt in new[] { Format(7, 1, 8000, 16, 2, 16000), Format(7, 1, 8000, 8, 2, 8000), Format(7, 1, 8000, 8, 1, 9000), Format(6, 3, 8000, 8, 3, 24000), Format(6, 1, 1000, 8, 1, 1000) })
            Assert.Throws<ArgumentException>(() => WaveAudio.Read(Wave(fmt, data)));
        Assert.Throws<ArgumentException>(() => WaveAudio.Read(Wave(Format(7, 2, 8000, 8, 2, 16000), [1]))); // no complete stereo frame
        var tooLong = new byte[8000 * 61]; Assert.Throws<NotSupportedException>(() => WaveAudio.Read(Wave(Format(7, 1, 8000, 8, 1, 8000), tooLong)));
        var ok = Wave(Format(6, 1, 8000, 8, 1, 8000), data); foreach (int length in new[] { 12, 30, 44, ok.Length - 1 }) Assert.ThrowsAny<Exception>(() => WaveAudio.Read(ok.AsSpan(0, length)));
    }

    // ---- IEEE float ----

    [Fact] public void FloatConversionRoundsHalfToEvenAndClips()
    {
        Assert.Equal(0, WaveCodecs.FloatToPcm(0)); Assert.Equal(16384, WaveCodecs.FloatToPcm(0.5)); Assert.Equal(-16384, WaveCodecs.FloatToPcm(-0.5));
        Assert.Equal(32767, WaveCodecs.FloatToPcm(1.0)); Assert.Equal(-32768, WaveCodecs.FloatToPcm(-1.0)); Assert.Equal(32767, WaveCodecs.FloatToPcm(3.0));
        Assert.Equal(0, WaveCodecs.FloatToPcm(0.5 / 32768)); Assert.Equal(2, WaveCodecs.FloatToPcm(1.5 / 32768)); Assert.Equal(2, WaveCodecs.FloatToPcm(2.5 / 32768));
        Assert.Equal(0, WaveCodecs.FloatToPcm(double.NaN)); Assert.Equal(32767, WaveCodecs.FloatToPcm(double.PositiveInfinity)); Assert.Equal(-32768, WaveCodecs.FloatToPcm(double.NegativeInfinity));
    }

    [Theory] [InlineData(32, 1, 44100)] [InlineData(32, 2, 22050)] [InlineData(64, 1, 8000)]
    public void FloatSoundsDecodeToPcm(int bits, int channels, int rate)
    {
        int frames = rate / 20, size = bits / 8; var values = new double[frames * channels]; var data = new byte[values.Length * size];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = Math.Sin(i * 0.01) * 1.2; // includes clipped samples
            if (bits == 32) BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(i * 4), (float)values[i]); else BinaryPrimitives.WriteDoubleLittleEndian(data.AsSpan(i * 8), values[i]);
        }
        // Corpus variant: 16-byte fmt (no cbSize), fact and a PEAK chunk are tolerated.
        var clip = WaveAudio.Read(Wave(Format(3, channels, rate, bits, channels * size, rate * channels * size, cbSize: null), data, (uint)frames));
        Assert.Equal("IEEE float", clip.CodecName); Assert.True(clip.IsDecoded); Assert.Equal(frames * 1000.0 / rate, clip.DurationMs, 6);
        var pcm = Pcm(clip); Assert.Equal(values.Length, pcm.Length);
        for (int i = 0; i < values.Length; i++) Assert.Equal(WaveCodecs.FloatToPcm(bits == 32 ? (float)values[i] : values[i]), pcm[i]);
        Assert.Throws<ArgumentException>(() => WaveAudio.Read(Wave(Format(3, 1, 8000, 24, 3, 24000), new byte[300])));
        Assert.Throws<ArgumentException>(() => WaveAudio.Read(Wave(Format(3, 1, 8000, 32, 4, 8000), new byte[400])));
    }

    // ---- MPEG Layer-3 ----

    /// <summary>A Layer III frame header (sync, version, layer III, no CRC, bitrate index, rate index, padding, channel mode) and zero payload.</summary>
    internal static byte[] Mp3Frame(int versionBits, int bitrateIndex, int rateIndex, bool padding, bool mono)
    {
        uint h = 0xFFE00000u | (uint)versionBits << 19 | 1u << 17 | 1u << 16 | (uint)bitrateIndex << 12 | (uint)rateIndex << 10 | (padding ? 1u << 9 : 0) | (mono ? 3u << 6 : 0);
        var header = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(header, h);
        var parsed = MpegAudioFrames.TryHeader(header)!.Value; var frame = new byte[parsed.Length]; header.CopyTo(frame, 0); return frame;
    }
    internal static byte[] Mp3Format(int channels, int rate, int byteRate) => Format(0x55, channels, rate, 0, 1, byteRate, 12,
        [1, 0, 2, 0, 0, 0, 0x0A, 0x02, 1, 0, 0x71, 0x05]); // MPEGLAYER3WAVEFORMAT: wID 1, fdwFlags 2, nBlockSize 522, nFramesPerBlock 1, nCodecDelay 1393

    [Fact] public void Mp3FrameHeadersGiveLengthRateAndChannels()
    {
        // MPEG-1 160 kbps 44.1 kHz: 144 × 160000 / 44100 = 522 bytes (+1 padded) — the 1,028 corpus records of this variant.
        var f = MpegAudioFrames.TryHeader(Mp3Frame(3, 10, 0, false, false))!.Value;
        Assert.Equal((1, 44100, 160, 2, 522, 1152), (f.Version, f.SampleRate, f.BitrateKbps, f.Channels, f.Length, f.SamplesPerFrame));
        Assert.Equal(523, MpegAudioFrames.TryHeader(Mp3Frame(3, 10, 0, true, false))!.Value.Length);
        // MPEG-2.5 16 kbps 11.025 kHz mono: 72 × 16000 / 11025 = 104 bytes, 576 samples (corpus nBlockSize 104).
        var g = MpegAudioFrames.TryHeader(Mp3Frame(0, 2, 0, false, true))!.Value;
        Assert.Equal((25, 11025, 16, 1, 104, 576), (g.Version, g.SampleRate, g.BitrateKbps, g.Channels, g.Length, g.SamplesPerFrame));
        // MPEG-2 32 kbps 22.05 kHz: 72 × 32000 / 22050 = 104; 16 kHz 16 kbps: 72.
        Assert.Equal(104, MpegAudioFrames.TryHeader(Mp3Frame(2, 4, 0, false, true))!.Value.Length);
        Assert.Equal(72, MpegAudioFrames.TryHeader(Mp3Frame(2, 2, 2, false, true))!.Value.Length);
        Assert.Null(MpegAudioFrames.TryHeader([0xFF, 0xFB, 0xF0, 0x00])); // bitrate index 15
        Assert.Null(MpegAudioFrames.TryHeader([0xFF, 0xFB, 0x00, 0x00])); // free format
        Assert.Null(MpegAudioFrames.TryHeader([0xFF, 0xFD, 0x90, 0x00])); // layer II
        Assert.Null(MpegAudioFrames.TryHeader([0xFF, 0xEB, 0x90, 0x00])); // reserved version
    }

    [Theory] [InlineData(3, 10, 0, false, 44100, 2)] [InlineData(0, 2, 0, true, 11025, 1)] [InlineData(2, 4, 0, true, 22050, 1)] [InlineData(2, 2, 2, true, 16000, 1)]
    public void Mp3SoundsKeepTheStreamAndMeasureCompleteFrames(int version, int bitrate, int rateIndex, bool mono, int rate, int channels)
    {
        var frame = Mp3Frame(version, bitrate, rateIndex, false, mono); int spf = version == 3 ? 1152 : 576;
        var data = Enumerable.Repeat(frame, 20).SelectMany(x => x).Concat(frame.Take(frame.Length / 2)).ToArray(); // + a partial last frame
        // The fact chunk is ignored for MP3 (corpus values are truncated to whole seconds or include encoder delay).
        var wave = Wave(Mp3Format(channels, rate, frame.Length * rate / spf), data, 0);
        var clip = WaveAudio.Read(wave);
        Assert.Equal(WavePlayableFormat.MpegLayer3, clip.PlayableFormat); Assert.Equal(".mp3", clip.FileExtension); Assert.False(clip.IsDecoded);
        Assert.Equal("MPEG Layer-3", clip.CodecName); Assert.Equal(rate, clip.SampleRate); Assert.Equal(channels, clip.Channels); Assert.Equal(0, clip.BitsPerSample);
        Assert.Equal(20.0 * spf * 1000 / rate, clip.DurationMs, 6);
        Assert.Equal(data, clip.ToArray()); // the unchanged data chunk
        Assert.Equal(wave.Length, clip.EnvelopeLength);
        var walk = MpegAudioFrames.Read(data, 1000); Assert.Equal(20, walk.Frames); Assert.Equal(frame.Length / 2, walk.PartialTail); Assert.Equal(0, walk.JunkBytes);
    }

    [Fact] public void MalformedMp3IsRefusedWithAReason()
    {
        var frame = Mp3Frame(3, 10, 0, false, false); var data = Enumerable.Repeat(frame, 4).SelectMany(x => x).ToArray();
        Assert.Contains("disagree", Assert.Throws<ArgumentException>(() => WaveAudio.Read(Wave(Mp3Format(1, 44100, 20000), data))).Message); // mono fmt, stereo frames
        Assert.Contains("disagree", Assert.Throws<ArgumentException>(() => WaveAudio.Read(Wave(Mp3Format(2, 22050, 20000), data))).Message);
        Assert.Throws<ArgumentException>(() => WaveAudio.Read(Wave(Mp3Format(2, 44100, 20000), new byte[5000]))); // no frame at all
        Assert.Throws<ArgumentException>(() => WaveAudio.Read(Wave(Mp3Format(2, 44100, 20000), frame.Take(100).ToArray()))); // only a partial frame
        // Junk between frames is skipped up to a bound; leading junk too.
        var junk = frame.Concat(new byte[300]).Concat(frame).ToArray(); var walk = MpegAudioFrames.Read(junk, 100); Assert.Equal(2, walk.Frames); Assert.Equal(300, walk.JunkBytes);
        Assert.Throws<ArgumentException>(() => MpegAudioFrames.Read(frame.Concat(new byte[MpegAudioFrames.MaxJunkBytes + 1]).Concat(frame).ToArray(), 100));
        // A different sample rate mid-stream is not part of the stream.
        var mixed = frame.Concat(Mp3Frame(3, 10, 1, false, false)).ToArray(); Assert.Equal(1, MpegAudioFrames.Read(mixed, 100).Frames);
        Assert.Throws<NotSupportedException>(() => MpegAudioFrames.Read(data, 3));
        var tooLong = Enumerable.Repeat(frame, 2400).SelectMany(x => x).ToArray(); // 62.7 s
        Assert.Throws<NotSupportedException>(() => WaveAudio.Read(Wave(Mp3Format(2, 44100, 20000), tooLong)));
    }

    // ---- Identification, unsupported codecs and the existing codecs ----

    [Fact] public void InspectIdentifiesEveryCodecWithoutDecoding()
    {
        var gsm = Wave(Format(0x31, 1, 8000, 0, 65, 1625, 2, [0x40, 0x01]), new byte[650]);
        var info = WaveAudio.Inspect(gsm); Assert.Equal(0x31, info.Tag); Assert.Equal("GSM 6.10", info.CodecName); Assert.False(info.IsPlayableCodec); Assert.Equal(650, info.DataBytes);
        Assert.Contains("GSM 6.10", Assert.Throws<NotSupportedException>(() => WaveAudio.Read(gsm)).Message);
        Assert.True(WaveAudio.Inspect(Wave(Format(7, 1, 8000, 8, 1, 8000), new byte[8])).IsPlayableCodec);
        Assert.Equal("Not a RIFF/WAVE record.", WaveAudio.Inspect([1, 2, 3]).Problem); Assert.NotNull(WaveAudio.Inspect(gsm.AsSpan(0, 30)).Problem);
        foreach (int tag in new[] { 1, 2, 3, 6, 7, 0x11, 0x55 }) Assert.True(WaveAudio.IsPlayableCodec(tag));
        foreach (int tag in new[] { 0x22, 0x31, 0x32, 0x70, 0x130, 0x1C07, 0xFFFE }) Assert.False(WaveAudio.IsPlayableCodec(tag));
    }

    [Fact] public void PcmAndAdpcmAreUnchanged()
    {
        var pcm = AudioTests.Pcm(); var clip = WaveAudio.Read(pcm);
        Assert.Equal(pcm, clip.ToArray()); Assert.False(clip.IsDecoded); Assert.Equal(".wav", clip.FileExtension); Assert.Equal(WavePlayableFormat.PcmWave, clip.PlayableFormat);
    }

    [Fact] public async Task RuntimeAudioUsesTheNewFormatsForDurationsAndCueing()
    {
        // An AgentAudio session over an ACS whose two frames use µ-law and MP3 sounds: durations come from the decoded/walked lengths.
        var mu = Wave(Format(7, 1, 8000, 8, 1, 8000), new byte[4000]);
        var frame = Mp3Frame(2, 4, 0, false, true); var mp3 = Wave(Mp3Format(1, 22050, 4000), Enumerable.Repeat(frame, 10).SelectMany(x => x).ToArray());
        var source = new FakeSource([WaveAudio.Read(mu), WaveAudio.Read(mp3)]);
        var played = new List<WaveAudio>();
        using var audio = new AgentAudio(() => new RecordingSink(played), false, () => source.Character) { Enabled = true };
        await audio.PrepareAsync(source, [0], CancellationToken.None);
        Assert.Equal(500, audio.EffectDuration(0, 0), 6); Assert.Equal(10 * 576 * 1000.0 / 22050, audio.EffectDuration(0, 1), 6);
        audio.Process([new(0, 1, "frame", 0, 0)], 0); audio.Process([new(10, 1, "frame", 0, 1)], 10);
        Assert.Equal([7, 0x55], played.Select(p => p.SourceCodec));
    }

    [CorpusFact] public void EveryCorpusRecordOfTheNewFormatsIsReadAndOthersStayIdentified()
    {
        string corpus = Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        var seen = new HashSet<string>(StringComparer.Ordinal); var counts = new Dictionary<int, int>(); var failures = new List<string>(); int unsupported = 0;
        foreach (string file in Directory.EnumerateFiles(corpus, "*.acs", SearchOption.AllDirectories))
        {
            byte[] bytes = File.ReadAllBytes(file); if (!seen.Add(ProjectStore.Hash(bytes))) continue;
            AcsDocument doc; try { doc = AcsDocument.Open(bytes, file); } catch (AcsFormatException) { continue; }
            foreach (var asset in doc.Character.Sounds)
            {
                var record = bytes.AsSpan((int)asset.Block.Offset, (int)asset.Block.Size); var info = WaveAudio.Inspect(record);
                if (info.Tag is not (3 or 6 or 7 or 0x55)) { if (!info.IsPlayableCodec && info.Problem == null) unsupported++; continue; }
                counts[info.Tag] = counts.GetValueOrDefault(info.Tag) + 1;
                try { var clip = WaveAudio.Read(record); Assert.True(clip.DurationMs > 0); if (info.Tag == 0x55) Assert.Equal(info.SampleRate, clip.SampleRate); }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { failures.Add($"{Path.GetFileName(file)}: {ex.Message}"); }
            }
        }
        // tools/AcsResearch/audio_scan.py over the same corpus: 2 float, 1 A-law, 2 µ-law, 1,044 MPEG Layer-3 records.
        Assert.Equal(2, counts[3]); Assert.Equal(1, counts[6]); Assert.Equal(2, counts[7]); Assert.Equal(1044, counts[0x55]);
        Assert.Empty(failures);
        Assert.Equal(24, unsupported); // GSM, ACELP, L&H, TrueSpeech, MSN Audio and one unregistered tag: preserved, identified, not played
    }

    sealed class RecordingSink(List<WaveAudio> played) : IAudioSink
    {
        public void Play(WaveAudio clip, double offsetMs) => played.Add(clip);
        public void Stop() { }
        public void Dispose() { }
    }
    sealed class FakeSource(WaveAudio[] sounds) : ICharacterSource
    {
        public Character Character { get; } = new(2, 1, Guid.Empty, 1, 1, 0, 0x110, 2, [], [0], new(),
            [new("A", "A", 2, "", [new([], 0, 10, -1, [], []), new([], 1, 10, -1, [], [])], 0)], [], [new(new(0, 1), 0), new(new(0, 1), 0)], [], []);
        public CharacterContent Content => throw new NotSupportedException();
        public string Source => "fake";
        public DecodedAnimation DecodeAnimation(int index, CancellationToken cancellation = default) => throw new NotSupportedException();
        public WaveAudio ReadSound(int index) => sounds[index];
        public MouthFrame DecodeMouthFrame(int animation, int frame, MouthShape shape, CancellationToken cancellation = default) => throw new NotSupportedException();
    }
}
