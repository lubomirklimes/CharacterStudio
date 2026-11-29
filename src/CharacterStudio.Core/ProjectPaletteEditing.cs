using CharacterRuntime.Acs;
using CharacterRuntime.Core;
namespace CharacterStudio.Core;

/// <summary>One image affected by a palette remap preview.</summary>
public sealed record PaletteRemapImage(string ImageId,int ChangedPixels,int BecomeTransparent,int BecomeVisible,int MaxColorDifference,string? Refusal);

/// <summary>What a palette remap would change, computed without mutating the project.</summary>
public sealed record PaletteRemapPreview(IReadOnlyList<PaletteRemapImage> Images,int ChangedPixels,int BecomeTransparent,int MaxColorDifference,
    double MeanColorDifference,IReadOnlyList<string> Problems)
{
    public bool CanApply=>Problems.Count==0&&ChangedPixels>0;
    /// <summary>One short line for the UI.</summary>
    public string Summary=>ChangedPixels==0?"No pixel uses the remapped colors.":
        $"{Images.Count(i=>i.ChangedPixels>0)} images · {ChangedPixels:N0} pixels change · largest color difference {MaxColorDifference}"+
        (BecomeTransparent>0?$" · {BecomeTransparent:N0} pixels become transparent":"");
}

/// <summary>Character-wide palette, localized-name and palette-remap editing. Every change is one atomic Undo step;
/// metadata edits never touch image indices, and a remap rewrites indices only after a full preflight.</summary>
public sealed partial class ProjectDocument
{
    /// <summary>Sets palette colors (RGB 0xRRGGBB). The stored reserved high byte of each entry is kept. Pixels keep their indices.</summary>
    public bool SetPaletteColors(ProjectEditHistory history,IReadOnlyDictionary<int,uint> colors)
    {
        RequireAuthoringHistory(history);ArgumentNullException.ThrowIfNull(colors);
        var before=Model.Metadata.Palette.ToArray();var after=before.ToArray();
        foreach(var (index,rgb) in colors)
        {
            if((uint)index>=(uint)before.Length)throw new ArgumentOutOfRangeException(nameof(colors),$"Palette index {index} is outside the {before.Length}-color palette.");
            if(rgb>0xFFFFFF)throw new ArgumentOutOfRangeException(nameof(colors),"Colors are 24-bit RGB values.");
            after[index]=(before[index]&0xFF000000)|rgb;
        }
        if(after.SequenceEqual(before))return false;
        return history.ApplyMutation(-1,-1,colors.Count==1?"Edit palette color":"Edit palette colors",
            ()=>{Model.Metadata.Palette=after.ToArray();Validate();},()=>{Model.Metadata.Palette=before.ToArray();Validate();},pixelsChanged:true);
    }

    /// <summary>Replaces all localized names (language, name, description, extra description) as one Undo step.
    /// Language IDs must be unique; the first entry is the one applications show by default.</summary>
    public bool SetLocalizedNames(ProjectEditHistory history,IReadOnlyList<LocalizedName> names)
    {
        RequireAuthoringHistory(history);ArgumentNullException.ThrowIfNull(names);
        if(names.Count is <1 or >256)throw new ArgumentException("Keep between 1 and 256 languages.",nameof(names));
        if(names.Select(n=>n.Language).Distinct().Count()!=names.Count)throw new ArgumentException("Each language can appear only once.",nameof(names));
        var old=Model.Metadata.Names.ToList();
        for(int i=0;i<names.Count;i++)
        {
            var n=names[i];if(n.Language==0)throw new ArgumentException("Choose a language ID (for example 1033 for English).",nameof(names));
            // Unchanged entries from the source are kept as they are, even if they exceed the editor's own limits.
            if(i<old.Count&&old[i]==n)continue;
            RequireCharacterText(n.Name,n.Description);
            if(n.ExtraDescription.Length>1024||n.ExtraDescription.Contains('\0'))throw new ArgumentException("Extra descriptions are limited to 1024 characters.",nameof(names));
        }
        if(old.SequenceEqual(names))return false;
        var after=names.ToList();var candidate=Snapshot();candidate.Model.Metadata.Names=after.ToList();candidate.Validate();
        return history.ApplyMutation(-1,-1,"Edit character names",()=>{Model.Metadata.Names=after.ToList();Validate();},()=>{Model.Metadata.Names=old.ToList();Validate();});
    }

    /// <summary>Previews mapping every pixel index i to mapping[i] while the palette becomes <paramref name="palette"/> (same length).
    /// Nothing changes. The transparent key must map to itself and no visible index may map to the key unless allowed.</summary>
    public PaletteRemapPreview PreviewPaletteRemap(IReadOnlyList<byte> mapping,IReadOnlyList<uint>? palette=null,bool allowNewTransparency=false,CancellationToken cancellation=default)
    {
        var meta=Model.Metadata;var target=(palette??meta.Palette).ToArray();var problems=new List<string>();
        if(mapping.Count!=256)throw new ArgumentException("Supply a 256-entry index mapping.",nameof(mapping));
        if(target.Length!=meta.Palette.Length)problems.Add("A remap keeps the palette size.");
        byte key=meta.TransparentIndex;
        if(mapping[key]!=key)problems.Add("The transparent index must stay transparent.");
        for(int i=0;i<meta.Palette.Length;i++)if(mapping[i]>=target.Length&&mapping[i]!=key)problems.Add($"Index {i} maps to {mapping[i]}, outside the palette.");
        var images=new List<PaletteRemapImage>();int changed=0,transparent=0,maxDiff=0;double sumDiff=0;
        int Diff(uint a,uint b)=>Math.Max(Math.Abs((int)((a>>16)&255)-(int)((b>>16)&255)),Math.Max(Math.Abs((int)((a>>8)&255)-(int)((b>>8)&255)),Math.Abs((int)(a&255)-(int)(b&255))));
        foreach(var image in Model.Images)
        {
            cancellation.ThrowIfCancellationRequested();if(image.Undecodable!=null)continue;
            byte[] data=ReadBlob(image.Indices),next=Remapped(data,image.Width,image.Height,mapping);
            int c=0,t=0,v=0,d=0;int stride=(image.Width+3)&~3;
            for(int y=0;y<image.Height;y++)for(int x=0;x<image.Width;x++)
            {
                int at=y*stride+x;byte a=data[at],b=next[at];
                if(a==key&&b==key)continue;
                if(b==key){t++;c++;continue;}
                if(a==key){v++;c++;continue;}
                int diff=a<meta.Palette.Length&&b<target.Length?Diff(meta.Palette[a],target[b]):255;
                if(a!=b||diff!=0){c++;d=Math.Max(d,diff);sumDiff+=diff;}
            }
            if(c==0)continue;
            string? refusal=null;
            if(!next.AsSpan().SequenceEqual(data))
                try{CompilerSupport.ImageSuffix(this,image,next,cancellation);}
                catch(AcsFormatException ex){refusal=ex.Message;}
            images.Add(new(image.Id,c,t,v,d,refusal));changed+=c;transparent+=t;maxDiff=Math.Max(maxDiff,d);
        }
        if(transparent>0&&!allowNewTransparency)problems.Add($"{transparent:N0} visible pixels would become transparent.");
        foreach(var r in images.Where(i=>i.Refusal!=null))problems.Add($"Image {r.ImageId}: {r.Refusal}");
        int colored=changed-transparent-images.Sum(i=>i.BecomeVisible);
        return new(images,changed,transparent,maxDiff,colored>0?sumDiff/colored:0,problems);
    }

    /// <summary>Applies a previewed remap: new palette plus rewritten image indices, atomically, as one Undo step.</summary>
    public bool ApplyPaletteRemap(ProjectEditHistory history,IReadOnlyList<byte> mapping,IReadOnlyList<uint>? palette=null,bool allowNewTransparency=false,CancellationToken cancellation=default)
    {
        RequireAuthoringHistory(history);
        var preview=PreviewPaletteRemap(mapping,palette,allowNewTransparency,cancellation);
        if(preview.Problems.Count>0)throw new InvalidOperationException("Palette remap refused: "+string.Join(" ",preview.Problems));
        var oldPalette=Model.Metadata.Palette.ToArray();var newPalette=(palette??oldPalette).ToArray();
        if(preview.ChangedPixels==0&&newPalette.SequenceEqual(oldPalette))return false;
        var map=mapping.ToArray();var affected=preview.Images.Select(i=>i.ImageId).ToHashSet(StringComparer.Ordinal);
        var beforeAssets=CaptureAssetState();ProjectAssetState? afterAssets=null;
        return history.ApplyMutation(-1,-1,"Remap palette",()=>
        {
            if(afterAssets!=null){RestoreAssetState(afterAssets);Model.Metadata.Palette=newPalette.ToArray();Validate();return;}
            try
            {
                Model.Metadata.Palette=newPalette.ToArray();
                foreach(var image in Model.Images.Where(i=>affected.Contains(i.Id)))
                {
                    byte[] next=Remapped(ReadBlob(image.Indices),image.Width,image.Height,map);
                    CompilerSupport.ImageSuffix(this,image,next,cancellation);
                    blobs[image.Indices.Path]=next;image.Indices.Bytes=next.LongLength;image.Indices.Sha256=ProjectStore.Hash(next);
                }
                Validate();afterAssets=CaptureAssetState();
            }
            catch{RestoreAssetState(beforeAssets);Model.Metadata.Palette=oldPalette.ToArray();throw;}
        },()=>{RestoreAssetState(beforeAssets);Model.Metadata.Palette=oldPalette.ToArray();Validate();},pixelsChanged:true);
    }

    /// <summary>A 256-entry identity mapping with <paramref name="from"/> redirected to <paramref name="to"/>.</summary>
    public static byte[] RedirectIndex(byte from,byte to){var map=Enumerable.Range(0,256).Select(i=>(byte)i).ToArray();map[from]=to;return map;}

    static byte[] Remapped(byte[] data,int width,int height,IReadOnlyList<byte> map)
    {
        var next=data.ToArray();int stride=(width+3)&~3;
        // Only visible columns are remapped; row padding keeps its original bytes.
        for(int y=0;y<height;y++)for(int x=0;x<width;x++){int at=y*stride+x;next[at]=map[next[at]];}
        return next;
    }
}
