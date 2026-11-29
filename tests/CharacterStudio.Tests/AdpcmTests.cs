using System.Buffers.Binary;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

public sealed class AdpcmTests
{
    static readonly short[] Coefficients=[256,0,512,-256,0,0,192,64,240,0,460,-208,392,-232];
    public static byte[] MsAdpcm(byte[] data,int align,int perBlock,int? fact=null,short[]? coefficients=null)
    {
        var c=coefficients??Coefficients;using var s=new MemoryStream();using var w=new BinaryWriter(s);
        int fmt=18+4+c.Length*2;int factBytes=fact==null?0:12;
        w.Write("RIFF"u8);w.Write(4+8+fmt+factBytes+8+data.Length+(data.Length&1));w.Write("WAVEfmt "u8);w.Write(fmt);
        w.Write((ushort)2);w.Write((ushort)1);w.Write(8000);w.Write(4096);w.Write((ushort)align);w.Write((ushort)4);w.Write((ushort)(4+c.Length*2));
        w.Write((ushort)perBlock);w.Write((ushort)(c.Length/2));foreach(short v in c)w.Write(v);
        if(fact!=null){w.Write("fact"u8);w.Write(4);w.Write(fact.Value);}
        w.Write("data"u8);w.Write(data.Length);w.Write(data);if((data.Length&1)!=0)w.Write((byte)0);return s.ToArray();
    }
    public static byte[] ImaAdpcm(byte[] data,int align,int perBlock)
    {
        using var s=new MemoryStream();using var w=new BinaryWriter(s);
        w.Write("RIFF"u8);w.Write(4+8+20+8+data.Length);w.Write("WAVEfmt "u8);w.Write(20);
        w.Write((ushort)0x11);w.Write((ushort)1);w.Write(8000);w.Write(4055);w.Write((ushort)align);w.Write((ushort)4);w.Write((ushort)2);w.Write((ushort)perBlock);
        w.Write("data"u8);w.Write(data.Length);w.Write(data);return s.ToArray();
    }
    static short[] Samples(WaveAudio a){var b=a.ToArray();var r=new short[(b.Length-44)/2];for(int i=0;i<r.Length;i++)r[i]=BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(44+i*2));return r;}
    // predictor 0, delta 16, sample1 100, sample2 50, then nibbles +1 / -1.
    static readonly byte[] MsBlock=[0,16,0,100,0,50,0,0x1F];

    [Fact] public void MicrosoftAdpcmDecodesHandComputedBlockAndKeepsSourceEnvelope()
    {
        byte[] wave=MsAdpcm(MsBlock,8,4);var audio=WaveAudio.Read(wave);
        Assert.Equal([50,100,116,100],Samples(audio));
        Assert.Equal(2,audio.SourceCodec);Assert.True(audio.IsDecoded);Assert.Equal(16,audio.BitsPerSample);Assert.Equal(0.5,audio.DurationMs);
        Assert.Equal(wave.Length,audio.EnvelopeLength);Assert.Equal("Microsoft ADPCM",audio.CodecName);
        // The playable output is a canonical PCM RIFF that the PCM reader accepts unchanged.
        var pcm=WaveAudio.Read(audio.ToArray());Assert.Equal(1,pcm.SourceCodec);Assert.Equal(audio.ToArray(),pcm.ToArray());
    }
    [Fact] public void FactChunkTrimsEncoderPaddingAndPartialMicrosoftBlocksDecodePresentBytes()
    {
        Assert.Equal([50,100,116],Samples(WaveAudio.Read(MsAdpcm(MsBlock,8,4,fact:3))));
        // Block alignment 9 (samples/block 6) with only 8 bytes: the trailing partial block decodes its 4 samples.
        Assert.Equal([50,100,116,100],Samples(WaveAudio.Read(MsAdpcm(MsBlock,9,6))));
    }
    [Fact] public void ImaAdpcmDecodesHandComputedBlockAndIgnoresPartialTrailingBlock()
    {
        byte[] block=[0,0,0,0,0x07,0,0,0];
        Assert.Equal([0,11,13,14,15,16,17,18,19],Samples(WaveAudio.Read(ImaAdpcm(block,8,9))));
        // The Windows IMA codec (ACM) drops a trailing partial block; the portable decoder matches it.
        Assert.Equal(9,Samples(WaveAudio.Read(ImaAdpcm([..block,0,0,0,0,1,2],8,9))).Length);
        Assert.Equal(0x11,WaveAudio.Read(ImaAdpcm(block,8,9)).SourceCodec);
    }
    [Fact] public void UndocumentedOrInconsistentAdpcmHeadersAreRefusedNotGuessed()
    {
        var custom=Coefficients.ToArray();custom[0]=255;
        Assert.Contains("nonstandard",Assert.Throws<NotSupportedException>(()=>WaveAudio.Read(MsAdpcm(MsBlock,8,4,coefficients:custom))).Message);
        Assert.Throws<ArgumentException>(()=>WaveAudio.Read(MsAdpcm(MsBlock,8,5)));
        Assert.Throws<ArgumentException>(()=>WaveAudio.Read(MsAdpcm([9,16,0,100,0,50,0,0x1F],8,4)));
        Assert.Throws<ArgumentException>(()=>WaveAudio.Read(ImaAdpcm([0,0,89,0,0,0,0,0],8,9)));
        Assert.Throws<ArgumentException>(()=>WaveAudio.Read(ImaAdpcm([0,0,0,1,0,0,0,0],8,9)));
        // Phase 5D: MPEG Layer-3 (85) became a supported tag; GSM 6.10 (49) stays unsupported (intentional test change).
        var gsm=AudioTests.Pcm();gsm[20]=0x31;Assert.Contains("codec 49",Assert.Throws<NotSupportedException>(()=>WaveAudio.Read(gsm)).Message);
    }
    [Fact] public void AdpcmReplacementIsStoredVerbatimAndPreviewDecodes()
    {
        string root=Path.Combine(Path.GetTempPath(),"agentstudio-adpcm-"+Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);string source=Path.Combine(root,"fixture.acs"),dir=Path.Combine(root,"project");File.WriteAllBytes(source,ProjectFixture.Create());ProjectStore.Decompile(source,dir);var p=ProjectDocument.Open(dir);byte[] wave=MsAdpcm(MsBlock,8,4);string id=p.Model.Sounds[0].Id;
            p.ReplaceSoundPcm(id,wave);Assert.Equal(wave,p.ReadSound(0));
            Assert.Throws<ArgumentException>(()=>p.ReplaceSoundPcm(id,[..wave,0]));Assert.Equal(wave,p.ReadSound(0));
            p.Save(Path.Combine(root,"saved"));var reopened=ProjectDocument.Open(Path.Combine(root,"saved"));
            Assert.Equal(wave,reopened.ReadSound(0));Assert.Equal([50,100,116,100],Samples(WaveAudio.Read(reopened.ReadSound(0))));
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
