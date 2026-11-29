using System.Text.Json;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.Core;

/// <summary>Standalone project session. Opening and rendering never opens or locates an ACS file.</summary>
public sealed partial class ProjectDocument
{
    readonly Dictionary<string,byte[]> blobs;
    readonly ProjectLimits limits;
    public CharacterProject Model { get; }
    public string OriginRevision { get; private set; }="";
    public string? RecoveryNotice { get; private set; }
    public IReadOnlyList<string> Warnings => Array.AsReadOnly(ProjectValidation.Warnings(Model));
    ProjectDocument(CharacterProject model,Dictionary<string,byte[]> blobs,ProjectLimits limits)
    { Model=model;this.blobs=blobs;this.limits=limits; }
    public static ProjectDocument Open(string directory,ProjectLimits? policy=null,CancellationToken cancellation=default)
    {
        string? recovery=ProjectPersistence.Recover(directory);
        // The document is validated from exactly the bytes that produced its revision; the second capture
        // still refuses a project that changed while it was being opened.
        var (document,scan)=ProjectPersistence.ReadVerified(directory,policy,cancellation);
        string after=ProjectPersistence.CaptureRevision(directory,cancellation);
        if(scan.Revision!=after)throw new IOException("Project changed while opening. Retry after the external writer finishes.");
        document.OriginRevision=after;document.RecoveryNotice=recovery;return document;
    }
    /// <param name="files">Bytes of the files under <paramref name="directory"/> by relative path, already read by a
    /// revision scan; null reads each file from disk.</param>
    internal static ProjectDocument OpenCore(string directory,ProjectLimits? policy,CancellationToken cancellation,Func<string,long,byte[]>? files=null)
    {
        var l=policy??new();string root=Path.GetFullPath(directory);
        var links=files==null?new ProjectPaths.LinkGuard(root):null;
        byte[] ReadBounded(string relative,long maximum)
        {
            cancellation.ThrowIfCancellationRequested();ProjectPaths.Relative(relative);
            if(files!=null)return files(relative,maximum);
            string path=Path.GetFullPath(Path.Combine(root,relative));links!.Check(path);
            using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            if(input.Length>maximum||input.Length>int.MaxValue) throw new AcsFormatException("project-limit","File exceeds project policy: "+Path.GetFileName(path));
            var data=new byte[(int)input.Length];input.ReadExactly(data);return data;
        }
        byte[] json=ReadBounded(ProjectStore.ManifestName,l.ManifestBytes);
        using var tree=JsonDocument.Parse(json,new() { MaxDepth=64 });ProjectValidation.CheckJson(tree.RootElement);
        var m=JsonSerializer.Deserialize<CharacterProject>(json,ProjectStore.Json)??throw new AcsFormatException("project-validation","Null project.");
        ProjectValidation.Require(m.SchemaVersion==1,"Unsupported project schema version.");
        // JSON nulls and missing sections are rejected before traversing asset descriptors.
        ProjectValidation.Require(m.Metadata!=null&&m.Images!=null&&m.Sounds!=null&&m.Opaque!=null&&m.Animations!=null&&m.States!=null,"Missing project sections.");
        ProjectValidation.Require(m.Images!.Count<=l.MaxImages&&m.Sounds!.Count<=l.MaxRecords&&m.Opaque!.Count<=l.MaxRecords,"Asset count exceeds policy.");
        var blobs=new Dictionary<string,byte[]>(StringComparer.Ordinal);long total=0;
        foreach(var b in ProjectValidation.Blobs(m))
        {
            ProjectValidation.Require(b!=null&&b.Bytes>=0&&b.Bytes<=l.BlobBytes,"Invalid binary asset descriptor.");
            total+=b!.Bytes;ProjectValidation.Require(total<=l.TotalBlobBytes,"Aggregate binary budget exceeded.");
            ProjectPaths.Relative(b.Path);
            ProjectValidation.Require(!blobs.ContainsKey(b.Path),"Duplicate binary asset path.");
            var bytes=ReadBounded(b.Path,Math.Min(l.BlobBytes,b.Bytes));
            ProjectValidation.Require(bytes.LongLength==b.Bytes&&ProjectStore.Hash(bytes)==b.Sha256,"Asset size/hash mismatch: "+b.Path);
            blobs.Add(b.Path,bytes);
        }
        links?.Recheck();
        ProjectValidation.Validate(m,blobs,l,cancellation);return new(m,blobs,l);
    }
    /// <summary>The image's padded index blob without a copy (blobs are immutable; edits replace them).</summary>
    internal ReadOnlyMemory<byte> IndexBlob(ProjectImage image)=>blobs.TryGetValue(image.Indices.Path,out var b)?b:throw new AcsFormatException("project-reference","Missing binary asset.");
    internal bool TryBlob(string path,out ReadOnlySpan<byte> bytes){bool found=blobs.TryGetValue(path,out var data);bytes=data;return found;}
    public byte[] ReadBlob(ProjectBlob descriptor)=>blobs.TryGetValue(descriptor.Path,out var b)?b.ToArray():throw new AcsFormatException("project-reference","Missing binary asset.");
    public byte[] ReadSound(int index)=>ReadBlob(Model.Sounds[index].Original);
    public void Validate(CancellationToken cancellation=default)
    {
        byte[] json=JsonSerializer.SerializeToUtf8Bytes(Model,ProjectStore.Json);
        if(json.Length>limits.ManifestBytes)throw new AcsFormatException("project-limit","Manifest exceeds validation policy.");
        using var tree=JsonDocument.Parse(json);ProjectValidation.CheckJson(tree.RootElement);
        ProjectValidation.Validate(Model,blobs,limits,cancellation);
    }
    public ProjectDocument Snapshot()
    {
        byte[] json=JsonSerializer.SerializeToUtf8Bytes(Model,ProjectStore.Json);
        if(json.Length>limits.ManifestBytes)throw new AcsFormatException("project-limit","Snapshot manifest exceeds policy.");
        var model=JsonSerializer.Deserialize<CharacterProject>(json,ProjectStore.Json)!;
        // Immutable byte arrays can be shared; replacement entries belong to each session.
        return new(model,new Dictionary<string,byte[]>(blobs,StringComparer.Ordinal),limits);
    }
    public void Save(string newDirectory,CancellationToken cancellation=default)=>_=Publish(newDirectory,cancellation,null);
    internal ProjectStore.PublishResult Publish(string newDirectory,CancellationToken cancellation,IReadOnlyDictionary<string,string>? linkSources,bool validated=false)=>ProjectStore.Publish(Model,
        ProjectValidation.Blobs(Model).ToDictionary(b=>b.Path,b=>blobs[b.Path],StringComparer.Ordinal),newDirectory,limits,cancellation,linkSources,validated);

    // Only a neutral playback adapter uses inspection records. They are never the stored project schema.
    public Character ToPlaybackCharacter()
    {
        var m=Model.Metadata;var imageIds=Model.Images.Select((i,n)=>(i.Id,n)).ToDictionary(x=>x.Id,x=>x.n,StringComparer.Ordinal);
        var soundIds=Model.Sounds.Select((i,n)=>(i.Id,n)).ToDictionary(x=>x.Id,x=>x.n,StringComparer.Ordinal);
        return new(m.Major,m.Minor,m.Id,m.Width,m.Height,m.TransparentIndex,m.Style,m.UnknownHeader,m.Names.ToArray(),m.Palette.ToArray(),
            Model.States.ToDictionary(s=>s.Name,s=>s.Animations.ToArray(),StringComparer.Ordinal),
            Model.Animations.Select(a=>new Animation(a.Name,a.StoredName,a.ReturnType,a.ReturnName,a.Frames.Select(f=>new Frame(
                f.Layers.Select(l=>new Layer((uint)imageIds[l.ImageId],l.X,l.Y)).ToArray(),f.SoundId==null?f.SoundSentinel:checked((short)soundIds[f.SoundId]),
                f.DurationTicks,f.ExitFrame,f.Branches.ToArray(),f.MouthRecords.ToArray())).ToArray(),a.Tail.Length) { TrailingBytes=a.Tail.ToArray() }).ToArray(),
            Model.Images.Select(i=>new Asset(new(0,(uint)i.Original.Bytes),i.Checksum)).ToArray(),
            Model.Sounds.Select(i=>new Asset(new(0,(uint)i.Original.Bytes),i.Checksum)).ToArray(),[],Warnings.ToArray());
    }
    RgbaBitmap Image(int index)
    {
        var i=Model.Images[index];return AcsDocument.DecodeIndexed(blobs[i.Indices.Path],i.Width,i.Height,Model.Metadata.Palette,Model.Metadata.TransparentIndex);
    }
    public DecodedAnimation DecodeAnimation(int animationIndex,CancellationToken cancellation=default)
    {
        var a=Model.Animations[animationIndex];var meta=Model.Metadata;
        var ids=Model.Images.Select((i,n)=>(i.Id,n)).ToDictionary(x=>x.Id,x=>x.n,StringComparer.Ordinal);
        var images=new Dictionary<int,RgbaBitmap>();long imageBytes=0,frameBytes=0;var result=new List<RgbaBitmap>();RgbaBitmap? previous=null;
        foreach(var f in a.Frames)
        {
            cancellation.ThrowIfCancellationRequested();
            if(f.Layers.Count>1024)throw new AcsFormatException("layer-limit","Project preview exceeds 1024 layers/frame.");
            if(Compositor.HoldsPreviousFrame(f.Layers.Count,previous)) { result.Add(previous!);continue; }
            var layers=new List<BitmapLayer?>();
            foreach(var layer in f.Layers)
            {
                int index=ids[layer.ImageId];
                // Like the native renderer, an undecodable image ends drawing of this frame's remaining (front) layers.
                if(Model.Images[index].Undecodable!=null){layers.Add(null);continue;}
                if(!images.TryGetValue(index,out var bitmap))
                {
                    bitmap=Image(index);imageBytes+=bitmap.ByteLength;
                    if(imageBytes>128L*1024*1024)throw new AcsFormatException("image-cache-limit","Project preview image cache exceeds 128 MiB.");
                    images.Add(index,bitmap);
                }
                layers.Add(new(bitmap,layer.X,layer.Y));
            }
            frameBytes+=(long)meta.Width*meta.Height*4;
            if(frameBytes>128L*1024*1024)throw new AcsFormatException("animation-limit","Project preview exceeds 128 MiB frames.");
            previous=Compositor.ComposeFrame(meta.Width,meta.Height,layers);result.Add(previous);
        }
        return new(a.Name,result.AsReadOnly(),a.Frames.Select(f=>f.DurationTicks*10).ToArray(),Warnings);
    }
    public MouthFrame DecodeMouthFrame(int animation,int frame,MouthShape shape)
    {
        var f=Model.Animations[animation].Frames[frame];var mouths=MouthOverlayRecords.Read(f.MouthRecords);
        // The one mouth rule (MouthEligibility.Check); this path reports every refusal with one message (DI-MOUTH-ERRORS).
        var check=MouthEligibility.Check(mouths,shape,f.Layers.Count,Model.Images.Count);
        if(!check.CanDraw)throw new NotSupportedException("Project mouth preview uses the same bounded color-key contract as ACS.");
        var ids=Model.Images.Select((i,n)=>(i.Id,n)).ToDictionary(x=>x.Id,x=>x.n,StringComparer.Ordinal);var m=Model.Metadata;var mouth=check.Record!;
        BitmapLayer? Layer(int index,int x,int y)=>Model.Images[index].Undecodable!=null?null:new(Image(index),x,y);
        var layers=f.Layers.Select(l=>Layer(ids[l.ImageId],l.X,l.Y)).ToArray();
        return new(MouthCompositor.ComposeFrame(m.Width,m.Height,layers,Layer((int)mouth.ImageIndex,mouth.X,mouth.Y),mouth.ReplaceFlag==1),Warnings);
    }
}
