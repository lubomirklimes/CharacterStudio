using System.ComponentModel;
using System.IO;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App;

public sealed partial class CharacterEditorViewModel
{
    bool refreshingStructure;
    string structureStatus="";
    /// <summary>Last structure-edit result; repeated identical results are raised again so the status bar shows them anew.</summary>
    public string StructureStatus {get=>structureStatus;private set{if(!Set(ref structureStatus,value))Changed();}}
    public bool CanAuthorAnimations=>!disposed&&document?.Project!=null&&history!=null&&!IsFileBusy&&!changingHistory&&!refreshingStructure&&!exporting&&!HasPendingEdits;
    public bool CanAuthorFrames=>CanAuthorAnimations&&CanEditDuration&&EditableFrame!=null&&ControlAnimation?.Tail.Length==0;
    public string StructureAuthoringHint=>disposed?"The workspace is closed.":document==null?"Open an editable project to author frames or animations.":
        !IsProject?"Raw ACS is read-only. Decompile it to a project before authoring.":
        IsFileBusy||changingHistory||refreshingStructure||exporting?"Wait for the current operation to finish.":
        IsPreviewPlaying||requestPresentation||SemanticPreview?"Stop playback and select a source frame before editing the timeline.":
        HasPendingEdits?"Apply or revert pending drafts before changing frames or animations.":
        document.Project!.Model.Animations.Count==0?"No animations. Create an animation to begin.":
        ControlAnimation==null?"Select an animation, or create a new one.":
        ControlAnimation.Tail.Length>0?"Selected animation has opaque trailing data; frame structural references are unproven.":
        !CanEditDuration?"Select a prepared source frame to author frames. Animation creation remains available.":
        "Frame tools use source order. Referenced deletions and unsupported structures are refused with exact reasons.";
    public RelayCommand AddFrameBeforeCommand {get;private set;}=null!;
    public RelayCommand AddFrameAfterCommand {get;private set;}=null!;
    public RelayCommand DuplicateFrameCommand {get;private set;}=null!;
    public RelayCommand DeleteFrameCommand {get;private set;}=null!;
    public RelayCommand MoveFrameEarlierCommand {get;private set;}=null!;
    public RelayCommand MoveFrameLaterCommand {get;private set;}=null!;

    void InitializeStructureEditing()
    {
        AddFrameBeforeCommand=new(()=>_=RunFrameAuthoringAsync("before"),()=>CanTimelineEdit);
        AddFrameAfterCommand=new(()=>_=RunFrameAuthoringAsync("after"),()=>CanTimelineEdit);
        DuplicateFrameCommand=new(()=>_=RunFrameAuthoringAsync("duplicate"),()=>CanTimelineEdit);
        DeleteFrameCommand=new(()=>_=RunFrameAuthoringAsync("delete"),()=>CanTimelineEdit&&FrameRows.Length>1);
        MoveFrameEarlierCommand=new(()=>_=RunFrameAuthoringAsync("earlier"),()=>CanTimelineEdit&&TimelineSelection.DefaultIfEmpty(selectedFrame).Min()>0);
        MoveFrameLaterCommand=new(()=>_=RunFrameAuthoringAsync("later"),()=>CanTimelineEdit&&TimelineSelection.DefaultIfEmpty(selectedFrame).Max()<FrameRows.Length-1);
        PropertyChanged+=(_,e)=>
        {
            if(e.PropertyName is nameof(CanEditDuration) or nameof(IsFileBusy) or nameof(IsProject) or nameof(HasPendingEdits)
                or nameof(SelectedAnimationIndex) or nameof(SelectedFrameIndex) or nameof(AnimationNames))RefreshStructureCommands();
        };
        RefreshStructureCommands();
    }
    void RefreshStructureCommands()
    {
        Changed(nameof(CanAuthorAnimations));Changed(nameof(CanAuthorFrames));Changed(nameof(StructureAuthoringHint));
        foreach(var command in new[]{AddFrameBeforeCommand,AddFrameAfterCommand,DuplicateFrameCommand,DeleteFrameCommand,MoveFrameEarlierCommand,MoveFrameLaterCommand})command?.Refresh();
    }
    void RequireStructureAuthoring(bool frame)
    {
        if(!(frame?CanAuthorFrames:CanAuthorAnimations))throw new InvalidOperationException(StructureAuthoringHint);
    }
    EditorSelection CurrentStructureSelection()
    {
        var animations=document!.Project!.Model.Animations;if(animations.Count==0)return new(-1,-1);
        int animation=Math.Clamp(selectedIndex,0,animations.Count-1),count=animations[animation].Frames.Count;
        return new(animation,count==0?-1:Math.Clamp(selectedFrame,0,count-1)){Frames=TimelineSelection.Length>1?TimelineSelection:null};
    }
    int RequireSelectedAuthoringAnimation()
    {
        if(document?.Project==null||selectedIndex<0||selectedIndex>=document.Project.Model.Animations.Count)
            throw new InvalidOperationException("Select an existing animation.");
        return selectedIndex;
    }
    async Task QuiesceStructureReadersAsync()
    {
        Task[] pending=[SelectionTask,RequestTask,MouthTask];
        ReplaceWork();ResetRequests();ClearVisemes();
        try{await Task.WhenAll(pending);}catch(OperationCanceledException){}
    }
    async Task RefreshStructureAsync(EditorSelection requested)
    {
        var source=document;if(source?.Project==null)return;
        refreshingStructure=true;
        ReplaceWork();ClearPreview();source.RefreshCharacter();
        var character=source.Character;int animation=character.Animations.Length==0?-1:Math.Clamp(requested.Animation,0,character.Animations.Length-1);
        selectedIndex=animation;
        AnimationNames=character.Animations.Select(a=>a.Name).ToArray();RequestAnimationIndex=animation;LoadStates(character);
        Details=$"{character.Names.FirstOrDefault()?.Name??Path.GetFileName(source.Source)} · {character.Width}×{character.Height} px · {character.Animations.Length} animations\n{source.Source}";
        Changed(nameof(SelectedAnimationIndex));Changed(nameof(PreviewWidth));Changed(nameof(PreviewHeight));
        if(animation<0)
        {
            selectedFrame=-1;FrameRows=[];Changed(nameof(SelectedFrameIndex));Changed(nameof(SelectedFrameRow));
            LoadDurationText();LoadLayerRows();LoadControlDrafts();Status="No animations. Create an animation to begin.";RefreshCommands();return;
        }
        SelectionTask=PrepareSelectionAsync();await SelectionTask;
        if(!ReferenceEquals(source,document)||disposed)return;
        LoadFrameRows(Math.Max(0,requested.Frame));SetTimelineSelection(requested.Frames??[requested.Frame],requested.Frame);LoadLayerRows();RefreshCommands();
    }
    async Task<bool> ApplyStructureAsync(Func<ProjectDocument,ProjectEditHistory,EditorSelection,bool> mutate,
        Func<ProjectDocument,EditorSelection,EditorSelection> target,bool requireFrame,string label)
    {
        PreviewSource? source=null;EditorSelection? before=null;bool ownsOperation=false;string? report=null;
        try
        {
            RequireStructureAuthoring(requireFrame);source=document!;before=CurrentStructureSelection();ownsOperation=true;
            changingHistory=true;refreshingStructure=true;RefreshDurationCommands();
            await QuiesceStructureReadersAsync();
            if(disposed||!ReferenceEquals(source,document))throw new InvalidOperationException("Project session changed during authoring.");
            bool changed=mutate(source.Project!,history!,before);
            if(!changed){StructureStatus=report="No change: "+label+".";return false;}
            IsDirty=history!.IsDirty;await RefreshStructureAsync(target(source.Project!,before));StructureStatus=report=label+" applied.";return true;
        }
        catch(Exception error)when(IsExpected(error)||error is InvalidOperationException)
        {
            StructureStatus=report=error.Message;
            if(source!=null&&before!=null&&ReferenceEquals(source,document)&&!disposed&&decoded==null)
                await RefreshStructureAsync(before);
            throw;
        }
        finally
        {
            if(ownsOperation)
            {
                changingHistory=false;refreshingStructure=false;Changed(nameof(SelectedAnimationIndex));RefreshDurationCommands();
                if(source!=null&&ReferenceEquals(source,document)&&!disposed)SeekSelectedFrame();
                // Seeking re-renders the preview, whose playback state also reaches the status bar; report the result last.
                if(report!=null&&!disposed)StructureStatus=report;
            }
        }
    }

    public Task RunFrameAuthoringAsync(string operation)
    {
        if(!CanTimelineEdit){StructureStatus=TimelineEditHint;return Task.CompletedTask;}
        Task task=operation is "duplicate" or "delete"?RunTimelineOperationAsync(operation):operation is "earlier" or "later"?RunTimelineOperationAsync("move",operation=="earlier"?TimelineSelection.DefaultIfEmpty(selectedFrame).Min()-1:TimelineSelection.DefaultIfEmpty(selectedFrame).Max()+2):RunFrameAuthoringCoreAsync(operation);EditorTask=task;return task;
    }
    async Task RunFrameAuthoringCoreAsync(string operation)
    {
        try
        {
            await ApplyStructureAsync((p,h,old)=>operation switch
            {
                "before"=>p.InsertBlankFrame(h,old.Animation,old.Frame,old),
                "after"=>p.InsertBlankFrame(h,old.Animation,old.Frame+1,old),
                "duplicate"=>p.DuplicateFrame(h,old.Animation,old.Frame,old),
                "delete"=>p.DeleteFrame(h,old.Animation,old.Frame,old),
                "earlier"=>p.MoveFrame(h,old.Animation,old.Frame,old.Frame-1,old),
                "later"=>p.MoveFrame(h,old.Animation,old.Frame,old.Frame+1,old),
                _=>throw new ArgumentException("Unknown frame authoring operation.",nameof(operation))
            },(p,old)=>new(old.Animation,operation switch
            {
                "after" or "duplicate"=>old.Frame+1,"earlier"=>old.Frame-1,"later"=>old.Frame+1,
                "delete"=>Math.Min(old.Frame,p.Model.Animations[old.Animation].Frames.Count-1),_=>old.Frame
            }),true,"Frame "+operation);
        }
        catch(Exception error)when(IsExpected(error)||error is InvalidOperationException){StructureStatus=error.Message;}
    }
    public Task<int> CreateAnimationAsync(string name)
    {
        Task<int> task=CreateAnimationCoreAsync(name,false);EditorTask=task;return task;
    }
    public Task<int> DuplicateAnimationAsync(string name)
    {
        Task<int> task=CreateAnimationCoreAsync(name,true);EditorTask=task;return task;
    }
    async Task<int> CreateAnimationCoreAsync(string name,bool duplicate)
    {
        int result=-1;
        await ApplyStructureAsync((p,h,old)=>{result=duplicate?p.DuplicateAnimation(h,RequireSelectedAuthoringAnimation(),name,old):p.CreateAnimation(h,name,old);return true;},
            (_,_)=>new(result,0),false,duplicate?"Duplicate animation":"Create animation");
        return result;
    }
    public Task<bool> RenameAnimationAsync(string name)
    {
        Task<bool> task=ApplyStructureAsync((p,h,old)=>p.RenameAnimation(h,RequireSelectedAuthoringAnimation(),name,old),(_,old)=>old,false,"Rename animation");EditorTask=task;return task;
    }
    public Task<bool> DeleteAnimationAsync()
    {
        Task<bool> task=ApplyStructureAsync((p,h,old)=>p.DeleteAnimation(h,RequireSelectedAuthoringAnimation(),old),
            (p,old)=>new(Math.Min(old.Animation,p.Model.Animations.Count-1),0),false,"Delete animation");EditorTask=task;return task;
    }
}
