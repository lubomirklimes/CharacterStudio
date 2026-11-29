using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using CharacterRuntime.Acs;

namespace CharacterStudio.Imaging;

/// <summary>Small diagnostic PNG encoder: RGBA8, filter 0, standard zlib, no external dependency.</summary>
public static class PngWriter
{
    public static void Write(Stream output, RgbaBitmap bitmap, CancellationToken cancellation = default)
    {
        output.Write(new byte[] {137,80,78,71,13,10,26,10});
        byte[] header = new byte[13]; BinaryPrimitives.WriteInt32BigEndian(header, bitmap.Width); BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), bitmap.Height); header[8]=8; header[9]=6;
        Chunk(output,"IHDR",header);
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, true))
            for (int y=0; y<bitmap.Height; y++) { cancellation.ThrowIfCancellationRequested(); z.WriteByte(0); z.Write(bitmap.Pixels.Slice(y*bitmap.Width*4,bitmap.Width*4)); }
        cancellation.ThrowIfCancellationRequested();
        Chunk(output,"IDAT",compressed.ToArray()); Chunk(output,"IEND",[]);
    }
    static void Chunk(Stream output,string type,byte[] data)
    {
        Span<byte> word=stackalloc byte[4]; BinaryPrimitives.WriteInt32BigEndian(word,data.Length); output.Write(word);
        byte[] name=Encoding.ASCII.GetBytes(type); output.Write(name); output.Write(data); uint crc=0xffffffff;
        foreach(byte b in name.Concat(data)) { crc^=b; for(int i=0;i<8;i++) crc=(crc>>1)^((crc&1)!=0?0xedb88320u:0); }
        BinaryPrimitives.WriteUInt32BigEndian(word,~crc); output.Write(word);
    }
}
