using System.Buffers.Binary;
using System.Text;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterStudio.Core;

internal static class CompilerSupport
{
    internal static AcsFormatException Unsupported(string detail)=>new("compiler-unsupported",detail);
    internal static void Require(bool value,string detail) {if(!value)throw Unsupported(detail);}
    /// <param name="allowInconsistentStyle">Skip the Style/block agreement check (editing preflight of a project that is being repaired);
    /// the compiler never sets it.</param>
    internal static Dictionary<string,byte[]> Metadata(ProjectDocument project,bool allowInconsistentStyle=false)
    {
        var m=project.Model;var blocks=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        foreach(var o in m.Opaque)
        {
            // Retained configuration of a disabled feature (phase 5A): editor-only, never compiled; checked like an active block.
            if(o.Kind is ProjectDocument.DisabledTtsKind or ProjectDocument.DisabledBalloonKind){ValidateMetadataBlock(o.Kind[..o.Kind.IndexOf('-')],project.ReadBlob(o.Data));continue;}
            Require(o.Kind is "tts" or "balloon" or "icon" or "header-tail" or "file-trailer",$"Opaque block '{o.Id}' kind '{o.Kind}' cannot be safely relocated. No output published.");
            Require(blocks.TryAdd(o.Kind,project.ReadBlob(o.Data)),"Duplicate optional metadata block: "+o.Kind);
        }
        foreach(var (kind,flag) in new[]{("tts",0x20u),("balloon",0x200u)})
            if(!allowInconsistentStyle)Require(blocks.ContainsKey(kind)==((m.Metadata.Style&flag)!=0),$"Style and retained {kind} block disagree; supply exact supported metadata, not guessed defaults.");
        foreach(var pair in blocks)
            ValidateMetadataBlock(pair.Key,pair.Value);
        return blocks;
    }
    /// <summary>Phase 7D F5: exactly one balloon bit and not both voice bits, or Microsoft Agent 6.1 refuses the file (0x80070570). Compile
    /// only: editing, comparison and inspection of an existing project with such a Style stay possible (it can be repaired).</summary>
    internal static void Style(CharacterProject m)
    {
        if(HeaderConventions.NativeStyleProblems(m.Metadata.Style) is {Count:>0} problems)
            throw Unsupported(string.Join("; ",problems)+". Microsoft Agent 6.1 refuses such a character (0x80070570). Use Repair Style in Properties › Character Style (or the Text-to-speech and Word balloon check boxes) to set exactly one balloon bit and at most one voice bit. No output published.");
    }
    internal static void ValidateMetadataBlock(string kind,byte[] bytes)
    {
        var r=new Cursor(bytes);
        switch(kind)
        {
            case "tts":r.Skip(38);byte has=r.U8();Require(has<=1,"Unsupported TTS flag.");if(has==1){r.Skip(2);r.String();r.Skip(4);r.String();}break;
            case "balloon":r.Skip(14);r.String();r.Skip(10);break;
            case "icon":byte present=r.U8();Require(present<=1,"Unsupported icon presence flag.");if(present==1){Dib(r.Bytes(r.U32()));Dib(r.Bytes(r.U32()));}break;
            case "header-tail":int names=r.U16();for(int i=0;i<names;i++){r.Skip(2);r.String();r.String();r.String();}break;
            // Bytes after the last referenced block: nothing points into them, so they are appended unchanged after the last block.
            case "file-trailer":Require(bytes.Length is >0 and <=16*1024*1024,"Invalid trailing file block.");return;
            default:throw Unsupported("Unknown metadata block: "+kind);
        }
        Require(r.End,"Unknown bytes after "+kind+"; relocation is unproven.");
    }
    static void Dib(byte[] b)
    {
        Require(b.Length>=40,"Truncated icon DIB.");
        uint U(int p)=>BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(p));
        int I(int p)=>BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(p));
        int bits=BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(14)),planes=BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(12));
        Require(U(0)==40&&I(4)>0&&I(4)<=256&&I(8)>0&&I(8)<=256&&planes==1&&bits is 1 or 4 or 8 or 24 or 32&&U(16)==0,
            "Only bounded BITMAPINFOHEADER40/uncompressed icon DIBs are relocatable; profile/compressed variants refused.");
        long colors=U(32)!=0?U(32):bits<=8?1L<<bits:0;
        Require(colors<=256,"Icon palette exceeds policy.");long image=((I(4)*(long)bits+31)/32)*4*I(8);
        Require(b.LongLength==40+colors*4+image&&(U(20)==0||U(20)==image),"Unknown icon DIB suffix/size; cannot relocate safely.");
    }
    internal static byte[] ImageSuffix(ProjectDocument project,ProjectImage image,byte[] indices,CancellationToken cancellation=default)
    {
        cancellation.ThrowIfCancellationRequested();
        byte[] raw=project.ReadBlob(image.Original);var (_,_,original)=ProjectStore.ReadIndices(raw,new());
        ImageRecordFormat.TryReadHeader(raw,out var header);byte[] suffix=ImageRecordFormat.Suffix(raw,header).ToArray(); // ReadIndices validated the layout
        if(suffix.Length==0)return new byte[8];
        // Unchanged pixels: the auxiliary bytes (region/mask in any observed variant) are self-contained and are kept verbatim.
        if(original.AsSpan().SequenceEqual(indices))return suffix;
        Require(suffix.Length>=8,"Unknown image suffix: "+image.Id);
        uint packed=BinaryPrimitives.ReadUInt32LittleEndian(suffix),expanded=BinaryPrimitives.ReadUInt32LittleEndian(suffix.AsSpan(4));
        if(packed==0&&expanded==0){Require(suffix.Length==8,"Trailing bytes after empty image region: "+image.Id);return suffix;}
        Require(packed==suffix.Length-8&&expanded is >=32 and <=16*1024*1024,"Unsupported image-region envelope: "+image.Id);
        var data=ImageCompression.Decode(suffix[8..],(int)expanded,cancellation);
        uint U(int p)=>BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(p));
        int I(int p)=>BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p));
        Require(U(0)==32&&U(4)==1&&U(8)<=100_000&&data.LongLength==32L+U(8)*16L&&U(12)<=16*1024*1024,
            "Region is not the supported pointer-free rectangle layout: "+image.Id);
        int minX=int.MaxValue,minY=int.MaxValue,maxX=0,maxY=0;
        for(int p=32;p<data.Length;p+=16)
        {
            cancellation.ThrowIfCancellationRequested();
            int left=I(p),top=I(p+4),right=I(p+8),bottom=I(p+12);
            Require(left>=0&&top>=0&&left<right&&top<bottom&&right<=image.Width&&bottom<=image.Height,"Nonlocal/invalid image region rectangle: "+image.Id);
            minX=Math.Min(minX,left);minY=Math.Min(minY,top);maxX=Math.Max(maxX,right);maxY=Math.Max(maxY,bottom);
        }
        if(U(8)==0)minX=minY=0;
        Require(I(16)==minX&&I(20)==minY&&I(24)==maxX&&I(28)==maxY,"Unknown region bounds: "+image.Id);
        // Historical nRgnSize inconsistencies are preserved, never normalized or claimed valid for GDI.
        if(original.AsSpan().SequenceEqual(indices))return suffix;
        try
        {
            AuxiliaryImageRegion.ValidateSource(suffix,original,image.Width,image.Height,project.Model.Metadata.TransparentIndex,cancellation);
            return AuxiliaryImageRegion.Encode(indices,image.Width,image.Height,project.Model.Metadata.TransparentIndex,cancellation);
        }
        catch(AcsFormatException ex){throw Unsupported("Image "+image.Id+" retained region cannot be regenerated: "+ex.Message);}
    }
    internal static void Controls(CharacterProject m)
    {
        Require(m.Metadata.Major==2&&m.Metadata.Minor<=1,"Supported compiler header fields are 2.0/2.1 only.");
        Require(m.Metadata.Names.Count<=ushort.MaxValue&&m.States.Count<=ushort.MaxValue,"Metadata counts cannot fit ACS u16 fields.");
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var a in m.Animations)Require(a.Name.Length>0&&names.Add(a.Name),"Empty/ambiguous animation index name: "+a.Name);
        // Unresolved state entries are plain strings kept verbatim; ProjectDiagnostics reports them (the runtime skips them).
        foreach(var a in m.Animations)
        {
            Require(a.Tail.Length==0,"Animation '"+a.Name+"' has unknown trailing bytes; relocation is unproven.");
            Require(a.ReturnType<=2,"Unknown return type: "+a.Name);
            // Unresolved/self named returns and exit fields past the last frame are representable and kept verbatim;
            // ProjectDiagnostics reports them as native-runtime concerns instead of refusing compilation.
            foreach(var f in a.Frames)
            {
                // Phase 8 (7C N5, 7D A3/A4): exit values below -2, out-of-range exit and branch targets and branch sums above 100 % are
                // representable and accepted by Microsoft Agent 6.1 and CharacterRuntime; they are kept verbatim and ProjectDiagnostics reports them.
                Require(f.SoundSentinel is -1 or -2,"Unsupported negative sound sentinel: "+a.Name);
                var mouths=MouthOverlayRecords.Read(f.MouthRecords);
                Require(mouths.Count<=7&&mouths.All(r=>r.Type<=6&&r.ReplaceFlag<=1)&&mouths.Select(r=>r.Type).Distinct().Count()==mouths.Count,
                    "Unsupported mouth flags/types/duplicates: "+a.Name);
            }
        }
    }
    internal sealed class Cursor(byte[] bytes)
    {
        int position;
        public bool End=>position==bytes.Length;
        public byte[] Bytes(uint count) {Require(count<=int.MaxValue&&count<=bytes.Length-position,"Truncated optional metadata.");var b=bytes.AsSpan(position,(int)count).ToArray();position+=(int)count;return b;}
        public void Skip(uint count)=>Bytes(count);
        public byte U8()=>Bytes(1)[0];
        public ushort U16()=>BinaryPrimitives.ReadUInt16LittleEndian(Bytes(2));
        public uint U32()=>BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
        public void String()
        {
            uint n=U32();Require(n<=65536,"Optional metadata string exceeds policy.");if(n==0)return;
            try {new UnicodeEncoding(false,false,true).GetString(Bytes(n*2));}catch(DecoderFallbackException){throw Unsupported("Invalid optional UTF-16.");}
            Require(U16()==0,"Invalid optional string terminator.");
        }
    }
}
