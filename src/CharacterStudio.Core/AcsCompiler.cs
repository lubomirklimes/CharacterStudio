using System.Security.Cryptography;
using System.Text;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterStudio.Core;

public sealed record CompilerLimits(int MaxOutputBytes=AcsReader.MaxFileBytes,int MaxEncodedImageBytes=32*1024*1024);
public sealed record CompileResult(string Output,string Sha256,long Bytes,int Images,int Sounds,int Animations,string[] Notices);

public static class AcsCompiler
{
    /// <summary>Largest padded image (stride × height) Microsoft Agent 6.1 decodes (static reading of AgentDp2, phase 7D).</summary>
    public const long NativeImageBytes=10_000_000;
    public static CompileResult Compile(ProjectDocument project,string destination,CancellationToken cancellation=default,CompilerLimits? policy=null)
    {
        var limits=policy??new();
        if(limits.MaxOutputBytes is <36 or >AcsReader.MaxFileBytes||limits.MaxEncodedImageBytes is <9 or >32*1024*1024)throw new ArgumentOutOfRangeException(nameof(policy));
        cancellation.ThrowIfCancellationRequested();project.Validate(cancellation);var snapshot=project.Snapshot();
        CompilerSupport.Controls(snapshot.Model);CompilerSupport.Style(snapshot.Model);var blocks=CompilerSupport.Metadata(snapshot);
        string output=ProjectPaths.Output(destination);
        if(!Path.GetExtension(output).Equals(".acs",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Choose a new .acs output file.");
        if(File.Exists(output)||Directory.Exists(output))throw new IOException("Compiler output must not exist; existing files/directories are never replaced.");
        string folder=Path.GetDirectoryName(output)!;Directory.CreateDirectory(folder);
        string temporary=Path.Combine(folder,".agentstudio-compile-"+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            using(var file=new FileStream(temporary,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
            {
                Write(snapshot,blocks,new Sink(file,limits.MaxOutputBytes),limits,cancellation);cancellation.ThrowIfCancellationRequested();file.Flush(true);
            }
            // Normal ACS input path, not a compiler-aware reader or project fallback.
            AcsReader.ReadFile(temporary);cancellation.ThrowIfCancellationRequested();
            string sha;long bytes;
            using(var file=File.OpenRead(temporary)){bytes=file.Length;sha=Convert.ToHexString(SHA256.HashData(file));}
            cancellation.ThrowIfCancellationRequested();ProjectPaths.NoLinks(output);ProjectPaths.NoLinks(temporary);File.Move(temporary,output,false);
            var m=snapshot.Model;
            // Phase 6B (7D NativeLzVerification §5, static evidence E3): Microsoft Agent 6.1 refuses images whose padded size exceeds
            // 10,000,000 bytes. A warning, not an error, until confirmed natively.
            int oversized=m.Images.Count(i=>(long)((i.Width+3)&~3)*i.Height>NativeImageBytes);
            string[] native=oversized==0?[]:[$"Warning: {oversized} image(s) exceed {NativeImageBytes:N0} padded bytes (stride × height); Microsoft Agent 6.1 is expected to refuse them (static analysis, not verified natively). CharacterRuntime plays them."];
            return new(output,sha,bytes,m.Images.Count,m.Sounds.Count,m.Animations.Count,
                [..native,"New layout, lengths, compressed image streams and directory locators rebuilt; source offsets ignored.",
                 "Asset index checksum words emitted as zero, matching the inspected Double Agent writer; original Microsoft enforcement is unproven.",
                 "Unchanged images keep their region bytes verbatim; edited canonical transparent-silhouette regions are regenerated. Native Agent mask/timing fidelity remains unproven.",
                 "Undecodable source image blocks and a trailing unreferenced file block are relocated byte-exact.",
                 "Redundant header names reconstructed from editable metadata. Unknown opaque blocks/tails are rejected, not discarded."]);
        }
        finally {if(File.Exists(temporary)){ProjectPaths.NoLinks(temporary);File.Delete(temporary);}}
    }
    static void Write(ProjectDocument project,Dictionary<string,byte[]> blocks,Sink w,CompilerLimits limits,CancellationToken ct)
    {
        var m=project.Model;var meta=m.Metadata;
        w.U32(0xabcdabc3);for(int i=0;i<8;i++)w.U32(0);
        var sections=new Locator[4];
        sections[0]=w.Block(()=>
        {
            w.U16(meta.Minor);w.U16(meta.Major);long namesFixup=w.Position;w.U32(0);w.U32(0);
            w.Bytes(meta.Id.ToByteArray());w.U16(meta.Width);w.U16(meta.Height);w.U8(meta.TransparentIndex);w.U32(meta.Style);w.U32(meta.UnknownHeader);
            if(blocks.TryGetValue("tts",out var tts))w.Bytes(tts);
            if(blocks.TryGetValue("balloon",out var balloon))w.Bytes(balloon);
            w.U32((uint)meta.Palette.Length);foreach(uint color in meta.Palette)w.U32(color);
            if(blocks.TryGetValue("icon",out var icon))w.Bytes(icon);else w.U8(0);
            w.U16((ushort)m.States.Count);
            foreach(var state in m.States){ct.ThrowIfCancellationRequested();w.String(state.Name);w.U16((ushort)state.Animations.Count);foreach(string name in state.Animations)w.String(name);}
            var names=w.Block(()=>{w.U16((ushort)meta.Names.Count);foreach(var name in meta.Names){w.U16(name.Language);w.String(name.Name);w.String(name.Description);w.String(name.ExtraDescription);}});
            long end=w.Position;w.Position=namesFixup;w.Locator(names);w.Position=end;
        });
        var imageIds=m.Images.Select((image,i)=>(image.Id,i)).ToDictionary(x=>x.Id,x=>x.i,StringComparer.Ordinal);
        var soundIds=m.Sounds.Select((sound,i)=>(sound.Id,i)).ToDictionary(x=>x.Id,x=>x.i,StringComparer.Ordinal);
        var animations=new List<Locator>();
        foreach(var a in m.Animations)
        {
            ct.ThrowIfCancellationRequested();animations.Add(w.Block(()=>
            {
                w.String(a.StoredName);w.U8(a.ReturnType);w.String(a.ReturnName);w.U16((ushort)a.Frames.Count);
                foreach(var f in a.Frames)
                {
                    ct.ThrowIfCancellationRequested();w.U16((ushort)f.Layers.Count);
                    foreach(var layer in f.Layers){w.U32((uint)imageIds[layer.ImageId]);w.I16(layer.X);w.I16(layer.Y);}
                    w.I16(f.SoundId==null?f.SoundSentinel:checked((short)soundIds[f.SoundId]));w.U16(f.DurationTicks);w.I16(f.ExitFrame);
                    w.U8((byte)f.Branches.Length);foreach(uint branch in f.Branches)w.U32(branch);
                    w.U8((byte)(f.MouthRecords.Length/14));w.Bytes(f.MouthRecords);
                }
            }));
        }
        sections[1]=w.Block(()=>{w.U32((uint)m.Animations.Count);for(int i=0;i<m.Animations.Count;i++){w.String(m.Animations[i].Name);w.Locator(animations[i]);}});
        var images=new List<Locator>();
        foreach(var image in m.Images)
        {
            ct.ThrowIfCancellationRequested();
            // A damaged source block is relocated byte-exact; image blocks hold no file offsets.
            if(image.Undecodable!=null){byte[] original=project.ReadBlob(image.Original);images.Add(w.Block(()=>w.Bytes(original)));continue;}
            byte[] indices=project.ReadBlob(image.Indices);
            byte[] suffix=CompilerSupport.ImageSuffix(project,image,indices,ct);
            byte[] encoded=AcsImageEncoder.Encode(indices,limits.MaxEncodedImageBytes,ct);
            images.Add(w.Block(()=>{w.U8(1);w.U16(image.Width);w.U16(image.Height);w.U8(1);w.U32((uint)encoded.Length);w.Bytes(encoded);w.Bytes(suffix);}));
        }
        sections[2]=w.Block(()=>{w.U32((uint)images.Count);foreach(var image in images){w.Locator(image);w.U32(0);}});
        var sounds=new List<Locator>();
        for(int i=0;i<m.Sounds.Count;i++){ct.ThrowIfCancellationRequested();int index=i;sounds.Add(w.Block(()=>w.Bytes(project.ReadSound(index))));}
        sections[3]=w.Block(()=>{w.U32((uint)sounds.Count);foreach(var sound in sounds){w.Locator(sound);w.U32(0);}});
        // Unreferenced bytes that followed every block in the source stay after every block.
        if(blocks.TryGetValue("file-trailer",out var trailer))w.Bytes(trailer);
        w.Position=4;foreach(var section in sections)w.Locator(section);
    }
    sealed class Sink(Stream stream,int maximum)
    {
        readonly BinaryWriter writer=new(stream,Encoding.Unicode,true);
        public long Position {get=>stream.Position;set=>stream.Position=value;}
        void Ensure(long count) {if(count<0||Position>maximum-count)throw new AcsFormatException("compiler-limit","Compiled ACS exceeds output byte budget.");}
        public void Bytes(byte[] value){Ensure(value.Length);writer.Write(value);}
        public void U8(byte value){Ensure(1);writer.Write(value);}
        public void U16(ushort value){Ensure(2);writer.Write(value);}
        public void I16(short value){Ensure(2);writer.Write(value);}
        public void U32(uint value){Ensure(4);writer.Write(value);}
        public void Locator(Locator loc){U32(loc.Offset);U32(loc.Size);}
        public Locator Block(Action write){long start=Position;write();return new(checked((uint)start),checked((uint)(Position-start)));}
        public void String(string value)
        {
            if(value.Length>65536)throw new AcsFormatException("compiler-limit","String exceeds source UTF-16-unit policy.");
            byte[] bytes;
            try {bytes=new UnicodeEncoding(false,false,true).GetBytes(value);}catch(EncoderFallbackException){throw CompilerSupport.Unsupported("Unpaired UTF-16 cannot be compiled losslessly.");}
            U32((uint)value.Length);if(value.Length>0){Bytes(bytes);U16(0);}
        }
    }
}
