using System.Text;

namespace CharacterStudio.Tests;

internal static class ProjectFixture
{
    internal static byte[] Create()
    {
        byte[] Block(Action<BinaryWriter> write) { using var s=new MemoryStream();using var w=new BinaryWriter(s);write(w);return s.ToArray(); }
        void Str(BinaryWriter w,string value) { w.Write((uint)value.Length);if(value.Length>0) { w.Write(Encoding.Unicode.GetBytes(value));w.Write((ushort)0); } }
        byte[] names=Block(w=> { w.Write((ushort)1);w.Write((ushort)0x405);Str(w,"Synthetic");Str(w,"Editable ACS fixture");Str(w,"No proprietary data");w.Write((byte)0x73); });
        byte[] header=Block(w=>
        {
            w.Write((ushort)1);w.Write((ushort)2);w.Write(0u);w.Write((uint)names.Length);w.Write(Guid.Parse("12345678-1234-5678-90ab-1234567890ab").ToByteArray());
            w.Write((ushort)2);w.Write((ushort)2);w.Write((byte)2);w.Write(0x220u);w.Write(0xfedcba98u);
            w.Write(Enumerable.Range(0,38).Select(i=>(byte)i).ToArray());w.Write((byte)1);w.Write((ushort)0x405);Str(w,"Voice");w.Write(0x11223344u);Str(w,"Opaque");
            w.Write(new byte[14]);Str(w,"Font");w.Write(new byte[10]);
            w.Write(3u);w.Write(0xaaff0000u);w.Write(0xbb00ff00u);w.Write(0xcc0000ffu);
            w.Write((byte)1);w.Write(2u);w.Write(new byte[]{8,9});w.Write(3u);w.Write(new byte[]{6,7,8});
            w.Write((ushort)1);Str(w,"Showing");w.Write((ushort)1);Str(w,"Run");w.Write(new byte[]{0xfa,0xfb});
        });
        void Frame(BinaryWriter w,int mode)
        {
            w.Write((ushort)(mode==0?2:mode==1?1:0));
            if(mode<2) { w.Write(0u);w.Write((short)-1);w.Write((short)0); }
            if(mode==0) { w.Write(1u);w.Write((short)1);w.Write((short)-1); }
            w.Write((short)(mode==0?0:mode==1?-2:1));w.Write((ushort)(mode==0?0:mode==1?5:2));w.Write((short)(mode==0?-2:mode==1?-1:1));
            w.Write((byte)(mode==0?1:0));if(mode==0)w.Write(0x00640001u);
            w.Write((byte)(mode==0?1:0));
            if(mode==0) { w.Write((byte)0);w.Write((byte)1);w.Write((ushort)1);w.Write((byte)0x77);w.Write((byte)0);w.Write((short)-3);w.Write((short)4);w.Write((short)-300);w.Write((short)500); }
        }
        byte[] run=Block(w=> { Str(w,"RUN");w.Write((byte)0);Str(w,"Return");w.Write((ushort)3);for(int i=0;i<3;i++)Frame(w,i);w.Write(new byte[]{0xaa,0xbb}); });
        byte[] ret=Block(w=> { Str(w,"RETURN");w.Write((byte)2);Str(w,"");w.Write((ushort)1);Frame(w,1); });
        byte[] Image(byte[] indices)=>Block(w=> { w.Write((byte)1);w.Write((ushort)2);w.Write((ushort)2);w.Write((byte)0);w.Write(8u);w.Write(indices);w.Write(0u);w.Write(0u);w.Write(new byte[]{0xde,0xad}); });
        byte[][] images=[Image([0,1,0xff,0xfe,2,0,0xfd,0xfc]),Image([1,2,0xab,0xcd,0,1,0xef,0x99])];
        byte[][] sounds=[Encoding.ASCII.GetBytes("RIFF\u0001\0\0\0WAVEfmt \u0002ADPCM untouched"),[0x52,0x49,0x46,0x46,0xff,0xff,0xff,0xff,7]];
        using var file=new MemoryStream();using var output=new BinaryWriter(file);output.Write(0xabcdabc3u);output.Write(new byte[32]);
        (uint Offset,uint Length) Put(byte[] data) { var p=((uint)file.Position,(uint)data.Length);output.Write(data);return p; }
        var h=Put(header);var n=Put(names);output.Write(new byte[]{0x81,0x82,0x83});var a=Put(run);var b=Put(ret);
        var im=images.Select(Put).ToArray();var so=sounds.Select(Put).ToArray();
        var ai=Put(Block(w=> { w.Write(2u);Str(w,"Run");w.Write(a.Offset);w.Write(a.Length);Str(w,"Return");w.Write(b.Offset);w.Write(b.Length);w.Write((byte)0x74); }));
        byte[] Index((uint Offset,uint Length)[] assets)=>Block(w=> { w.Write((uint)assets.Length);foreach(var item in assets) { w.Write(item.Offset);w.Write(item.Length);w.Write(0x12345678u); }w.Write((byte)0x75); });
        var ii=Put(Index(im));var si=Put(Index(so));output.Write(new byte[]{0xf1,0xf2});
        file.Position=4;foreach(var loc in new[]{h,ai,ii,si}) { output.Write(loc.Offset);output.Write(loc.Length); }
        file.Position=h.Offset+4;output.Write(n.Offset);return file.ToArray();
    }
}
