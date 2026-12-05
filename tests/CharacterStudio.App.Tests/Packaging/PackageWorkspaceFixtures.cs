using System.IO;
using System.IO.Compression;
using System.Buffers.Binary;
using System.Text;
using CharacterStudio.App.Tests.Runtime;
using Xunit;

namespace CharacterStudio.App.Tests;

/// <summary>Synthetic fixtures of the Package workspace tests: ACS characters made by SyntheticAcs (RuntimeCharacter, with a chosen GUID),
/// media bytes of every CP §8 type, temporary folders, the two linked view models (silent audio, fake speech, manual frames) and waiting
/// helpers for the dispatcher-bound async work. No proprietary data.</summary>
static class PackageFixtures
{
    public static readonly Guid RuntimeGuid = new("a5b2c3d4-0000-4000-8000-00000000600a");
    public static readonly Guid OwlGuid = new("0b1c2d3e-4f50-4a61-8b72-0c1d2e3f4a01");
    public static readonly Guid FoxGuid = new("0b1c2d3e-4f50-4a61-8b72-0c1d2e3f4a02");

    /// <summary>The synthetic runtime character (Greet, Wave, Talk … and the SHOWING/HIDING/SPEAKING states) with <paramref name="guid"/>.</summary>
    public static byte[] Acs(Guid? guid = null)
    {
        var bytes = RuntimeCharacter.Bytes();
        if (guid is not { } g || g == RuntimeGuid) return bytes;
        byte[] old = RuntimeGuid.ToByteArray();
        int at = bytes.AsSpan().IndexOf(old);
        Assert.True(at >= 0, "the GUID of the synthetic character was not found");
        Assert.Equal(-1, bytes.AsSpan(at + 16).IndexOf(old));
        g.ToByteArray().CopyTo(bytes, at);
        return bytes;
    }

    public static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);

    /// <summary>A valid 1 × 1 RGBA PNG.</summary>
    public static byte[] Png(byte red = 200)
    {
        using var s = new MemoryStream();
        s.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        void Chunk(string type, byte[] data)
        {
            var len = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(len, (uint)data.Length); s.Write(len);
            byte[] typed = [.. Encoding.ASCII.GetBytes(type), .. data];
            s.Write(typed);
            var crc = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(typed)); s.Write(crc);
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

    /// <summary>8 kHz 8-bit mono PCM of <paramref name="ms"/> milliseconds.</summary>
    public static byte[] Wav(int ms = 250) => RuntimeCharacter.Pcm(ms);

    /// <summary><paramref name="frames"/> MPEG-1 Layer III frames, 128 kbps, 44.1 kHz (417 bytes each, zero payload).</summary>
    public static byte[] Mp3(int frames = 20)
    {
        var bytes = new byte[417 * frames];
        for (int i = 0; i < frames; i++) { bytes[i * 417] = 0xFF; bytes[i * 417 + 1] = 0xFB; bytes[i * 417 + 2] = 0x90; }
        return bytes;
    }

    /// <summary>⌊frames × 1152 × 1000 ÷ 44100⌋ (CP §8.1).</summary>
    public static int Mp3EstimateMs(int frames) => (int)((long)frames * 1152 * 1000 / 44100);

    /// <summary>A temporary folder removed on dispose.</summary>
    public sealed class Temp : IDisposable
    {
        public string Root { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cs-package-ws-" + Guid.NewGuid().ToString("N"));
        public Temp() => Directory.CreateDirectory(Root);
        public string Path(params string[] parts) => System.IO.Path.Combine([Root, .. parts]);
        public string Write(string relative, byte[] bytes)
        {
            string p = Path(relative);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(p)!);
            File.WriteAllBytes(p, bytes);
            return p;
        }
        public string Text(string relative, string text) => Write(relative, Utf8(text));
        public void Dispose() { try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    /// <summary>The Script and Package workspaces linked as in the application (manual frames, silent audio, fake speech).</summary>
    public sealed class Harness : IDisposable
    {
        public ManualFrameSource Frames { get; } = new();
        public ScriptWorkspaceViewModel Scripts { get; }
        public PackageWorkspaceViewModel Packages { get; }
        public List<string> Confirms { get; } = [];
        public List<string> Asks { get; } = [];
        public bool ConfirmAnswer { get; set; } = true;
        public bool? AskAnswer { get; set; } = true;
        public string? SavePath { get; set; }

        public Harness(ScriptSettingsStore? settings = null)
        {
            settings ??= new ScriptSettingsStore(null);
            Scripts = new ScriptWorkspaceViewModel(settings, Frames, StageTestSupport.Options());
            Packages = new PackageWorkspaceViewModel(settings, () => Scripts)
            {
                Confirm = (m, _) => { Confirms.Add(m); return ConfirmAnswer; },
                Ask = (m, _) => { Asks.Add(m); return AskAnswer; },
                PickSavePath = (_, _, _) => SavePath,
            };
        }

        public void Dispose() { Packages.Dispose(); Scripts.Dispose(); }

        /// <summary>New package with the Characters group selected (the metadata editor is closed, so its drafts are not committed over
        /// later edits; see <see cref="PackageWorkspaceItemTests.MetadataEditorDoesNotRevertDefaultsSetByAnAdd"/>).</summary>
        public async Task NewAsync()
        {
            Assert.True(await Packages.NewAsync());
            Packages.SelectedNode = Packages.Tree[0].Children[0];
            Assert.Null(Packages.Editor);
        }

        /// <summary>Starts the active document (run or debug) and pumps frames until it ends or suspends.</summary>
        public void Run(bool debug = false)
        {
            (debug ? Scripts.DebugCommand : Scripts.RunCommand).Execute(null);
            Assert.True(Scripts.Session.IsActive, Scripts.Status);
            Pump();
        }

        public void Pump() => StageTestSupport.Pump(Frames, () => !Scripts.Session.IsActive || Scripts.Session.IsSuspended, 16, 3000);

        /// <summary>A valid analysis of the active document (analysis is asynchronous; this analyzes now).</summary>
        public void Analyze()
        {
            var r = Scripts.Validate();
            Assert.True(r is { IsValid: true }, Scripts.Status + " " + string.Join("; ", r?.Diagnostics.Select(d => d.Code + " " + d.Message) ?? []));
        }
    }

    /// <summary>Waits (letting the dispatcher run timers and continuations) until <paramref name="done"/>.</summary>
    public static async Task Until(Func<bool> done, int timeoutMs = 8000)
    {
        var limit = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!done() && DateTime.UtcNow < limit) await Task.Delay(15);
        Assert.True(done(), "condition not reached in time");
    }

    /// <summary>The run's events as (time relative to its <c>script-started</c>, kind, text); the log is on one logical clock across runs.</summary>
    public static IReadOnlyList<(double Time, string Kind, string Text)> Relative(ScriptDebugSession session)
    {
        var events = session.Events.All.ToArray();
        double start = events.Last(e => e.Kind == "script-started").TimeMs;
        long from = events.Last(e => e.Kind == "script-started").Sequence;
        return [.. events.Where(e => e.Sequence >= from).Select(e => (e.TimeMs - start, e.Kind, e.Text))];
    }

    public static string Dump(ScriptDebugSession session) => string.Join("\n", session.Events.All.Select(e => e.ToString()));

    /// <summary>Texts of the script-raised events of the latest run (in order).</summary>
    public static IReadOnlyList<string> Raised(ScriptDebugSession session) => [.. Relative(session).Where(e => e.Kind == "script-raised").Select(e => e.Text)];

    public static string[] TempFiles(string folder) => Directory.GetFiles(folder, "*.tmp", SearchOption.AllDirectories);
}
