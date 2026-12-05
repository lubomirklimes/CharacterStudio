using System.Globalization;
using System.Windows;
using System.Windows.Media.Imaging;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App;

public sealed record PreviewLayer(int Index,BitmapSource Image,double X,double Y,double Width,double Height);

public sealed partial class CharacterEditorViewModel
{
    int[] timelineSelection=[];
    bool snapToGrid;
    int gridSize=4;
    string batchTicks="10";
    (int Animation,int Frame,int Layer,short X,short Y)? placementGesture;
    readonly Dictionary<string,BitmapSource> directBitmaps=[];
    ProjectDocument? directBitmapProject;
    long directBitmapRevision=-1;
    public int[] TimelineSelection=>timelineSelection.ToArray();
    public string TimelineSelectionText=>$"{timelineSelection.Length} selected";
    public string BatchDurationTicks {get=>batchTicks;set=>Set(ref batchTicks,value);}
    public bool SnapToGrid {get=>snapToGrid;set=>Set(ref snapToGrid,value);}
    public int GridSize {get=>gridSize;set{if(value is >=1 and <=256)Set(ref gridSize,value);}}
    public bool CanTimelineEdit=>CanAuthorFrames&&!IsPreviewPlaying&&!requestPresentation&&!SemanticPreview;
    public string TimelineEditHint=>!IsProject?"Read-only ACS: decompile to edit frames.":IsPreviewPlaying||requestPresentation||SemanticPreview?
        "Stop playback and select a source frame before editing the timeline.":StructureAuthoringHint;
    bool DirectLayersSupported=>EditableFrame is {Layers.Count:>0} frame&&document?.Project is {} project&&frame.Layers.Select(l=>l.ImageId).Distinct()
        .Sum(id=>{var image=project.Model.Images.Single(i=>i.Id==id);return (long)image.Width*image.Height*4;})<=128L*1024*1024;
    public bool CanDirectEdit=>editWorkspace&&editTab==EditTab.Tools&&canvasTool==CanvasTool.MoveLayer&&CanEditLayers&&!HasPendingEdits&&!refreshingStructure&&!IsPreviewPlaying&&!requestPresentation&&!SemanticPreview&&!mouthApplied&&!visemes.HasCues&&DirectLayersSupported;
    public string DirectEditHint=>!IsProject?"Read-only ACS: decompile to edit layers.":!editWorkspace?"Preview mode: choose Edit to select and move image layers.":canvasTool!=CanvasTool.MoveLayer||editTab!=EditTab.Tools?"Choose Move layer (V) in the Tools tab to move image layers.":
        IsPreviewPlaying||requestPresentation||SemanticPreview?"Stop playback and select a source frame to edit layers.":mouthApplied||visemes.HasCues?"Clear the mouth preview to edit layers.":
        EditableFrame is {Layers.Count:0}?"This source frame has no image layers; its preview can hold the preceding pose. Add a layer in the Frame Editor to edit it.":
        !DirectLayersSupported?"This frame exceeds the direct preview image budget or has no editable source frame.":
        !CanDirectEdit?"Finish the current operation or apply/revert pending fields first.":"Drag a layer to move it. Arrow keys: 1 px (one grid step with Snap); Shift: 10 px. Esc cancels. Snap uses the grid size in pixels.";
    public PreviewLayer[] PreviewLayers=>EditableFrame?.Layers.Select((l,i)=>
    {
        var asset=document!.Project!.Model.Images.Single(a=>a.Id==l.ImageId);
        return new PreviewLayer(i,LayerBitmap(asset),l.X*Zoom,l.Y*Zoom,asset.Width*Zoom,asset.Height*Zoom);
    }).ToArray()??[];
    BitmapSource LayerBitmap(ProjectImage asset)
    {
        var p=document!.Project!;
        if(!ReferenceEquals(directBitmapProject,p)||directBitmapRevision!=history?.Revision){directBitmaps.Clear();directBitmapProject=p;directBitmapRevision=history?.Revision??-1;}
        if(directBitmaps.TryGetValue(asset.Id,out var cached))return cached;
        // Evict between source frames as well as revisions; shared layer instances reuse the same bitmap.
        if(directBitmaps.Values.Sum(i=>(long)i.PixelWidth*i.PixelHeight*4)+(long)asset.Width*asset.Height*4>128L*1024*1024)directBitmaps.Clear();
        byte[] indices=p.ReadBlob(asset.Indices);int stride=(asset.Width+3)&~3;var pixels=new byte[asset.Width*asset.Height*4];
        for(int y=0;y<asset.Height;y++)for(int x=0;x<asset.Width;x++)
        {
            byte index=indices[(asset.Height-1-y)*stride+x];if(index==p.Model.Metadata.TransparentIndex)continue;
            uint color=p.Model.Metadata.Palette[index];int at=(y*asset.Width+x)*4;
            pixels[at]=(byte)color;pixels[at+1]=(byte)(color>>8);pixels[at+2]=(byte)(color>>16);pixels[at+3]=255;
        }
        var result=BitmapSource.Create(asset.Width,asset.Height,96,96,System.Windows.Media.PixelFormats.Bgra32,null,pixels,asset.Width*4);result.Freeze();directBitmaps[asset.Id]=result;return result;
    }
    public void SetTimelineSelection(IEnumerable<int> indices,int lead)
    {
        using var _=Notifications();
        var next=indices.Where(i=>i>=0&&i<FrameRows.Length).Distinct().Order().ToArray();
        if(next.Length==0&&SelectedFrameIndex>=0)next=[SelectedFrameIndex];
        if(next.Contains(lead))SelectedFrameIndex=lead;
        timelineSelection=next;Changed(nameof(TimelineSelection));Changed(nameof(TimelineSelectionText));RefreshStructureCommands();
    }
    public bool ApplyTimelineDuration(IEnumerable<int> frames,int ticks)
    {
        if(!CanTimelineEdit){StructureStatus=TimelineEditHint;return false;}
        var picked=frames.ToArray();
        try
        {
            if(!history!.SetDurations(selectedIndex,picked,ticks,new(selectedIndex,selectedFrame){Frames=TimelineSelection}))return false;
            int lead=selectedFrame;IsDirty=history.IsDirty;RefreshEditedTiming(selectedIndex,lead);SetTimelineSelection(picked,lead);
            StructureStatus=$"{picked.Length} frame(s): {ticks} ticks · {ticks*10} ms.";return true;
        }
        catch(Exception ex)when(ex is ArgumentException or InvalidOperationException){StructureStatus=ex.Message;return false;}
    }
    public void ApplyBatchDuration()
    {
        if(!int.TryParse(batchTicks,NumberStyles.None,CultureInfo.InvariantCulture,out int ticks)){StructureStatus="Enter 0..65535 ticks (10 ms each).";return;}
        ApplyTimelineDuration(TimelineSelection,ticks);
    }
    public void ShowDurationFeedback(int ticks)=>StructureStatus=$"{ticks} ticks · {ticks*10} ms · release to apply; Esc to cancel.";
    public Task MoveTimelineFramesAsync(int boundary){EditorTask=RunTimelineOperationAsync("move",boundary);return EditorTask;}
    async Task RunTimelineOperationAsync(string operation,int boundary=-1)
    {
        if(!CanTimelineEdit){StructureStatus="Stop playback and apply or revert pending drafts before editing the timeline.";return;}
        int[] picked=timelineSelection.Length>0?TimelineSelection:[selectedFrame];
        int at=operation=="duplicate"?picked[^1]+1:operation=="delete"?Math.Min(picked[0],FrameRows.Length-picked.Length-1):boundary-picked.Count(i=>i<boundary);
        int[] after=operation=="delete"?[Math.Max(0,at)]:Enumerable.Range(at,picked.Length).ToArray();
        try
        {
            await ApplyStructureAsync((p,h,old)=>operation switch
            {
                "duplicate"=>p.DuplicateFrames(h,old.Animation,picked,old),
                "delete"=>p.DeleteFrames(h,old.Animation,picked,old),
                _=>p.MoveFrames(h,old.Animation,picked,boundary,old)
            },(_,old)=>new(old.Animation,Math.Max(0,at)){Frames=after},true,operation+" frames");
        }
        catch(Exception ex)when(IsExpected(ex)||ex is InvalidOperationException){StructureStatus=ex.Message;}
    }
    public static int SnapOffset(double value,int grid)=>checked((int)(Math.Round(value/Math.Max(1,grid),MidpointRounding.AwayFromZero)*Math.Max(1,grid)));
    public bool BeginLayerGesture(int layer)
    {
        if(!CanDirectEdit||EditableFrame is not {} f||layer<0||layer>=f.Layers.Count)return false;
        SelectedLayerIndex=layer;var l=f.Layers[layer];placementGesture=(selectedIndex,selectedFrame,layer,l.X,l.Y);return true;
    }
    public Point UpdateLayerGesture(double dx,double dy)
    {
        if(placementGesture is not {} g)return new();
        if(!CanDirectEdit||g.Animation!=selectedIndex||g.Frame!=selectedFrame){CancelLayerGesture();return new();}
        int x=Math.Clamp(SnapOffset(g.X+dx,snapToGrid?gridSize:1),short.MinValue,short.MaxValue);
        int y=Math.Clamp(SnapOffset(g.Y+dy,snapToGrid?gridSize:1),short.MinValue,short.MaxValue);
        return new(x,y);
    }
    public bool EndLayerGesture(double dx,double dy)
    {
        if(placementGesture is not {} g)return false;
        var point=UpdateLayerGesture(dx,dy);if(placementGesture==null)return false;
        placementGesture=null;
        RunLayerEdit(()=>ProjectLayerEditing.SetPlacement(document!.Project!.Model,history!,g.Animation,g.Frame,g.Layer,EditableFrame!.Layers[g.Layer].ImageId,(int)point.X,(int)point.Y),g.Layer);return true;
    }
    public void CancelLayerGesture(){placementGesture=null;}
    public bool NudgeLayer(int dx,int dy)
    {
        if(snapToGrid){if(Math.Abs(dx)==1)dx*=gridSize;if(Math.Abs(dy)==1)dy*=gridSize;}
        if(!BeginLayerGesture(selectedLayer))return false;return EndLayerGesture(dx,dy);
    }
    void InitializeVisualEditing()
    {
        PropertyChanged+=(_,e)=>
        {
            if(e.PropertyName is nameof(FrameRows)) {timelineSelection=selectedFrame>=0?[selectedFrame]:[];Changed(nameof(TimelineSelection));Changed(nameof(TimelineSelectionText));}
            if(e.PropertyName is nameof(CanEditDuration) or nameof(Position) or nameof(ActivePreviewMode) or nameof(HasPendingLayerEdit) or nameof(HasPendingControlEdit) or nameof(HasPendingMouthEdit) or nameof(ActiveMouthShape) or nameof(SelectedFrameRow))
            {Changed(nameof(CanDirectEdit));Changed(nameof(CanTimelineEdit));Changed(nameof(DirectEditHint));}
            if(e.PropertyName is nameof(Position) or nameof(ActivePreviewMode))RefreshStructureCommands();
        };
    }
}
