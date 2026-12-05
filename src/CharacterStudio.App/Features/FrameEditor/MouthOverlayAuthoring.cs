using System.Globalization;
using System.Windows.Media.Imaging;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App;

/// <summary>A copied mouth overlay configuration: image references (never copies of the images) with offsets and Replace body.</summary>
public sealed record MouthOverlayClipboard(int Animation,int Frame,string AnimationName,MouthOverlaySetEntry[] Entries)
{
    public string Label=>$"{Entries.Length} shape(s) from {AnimationName} frame {Frame+1}";
}

/// <summary>One reviewed row of an overlay import: which shape it fills, the reviewed PNG and its character-canvas offset.</summary>
public sealed record MouthOverlayImportItem(MouthShape Shape,PngImportCandidate Candidate,short X,short Y,bool Replace);

public enum MouthTargetScope { CurrentFrame, NextFrame, SelectedFrames, FrameRange, EntireAnimation }

// Mouth overlay set authoring for the Frame Editor's Mouth overlays toolbar. Every operation goes through ProjectDocument and the
// global edit history as one Undo step; images are shared by reference and only the Image Assets library creates new ones.
public sealed partial class CharacterEditorViewModel
{
    MouthOverlayClipboard? mouthClipboard;
    bool mouthPlacementMode;
    public MouthOverlayClipboard? MouthClipboard {get=>mouthClipboard;private set{if(Set(ref mouthClipboard,value)){Changed(nameof(HasMouthClipboard));Changed(nameof(MouthClipboardText));RefreshMouthSetState();}}}
    public bool HasMouthClipboard=>mouthClipboard!=null;
    public string MouthClipboardText=>mouthClipboard?.Label??"No overlay set copied.";

    bool MouthSetIdle=>IsProject&&CanEditDuration&&!exporting&&!IsFileBusy&&!changingHistory&&!HasPendingEdits;
    /// <summary>Why the overlay-set toolbar is disabled; empty when it can be used.</summary>
    public string MouthSetHint=>!IsProject?"Open an editable project to author mouth overlays.":!CanEditMouthOverlays?MouthOverlayUnavailableReason:
        HasPendingEdits?"Apply or revert pending drafts first.":!MouthSetIdle?"Wait for the current operation to finish.":"";
    public bool CanImportMouthOverlays=>MouthSetIdle&&CanEditMouthOverlays;
    public bool CanCopyMouthSet=>CanImportMouthOverlays&&DefinedMouthShapeCount>0;
    public bool CanPasteMouthSet=>CanImportMouthOverlays&&mouthClipboard!=null;
    public bool CanApplyMouthSetToFrames=>MouthSetIdle&&CanEditMouthOverlays&&(mouthClipboard!=null||DefinedMouthShapeCount>0);
    public bool CanClearMouthSet=>CanCopyMouthSet;
    public bool CanShiftMouthSet=>CanCopyMouthSet;
    public string ImportMouthHint=>CanImportMouthOverlays?$"Import a PNG as a new image and assign it to {mouthEditorShape} on this frame (one Undo step).":MouthSetHint;
    public string ImportMouthSetHint=>CanImportMouthOverlays?"Import up to seven PNG files and review the shape mapping, positions and conversion before assigning them (one Undo step).":MouthSetHint;
    public string CopyMouthSetHint=>CanCopyMouthSet?"Copy this frame's complete overlay set (image references, offsets, Replace body).":CanImportMouthOverlays?"This frame has no overlays to copy.":MouthSetHint;
    public string PasteMouthSetHint=>!CanImportMouthOverlays?MouthSetHint:mouthClipboard==null?"Copy an overlay set first.":$"Replace this frame's overlays with {mouthClipboard.Label} (one Undo step).";
    public string ApplyMouthSetHint=>CanApplyMouthSetToFrames?"Apply the copied set (or this frame's set) to the next, selected, a range or all frames, with a preview first.":
        CanImportMouthOverlays?"Copy an overlay set or define overlays on this frame first.":MouthSetHint;
    public string ClearMouthSetHint=>CanClearMouthSet?"Remove all mouth overlays from this frame (images stay in the library; one Undo step).":CanImportMouthOverlays?"This frame has no overlays.":MouthSetHint;
    public bool CanEditMouthImagePixels=>MouthSetIdle&&ImageAssetIds.Contains(mouthEditorImage)&&ImagePixelReason(mouthEditorImage).Length==0;
    public string MouthImagePixelsHint=>!ImageAssetIds.Contains(mouthEditorImage)?"Choose or import a mouth image first.":!MouthSetIdle?MouthSetHint:
        ImagePixelReason(mouthEditorImage) is {Length:>0} reason?reason:$"Edit the pixels of shared image '{mouthEditorImage}' (every frame using it changes).";

    /// <summary>When on, dragging on the preview moves the selected shape's overlay; release applies it (one Undo step).</summary>
    public bool MouthPlacementMode {get=>mouthPlacementMode;set{if(Set(ref mouthPlacementMode,value)){Changed(nameof(CanPlaceMouthOnPreview));Changed(nameof(MouthPlacementHint));}}}
    public bool CanPlaceMouthOnPreview=>mouthPlacementMode&&CanImportMouthOverlays&&ImageAssetIds.Contains(mouthEditorImage)&&!IsPreviewPlaying&&MouthEditorError.Length==0;
    public string MouthPlacementHint=>!mouthPlacementMode?"Turn on to drag the selected shape's overlay on the preview.":
        CanPlaceMouthOnPreview?$"Drag on the preview to place {mouthEditorShape}. Arrow keys: 1 px; Shift: 10 px. Release applies (one Undo step); Esc cancels.":
        IsPreviewPlaying?"Stop playback to place the overlay.":MouthDraftError.Length>0?MouthDraftError:MouthSetHint.Length>0?MouthSetHint:"Choose a mouth image first.";
    /// <summary>The overlay image and draft offset drawn over the preview while placing it.</summary>
    public (BitmapSource Image,int X,int Y)? MouthPlacementGhost
    {
        get
        {
            if(!CanPlaceMouthOnPreview||document?.Project is not {} p)return null;
            var image=p.Model.Images.FirstOrDefault(i=>i.Id==mouthEditorImage);if(image==null)return null;
            if(!short.TryParse(mouthEditorX,NumberStyles.Integer,CultureInfo.InvariantCulture,out short x)||!short.TryParse(mouthEditorY,NumberStyles.Integer,CultureInfo.InvariantCulture,out short y))return null;
            return (LayerBitmap(image),x,y);
        }
    }

    void RefreshMouthSetState()
    {
        foreach(string name in new[]{nameof(MouthSetHint),nameof(CanImportMouthOverlays),nameof(CanCopyMouthSet),nameof(CanPasteMouthSet),nameof(CanApplyMouthSetToFrames),nameof(CanClearMouthSet),
            nameof(CanShiftMouthSet),nameof(ImportMouthHint),nameof(ImportMouthSetHint),nameof(CopyMouthSetHint),nameof(PasteMouthSetHint),nameof(ApplyMouthSetHint),nameof(ClearMouthSetHint),
            nameof(CanEditMouthImagePixels),nameof(MouthImagePixelsHint),nameof(CanPlaceMouthOnPreview),nameof(MouthPlacementHint),nameof(MouthPlacementGhost)})Changed(name);
    }
    void InitializeMouthOverlayAuthoring()
    {
        PropertyChanged+=(_,e)=>
        {
            if(e.PropertyName is nameof(CanEditMouthOverlays) or nameof(MouthOverlayUnavailableReason) or nameof(DefinedMouthShapeCount) or nameof(HasPendingEdits)
                or nameof(MouthEditorShape) or nameof(MouthEditorImageId) or nameof(MouthEditorX) or nameof(MouthEditorY) or nameof(CanEditDuration) or nameof(IsFileBusy)
                or nameof(IsPreviewPlaying) or nameof(MouthDraftError) or nameof(SelectedFrameIndex) or nameof(ImageAssetIds) or nameof(MouthRecordExists))RefreshMouthSetState();
        };
    }

    /// <summary>Character-canvas origin suggested for full-canvas or cropped source PNGs: the offset of the frame layer whose image has the
    /// same size as the PNG (the PNG was cut from that image), otherwise (0, 0).</summary>
    public (int X,int Y,string Reason) SuggestMouthSourceOrigin(int sourceWidth,int sourceHeight)
    {
        if(EditableFrame is {} f&&document?.Project is {} p)
            for(int i=f.Layers.Count-1;i>=0;i--)
            {
                var l=f.Layers[i];var image=p.Model.Images.Single(x=>x.Id==l.ImageId);
                if(image.Width==sourceWidth&&image.Height==sourceHeight)return (l.X,l.Y,$"Aligned with layer {i+1} ({l.ImageId}), which has the same {sourceWidth} × {sourceHeight} size.");
            }
        var meta=document?.Project?.Model.Metadata;
        return (0,0,meta!=null&&meta.Width==sourceWidth&&meta.Height==sourceHeight?"Source PNGs match the character canvas; origin (0, 0).":
            $"No layer matches the {sourceWidth} × {sourceHeight} source canvas; origin (0, 0). Adjust it if the PNGs were exported relative to another position.");
    }
    public (int Width,int Height) CharacterCanvas=>document?.Project?.Model.Metadata is {} m?(m.Width,m.Height):(0,0);
    public (bool Clipped,bool Outside) MouthCanvasFit(int x,int y,int width,int height)=>document?.Project?.OverlayCanvasFit(x,y,width,height)??(false,false);
    public (uint[] Palette,byte Key) MouthImportPalette()
    {
        if(document?.Project is not {} p)throw new InvalidOperationException("Open an editable project first.");
        return (p.Model.Metadata.Palette.ToArray(),p.Model.Metadata.TransparentIndex);
    }
    /// <summary>Shapes already defined on this frame (for the import review: which rows replace an existing overlay).</summary>
    public HashSet<MouthShape> DefinedMouthShapes()=>EditableFrame is {} f&&CanEditMouthOverlays?MouthOverlayRecords.Read(f.MouthRecords).Select(r=>(MouthShape)r.Type).ToHashSet():[];

    /// <summary>Creates one image per reviewed row and assigns it to its shape on the current frame: one Undo step for all of it.</summary>
    public async Task<string[]> ImportMouthOverlaysAsync(IReadOnlyList<MouthOverlayImportItem> items,PngMappingOptions options,bool trim,uint[] expectedPalette,byte expectedKey)
    {
        if(!CanImportMouthOverlays)throw new InvalidOperationException(MouthSetHint);
        var p=document!.Project!;var m=p.Model.Metadata;
        if(m.TransparentIndex!=expectedKey||!m.Palette.AsSpan().SequenceEqual(expectedPalette))throw new InvalidOperationException("Palette changed since the preview. Review the import again.");
        if(items.Count==0)throw new ArgumentException("Assign at least one PNG to a mouth shape.");
        if(items.Select(i=>i.Shape).Distinct().Count()!=items.Count)throw new ArgumentException("Each mouth shape can be assigned only once.");
        var imports=new List<MouthOverlayImageImport>();
        foreach(var item in items)
        {
            var c=item.Candidate;c.Map(m.Palette,m.TransparentIndex,options,trim);
            if(!c.CanApply)throw new InvalidOperationException($"{item.Shape} ({c.FileName}): {c.Status}");
            imports.Add(new(item.Shape,c.Crop.Width,c.Crop.Height,c.Visible,item.X,item.Y,item.Replace,c.Name));
        }
        int a=selectedIndex,f=selectedFrame;string[] ids;
        try{ids=p.ImportMouthOverlays(history!,a,f,imports,MouthOverlayApplyMode.Merge,new(a,f){Frames=TimelineSelection});}
        catch(Exception ex)when(IsExpected(ex)||ex is InvalidOperationException){AssetEditStatus=ex.Message;throw;}
        IsDirty=history!.IsDirty;await RefreshEditedVisualsAsync(f,Math.Max(0,selectedLayer));
        MouthEditorShape=items[0].Shape;LoadMouthEditorDraft();
        AssetEditStatus=items.Count==1?$"Imported {ids[0]} and assigned it to {items[0].Shape} at ({items[0].X}, {items[0].Y}).":
            $"Imported {ids.Length} images and assigned {string.Join(", ",items.Select(i=>i.Shape))} on frame {f+1}.";
        return ids;
    }

    public void CopyMouthOverlaySet()
    {
        if(!CanCopyMouthSet){AssetEditStatus=CopyMouthSetHint;return;}
        var entries=document!.Project!.ReadMouthOverlaySet(selectedIndex,selectedFrame);
        MouthClipboard=new(selectedIndex,selectedFrame,document.Project.Model.Animations[selectedIndex].Name,entries);
        AssetEditStatus=$"Copied {MouthClipboard.Label}. Images are shared by reference.";
    }
    /// <summary>The set a bulk application uses: the clipboard, or this frame's set when nothing was copied.</summary>
    public MouthOverlayClipboard? MouthSetForApplication=>mouthClipboard??(CanCopyMouthSet?new(selectedIndex,selectedFrame,document!.Project!.Model.Animations[selectedIndex].Name,
        document.Project.ReadMouthOverlaySet(selectedIndex,selectedFrame)):null);
    public int SelectedAnimationFrameCount=>document?.Project?.Model.Animations.ElementAtOrDefault(selectedIndex)?.Frames.Count??0;
    public int[] MouthTargetFrames(MouthTargetScope scope,int from=0,int to=0)
    {
        int count=SelectedAnimationFrameCount;if(count==0)return [];
        return scope switch
        {
            MouthTargetScope.CurrentFrame=>[selectedFrame],
            MouthTargetScope.NextFrame=>selectedFrame+1<count?[selectedFrame+1]:[],
            MouthTargetScope.SelectedFrames=>TimelineSelection.Length>0?TimelineSelection:[selectedFrame],
            MouthTargetScope.FrameRange=>Enumerable.Range(Math.Clamp(Math.Min(from,to),0,count-1),Math.Abs(to-from)+1).Where(i=>i>=0&&i<count).ToArray(),
            _=>Enumerable.Range(0,count).ToArray(),
        };
    }
    public MouthOverlayTargetReview[] ReviewMouthSetTargets(MouthOverlayClipboard set,IReadOnlyList<int> frames,MouthOverlayApplyMode mode,int dx,int dy)
    {
        if(document?.Project is not {} p)return [];
        // Geometry is compared with the frame the set was copied from, also across animations.
        return p.ReviewMouthOverlayTargets(selectedIndex,set.Frame,frames,set.Entries,mode,dx,dy,set.Animation);
    }
    /// <summary>Applies a set to frames of the selected animation as one Undo step; refuses when any target cannot hold overlays.</summary>
    public async Task<bool> ApplyMouthSetAsync(MouthOverlayClipboard set,IReadOnlyList<int> frames,MouthOverlayApplyMode mode,int dx=0,int dy=0)
    {
        if(!MouthSetIdle){AssetEditStatus=MouthSetHint;return false;}
        if(frames.Count==0){AssetEditStatus="Choose at least one target frame.";return false;}
        var p=document!.Project!;int a=selectedIndex,f=selectedFrame;
        try
        {
            bool changed=p.ApplyMouthOverlaySet(history!,a,frames,set.Entries,mode,dx,dy,frames.Count==1?"Paste mouth overlay set":$"Apply mouth overlay set to {frames.Count} frames",new(a,f){Frames=TimelineSelection});
            if(!changed){AssetEditStatus="Overlays already match; nothing changed.";return false;}
            IsDirty=history!.IsDirty;await RefreshEditedVisualsAsync(f,Math.Max(0,selectedLayer));LoadMouthEditorDraft();
            AssetEditStatus=$"Applied {set.Entries.Length} shape(s) to {frames.Count} frame(s){(dx!=0||dy!=0?$", shifted by ({dx}, {dy})":"")}. One Undo step.";return true;
        }
        catch(Exception ex)when(IsExpected(ex)||ex is InvalidOperationException){AssetEditStatus=ex.Message;return false;}
    }
    public Task<bool> PasteMouthOverlaySetAsync()=>mouthClipboard is {} set&&CanPasteMouthSet?ApplyMouthSetAsync(set,[selectedFrame],MouthOverlayApplyMode.Replace):Task.FromResult(false);
    public async Task<bool> ClearMouthOverlaySetAsync()
    {
        if(!CanClearMouthSet){AssetEditStatus=ClearMouthSetHint;return false;}
        int a=selectedIndex,f=selectedFrame;
        try
        {
            if(!document!.Project!.ClearMouthOverlays(history!,a,[f],new(a,f){Frames=TimelineSelection}))return false;
            IsDirty=history!.IsDirty;await RefreshEditedVisualsAsync(f,Math.Max(0,selectedLayer));LoadMouthEditorDraft();
            AssetEditStatus="Cleared all mouth overlays on this frame. Images stay in the library.";return true;
        }
        catch(Exception ex)when(IsExpected(ex)||ex is InvalidOperationException){AssetEditStatus=ex.Message;return false;}
    }
    /// <summary>Shared position adjustment: moves every shape of this frame by the same amount (one Undo step).</summary>
    public async Task<bool> ShiftMouthOverlaySetAsync(int dx,int dy)
    {
        if(!CanShiftMouthSet){AssetEditStatus=MouthSetHint;return false;}
        int a=selectedIndex,f=selectedFrame;
        try
        {
            if(!document!.Project!.OffsetMouthOverlays(history!,a,f,dx,dy))return false;
            IsDirty=history!.IsDirty;await RefreshEditedVisualsAsync(f,Math.Max(0,selectedLayer));LoadMouthEditorDraft();
            AssetEditStatus=$"Moved all {DefinedMouthShapeCount} shapes by ({dx}, {dy}).";return true;
        }
        catch(Exception ex)when(IsExpected(ex)||ex is InvalidOperationException){AssetEditStatus=ex.Message;return false;}
    }
    /// <summary>Places the selected shape at (x, y) and applies it as one Undo step (visual positioning on the preview).</summary>
    public async Task<bool> PlaceMouthOverlayAsync(int x,int y)
    {
        if(!CanPlaceMouthOnPreview)return false;
        MouthEditorX=Math.Clamp(x,short.MinValue,short.MaxValue).ToString(CultureInfo.InvariantCulture);
        MouthEditorY=Math.Clamp(y,short.MinValue,short.MaxValue).ToString(CultureInfo.InvariantCulture);
        if(!HasPendingMouthEdit)return false;
        await ApplyMouthAssetAsync(false);return true;
    }
    public PixelEditorSession? CreateMouthImagePixelSession()
    {
        if(!CanEditMouthImagePixels){AssetEditStatus=MouthImagePixelsHint;return null;}
        return CreateImagePixelSession(mouthEditorImage);
    }
    /// <summary>After an image is chosen in the library for the selected shape: put it in the draft (applied with Apply).</summary>
    public void ChooseMouthImage(string id){if(ImageAssetIds.Contains(id))MouthEditorImageId=id;}
}
