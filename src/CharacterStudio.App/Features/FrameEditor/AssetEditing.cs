using System.Globalization;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App;

public sealed record PixelEditorSession(string ImageId,int Width,int Height,uint[] Palette,byte TransparentIndex,
    Func<byte[]> ReadPixels,Func<byte[],Task<bool>> ApplyStroke,Func<bool,Task> NavigateHistory,Func<bool,bool> CanNavigateHistory,Func<string> ReadStatus);

public sealed partial class CharacterEditorViewModel
{
    string replacementSound="",mouthEditorImage="",mouthEditorX="0",mouthEditorY="0",assetStatus="";
    MouthShape mouthEditorShape;
    bool mouthEditorReplace,loadingAssetDraft;
    string mouthBaseline="";
    public string[] AssetSoundIds=>document?.Project?.Model.Sounds.Select(s=>s.Id).ToArray()??[];
    public string ReplacementSoundId {get=>replacementSound;set {if(Set(ref replacementSound,value))RefreshAssetCommands();}}
    public MouthShape[] MouthEditorShapes {get;}=Enum.GetValues<MouthShape>();
    public MouthShape MouthEditorShape {get=>mouthEditorShape;set {if(Set(ref mouthEditorShape,value))LoadMouthEditorDraft();}}
    public string MouthEditorImageId {get=>mouthEditorImage;set {if(Set(ref mouthEditorImage,value))RefreshAssetCommands();}}
    public string MouthEditorX {get=>mouthEditorX;set {if(Set(ref mouthEditorX,value))RefreshAssetCommands();}}
    public string MouthEditorY {get=>mouthEditorY;set {if(Set(ref mouthEditorY,value))RefreshAssetCommands();}}
    public bool MouthEditorReplace {get=>mouthEditorReplace;set {if(Set(ref mouthEditorReplace,value))RefreshAssetCommands();}}
    public string AssetEditStatus {get=>assetStatus;private set=>Set(ref assetStatus,value);}
    string MouthDraftKey=>$"{mouthEditorShape}|{mouthEditorImage}|{mouthEditorX}|{mouthEditorY}|{mouthEditorReplace}";
    public bool HasPendingMouthEdit=>!loadingAssetDraft&&IsProject&&selectedFrame>=0&&mouthBaseline.Length>0&&MouthDraftKey!=mouthBaseline;
    public string MouthEditorError
    {
        get
        {
            if(!IsProject||EditableFrame==null)return "Select an editable source frame.";
            try{document!.Project!.EditableMouthOverlays(selectedIndex,selectedFrame);}
            catch(Exception ex)when(IsExpected(ex)||ex is InvalidOperationException){return ex.Message;}
            return !short.TryParse(mouthEditorX,NumberStyles.Integer,CultureInfo.InvariantCulture,out _)||!short.TryParse(mouthEditorY,NumberStyles.Integer,CultureInfo.InvariantCulture,out _)
                ?"Mouth offsets must be integers from -32768 to 32767.":!ImageAssetIds.Contains(mouthEditorImage)?"Choose an existing mouth image asset.":"";
        }
    }
    /// <summary>Why this frame cannot hold mouth overlays (shown as a neutral hint, not a validation error); empty when it can.</summary>
    public string MouthOverlayUnavailableReason
    {
        get
        {
            if(!IsProject||EditableFrame==null)return "Select an editable frame.";
            if(EditableFrame.Layers.Count==0)return "Add an image layer first; mouth overlays are drawn over the frame's layers.";
            try{document!.Project!.EditableMouthOverlays(selectedIndex,selectedFrame);return "";}
            catch(Exception ex)when(IsExpected(ex)||ex is InvalidOperationException){return ex.Message;}
        }
    }
    public bool CanEditMouthOverlays=>MouthOverlayUnavailableReason.Length==0;
    /// <summary>Validation of the mouth draft itself (offsets, image); empty while the frame cannot hold overlays.</summary>
    public string MouthDraftError=>CanEditMouthOverlays?MouthEditorError:"";
    /// <summary>True when the selected shape already has a record on this frame.</summary>
    public bool MouthRecordExists=>EditableFrame is {} f&&CanEditMouthOverlays&&MouthOverlayRecords.Read(f.MouthRecords).Any(r=>r.Type==(byte)mouthEditorShape);
    public string MouthRecordStatus=>!CanEditMouthOverlays?"":MouthRecordExists?$"{mouthEditorShape} is defined on this frame.":$"No {mouthEditorShape} overlay on this frame yet — choose an image and Apply to add it.";
    public bool CanReplaceSoundAsset=>CanManageSounds&&AssetSoundIds.Contains(replacementSound);
    /// <summary>Sounds can be added, replaced and removed: an editable project with a selected frame, no file operation and no pending draft.</summary>
    public bool CanManageSounds=>CanEditDuration&&!exporting&&!HasPendingEdits;
    public string SoundAuthoringHint=>!IsProject?"Original ACS files are read-only. Decompile to add sounds.":
        IsFileBusy||exporting||changingHistory?"Wait for the current operation to finish.":
        HasPendingEdits?"Apply or revert pending drafts before managing sounds.":
        !CanEditDuration?"Select an editable frame before managing sounds.":
        $"Import a WAV file ({ProjectDocument.SoundImportFormats}) as a new sound asset, stored unchanged; one Undo step.";
    /// <summary>Frames that play the sound chosen in Properties › Assets.</summary>
    IReadOnlyList<SoundReference> SelectedSoundUses=>document?.Project is {} p&&AssetSoundIds.Contains(replacementSound)?p.SoundReferences(replacementSound):[];
    public string SelectedSoundUsageText=>document?.Project==null||!AssetSoundIds.Contains(replacementSound)?"":
        SelectedSoundUses.Count is var n&&n==0?"Not used by any frame":n==1?"Used by 1 frame":$"Used by {n} frames";
    public bool CanRemoveSoundAsset=>CanManageSounds&&AssetSoundIds.Contains(replacementSound)&&SelectedSoundUses.Count==0;
    public string RemoveSoundHint=>!CanManageSounds?SoundAuthoringHint:!AssetSoundIds.Contains(replacementSound)?"Choose a sound to remove.":
        SelectedSoundUses is {Count:>0} uses?ProjectDocument.SoundInUseMessage(replacementSound,uses).Replace("; nothing was removed.","."):
        $"Remove the unused sound '{replacementSound}' from the project (one Undo step).";
    /// <summary>Imports <paramref name="wave"/> as a new sound named after <paramref name="name"/> (a file stem). With
    /// <paramref name="assignToSelectedFrame"/>, the selected frame plays it, in the same Undo step. Returns the new ID, or null with the
    /// reason in <see cref="AssetEditStatus"/> (and the Sound section status when assigning).</summary>
    public async Task<string?> AddSoundAssetAsync(byte[] wave,string? name,bool assignToSelectedFrame)
    {
        var p=document?.Project;
        void Report(string text){AssetEditStatus=text;if(assignToSelectedFrame)SoundStatusText=text;}
        if(p==null||history==null||!CanManageSounds){Report(SoundAuthoringHint);return null;}
        if(assignToSelectedFrame&&!CanEditFrameControls){Report("This frame's sound cannot be edited here.");return null;}
        try
        {
            int animation=selectedIndex,frame=selectedFrame;
            string id=p.AddSound(history,wave,name,assignToSelectedFrame?(animation,frame):null,assignToSelectedFrame?"Add sound to frame":"Add sound");
            IsDirty=history.IsDirty;
            await RefreshEditedVisualsAsync(frame,Math.Max(0,selectedLayer));
            Changed(nameof(AssetSoundIds));ReplacementSoundId=id;
            Report(assignToSelectedFrame?$"Added sound {id} and assigned it to frame {frame+1}.":$"Added sound {id}. Choose it in Frame Editor › Sound to play it on a frame.");
            return id;
        }
        catch(Exception ex)when(IsExpected(ex)||ex is InvalidOperationException){Report(ex.Message);return null;}
        finally{RefreshAssetCommands();}
    }
    /// <summary>Removes the sound <paramref name="soundId"/> when no frame plays it (one Undo step); a used sound is refused with the frames
    /// that use it.</summary>
    public async Task<bool> RemoveSoundAssetAsync(string soundId)
    {
        var p=document?.Project;
        if(p==null||history==null||!CanManageSounds){AssetEditStatus=SoundAuthoringHint;return false;}
        try
        {
            p.RemoveSounds(history,[soundId]);IsDirty=history.IsDirty;
            await RefreshEditedVisualsAsync(selectedFrame,Math.Max(0,selectedLayer));
            Changed(nameof(AssetSoundIds));ReplacementSoundId=EditableFrame?.SoundId??AssetSoundIds.FirstOrDefault()??"";
            AssetEditStatus=$"Removed sound {soundId}. Undo restores it.";return true;
        }
        catch(Exception ex)when(IsExpected(ex)||ex is InvalidOperationException){AssetEditStatus=ex.Message;return false;}
        finally{RefreshAssetCommands();}
    }
    public bool CanOpenPixelEditor=>PixelEditorUnavailableReason.Length==0;
    public string PixelEditorUnavailableReason
    {
        get
        {
            if(document==null)return "Open an editable project to edit pixels.";
            if(!IsProject)return "Raw ACS is read-only. Decompile it to a project to edit pixels.";
            if(IsFileBusy||exporting||changingHistory)return "Wait for the current operation to finish before editing pixels.";
            if(!CanEditDuration)return "Select an editable source frame to edit pixels.";
            if(HasPendingEdits)return "Apply or revert pending drafts before editing pixels.";
            if(selectedLayer<0||selectedLayer>=LayerRows.Length)return "Select a layer to edit its shared image pixels.";
            var p=document.Project!;string id=LayerRows[selectedLayer].ImageId;
            var image=p.Model.Images.Single(i=>i.Id==id);
            if(image.Width>IndexedPixelOperations.MaxDimension||image.Height>IndexedPixelOperations.MaxDimension)return $"Image '{id}' is {image.Width} × {image.Height}. Pixel editor supports images up to {IndexedPixelOperations.MaxDimension} × {IndexedPixelOperations.MaxDimension}; this asset remains preserved.";
            try{p.ValidatePixelEditing(id);}
            catch(NotSupportedException ex){return ex.Message;}
            return "";
        }
    }
    public string PixelEditorHint=>PixelEditorUnavailableReason is {Length:>0} reason?reason:
        $"Edit shared image '{LayerRows[selectedLayer].ImageId}'; changes affect every layer and mouth reference."+
        (document!.Project!.HasPixelEditingRegion(LayerRows[selectedLayer].ImageId)?" Geometric transparency region will be regenerated. Preview uses color-key pixels; native Agent mask behavior is unverified.":"");
    bool HasUnrelatedMouthDraft=>HasPendingDurationEdit||HasPendingLayerEdit||HasPendingControlEdit;
    public RelayCommand ApplyMouthEditorCommand {get;private set;}=null!;
    public RelayCommand RemoveMouthEditorCommand {get;private set;}=null!;
    public RelayCommand RevertMouthEditorCommand {get;private set;}=null!;
    void InitializeAssetEditing()
    {
        ApplyMouthEditorCommand=new(()=>EditorTask=ApplyMouthAssetAsync(false),()=>CanEditDuration&&!exporting&&!HasUnrelatedMouthDraft&&MouthEditorError.Length==0);
        RemoveMouthEditorCommand=new(()=>EditorTask=ApplyMouthAssetAsync(true),()=>CanEditDuration&&!exporting&&!HasUnrelatedMouthDraft&&MouthEditorError.Length==0&&MouthRecordExists);
        RevertMouthEditorCommand=new(LoadMouthEditorDraft,()=>IsProject&&HasPendingMouthEdit);
        PropertyChanged+=(_,e)=>
        {
            if(e.PropertyName is nameof(SelectedFrameIndex) or nameof(SelectedAnimationIndex))
            {
                Changed(nameof(AssetSoundIds));ReplacementSoundId=EditableFrame?.SoundId??AssetSoundIds.FirstOrDefault()??"";LoadMouthEditorDraft();
            }
            else if(e.PropertyName is nameof(CanEditDuration) or nameof(SelectedLayerIndex) or nameof(IsFileBusy)
                or nameof(HasPendingDurationEdit) or nameof(HasPendingLayerEdit) or nameof(HasPendingControlEdit))RefreshAssetCommands();
        };
    }
    void LoadMouthEditorDraft()
    {
        loadingAssetDraft=true;
        try
        {
            MouthOverlayRecord? record=null;
            if(EditableFrame is {} frame)record=MouthOverlayRecords.Read(frame.MouthRecords).FirstOrDefault(r=>r.Type==(byte)mouthEditorShape);
            MouthEditorImageId=record!=null&&record.ImageIndex<ImageAssetIds.Length?ImageAssetIds[(int)record.ImageIndex]:ImageAssetIds.FirstOrDefault()??"";
            MouthEditorX=(record?.X??0).ToString(CultureInfo.InvariantCulture);MouthEditorY=(record?.Y??0).ToString(CultureInfo.InvariantCulture);MouthEditorReplace=record?.ReplaceFlag==1;
            mouthBaseline=MouthDraftKey;
        }
        finally{loadingAssetDraft=false;RefreshAssetCommands();}
    }
    void RefreshAssetCommands()
    {
        ApplyMouthEditorCommand?.Refresh();RemoveMouthEditorCommand?.Refresh();RevertMouthEditorCommand?.Refresh();
        Changed(nameof(CanReplaceSoundAsset));Changed(nameof(CanManageSounds));Changed(nameof(SoundAuthoringHint));Changed(nameof(CanRemoveSoundAsset));Changed(nameof(RemoveSoundHint));Changed(nameof(SelectedSoundUsageText));Changed(nameof(CanAddFrameSound));Changed(nameof(AddFrameSoundHint));
        Changed(nameof(CanOpenPixelEditor));Changed(nameof(MouthEditorError));Changed(nameof(MouthOverlayUnavailableReason));Changed(nameof(CanEditMouthOverlays));Changed(nameof(MouthDraftError));Changed(nameof(MouthRecordExists));Changed(nameof(MouthRecordStatus));Changed(nameof(HasPendingMouthEdit));Changed(nameof(HasPendingEdits));Changed(nameof(PendingEditNotice));
        Changed(nameof(PixelEditorUnavailableReason));Changed(nameof(PixelEditorHint));
        Changed(nameof(CanManageImages));Changed(nameof(ImageAuthoringHint));
        SaveProjectCommand?.Refresh();SaveAsCommand?.Refresh();CompileCommand?.Refresh();ExportAcdCommand?.Refresh();
    }
    public async Task<bool> ReplaceSoundAssetAsync(string soundId,byte[] wave)
    {
        if(!CanReplaceSoundAsset)return false;
        if(wave.Length>ProjectDocument.MaxSoundImportBytes){AssetEditStatus="Sound import is limited to 1 MiB in this editor.";return false;}
        byte[] detached=wave.ToArray();
        bool replaced=await RunAssetMutationAsync("Replace sound",p=>p.ReplaceSoundPcm(soundId,detached));
        // Refreshing the visuals reloads the frame selection, which resets the Assets picker to the frame's sound; keep the replaced one.
        if(AssetSoundIds.Contains(soundId)){ReplacementSoundId=soundId;RefreshAssetCommands();}
        return replaced;
    }
    async Task<bool> RunAssetMutationAsync(string label,Action<ProjectDocument> edit)
    {
        var p=document?.Project;if(p==null||history==null||!CanEditDuration)return false;
        if(HasPendingEdits){AssetEditStatus="Apply or revert pending drafts before editing shared assets.";return false;}
        try
        {
            var before=p.CaptureAssetState();ProjectAssetState? after=null;
            bool changed=history.ApplyMutation(-1,-1,label,()=>{if(after!=null)p.RestoreAssetState(after);else{edit(p);after=p.CaptureAssetState();}},()=>p.RestoreAssetState(before),true);
            if(!changed){AssetEditStatus="No asset change.";return false;}
            IsDirty=history.IsDirty;int frame=selectedFrame,layer=selectedLayer;
            await RefreshEditedVisualsAsync(frame,Math.Max(0,layer));AssetEditStatus=label+" applied to shared asset.";return true;
        }
        catch(Exception ex)when(IsExpected(ex)||ex is InvalidOperationException){AssetEditStatus=ex.Message;return false;}
        finally{RefreshAssetCommands();}
    }
    async Task ApplyMouthAssetAsync(bool remove)
    {
        var p=document?.Project;var frame=EditableFrame;if(p==null||history==null||frame==null)return;
        if(HasUnrelatedMouthDraft){AssetEditStatus="Apply or revert the other editor drafts before editing mouth records.";return;}
        try
        {
            int a=selectedIndex,f=selectedFrame;var shape=mouthEditorShape;string id=mouthEditorImage;
            short x=short.Parse(mouthEditorX,CultureInfo.InvariantCulture),y=short.Parse(mouthEditorY,CultureInfo.InvariantCulture);bool replace=mouthEditorReplace;
            byte[] before=frame.MouthRecords.ToArray();byte[]? after=null;
            bool changed=history.ApplyMutation(a,f,remove?"Remove mouth record":"Edit mouth record",()=>
            {
                if(after!=null)frame.MouthRecords=after.ToArray();
                else{if(remove)p.RemoveMouthOverlay(a,f,shape);else p.SetMouthOverlay(a,f,shape,id,x,y,replace);after=frame.MouthRecords.ToArray();}
            },()=>frame.MouthRecords=before.ToArray(),true);
            if(changed){IsDirty=history.IsDirty;await RefreshEditedVisualsAsync(f,Math.Max(0,selectedLayer));}
            LoadMouthEditorDraft();AssetEditStatus=changed?"Mouth record applied.":"No mouth change.";
        }
        catch(Exception ex)when(IsExpected(ex)||ex is InvalidOperationException){AssetEditStatus=ex.Message;}
    }
    public PixelEditorSession? CreatePixelEditorSession()
    {
        if(!CanOpenPixelEditor){AssetEditStatus=PixelEditorUnavailableReason;return null;}
        return CreateImagePixelSession(LayerRows[selectedLayer].ImageId);
    }
    PixelEditorSession CreateImagePixelSession(string id)
    {
        var p=document!.Project!;var image=p.Model.Images.Single(i=>i.Id==id);
        void RequireImagePresent()
        {
            if(!p.Model.Images.Any(current=>ReferenceEquals(current,image)))throw new PixelEditorAssetUnavailableException(id);
        }
        byte[] Read()
        {
            if(!ReferenceEquals(p,document?.Project))throw new InvalidOperationException("The project session changed. Close this pixel editor.");
            RequireImagePresent();
            var data=p.ReadBlob(image.Indices);int stride=(image.Width+3)&~3;var pixels=new byte[image.Width*image.Height];
            for(int y=0;y<image.Height;y++)data.AsSpan((image.Height-1-y)*stride,image.Width).CopyTo(pixels.AsSpan(y*image.Width,image.Width));return pixels;
        }
        return new(id,image.Width,image.Height,p.Model.Metadata.Palette.ToArray(),p.Model.Metadata.TransparentIndex,Read,
            pixels=>
            {
                if(!ReferenceEquals(p,document?.Project))return Task.FromResult(false);
                RequireImagePresent();
                return RunAssetMutationAsync("Indexed pixel stroke",project=>project.ReplaceIndexedPixels(id,pixels.ToArray()));
            },
            async redo=>{if(!ReferenceEquals(p,document?.Project))return;var command=redo?RedoCommand:UndoCommand;if(command.CanExecute(null)){command.Execute(null);await EditorTask;}},
            redo=>ReferenceEquals(p,document?.Project)&&(redo?RedoCommand:UndoCommand).CanExecute(null),()=>AssetEditStatus);
    }
}
