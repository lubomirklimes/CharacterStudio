using System.IO;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Wpf;
using CharacterStudio.App;
using CharacterStudio.Imaging;

namespace CharacterStudio.App.Tests;

/// <summary>3A-2 (DI-AUDIO-PATH): WPF audio output writes its WAV files into a folder it owns under the temporary folder (or a folder the
/// host chooses), independent of the working and application directories; disposal deletes exactly those files.</summary>
public sealed class AudioOutputLocationTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-audio-" + Guid.NewGuid().ToString("N"));
    public AudioOutputLocationTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    static WaveAudio Clip()
    {
        using var stream = new MemoryStream(); using var w = new BinaryWriter(stream); w.Write("RIFF"u8); w.Write(836); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((ushort)1); w.Write((ushort)1); w.Write(8000); w.Write(8000); w.Write((ushort)1); w.Write((ushort)8); w.Write("data"u8); w.Write(800); w.Write(new byte[800]);
        return WaveAudio.Read(stream.ToArray());
    }

    [Fact] public void DefaultFolderIsUnderTheTemporaryFolderNotTheApplicationOrWorkingDirectory()
    {
        string temp = Path.GetFullPath(Path.GetTempPath());
        Assert.StartsWith(temp, TemporaryAudioFiles.DefaultRoot, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("artifacts", TemporaryAudioFiles.DefaultRoot, StringComparison.OrdinalIgnoreCase);
        using var files = new TemporaryAudioFiles(); var clip = Clip();
        string path = files.PathOf(clip);
        try
        {
            Assert.StartsWith(Path.GetFullPath(TemporaryAudioFiles.DefaultRoot), path, StringComparison.OrdinalIgnoreCase);
            Assert.False(path.StartsWith(AppContext.BaseDirectory, StringComparison.OrdinalIgnoreCase));
            Assert.False(path.StartsWith(Path.Combine(Environment.CurrentDirectory, "artifacts"), StringComparison.OrdinalIgnoreCase));
            Assert.Equal(clip.ToArray(), File.ReadAllBytes(path));
            Assert.Equal(path, files.PathOf(clip)); // one file per clip instance
        }
        finally { files.Dispose(); }
        Assert.False(File.Exists(path)); Assert.False(Directory.Exists(files.Folder));
    }

    [Fact] public void OverlappingInstancesOwnSeparateFoldersAndDisposeOnlyTheirOwnFiles()
    {
        var first = new TemporaryAudioFiles(root); var second = new TemporaryAudioFiles(root); var clip = Clip();
        string a = first.PathOf(clip), b = second.PathOf(clip);
        Assert.NotEqual(first.Folder, second.Folder); Assert.NotEqual(a, b);
        // An unrelated file in the shared parent and one placed into the first instance's folder are never deleted.
        string unrelated = Path.Combine(root, "unrelated.wav"); File.WriteAllBytes(unrelated, [1, 2, 3]);
        string foreign = Path.Combine(first.Folder!, "foreign.txt"); File.WriteAllText(foreign, "keep");
        first.Dispose(); first.Dispose(); // idempotent
        Assert.False(File.Exists(a)); Assert.True(File.Exists(foreign)); Assert.True(Directory.Exists(first.Folder)); // not deleted recursively
        Assert.True(File.Exists(b)); Assert.True(File.Exists(unrelated));
        Assert.Throws<ObjectDisposedException>(() => first.PathOf(clip));
        second.Dispose(); Assert.False(File.Exists(b)); Assert.False(Directory.Exists(second.Folder)); Assert.True(File.Exists(unrelated));
    }

    [Fact] public void LockedFilesAreLeftBehindWithoutFailingDisposal()
    {
        var files = new TemporaryAudioFiles(root); string path = files.PathOf(Clip());
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) files.Dispose();
        Assert.Equal([path], files.LeftBehind); Assert.True(File.Exists(path)); Assert.True(Directory.Exists(files.Folder));
    }

    [Fact] public void NothingIsCreatedBeforeTheFirstClipAndSinkDisposalIsSafe()
    {
        string parent = Path.Combine(root, "unused");
        var sink = new WindowsAudioSink(_ => { }, parent); Assert.Null(sink.AudioFolder);
        sink.Dispose(); sink.Dispose(); Assert.False(Directory.Exists(parent));
        Assert.Throws<ObjectDisposedException>(() => sink.Play(Clip(), 0));
    }

    [Fact] public void DialogFoldersNeverPointIntoTheBuildTreeOrProtectedLocations()
    {
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        Assert.Equal(documents, DialogFolders.ForOutput(null, Path.Combine(root, "missing")));
        Assert.Equal(Path.GetFullPath(root), DialogFolders.ForOutput(Path.Combine(root, "missing"), root));
        // A source opened from a protected corpus is not offered as an output folder.
        foreach (string corpus in ProtectedLocations.Roots.Where(Directory.Exists).Take(1))
        {
            Assert.Equal(documents, DialogFolders.ForOutput(corpus));
            Assert.Equal(Path.GetFullPath(corpus), DialogFolders.ForOpen(corpus)); // reading from it is fine
        }
        Assert.Equal(Path.GetFullPath(root), DialogFolders.Parent(Path.Combine(root, "a.acs")));
    }

    [Fact] public void Mp3ClipsAreWrittenAsTheirUnchangedStreamWithAnMp3ExtensionAndG711AsDecodedWav()
    {
        // Phase 5D: the Windows output plays MPEG Layer-3 through an .mp3 file (Media Foundation decoder) and decoded formats as PCM WAV.
        uint header = 0xFFE00000u | 2u << 19 | 1u << 17 | 1u << 16 | 4u << 12 | 3u << 6; // MPEG-2 Layer III 32 kbps 22.05 kHz mono
        var frame = new byte[104]; System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(frame, header);
        var stream = Enumerable.Repeat(frame, 5).SelectMany(x => x).ToArray();
        static byte[] Wave(byte[] fmt, byte[] data)
        {
            using var s = new MemoryStream(); using var w = new BinaryWriter(s); w.Write("RIFF"u8); w.Write(4 + 8 + fmt.Length + 8 + data.Length); w.Write("WAVE"u8);
            w.Write("fmt "u8); w.Write(fmt.Length); w.Write(fmt); w.Write("data"u8); w.Write(data.Length); w.Write(data); return s.ToArray();
        }
        byte[] Format(int tag, int channels, int rate, int bits, int align, int byteRate, byte[] extra)
        {
            using var s = new MemoryStream(); using var w = new BinaryWriter(s); w.Write((ushort)tag); w.Write((ushort)channels); w.Write(rate); w.Write(byteRate);
            w.Write((ushort)align); w.Write((ushort)bits); w.Write((ushort)extra.Length); w.Write(extra); return s.ToArray();
        }
        var mp3 = WaveAudio.Read(Wave(Format(0x55, 1, 22050, 0, 1, 4000, [1, 0, 2, 0, 0, 0, 104, 0, 1, 0, 0x71, 0x05]), stream));
        var mu = WaveAudio.Read(Wave(Format(7, 1, 8000, 8, 1, 8000, []), new byte[800]));
        using var files = new TemporaryAudioFiles(root);
        string a = files.PathOf(mp3), b = files.PathOf(mu);
        Assert.Equal(".mp3", Path.GetExtension(a)); Assert.Equal(stream, File.ReadAllBytes(a));
        Assert.Equal(".wav", Path.GetExtension(b)); Assert.Equal(mu.ToArray(), File.ReadAllBytes(b)); Assert.Equal(44 + 1600, new FileInfo(b).Length);
        files.Dispose(); Assert.False(File.Exists(a)); Assert.False(File.Exists(b));
    }
}
