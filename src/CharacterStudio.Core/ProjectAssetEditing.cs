using System.Buffers.Binary;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.Core;

/// <summary>Opaque immutable asset checkpoint for the originating project session's undo history.</summary>
public sealed class ProjectAssetState
{
    internal readonly ProjectDocument Owner;
    internal readonly Dictionary<string,byte[]> Blobs;
    internal readonly (bool Sound,string Id,string Path,long Bytes,string Hash)[] Descriptors;
    internal ProjectAssetState(ProjectDocument owner,Dictionary<string,byte[]> blobs,
        (bool,string,string,long,string)[] descriptors)
    { Owner=owner;Blobs=blobs;Descriptors=descriptors; }
}

public sealed partial class ProjectDocument
{
    readonly Dictionary<string,(string Fingerprint,bool HasRegion,string? Refusal)> pixelRegionChecks=new(StringComparer.Ordinal);
    public ProjectAssetState CaptureAssetState()=>new(this,new(blobs,StringComparer.Ordinal),
        Model.Sounds.Select(s=>(true,s.Id,s.Original.Path,s.Original.Bytes,s.Original.Sha256))
        .Concat(Model.Images.Select(i=>(false,i.Id,i.Indices.Path,i.Indices.Bytes,i.Indices.Sha256))).ToArray());

    public void RestoreAssetState(ProjectAssetState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if(!ReferenceEquals(state.Owner,this))throw new ArgumentException("Asset checkpoint belongs to another project session.",nameof(state));
        if(state.Descriptors.Count(d=>d.Sound)!=Model.Sounds.Count||state.Descriptors.Count(d=>!d.Sound)!=Model.Images.Count)
            throw new InvalidOperationException("Asset checkpoint requires the same stable asset set.");
        var targets=state.Descriptors.Select(d=>(Descriptor:d.Sound
            ?Model.Sounds.Single(s=>s.Id==d.Id).Original:Model.Images.Single(i=>i.Id==d.Id).Indices,State:d)).ToArray();
        foreach(var t in targets)
            if(t.Descriptor.Path!=t.State.Path)throw new InvalidOperationException("Asset paths changed since checkpoint capture.");
        blobs.Clear();foreach(var pair in state.Blobs)blobs.Add(pair.Key,pair.Value);
        foreach(var t in targets){t.Descriptor.Bytes=t.State.Bytes;t.Descriptor.Sha256=t.State.Hash;}
    }

    void ReplaceAsset(ProjectBlob descriptor,byte[] bytes)
    {
        var before=CaptureAssetState();
        try
        {
            blobs[descriptor.Path]=bytes;descriptor.Bytes=bytes.LongLength;descriptor.Sha256=ProjectStore.Hash(bytes);Validate();
        }
        catch{RestoreAssetState(before);throw;}
    }

    /// <summary>Replaces an existing stable sound ID with a validated bounded PCM or documented ADPCM RIFF (the same contract as a new sound,
    /// <see cref="ValidateSoundImport"/>); other sound blobs stay exact. The supplied envelope is stored verbatim (ADPCM is not re-encoded);
    /// preview decodes it on demand. Every frame that plays the sound keeps its reference and plays the new audio.</summary>
    public void ReplaceSoundPcm(string soundId,ReadOnlySpan<byte> wave)
    {
        var sound=Model.Sounds.SingleOrDefault(s=>s.Id==soundId)??throw new ArgumentException("Sound '"+soundId+"' does not exist.",nameof(soundId));
        ValidateSoundImport(wave);
        ReplaceAsset(sound.Original,wave.ToArray());
    }

    /// <summary>Sets a visible pixel in top-left coordinates, translating ACS bottom-up scanlines.</summary>
    public void SetIndexedPixel(string imageId,int x,int y,byte paletteIndex)
    {
        var image=Model.Images.Single(i=>i.Id==imageId);
        if((uint)x>=image.Width||(uint)y>=image.Height)throw new ArgumentOutOfRangeException(nameof(x),"Pixel must be inside the image.");
        var data=ReadBlob(image.Indices);data[(image.Height-1-y)*((image.Width+3)&~3)+x]=paletteIndex;
        ReplaceImageIndices(image,data);
    }

    /// <summary>Top-down visible row-major indices only. Existing bottom-up scanline padding and original compressed provenance stay exact.</summary>
    public void ReplaceIndexedPixels(string imageId,ReadOnlySpan<byte> pixels)
    {
        var image=Model.Images.Single(i=>i.Id==imageId);
        if(pixels.Length!=(long)image.Width*image.Height)throw new ArgumentException("Supply exactly width × height visible indices.",nameof(pixels));
        var data=ReadBlob(image.Indices);int stride=(image.Width+3)&~3;
        for(int y=0;y<image.Height;y++)pixels.Slice(y*image.Width,image.Width).CopyTo(data.AsSpan((image.Height-1-y)*stride,image.Width));
        ReplaceImageIndices(image,data);
    }

    void ReplaceImageIndices(ProjectImage image,byte[] data)
    {
        // Apply the compiler's region-preservation/regeneration policy before mutation.
        CompilerSupport.ImageSuffix(this,image,data);
        ReplaceAsset(image.Indices,data);
    }

    public IReadOnlyList<MouthOverlayRecord> EditableMouthOverlays(int animation,int frame)
    {
        var f=Model.Animations[animation].Frames[frame];var records=MouthOverlayRecords.Read(f.MouthRecords);
        if(f.Layers.Count==0)throw new NotSupportedException("Mouth overlays need a frame with at least one image layer.");
        if(records.Count>7||records.Any(r=>r.Type>6||r.ReplaceFlag>1||r.ImageIndex>=Model.Images.Count)
            ||records.Select(r=>r.Type).Distinct().Count()!=records.Count)
            throw new NotSupportedException("This frame has mouth records outside the seven documented shapes (duplicate/unknown types, reserved flags or an image index outside the image list). They are kept unchanged and are read-only.");
        foreach(int image in records.Select(r=>(int)r.ImageIndex).Distinct())RequireMouthImageSubset(image);
        return records;
    }

    public void ValidatePixelEditing(string imageId)
    {
        var image=Model.Images.SingleOrDefault(i=>i.Id==imageId);
        if(image==null)throw new NotSupportedException("Indexed pixel editing requires an existing image asset.");
        if(image.Undecodable!=null)throw new NotSupportedException("Image '"+imageId+"' cannot be decoded ("+image.Undecodable+"); its original bytes are kept unchanged and it is read-only.");
        string fingerprint=$"{image.Original.Path}|{image.Original.Sha256}|{image.Width}|{image.Height}|{Model.Metadata.TransparentIndex}";
        if(pixelRegionChecks.TryGetValue(imageId,out var cached)&&cached.Fingerprint==fingerprint)
        {if(cached.Refusal!=null)throw new NotSupportedException(cached.Refusal);return;}
        var raw=ReadBlob(image.Original);long start=10L+BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(6));
        if(start>raw.Length)throw new NotSupportedException("Indexed pixel editing: invalid original payload length; asset remains read-only.");
        var suffix=raw[(int)start..];
        if(suffix.Length==0||suffix.Length==8&&suffix.AsSpan().IndexOfAnyExcept((byte)0)<0)
        {pixelRegionChecks[imageId]=(fingerprint,false,null);return;}
        try
        {
            var (_,_,original)=ProjectStore.ReadIndices(raw,new());
            AuxiliaryImageRegion.ValidateSource(suffix,original,image.Width,image.Height,Model.Metadata.TransparentIndex);
            pixelRegionChecks[imageId]=(fingerprint,true,null);
        }
        catch(AcsFormatException ex)
        {
            string reason="Indexed pixel editing is read-only for image '"+imageId+"': retained auxiliary masks/regions or unknown image suffix variant: "+ex.Message+" Existing bytes remain preserved.";
            pixelRegionChecks[imageId]=(fingerprint,true,reason);throw new NotSupportedException(reason,ex);
        }
    }
    public bool HasPixelEditingRegion(string imageId)
    {
        ValidatePixelEditing(imageId);return pixelRegionChecks[imageId].HasRegion;
    }

    void RequireMouthImageSubset(int index,string operation="Mouth editing")
    {
        if((uint)index>=(uint)Model.Images.Count)throw new NotSupportedException(operation+" requires an existing image asset.");
        var image=Model.Images[index];
        // Mouth records only reference images; no image byte (pixels, region or mask) changes, so any decodable image is usable.
        if(image.Undecodable!=null)
            throw new NotSupportedException(operation+": image '"+image.Id+"' cannot be decoded ("+image.Undecodable+"); its original bytes are kept unchanged.");
    }

    /// <summary>Edits/adds one supported raw 14-byte record. Unknown position words on existing records stay verbatim.</summary>
    public void SetMouthOverlay(int animation,int frame,MouthShape shape,string imageId,short x,short y,bool replace)
    {
        if(!Enum.IsDefined(shape))throw new ArgumentOutOfRangeException(nameof(shape));
        var records=EditableMouthOverlays(animation,frame);
        int image=Model.Images.FindIndex(i=>i.Id==imageId);
        if(image<0)throw new ArgumentException("Mouth image ID must resolve to a representable image index.",nameof(imageId));
        RequireMouthImageSubset(image);
        var f=Model.Animations[animation].Frames[frame];int at=records.ToList().FindIndex(r=>r.Type==(byte)shape);
        byte[] bytes=new byte[f.MouthRecords.Length+(at<0?14:0)];f.MouthRecords.CopyTo(bytes,0);
        if(at<0)at=records.Count;
        var record=bytes.AsSpan(at*14,14);record[0]=(byte)shape;record[1]=(byte)(replace?1:0);
        BinaryPrimitives.WriteUInt32LittleEndian(record[2..],(uint)image); // +2…+5: one u32 image index (F1)
        BinaryPrimitives.WriteInt16LittleEndian(record[6..],x);BinaryPrimitives.WriteInt16LittleEndian(record[8..],y);
        SetMouthRecords(f,bytes);
    }

    public void RemoveMouthOverlay(int animation,int frame,MouthShape shape)
    {
        if(!Enum.IsDefined(shape))throw new ArgumentOutOfRangeException(nameof(shape));
        var records=EditableMouthOverlays(animation,frame);int at=records.ToList().FindIndex(r=>r.Type==(byte)shape);
        if(at<0)return;
        var f=Model.Animations[animation].Frames[frame];var bytes=f.MouthRecords[..(at*14)].Concat(f.MouthRecords[((at+1)*14)..]).ToArray();
        SetMouthRecords(f,bytes);
    }
    void SetMouthRecords(ProjectFrame frame,byte[] bytes)
    {
        var before=frame.MouthRecords;
        try{frame.MouthRecords=bytes;Validate();}catch{frame.MouthRecords=before;throw;}
    }
}
