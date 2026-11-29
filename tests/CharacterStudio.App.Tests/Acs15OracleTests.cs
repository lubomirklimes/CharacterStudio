using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using CharacterRuntime.Acs;
using CharacterStudio.Tests.Legacy;
using Xunit;

namespace CharacterStudio.App.Tests;

/// <summary>Phase L1 gate: the portable <see cref="CompoundFile"/> reader against Microsoft's own structured-storage implementation
/// (ole32 <c>StgOpenStorage</c>), used only here as a Windows test oracle. Synthetic fixtures (CFB v3, v4 and a chained DIFAT) always; the
/// 32 corpus files when AGENTSTUDIO_CORPUS is set. Compared: stream name set, lengths and SHA-256.</summary>
public sealed class Acs15OracleTests
{
    static SortedSet<string> Portable(byte[] bytes)
    {
        var cfb = CompoundFile.Open(bytes);
        return new(cfb.Streams.Select(s => $"{s.Name}\t{s.Length}\t{Convert.ToHexString(SHA256.HashData(cfb.Read(s)))}"), StringComparer.Ordinal);
    }

    static SortedSet<string> Ole32(string path)
    {
        Assert.Equal(0, StgOpenStorage(path, IntPtr.Zero, 0x00000020, IntPtr.Zero, 0, out var storage)); // STGM_READ | STGM_SHARE_DENY_WRITE
        var result = new SortedSet<string>(StringComparer.Ordinal);
        try
        {
            storage.EnumElements(0, IntPtr.Zero, 0, out var elements);
            var buffer = new STATSTG[1];
            while (elements.Next(1, buffer, out uint got) == 0 && got == 1)
            {
                if (buffer[0].type != 2) continue; // storages: their streams are not root streams
                storage.OpenStream(buffer[0].pwcsName, IntPtr.Zero, 0x10, 0, out var stream);
                var data = new byte[buffer[0].cbSize]; int at = 0; IntPtr read = Marshal.AllocHGlobal(4);
                try { while (at < data.Length) { var chunk = new byte[Math.Min(1 << 20, data.Length - at)]; stream.Read(chunk, chunk.Length, read); int n = Marshal.ReadInt32(read); if (n == 0) break; chunk.AsSpan(0, n).CopyTo(data.AsSpan(at)); at += n; } }
                finally { Marshal.FreeHGlobal(read); Marshal.ReleaseComObject(stream); }
                result.Add($"{buffer[0].pwcsName}\t{at}\t{Convert.ToHexString(SHA256.HashData(data.AsSpan(0, at)))}");
            }
            Marshal.ReleaseComObject(elements);
        }
        finally { Marshal.ReleaseComObject(storage); }
        return result;
    }

    [Fact]
    public void SyntheticFixturesIncludingVersion4AndDifatMatchOle32()
    {
        string folder = Path.Combine(Path.GetTempPath(), "acs15-oracle-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var nested = CfbWriter.Write([("char.acf", new byte[64]), ("big", new byte[9000])], nested: new("Inner", [("hidden", new byte[100])]));
            foreach (var (name, bytes) in Acs15Fixtures.All().Append(("nested.cfb", nested)))
            {
                string path = Path.Combine(folder, name); File.WriteAllBytes(path, bytes);
                Assert.Equal(Ole32(path), Portable(bytes));
            }
        }
        finally { foreach (string f in Directory.GetFiles(folder)) File.Delete(f); Directory.Delete(folder); }
    }

    [LocalCorpusFact]
    public void AllCorpusStreamsMatchOle32()
    {
        int streams = 0, files = 0; var seen = new HashSet<string>(StringComparer.Ordinal);
        string root = Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        foreach (string path in Directory.EnumerateFiles(root, "*.acs", new EnumerationOptions { RecurseSubdirectories = true, MatchCasing = MatchCasing.CaseInsensitive }))
        {
            byte[] bytes = File.ReadAllBytes(path);
            if (!CompoundFile.HasSignature(bytes) || !seen.Add(Convert.ToHexString(SHA256.HashData(bytes)))) continue;
            files++;
            var expected = Ole32(path);
            Assert.Equal(expected, Portable(bytes));
            streams += expected.Count;
        }
        Assert.Equal((32, 913), (files, streams));
    }

    [ComImport, Guid("0000000d-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumSTATSTG
    {
        [PreserveSig] int Next(uint celt, [Out, MarshalAs(UnmanagedType.LPArray)] STATSTG[] rgelt, out uint fetched);
        void Skip(uint celt); void Reset(); void Clone(out IEnumSTATSTG e);
    }
    [ComImport, Guid("0000000b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IStorage
    {
        void CreateStream(string name, uint mode, uint r1, uint r2, out IStream s);
        void OpenStream([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr r1, uint mode, uint r2, out IStream s);
        void CreateStorage(string name, uint mode, uint r1, uint r2, out IStorage s);
        void OpenStorage(string name, IntPtr priority, uint mode, IntPtr exclude, uint r, out IStorage s);
        void CopyTo(uint n, IntPtr exclude, IntPtr snb, IStorage destination);
        void MoveElementTo(string name, IStorage destination, string newName, uint flags);
        void Commit(uint flags); void Revert();
        void EnumElements(uint r1, IntPtr r2, uint r3, out IEnumSTATSTG e);
    }
    [DllImport("ole32.dll", CharSet = CharSet.Unicode)]
    static extern int StgOpenStorage(string name, IntPtr priority, uint mode, IntPtr exclude, uint reserved, out IStorage storage);
}
