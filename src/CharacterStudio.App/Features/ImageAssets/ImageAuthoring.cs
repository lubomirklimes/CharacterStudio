using System.Windows.Media;
using System.Windows.Media.Imaging;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App;

public sealed record ImageAssetRow(string Id,int Width,int Height,bool Authored,int Uses)
{
    public string Label=>$"{Id} · {Width}×{Height}";
    public string Detail=>$"{(Authored?"Authored":"Source")} · {Uses} layer/mouth uses";
    public override string ToString()=>$"{Label}, {Detail}";
}

public sealed partial class CharacterEditorViewModel
{
    public string ImageAuthoringHint=>!IsProject?"Open an editable project to create or import image assets.":
        IsFileBusy||changingHistory||exporting?"Wait for the current operation to finish.":
        HasPendingEdits?"Apply or revert pending drafts before managing image assets.":
        !CanEditDuration?"Select an editable source frame before managing images.":
        "Create, duplicate or import an indexed image; assigning it to a layer is a separate explicit edit.";
    public bool CanManageImages=>IsProject&&!IsFileBusy&&!changingHistory&&!exporting&&!HasPendingEdits&&CanEditDuration;
    void RequireImageAuthoring()
    {
        if(!CanManageImages||document?.Project==null||history==null)throw new InvalidOperationException(ImageAuthoringHint);
    }
    public ImageAssetRow[] ImageAssets()
    {
        RequireImageAuthoring();var p=document!.Project!;var uses=new int[p.Model.Images.Count];
        var byId=p.Model.Images.Select((i,n)=>(i.Id,n)).ToDictionary(x=>x.Id,x=>x.n,StringComparer.Ordinal);
        foreach(var a in p.Model.Animations)foreach(var f in a.Frames)
        {
            foreach(var l in f.Layers)uses[byId[l.ImageId]]++;
            foreach(var m in MouthOverlayRecords.Read(f.MouthRecords))if(m.ImageIndex<uses.Length)uses[(int)m.ImageIndex]++;
        }
        return p.Model.Images.Select((i,n)=>new ImageAssetRow(i.Id,i.Width,i.Height,i.IsAuthored,uses[n])).ToArray();
    }
    /// <summary>Initial size offered for a new blank image: the size of <paramref name="likeImageId"/> when given (a mouth shape is drawn
    /// like the image it replaces), otherwise the character canvas, so a new layer image covers the frame.</summary>
    public (int Width,int Height) BlankImageDefaultSize(string? likeImageId=null)
    {
        var m=document?.Project?.Model;if(m==null)return(1,1);
        if(likeImageId!=null&&m.Images.FirstOrDefault(i=>i.Id==likeImageId) is {} image)return(image.Width,image.Height);
        static int Clamp(int value)=>Math.Clamp(value,1,ProjectDocument.MaxAuthoringDimension);
        return(Clamp(m.Metadata.Width),Clamp(m.Metadata.Height));
    }
    public (uint[] Palette,byte Key) ImagePalette()
    {
        RequireImageAuthoring();var m=document!.Project!.Model.Metadata;return(m.Palette.ToArray(),m.TransparentIndex);
    }
    public string ImagePixelReason(string id)
    {
        if(!CanManageImages)return ImageAuthoringHint;
        var p=document!.Project!;var image=p.Model.Images.SingleOrDefault(i=>i.Id==id);
        if(image==null)return "Select an image asset.";
        if(image.Width>IndexedPixelOperations.MaxDimension||image.Height>IndexedPixelOperations.MaxDimension)return $"Pixel editing and duplication support images up to {IndexedPixelOperations.MaxDimension}×{IndexedPixelOperations.MaxDimension}; this one is {image.Width}×{image.Height}. Original asset remains preserved.";
        try{p.ValidatePixelEditing(id);return "";}catch(NotSupportedException ex){return ex.Message;}
    }
    public PixelEditorSession? CreateAssetPixelEditorSession(string id)
    {
        string reason=ImagePixelReason(id);if(reason.Length>0){AssetEditStatus=reason;return null;}
        return CreateImagePixelSession(id);
    }
    public RgbaBitmap ReadAssetBitmap(string id)
    {
        RequireImageAuthoring();var p=document!.Project!;var i=p.Model.Images.Single(i=>i.Id==id);var bytes=p.ReadBlob(i.Indices);var palette=p.Model.Metadata.Palette;byte key=p.Model.Metadata.TransparentIndex;
        int w=i.Width,h=i.Height,stride=(w+3)&~3;var rgba=new byte[w*h*4];
        for(int y=0;y<h;y++)for(int x=0;x<w;x++)
        {
            byte index=bytes[(h-1-y)*stride+x];if(index==key)continue;uint color=palette[index];int at=(y*w+x)*4;
            rgba[at]=(byte)(color>>16);rgba[at+1]=(byte)(color>>8);rgba[at+2]=(byte)color;rgba[at+3]=255;
        }
        return new(w,h,rgba);
    }
    public static BitmapSource ImageAuthoringBitmap(RgbaBitmap bitmap)
    {
        byte[] bgra=bitmap.ToArray();for(int i=0;i<bgra.Length;i+=4)(bgra[i],bgra[i+2])=(bgra[i+2],bgra[i]);
        var result=BitmapSource.Create(bitmap.Width,bitmap.Height,96,96,PixelFormats.Bgra32,null,bgra,bitmap.Width*4);result.Freeze();return result;
    }
    async Task<string> CreateImageAsync(Func<ProjectDocument,ProjectEditHistory,string> create)
    {
        RequireImageAuthoring();string id=create(document!.Project!,history!);IsDirty=history!.IsDirty;
        await RefreshEditedVisualsAsync(selectedFrame,Math.Max(0,selectedLayer));AssetEditStatus=$"Created {id}. Existing layer references are unchanged.";return id;
    }
    public Task<string> CreateBlankImageAsync(int width,int height)=>CreateImageAsync((p,h)=>p.AddBlankImage(h,width,height));
    public Task<string> DuplicateImageAsync(string id)=>CreateImageAsync((p,h)=>p.DuplicateImage(h,id));
    public Task<string> ImportImageAsync(RgbaBitmap source,uint[] expectedPalette,byte expectedKey)
    {
        RequireImageAuthoring();var m=document!.Project!.Model.Metadata;
        if(m.TransparentIndex!=expectedKey||!m.Palette.AsSpan().SequenceEqual(expectedPalette))throw new InvalidOperationException("Palette changed since preview. Choose the PNG again.");
        var preview=PngImport.Map(source,m.Palette,m.TransparentIndex);
        if(!preview.CanApply)throw new InvalidOperationException("PNG contains rejected pixels; no image was created.");
        return CreateImageAsync((p,h)=>p.AddIndexedImage(h,source.Width,source.Height,preview.Indices));
    }
    /// <summary>Imports reviewed PNG candidates as new images named after their files, as one Undo step. Options are re-applied against
    /// the live palette so a palette change since the preview is refused instead of silently re-mapped.</summary>
    public Task<string[]> ImportImagesAsync(IReadOnlyList<PngImportCandidate> candidates,PngMappingOptions options,bool trim,uint[] expectedPalette,byte expectedKey)
    {
        RequireImageAuthoring();var m=document!.Project!.Model.Metadata;
        if(m.TransparentIndex!=expectedKey||!m.Palette.AsSpan().SequenceEqual(expectedPalette))throw new InvalidOperationException("Palette changed since preview. Choose the PNG files again.");
        if(candidates.Count==0)throw new ArgumentException("Choose at least one PNG.");
        var requests=new List<ProjectDocument.AuthoredImageRequest>();
        foreach(var c in candidates)
        {
            c.Map(m.Palette,m.TransparentIndex,options,trim);
            if(!c.CanApply)throw new InvalidOperationException($"{c.FileName}: {c.Status}");
            requests.Add(new(c.Crop.Width,c.Crop.Height,c.Visible,c.Name));
        }
        return CreateImagesAsync(requests,requests.Count==1?"Import PNG image":$"Import {requests.Count} PNG images");
    }
    async Task<string[]> CreateImagesAsync(IReadOnlyList<ProjectDocument.AuthoredImageRequest> requests,string label)
    {
        RequireImageAuthoring();string[] ids=document!.Project!.AddAuthoredImages(history!,requests,label,null);IsDirty=history!.IsDirty;
        await RefreshEditedVisualsAsync(selectedFrame,Math.Max(0,selectedLayer));AssetEditStatus=$"Created {string.Join(", ",ids)}. Existing layer references are unchanged.";return ids;
    }
    public async Task UseImageOnLayerAsync(string id)
    {
        RequireImageAuthoring();var f=EditableFrame!;bool changed=selectedLayer>=0&&selectedLayer<f.Layers.Count?
            ProjectLayerEditing.SetPlacement(document!.Project!.Model,history!,selectedIndex,selectedFrame,selectedLayer,id,f.Layers[selectedLayer].X,f.Layers[selectedLayer].Y):
            ProjectLayerEditing.Add(document!.Project!.Model,history!,selectedIndex,selectedFrame,id);
        if(changed){IsDirty=history!.IsDirty;await RefreshEditedVisualsAsync(selectedFrame,Math.Max(0,selectedLayer));}
        AssetEditStatus=changed?$"Layer now uses {id}.":"Layer already uses this image.";
    }
}
