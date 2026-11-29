using System.Buffers.Binary;
using System.Text.Json;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.Core;

public sealed record CompilationComparisonResult(bool Equal,int DifferenceCount,IReadOnlyList<SemanticDifference> Differences,
    int Images,int Sounds,int Animations,int Frames,int Mouths,int Traces,int RebuiltChecksumWords,string[] SoundHashes,string[] LayoutDecisions);

/// <summary>Semantic comparisons with explicit, narrow reconstruction decisions; no raw-stream/offset normalization of user data.</summary>
public static class CompilationComparison
{
    sealed record Indexed(int Width,int Height,byte[] Pixels,byte[] Suffix);
    sealed record Input(Character Character,Func<int,DecodedAnimation> Animation,Func<int,int,MouthShape,MouthFrame> Mouth,
        Func<int,Indexed> Image,Func<int,byte[]> Sound,Dictionary<string,byte[]> Metadata);
    public static CompilationComparisonResult Compare(ProjectDocument expected,string compiledAcs,CancellationToken cancellation=default)
    {
        var doc=AcsDocument.Open(compiledAcs);var c=doc.Character;
        using var stream=File.OpenRead(compiledAcs);if(stream.Length>AcsReader.MaxFileBytes)throw new AcsFormatException("limit","Compiled comparison input exceeds policy.");
        byte[] bytes=new byte[(int)stream.Length];stream.ReadExactly(bytes);
        byte[] Asset(Locator block)=>bytes.AsSpan((int)block.Offset,(int)block.Size).ToArray();
        var metadata=c.RetainedBlocks.ToDictionary(b=>b.Kind,b=>b.Bytes,StringComparer.Ordinal);
        foreach(var pair in metadata)CompilerSupport.ValidateMetadataBlock(pair.Key,pair.Value);
        var actual=new Input(c,a=>doc.DecodeAnimation(a,cancellation),(a,f,s)=>doc.DecodeMouthFrame(a,f,s,cancellation),i=>
        {
            byte[] raw=Asset(c.Images[i].Block);
            var (w,h,pixels,undecodable)=ProjectStore.ReadOrPlaceholder(raw,c.Palette.Length,c.TransparentIndex,new());
            if(undecodable!=null)return new(0,0,[],raw);
            int suffix=checked(10+(int)BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(6)));return new(w,h,pixels,raw[suffix..]);
        },i=>Asset(c.Sounds[i].Block),metadata);
        return CompareInputs(FromProject(expected,cancellation),actual,cancellation);
    }
    public static CompilationComparisonResult CompareProjects(ProjectDocument expected,ProjectDocument reloaded,CancellationToken cancellation=default)=>
        CompareInputs(FromProject(expected,cancellation),FromProject(reloaded,cancellation),cancellation);
    static Input FromProject(ProjectDocument p,CancellationToken ct)
    {
        p.Validate(ct);var metadata=CompilerSupport.Metadata(p);if(!metadata.ContainsKey("icon"))metadata.Add("icon",[0]);
        return new(p.ToPlaybackCharacter(),a=>p.DecodeAnimation(a,ct),(a,f,s)=>p.DecodeMouthFrame(a,f,s),i=>
        {
            var image=p.Model.Images[i];
            // Undecodable blocks compare as exact original bytes (the compiler relocates them verbatim).
            if(image.Undecodable!=null)return new(0,0,[],p.ReadBlob(image.Original));
            byte[] pixels=p.ReadBlob(image.Indices);return new(image.Width,image.Height,pixels,CompilerSupport.ImageSuffix(p,image,pixels));
        },p.ReadSound,metadata);
    }
    static object Semantic(Character c)=>new
    {
        c.Major,c.Minor,c.Id,c.Width,c.Height,c.TransparentIndex,c.Style,c.UnknownHeader,c.Names,c.Palette,
        states=c.States.Select(s=>new{name=s.Key,animations=s.Value}).ToArray(),imageCount=c.Images.Length,soundCount=c.Sounds.Length,
        animations=c.Animations.Select(a=>new{a.Name,a.StoredName,a.ReturnType,a.ReturnName,a.Frames,tail=a.TrailingBytes}).ToArray()
    };
    static CompilationComparisonResult CompareInputs(Input left,Input right,CancellationToken ct)
    {
        int count=0,frames=0,mouths=0,traces=0,checksums=0;var differences=new List<SemanticDifference>();var hashes=new List<string>();
        void Fail(string path,string detail){count++;if(differences.Count<128)differences.Add(new(path,detail));}
        void JsonDiff(JsonElement a,JsonElement b,string path)
        {
            if(JsonElement.DeepEquals(a,b))return;
            if(a.ValueKind!=b.ValueKind){Fail(path,"Different type.");return;}
            if(a.ValueKind==JsonValueKind.Object)
                foreach(var p in a.EnumerateObject()){if(b.TryGetProperty(p.Name,out var other))JsonDiff(p.Value,other,path+"."+p.Name);else Fail(path+"."+p.Name,"Missing field.");}
            else if(a.ValueKind==JsonValueKind.Array)
            {
                if(a.GetArrayLength()!=b.GetArrayLength())Fail(path,"Array length/order mismatch.");
                for(int i=0;i<Math.Min(a.GetArrayLength(),b.GetArrayLength());i++)JsonDiff(a[i],b[i],path+"["+i+"]");
            }
            else Fail(path,"Different value.");
        }
        JsonDiff(JsonSerializer.SerializeToElement(Semantic(left.Character),ProjectStore.Json),JsonSerializer.SerializeToElement(Semantic(right.Character),ProjectStore.Json),"character");
        foreach(string key in left.Metadata.Keys.Concat(right.Metadata.Keys).Distinct(StringComparer.Ordinal).Where(k=>k!="header-tail"))
            if(!left.Metadata.TryGetValue(key,out var a)||!right.Metadata.TryGetValue(key,out var b)||!a.AsSpan().SequenceEqual(b))Fail("metadata."+key,"Exact optional block mismatch.");
        for(int i=0;i<Math.Min(left.Character.Images.Length,right.Character.Images.Length);i++)
        {
            ct.ThrowIfCancellationRequested();var a=left.Image(i);var b=right.Image(i);
            if(a.Width!=b.Width||a.Height!=b.Height||!a.Pixels.AsSpan().SequenceEqual(b.Pixels))Fail($"images[{i}].indices","Dimensions/padded indexed bytes differ.");
            if(!a.Suffix.AsSpan().SequenceEqual(b.Suffix))Fail($"images[{i}].region","Retained region bytes differ.");
            if(right.Character.Images[i].Checksum!=0)Fail($"images[{i}].checksum","Compiler checksum policy is zero.");
            if(left.Character.Images[i].Checksum!=right.Character.Images[i].Checksum)checksums++;
        }
        for(int i=0;i<Math.Min(left.Character.Sounds.Length,right.Character.Sounds.Length);i++)
        {
            ct.ThrowIfCancellationRequested();byte[] a=left.Sound(i),b=right.Sound(i);hashes.Add(ProjectStore.Hash(b));
            if(!a.AsSpan().SequenceEqual(b))Fail($"sounds[{i}].bytes","Original sound payload differs.");
            if(right.Character.Sounds[i].Checksum!=0)Fail($"sounds[{i}].checksum","Compiler checksum policy is zero.");
            if(left.Character.Sounds[i].Checksum!=right.Character.Sounds[i].Checksum)checksums++;
        }
        for(int a=0;a<Math.Min(left.Character.Animations.Length,right.Character.Animations.Length);a++)
        {
            ct.ThrowIfCancellationRequested();var x=left.Animation(a);var y=right.Animation(a);
            for(int f=0;f<Math.Min(x.Frames.Count,y.Frames.Count);f++)
            {
                frames++;if(!x.Frames[f].ToArray().AsSpan().SequenceEqual(y.Frames[f].ToArray()))Fail($"render[{a}][{f}].rgba","Decoded RGBA differs.");
                if(x.DurationsMs[f]!=y.DurationsMs[f])Fail($"render[{a}][{f}].duration","Exact tick-derived duration differs.");
            }
        }
        int rest=Array.FindIndex(left.Character.Animations,a=>a.Name.Equals("RestPose",StringComparison.OrdinalIgnoreCase));
        if(rest>=0&&rest<right.Character.Animations.Length&&left.Character.Animations[rest].Frames.Length>0&&left.Character.Animations[rest].Frames[0].MouthOverlayBytes.Length>0)
            foreach(var shape in Enum.GetValues<MouthShape>())
            {
                // Raw records are compared exactly above; pixels are compared for every shape the renderer supports on both sides.
                byte[]? Render(Input input){try{return input.Mouth(rest,0,shape).Bitmap.ToArray();}catch(NotSupportedException){return null;}}
                byte[]? x=Render(left),y=Render(right);if(x==null&&y==null)continue;
                mouths++;if(x==null||y==null||!x.AsSpan().SequenceEqual(y))Fail("mouth."+shape,"Supported mouth RGBA differs.");
            }
        string[] names=new[]{"Greet","MoveRight","GestureLeft","RestPose"}.Select(n=>left.Character.Animations.FirstOrDefault(a=>a.Name.Equals(n,StringComparison.OrdinalIgnoreCase))?.Name)
            .OfType<string>().Concat(left.Character.Animations.Take(3).Select(a=>a.Name)).Distinct(StringComparer.Ordinal).ToArray();
        foreach(string name in names)
        {
            var a=AcsScheduler.Create(left.Character,17);var b=AcsScheduler.Create(right.Character,17);a.Request(name,0);b.Request(name,0);a.Request(name,0);b.Request(name,0);
            for(int ms=0;ms<=3000;ms+=10)
            {
                a.Update(ms);b.Update(ms);if(ms==100){a.Request(name,ms,true);b.Request(name,ms,true);}
                if(JsonSerializer.Serialize(a.DrainEvents())!=JsonSerializer.Serialize(b.DrainEvents()))Fail("requests."+name,"Seeded queue/interruption events differ.");
            }
            traces++;
        }
        return new(count==0,count,differences,left.Character.Images.Length,left.Character.Sounds.Length,left.Character.Animations.Length,frames,mouths,traces,checksums,hashes.ToArray(),
            ["Compared all supported semantic fields,exact indices/padding,regions,sounds,RGBA/mouth pixels and seeded requests.",
             "Source offsets/container hashes/compressed image bytes are reconstructed representations,not semantic equality fields.",
             "Asset checksum words deliberately rebuilt as zero; count reported separately. Redundant header-name copies reconstructed from editable names; absent regions emit the native zero envelope.",
             "No native runtime compatibility or mask-pixel parity implied by this self-reader comparison."]);
    }
}
