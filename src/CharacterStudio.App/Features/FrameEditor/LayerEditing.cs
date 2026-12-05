using System.Globalization;
using System.Windows.Media.Imaging;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App;

public sealed record EditorLayerRow(int Index,string ImageId,short X,short Y,BitmapSource? Thumbnail)
{
    public string Label=>$"{Index+1}. {ImageId}";
    /// <summary>Item text used by UI Automation: the visible row label.</summary>
    public override string ToString()=>Label;
    public string Position=>$"X {X}   Y {Y}";
}

public sealed partial class CharacterEditorViewModel
{
    EditorLayerRow[] layerRows=[];
    int? frameChosenDuringRefresh;
    int selectedLayer=-1;
    string layerX="0",layerY="0",layerImage="";
    public EditorLayerRow[] LayerRows {get=>layerRows;private set=>Set(ref layerRows,value);}
    string[] imageAssetIds=[];
    /// <summary>Image asset IDs in project order. The same array instance is returned while the IDs are unchanged, so
    /// readers do not allocate and the bound pickers keep their items instead of rebuilding them.</summary>
    public string[] ImageAssetIds
    {
        get
        {
            var images=document?.Project?.Model.Images;if(images==null)return [];
            bool same=images.Count==imageAssetIds.Length;
            for(int i=0;same&&i<images.Count;i++)same=string.Equals(images[i].Id,imageAssetIds[i],StringComparison.Ordinal);
            if(!same)imageAssetIds=images.Select(i=>i.Id).ToArray();
            return imageAssetIds;
        }
    }
    // Layer thumbnails depend only on the image's indices and the palette; both change only through history.
    readonly Dictionary<string,BitmapSource> layerThumbnails=new(StringComparer.Ordinal);
    (ProjectDocument? Project,long Revision) layerThumbnailKey;
    public int SelectedLayerIndex {get=>selectedLayer;set{if(Set(ref selectedLayer,value))LoadLayerDraft();}}
    public string LayerXText {get=>layerX;set{if(Set(ref layerX,value))RefreshLayerCommands();}}
    public string LayerYText {get=>layerY;set{if(Set(ref layerY,value))RefreshLayerCommands();}}
    public string LayerImageId {get=>layerImage;set{if(Set(ref layerImage,value))RefreshLayerCommands();}}
    ProjectFrame? EditableFrame=>document?.Project?.Model.Animations.ElementAtOrDefault(selectedIndex)?.Frames.ElementAtOrDefault(selectedFrame);
    bool CanEditLayers=>CanEditDuration&&!exporting&&!HasPendingDurationEdit&&!HasPendingControlEdit&&!HasPendingMouthEdit;
    public string LayerError=>!CanEditLayers?"":!short.TryParse(layerX,NumberStyles.Integer,CultureInfo.InvariantCulture,out _)||!short.TryParse(layerY,NumberStyles.Integer,CultureInfo.InvariantCulture,out _)?"Offsets must be whole numbers from -32768 to 32767.":!ImageAssetIds.Contains(layerImage)?"Choose an image asset.":"";
    public bool HasPendingLayerEdit=>IsProject&&selectedLayer>=0&&EditableFrame is {} f&&selectedLayer<f.Layers.Count&&
        (!short.TryParse(layerX,NumberStyles.Integer,CultureInfo.InvariantCulture,out var x)||x!=f.Layers[selectedLayer].X||
         !short.TryParse(layerY,NumberStyles.Integer,CultureInfo.InvariantCulture,out var y)||y!=f.Layers[selectedLayer].Y||LayerImageId!=f.Layers[selectedLayer].ImageId);
    /// <summary>True when the frame has a layer selected; placement fields only apply then.</summary>
    public bool HasSelectedLayer=>selectedLayer>=0&&selectedLayer<LayerRows.Length;
    /// <summary>Label of the image picker: the selected layer's image, or the image a new layer will use.</summary>
    public string LayerImageLabel=>HasSelectedLayer?"Image":"New layer";
    public RelayCommand ApplyLayerCommand {get;private set;}=null!;
    public RelayCommand AddLayerCommand {get;private set;}=null!;
    public RelayCommand DuplicateLayerCommand {get;private set;}=null!;
    public RelayCommand RemoveLayerCommand {get;private set;}=null!;
    public RelayCommand LayerUpCommand {get;private set;}=null!;
    public RelayCommand LayerDownCommand {get;private set;}=null!;
    void InitializeLayerEditing()
    {
        ApplyLayerCommand=new(()=>RunLayerEdit(()=>ProjectLayerEditing.SetPlacement(document!.Project!.Model,history!,selectedIndex,selectedFrame,selectedLayer,LayerImageId,short.Parse(layerX,CultureInfo.InvariantCulture),short.Parse(layerY,CultureInfo.InvariantCulture)),selectedLayer),()=>CanEditLayers&&selectedLayer>=0&&LayerError.Length==0);
        AddLayerCommand=new(()=>RunLayerEdit(()=>ProjectLayerEditing.Add(document!.Project!.Model,history!,selectedIndex,selectedFrame,LayerImageId,insertAt:0),0),()=>CanEditLayers&&ImageAssetIds.Contains(layerImage));
        DuplicateLayerCommand=new(()=>RunLayerEdit(()=>ProjectLayerEditing.Duplicate(document!.Project!.Model,history!,selectedIndex,selectedFrame,selectedLayer),selectedLayer+1),()=>CanEditLayers&&selectedLayer>=0);
        RemoveLayerCommand=new(()=>RunLayerEdit(()=>ProjectLayerEditing.Remove(document!.Project!.Model,history!,selectedIndex,selectedFrame,selectedLayer),Math.Max(0,selectedLayer-1)),()=>CanEditLayers&&selectedLayer>=0);
        LayerUpCommand=new(()=>MoveLayer(-1),()=>CanEditLayers&&selectedLayer>0);
        LayerDownCommand=new(()=>MoveLayer(1),()=>CanEditLayers&&selectedLayer>=0&&selectedLayer<LayerRows.Length-1);
    }
    /// <summary>Commits the selected layer's image/offset draft through the existing Apply command (Enter, focus loss or image choice).
    /// Invalid drafts are left in place with their validation message; nothing is applied.</summary>
    public bool CommitLayerDraft(){if(!HasPendingLayerEdit||!ApplyLayerCommand.CanExecute(null))return false;ApplyLayerCommand.Execute(null);return true;}
    /// <summary>Discards the layer draft and shows the applied values again (Esc).</summary>
    public void RevertLayerDraft()=>LoadLayerDraft();
    void MoveLayer(int delta){int next=selectedLayer+delta;RunLayerEdit(()=>ProjectLayerEditing.Move(document!.Project!.Model,history!,selectedIndex,selectedFrame,selectedLayer,next),next);}
    void RunLayerEdit(Func<bool> edit,int preferred)
    {
        try {if(edit()){IsDirty=history!.IsDirty;EditorTask=RefreshEditedVisualsAsync(selectedFrame,preferred);}}
        catch(Exception ex)when(IsExpected(ex)||ex is InvalidOperationException){EditStatus=ex.Message;}
    }
    async Task RefreshEditedVisualsAsync(int frame,int layer=0)
    {
        var source=document;int animation=selectedIndex;var selectedGroup=TimelineSelection;changingHistory=true;frameChosenDuringRefresh=null;RefreshDurationCommands();
        try
        {
            document!.RefreshCharacter();await PrepareSelectionAsync();
            if(!ReferenceEquals(source,document)||disposed||animation!=selectedIndex)return;
            // A frame chosen in the timeline while the edit was being applied (e.g. the click that committed a draft) wins.
            if(frameChosenDuringRefresh is int chosen&&chosen!=frame){frame=chosen;layer=0;}
            changingHistory=false;LoadFrameRows(frame);SetTimelineSelection(selectedGroup.Contains(frame)?selectedGroup:[frame],frame);LoadLayerRows(layer);SeekSelectedFrame();
        }
        finally {changingHistory=false;RefreshDurationCommands();}
    }
    ProjectFrame? layerRowsFrame;
    /// <summary>Reloads the layer rows. Without <paramref name="preferred"/>, reloading the same frame (after an edit, Undo or a refresh)
    /// keeps the selected layer; another frame starts at layer 1.</summary>
    void LoadLayerRows(int? preferred=null)
    {
        using var notifications=Notifications();
        var layers=EditableFrame?.Layers;
        var key=(document?.Project,history?.Revision??-1);
        if(layerThumbnailKey!=key||layerThumbnails.Count>512){layerThumbnails.Clear();layerThumbnailKey=key;}
        var used=new HashSet<string>(StringComparer.Ordinal);
        BitmapSource? Thumbnail(string id)
        {
            // At most 32 distinct thumbnails per frame, as before.
            if(!used.Contains(id)){if(used.Count>=32)return null;used.Add(id);}
            if(layerThumbnails.TryGetValue(id,out var prior))return prior;
            var project=document!.Project!;var image=project.Model.Images.Single(i=>i.Id==id);
            byte[] indices=project.ReadBlob(image.Indices);int width=Math.Min(48,(int)image.Width),height=Math.Min(48,(int)image.Height),stride=(image.Width+3)&~3;
            byte[] pixels=new byte[width*height*4];
            for(int y=0;y<height;y++)for(int x=0;x<width;x++)
            {
                byte index=indices[(image.Height-1-y*image.Height/height)*stride+x*image.Width/width];
                if(index==project.Model.Metadata.TransparentIndex)continue;
                uint color=project.Model.Metadata.Palette[index];int at=(y*width+x)*4;
                pixels[at]=(byte)color;pixels[at+1]=(byte)(color>>8);pixels[at+2]=(byte)(color>>16);pixels[at+3]=255;
            }
            var bitmap=BitmapSource.Create(width,height,96,96,System.Windows.Media.PixelFormats.Bgra32,null,pixels,width*4);bitmap.Freeze();layerThumbnails[id]=bitmap;return bitmap;
        }
        var rows=layers?.Select((l,i)=>new EditorLayerRow(i,l.ImageId,l.X,l.Y,Thumbnail(l.ImageId))).ToArray()??[];
        // Equal rows (same layers, same cached thumbnails) keep the bound collection and its containers.
        if(!rows.AsSpan().SequenceEqual(LayerRows))LayerRows=rows;
        var frameObject=EditableFrame;int target=preferred??(ReferenceEquals(frameObject,layerRowsFrame)&&selectedLayer>=0?selectedLayer:0);layerRowsFrame=frameObject;
        selectedLayer=LayerRows.Length==0?-1:Math.Clamp(target,0,LayerRows.Length-1);Changed(nameof(SelectedLayerIndex));Changed(nameof(ImageAssetIds));LoadLayerDraft();
    }
    void LoadLayerDraft()
    {
        var row=LayerRows.ElementAtOrDefault(selectedLayer);LayerXText=(row?.X??0).ToString(CultureInfo.InvariantCulture);LayerYText=(row?.Y??0).ToString(CultureInfo.InvariantCulture);LayerImageId=row?.ImageId??ImageAssetIds.FirstOrDefault()??"";RefreshLayerCommands();
    }
    void RefreshLayerCommands()
    {
        ApplyLayerCommand?.Refresh();AddLayerCommand?.Refresh();DuplicateLayerCommand?.Refresh();RemoveLayerCommand?.Refresh();LayerUpCommand?.Refresh();LayerDownCommand?.Refresh();
        Changed(nameof(LayerError));Changed(nameof(HasPendingLayerEdit));Changed(nameof(HasSelectedLayer));Changed(nameof(LayerImageLabel));SaveProjectCommand?.Refresh();SaveAsCommand?.Refresh();CompileCommand?.Refresh();ExportAcdCommand?.Refresh();Changed(nameof(PendingEditNotice));
    }
}
