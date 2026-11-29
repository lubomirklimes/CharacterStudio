using System.Buffers.Binary;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterStudio.Core;

/// <summary>Append-only authored image identities with immutable generated seed blocks and global history.</summary>
public sealed partial class ProjectDocument
{
    readonly HashSet<string> issuedImageIds=new(StringComparer.OrdinalIgnoreCase);
    long authoredImageSerial;

    public static ProjectDocument CreateAuthored(int width,int height,uint[] palette,byte transparentIndex,ProjectLimits? policy=null)
    {
        ArgumentNullException.ThrowIfNull(palette);AuthoringDimensions(width,height);
        if(palette.Length is <1 or >256)throw new ArgumentException("Authoring requires 1..256 ordered palette entries.",nameof(palette));
        var model=new CharacterProject
        {
            IsAuthored=true,SourceBytes=0,SourceSha256="",ToolVersion="AgentStudio-GateI-1",
            // Corpus-backed header defaults for a character without TTS and balloon blocks (HeaderConventions; research F-07, R1-2).
            Metadata=new(){Major=2,Minor=1,Id=Guid.NewGuid(),Width=(ushort)width,Height=(ushort)height,
                Style=HeaderConventions.AuthoredStyle,UnknownHeader=HeaderConventions.ObservedHeaderWord,
                Palette=palette.ToArray(),TransparentIndex=transparentIndex,
                Names=[new(1033,"Authored character","Original-free indexed character.","")]},
            Animations=[new(){Name="Greet",StoredName="Greet",ReturnType=2,
                Frames=[new(){DurationTicks=10,ExitFrame=-2}]}]
        };
        var result=new ProjectDocument(model,new(StringComparer.Ordinal),policy??new());result.Validate();return result;
    }

    public string AddBlankImage(ProjectEditHistory history,int width,int height)
    {
        AuthoringDimensions(width,height);
        return AddAuthoredImage(history,width,height,Enumerable.Repeat(Model.Metadata.TransparentIndex,width*height).ToArray(),"Create blank image");
    }

    public string AddIndexedImage(ProjectEditHistory history,int width,int height,byte[] visible,string? name=null)=>
        AddAuthoredImage(history,width,height,visible,"Create indexed image",name);

    public string DuplicateImage(ProjectEditHistory history,string imageId)
    {
        ArgumentNullException.ThrowIfNull(history);history.RequireProject(Model);
        var image=Model.Images.SingleOrDefault(i=>i.Id==imageId)??throw new ArgumentException("Select an existing image asset.",nameof(imageId));
        AuthoringDimensions(image.Width,image.Height);ValidatePixelEditing(imageId);
        var data=ReadBlob(image.Indices);int stride=(image.Width+3)&~3;var visible=new byte[image.Width*image.Height];
        for(int y=0;y<image.Height;y++)data.AsSpan((image.Height-1-y)*stride,image.Width).CopyTo(visible.AsSpan(y*image.Width));
        return AddAuthoredImage(history,image.Width,image.Height,visible,"Duplicate image");
    }

    /// <summary>CharacterStudio authoring policy for new canvases and images. ACS stores 16-bit dimensions and the project, region and
    /// decoder policies already accept 2048; the former 256 limit was an implementation restriction, not an ACS or Double Agent one.</summary>
    public const int MaxAuthoringDimension=2048;
    static void AuthoringDimensions(int width,int height)
    {
        if(width is <1 or >MaxAuthoringDimension||height is <1 or >MaxAuthoringDimension)
            throw new ArgumentOutOfRangeException(nameof(width),$"Image authoring supports dimensions 1..{MaxAuthoringDimension} without resizing or cropping.");
    }

    static byte[] AuthoredSeed(int width,int height,byte[] padded,byte key)
    {
        byte[] region=AuxiliaryImageRegion.Encode(padded,width,height,key);
        var raw=new byte[10+padded.Length+region.Length];raw[0]=1;
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(1),(ushort)width);BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(3),(ushort)height);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(6),(uint)padded.Length);padded.CopyTo(raw,10);region.CopyTo(raw,10+padded.Length);return raw;
    }

    internal static void ValidateAuthoredImageSeed(ProjectImage image,byte[] raw,byte[] seed,ProjectMetadata metadata)
    {
        ProjectValidation.Require(image.Width<=MaxAuthoringDimension&&image.Height<=MaxAuthoringDimension&&image.SourceOffset==0&&image.Checksum==0,"Invalid authored image dimensions/source provenance.");
        int stride=(image.Width+3)&~3;
        for(int y=0;y<image.Height;y++)
        {
            for(int x=0;x<image.Width;x++)ProjectValidation.Require(seed[y*stride+x]==metadata.TransparentIndex||seed[y*stride+x]<metadata.Palette.Length,"Authored seed pixel outside palette.");
            ProjectValidation.Require(seed.AsSpan(y*stride+image.Width,stride-image.Width).IndexOfAnyExcept((byte)0)<0,"Authored seed padding must be zero.");
        }
        // The stored image bytes must be exact; the region suffix must be the canonical silhouette region. The region is compared by its
        // decoded geometry, not its compressed bytes: projects saved before phase 6B hold the former LZ encoder's output (DI-LZ-SEED).
        byte[] expected=AuthoredSeed(image.Width,image.Height,seed,metadata.TransparentIndex);int prefix=10+seed.Length;
        bool exact=raw.AsSpan().SequenceEqual(expected);
        if(!exact)
        {
            ProjectValidation.Require(raw.Length>prefix&&raw.AsSpan(0,prefix).SequenceEqual(expected.AsSpan(0,prefix)),"Authored seed must be the exact generated raw image and canonical silhouette region.");
            try{AuxiliaryImageRegion.ValidateSource(raw[prefix..],seed,image.Width,image.Height,metadata.TransparentIndex);}
            catch(AcsFormatException){ProjectValidation.Require(false,"Authored seed must be the exact generated raw image and canonical silhouette region.");}
        }
    }

    string AddAuthoredImage(ProjectEditHistory history,int width,int height,byte[] visible,string label,string? name=null)=>
        AddAuthoredImages(history,[new(width,height,visible,name)],label,null)[0];

    /// <summary>Readable, path-safe image ID from a source name (file stem): ASCII letters, digits, '-' and '_'; diacritics are removed.
    /// Returns null when nothing usable remains.</summary>
    public static string? ImageIdFromName(string? name)
    {
        if(string.IsNullOrWhiteSpace(name))return null;
        var text=new System.Text.StringBuilder();
        foreach(char c in name.Normalize(System.Text.NormalizationForm.FormD))
        {
            if(System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.NonSpacingMark)continue;
            if(c<128&&(char.IsLetterOrDigit(c)||c is '-' or '_'))text.Append(c);
            else if(text.Length>0&&text[^1]!='-')text.Append('-');
        }
        string id=text.ToString().Trim('-','_');if(id.Length>48)id=id[..48].TrimEnd('-','_');
        if(id.Length==0)return null;
        // Windows device names cannot be file names, even with an extension.
        string upper=id.ToUpperInvariant();
        if(upper is "CON" or "PRN" or "AUX" or "NUL"||upper.Length==4&&(upper.StartsWith("COM",StringComparison.Ordinal)||upper.StartsWith("LPT",StringComparison.Ordinal))&&char.IsDigit(upper[3]))id+="-image";
        return id;
    }

    /// <summary>One new authored image: visible top-down indices and an optional readable name (see <see cref="ImageIdFromName"/>).</summary>
    public sealed record AuthoredImageRequest(int Width,int Height,byte[] Visible,string? Name=null);

    /// <summary>Validated new authored image records (IDs, generated seed and padded indices) for requests, not yet attached.</summary>
    List<(ProjectImage Image,string Raw,string Index,byte[] RawBytes,byte[] Padded)> PrepareAuthoredImages(IReadOnlyList<AuthoredImageRequest> requests,out long serial)
    {
        var prepared=new List<(ProjectImage Image,string Raw,string Index,byte[] RawBytes,byte[] Padded)>();
        var reserved=new HashSet<string>(StringComparer.OrdinalIgnoreCase);serial=authoredImageSerial;
        bool Used(string value)=>reserved.Contains(value)||issuedImageIds.Contains(value)||Model.Images.Any(i=>i.Id.Equals(value,StringComparison.OrdinalIgnoreCase))
            ||Model.Sounds.Any(i=>i.Id.Equals(value,StringComparison.OrdinalIgnoreCase))||Model.Opaque.Any(i=>i.Id.Equals(value,StringComparison.OrdinalIgnoreCase));
        bool PathUsed(string raw,string index)=>reserved.Contains(raw)||reserved.Contains(index)||
            ProjectValidation.Blobs(Model).Any(b=>b.Path.Equals(raw,StringComparison.OrdinalIgnoreCase)||b.Path.Equals(index,StringComparison.OrdinalIgnoreCase));
        foreach(var request in requests)
        {
            ArgumentNullException.ThrowIfNull(request);AuthoringDimensions(request.Width,request.Height);var visible=request.Visible;
            ArgumentNullException.ThrowIfNull(visible);
            if(visible.Length!=request.Width*request.Height)throw new ArgumentException("Supply exactly width × height visible indices.",nameof(requests));
            foreach(byte sample in visible)if(sample!=Model.Metadata.TransparentIndex&&sample>=Model.Metadata.Palette.Length)throw new ArgumentException("Pixel references an unavailable palette index.",nameof(requests));
            int stride=(request.Width+3)&~3;var padded=new byte[stride*request.Height];
            for(int y=0;y<request.Height;y++)visible.AsSpan(y*request.Width,request.Width).CopyTo(padded.AsSpan((request.Height-1-y)*stride));
            byte[] raw=AuthoredSeed(request.Width,request.Height,padded,Model.Metadata.TransparentIndex);
            string id,rawPath,indexPath;
            if(ImageIdFromName(request.Name) is {} stem)
            {
                for(int n=1;;n++)
                {
                    id=n==1?stem:$"{stem}-{n}";rawPath=$"images/{id}.bin";indexPath=$"images/{id}.indices";
                    if(!Used(id)&&!PathUsed(rawPath,indexPath))break;
                }
            }
            else
            {
                while(true)
                {
                    id=$"authored-image-{serial:D6}";rawPath=$"images/{id}.bin";indexPath=$"images/{id}.indices";
                    if(!Used(id)&&!PathUsed(rawPath,indexPath))break;serial=checked(serial+1);
                }
                serial=checked(serial+1);
            }
            reserved.Add(id);reserved.Add(rawPath);reserved.Add(indexPath);
            prepared.Add((new ProjectImage{Id=id,IsAuthored=true,Width=(ushort)request.Width,Height=(ushort)request.Height,
                Original=new(){Path=rawPath,Bytes=raw.Length,Sha256=ProjectStore.Hash(raw)},Indices=new(){Path=indexPath,Bytes=padded.Length,Sha256=ProjectStore.Hash(padded)}},rawPath,indexPath,raw,padded));
        }
        return prepared;
    }

    /// <summary>Adds images and optionally edits mouth references to them as ONE history step. <paramref name="references"/> runs after the
    /// images exist (receiving their IDs) and may only change frame mouth records; undo restores those records before removing the images.</summary>
    public string[] AddAuthoredImages(ProjectEditHistory history,IReadOnlyList<AuthoredImageRequest> requests,string label,Action<string[]>? references,
        int animation=-1,EditorSelection? beforeSelection=null,EditorSelection? afterSelection=null)
    {
        ArgumentNullException.ThrowIfNull(history);history.RequireProject(Model);ArgumentNullException.ThrowIfNull(requests);
        if(requests.Count is <1 or >256)throw new ArgumentException("Create 1..256 images at once.",nameof(requests));
        if(Model.Metadata.Palette.Length is <1 or >256)throw new InvalidOperationException("Image authoring requires an existing ordered palette with 1..256 entries.");
        var prepared=PrepareAuthoredImages(requests,out long serial);
        string[] ids=prepared.Select(p=>p.Image.Id).ToArray();
        // Validate a detached candidate before issuing an ID, changing live blobs or entering history.
        var candidate=Snapshot();
        foreach(var p in prepared){candidate.Model.Images.Add(p.Image);candidate.blobs.Add(p.Raw,p.RawBytes);candidate.blobs.Add(p.Index,p.Padded);}
        candidate.Validate();
        int position=Model.Images.Count;
        byte[][]? recordsBefore=null,recordsAfter=null;ProjectFrame[] frames=[];
        bool Attached()=>Model.Images.Count==position+prepared.Count&&prepared.Select((p,i)=>ReferenceEquals(Model.Images[position+i],p.Image)).All(x=>x);
        void AddImages()
        {
            foreach(var p in prepared){Model.Images.Add(p.Image);blobs.Add(p.Raw,p.RawBytes);blobs.Add(p.Index,p.Padded);}
        }
        void RemoveImages()
        {
            for(int i=prepared.Count-1;i>=0;i--){var p=prepared[i];Model.Images.RemoveAt(position+i);blobs.Remove(p.Raw);blobs.Remove(p.Index);}
        }
        void Attach()
        {
            if(Attached())return;
            if(Model.Images.Count!=position||prepared.Any(p=>Model.Images.Any(i=>i.Id==p.Image.Id)||blobs.ContainsKey(p.Raw)||blobs.ContainsKey(p.Index)))
                throw new InvalidOperationException("Authored asset set changed outside its history.");
            AddImages();
            bool firstRun=recordsAfter==null;
            try
            {
                if(references!=null)
                {
                    if(firstRun)
                    {
                        frames=Model.Animations.SelectMany(a=>a.Frames).ToArray();recordsBefore=frames.Select(f=>f.MouthRecords).ToArray();
                        references(ids);recordsAfter=frames.Select(f=>f.MouthRecords).ToArray();
                    }
                    else for(int i=0;i<frames.Length;i++)frames[i].MouthRecords=recordsAfter![i];
                }
                Validate();
            }
            catch
            {
                if(recordsBefore!=null)for(int i=0;i<frames.Length;i++)frames[i].MouthRecords=recordsBefore[i];
                if(firstRun){recordsAfter=null;recordsBefore=null;frames=[];}
                RemoveImages();throw;
            }
        }
        void Detach()
        {
            if(Model.Images.Count==position&&prepared.All(p=>!Model.Images.Any(i=>i.Id==p.Image.Id)&&!blobs.ContainsKey(p.Raw)&&!blobs.ContainsKey(p.Index)))return;
            if(!Attached())throw new InvalidOperationException("Authored asset identity changed outside its history.");
            byte[][] current=frames.Select(f=>f.MouthRecords).ToArray();
            if(recordsBefore!=null)for(int i=0;i<frames.Length;i++)frames[i].MouthRecords=recordsBefore[i];
            bool referenced=Model.Animations.Any(a=>a.Frames.Any(f=>f.Layers.Any(l=>ids.Contains(l.ImageId))||
                MouthOverlayRecords.Read(f.MouthRecords).Any(m=>m.ImageIndex>=position&&m.ImageIndex<position+prepared.Count)));
            if(referenced)
            {
                for(int i=0;i<frames.Length;i++)frames[i].MouthRecords=current[i];
                throw new InvalidOperationException("Undo layer/mouth references before undoing image creation.");
            }
            var saved=prepared.Select(p=>(Raw:blobs[p.Raw],Index:blobs[p.Index])).ToArray();
            RemoveImages();
            try{Validate();}
            catch
            {
                for(int i=0;i<prepared.Count;i++){var p=prepared[i];Model.Images.Insert(position+i,p.Image);blobs.Add(p.Raw,saved[i].Raw);blobs.Add(p.Index,saved[i].Index);}
                for(int i=0;i<frames.Length;i++)frames[i].MouthRecords=current[i];
                throw;
            }
        }
        if(!history.ApplyMutation(animation,-1,label,Attach,Detach,true,beforeSelection:beforeSelection,afterSelection:afterSelection))throw new InvalidOperationException("Authored image creation did not change the project.");
        foreach(var id in ids)issuedImageIds.Add(id);
        authoredImageSerial=Math.Max(authoredImageSerial,serial);return ids;
    }
}
