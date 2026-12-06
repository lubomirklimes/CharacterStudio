using System.ComponentModel;
using System.Globalization;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App;

// ToString is the screen-reader name of the list and combo box items (otherwise the record's member dump).
public sealed record EditorControlChoice(int Value,string Label){public override string ToString()=>Label;}
public sealed record EditorSoundChoice(string? Id,short Sentinel,string Label){public override string ToString()=>Label;}
public sealed record EditorStateRow(int Index,string Name){public override string ToString()=>Name;}

public sealed class EditorBranchDraft : INotifyPropertyChanged
{
    readonly Action changed;
    bool enabled;int target;string probability="0";
    public int Slot {get;}
    public bool Enabled {get=>enabled;set{if(enabled==value)return;enabled=value;Notify(nameof(Enabled));}}
    public int Target {get=>target;set{if(target==value)return;target=value;Notify(nameof(Target));}}
    public string Probability {get=>probability;set{if(probability==value)return;probability=value;Notify(nameof(Probability));}}
    public event PropertyChangedEventHandler? PropertyChanged;
    /// <summary>Removes this branch (later branches move up); set by the editor.</summary>
    public RelayCommand? RemoveCommand {get;set;}
    public EditorBranchDraft(int slot,Action changed){Slot=slot;this.changed=changed;}
    void Notify(string name){PropertyChanged?.Invoke(this,new(name));changed();}
}

public sealed partial class CharacterEditorViewModel
{
    EditorSoundChoice? frameSound;
    int controlExit=-2,returnMode=2,controlStateIndex=-1;
    string returnName="",stateName="",stateAnimations="",controlEditStatus="";
    bool loadingControlDrafts;
    public EditorBranchDraft[] BranchDrafts {get;private set;}=[];
    public EditorSoundChoice[] FrameSoundChoices {get;private set;}=[];
    public EditorControlChoice[] FrameTargetChoices {get;private set;}=[];
    public EditorControlChoice[] ExitTargetChoices {get;private set;}=[];
    public EditorControlChoice[] ReturnModeChoices {get;private set;}=[];
    public EditorStateRow[] EditableStates {get;private set;}=[];
    public string[] ReturnAnimationNames=>document?.Project?.Model.Animations.Where((_,i)=>i!=selectedIndex).Select(a=>a.Name).ToArray()??[];
    public EditorSoundChoice? SelectedFrameSound {get=>frameSound;set{if(Set(ref frameSound,value))RefreshControlCommands();}}
    public int ControlExitTarget {get=>controlExit;set{if(Set(ref controlExit,value))RefreshControlCommands();}}
    public int AnimationReturnMode {get=>returnMode;set{if(Set(ref returnMode,value))RefreshControlCommands();}}
    public string AnimationReturnName {get=>returnName;set{if(Set(ref returnName,value))RefreshControlCommands();}}
    public int SelectedEditableStateIndex
    {
        get=>controlStateIndex;
        set
        {
            // Replacing ItemsSource temporarily clears a Selector. It is not a user request
            // to abandon the selected mapping or its draft when mappings still exist.
            if(loadingControlDrafts||value<0&&EditableStates.Length>0)return;
            if(Set(ref controlStateIndex,value)){LoadStateControlDraft();Changed(nameof(SelectedEditableState));}
        }
    }
    public EditorStateRow? SelectedEditableState
    {
        get=>EditableStates.ElementAtOrDefault(controlStateIndex);
        set
        {
            if(loadingControlDrafts)return;
            if(value==null){if(EditableStates.Length==0)SelectedEditableStateIndex=-1;return;}
            if(value.Index>=0&&value.Index<EditableStates.Length&&EditableStates[value.Index]==value)SelectedEditableStateIndex=value.Index;
        }
    }
    public string StateNameText {get=>stateName;set{if(Set(ref stateName,value))RefreshControlCommands();}}
    public string StateAnimationsText {get=>stateAnimations;set{if(Set(ref stateAnimations,value))RefreshControlCommands();}}
    public string ControlEditStatus {get=>controlEditStatus;private set=>Set(ref controlEditStatus,value);}
    bool CanEditControlProject=>!disposed&&!IsFileBusy&&!changingHistory&&!exporting&&document?.Project!=null;
    bool NoOtherControlDrafts=>!HasPendingDurationEdit&&!HasPendingLayerEdit&&!HasPendingMouthEdit;
    public string ControlDraftGuidance=>!NoOtherControlDrafts?"Apply or revert other editor drafts before applying controls.":
        new[]{HasPendingFrameControlEdit,HasPendingAnimationReturn,HasPendingStateMapping}.Count(p=>p)>1?"Apply one control section at a time. Revert these drafts, then edit the intended section.":"";
    public bool CanEditFrameControls=>CanEditControlProject&&EditableFrame is {} f&&f.Branches.Length<=3;
    public bool CanEditAnimationReturn=>CanEditControlProject&&selectedIndex>=0&&selectedIndex<document!.Project!.Model.Animations.Count;
    public bool CanChooseReturnAnimation=>CanEditAnimationReturn&&AnimationReturnMode==0;
    public bool CanEditStateMappings=>CanEditControlProject;
    ProjectAnimation? ControlAnimation=>document?.Project?.Model.Animations.ElementAtOrDefault(selectedIndex);
    ProjectState? ControlState=>document?.Project?.Model.States.ElementAtOrDefault(controlStateIndex);
    public string FrameControlError
    {
        get
        {
            if(!IsProject||EditableFrame==null)return "";
            if(EditableFrame.Branches.Length>3)return "More than three source branch slots: preserved read-only; this editor supports three.";
            if(SelectedFrameSound==null||SelectedFrameSound.Sentinel is not (-1 or -2))return "Choose an existing sound, No sound (-1), or Silent marker (-2).";
            if(ControlExitTarget< -2||ControlExitTarget>=ControlAnimation!.Frames.Count)return "Choose Continue, End path, or an existing source frame.";
            return TryControlBranches(out _,out string error)?"":error;
        }
    }
    public string AnimationReturnError
    {
        get
        {
            if(!IsProject||ControlAnimation==null)return "";
            if(AnimationReturnMode is <0 or >2)return "Unsupported source return mode is preserved. Choose a supported mode to edit.";
            if(AnimationReturnName.Length>65535||AnimationReturnName.Contains('\0'))return "Invalid return animation name.";
            if(AnimationReturnMode!=0)return "";
            var found=document!.Project!.Model.Animations.Select((a,i)=>(a,i)).Where(p=>p.a.Name.Equals(AnimationReturnName,StringComparison.OrdinalIgnoreCase)).ToArray();
            return found.Length!=1||found[0].i==selectedIndex?"Choose one existing return animation; self returns are unsupported.":"";
        }
    }
    public string StateMappingError
    {
        get
        {
            if(!IsProject)return "";
            if(string.IsNullOrWhiteSpace(StateNameText)||StateNameText.Length>65535||StateNameText.Contains('\0'))return "Enter a nonempty state name.";
            var model=document!.Project!.Model;
            if(model.States.Where((_,i)=>i!=controlStateIndex).Any(s=>s.Name.Equals(StateNameText,StringComparison.OrdinalIgnoreCase)))return "State name already exists ignoring case.";
            if(!TryStateAnimations(out var references,out string error))return error;
            return references.Any(n=>model.Animations.Count(a=>a.Name.Equals(n,StringComparison.OrdinalIgnoreCase))!=1)?"Each line must name one existing, unambiguous animation.":"";
        }
    }
    public bool HasPendingControlEdit=>HasPendingFrameControlEdit||HasPendingAnimationReturn||HasPendingStateMapping;
    public bool HasPendingFrameControlEdit=>IsProject&&EditableFrame is {} f&&f.Branches.Length<=3&&
        (SelectedFrameSound==null||f.SoundId!=SelectedFrameSound.Id||f.SoundSentinel!=SelectedFrameSound.Sentinel||f.ExitFrame!=ControlExitTarget||
         !TryControlBranches(out var branches,out _)||!f.Branches.SequenceEqual(branches.Select(b=>((uint)b.Probability<<16)|(uint)b.Target)));
    public bool HasPendingAnimationReturn=>IsProject&&ControlAnimation is {} a&&(a.ReturnType!=AnimationReturnMode||a.ReturnName!=AnimationReturnName);
    public bool HasPendingStateMapping=>IsProject&&(ControlState is {} s?
        s.Name!=StateNameText||NormalizeLines(StateAnimationsText)!=string.Join("\n",s.Animations):StateNameText.Length>0||StateAnimationsText.Length>0);
    public RelayCommand ApplyFrameControlsCommand {get;private set;}=null!;
    public RelayCommand ApplyReturnCommand {get;private set;}=null!;
    public RelayCommand ApplyStatesCommand {get;private set;}=null!;
    public RelayCommand AddStateCommand {get;private set;}=null!;
    public RelayCommand RemoveStateCommand {get;private set;}=null!;
    public RelayCommand StateUpCommand {get;private set;}=null!;
    public RelayCommand StateDownCommand {get;private set;}=null!;
    public RelayCommand RevertControlDraftsCommand {get;private set;}=null!;
    void InitializeControlEditing()
    {
        BranchDrafts=Enumerable.Range(1,3).Select(i=>new EditorBranchDraft(i,RefreshControlCommands)).ToArray();
        ApplyFrameControlsCommand=new(()=>
        {
            if(!TryControlBranches(out var branches,out _))return;
            RunControlEdit(()=>ProjectControlEditing.SetFrameControls(document!.Project!.Model,history!,selectedIndex,selectedFrame,
                SelectedFrameSound!.Id,SelectedFrameSound.Sentinel,(short)ControlExitTarget,branches),"Frame controls");
        },()=>CanEditFrameControls&&NoOtherControlDrafts&&!HasPendingAnimationReturn&&!HasPendingStateMapping&&FrameControlError.Length==0&&HasPendingFrameControlEdit);
        ApplyReturnCommand=new(()=>RunControlEdit(()=>ProjectControlEditing.SetAnimationReturn(document!.Project!.Model,history!,selectedIndex,(byte)AnimationReturnMode,AnimationReturnName),"Animation return"),
            ()=>CanEditAnimationReturn&&NoOtherControlDrafts&&!HasPendingFrameControlEdit&&!HasPendingStateMapping&&AnimationReturnError.Length==0&&HasPendingAnimationReturn);
        ApplyStatesCommand=new(()=>ApplyStateMapping(false),()=>CanEditStateMappings&&NoOtherControlDrafts&&!HasPendingFrameControlEdit&&!HasPendingAnimationReturn&&ControlState!=null&&StateMappingError.Length==0&&HasPendingStateMapping);
        AddStateCommand=new(()=>ApplyStateMapping(true),()=>CanEditStateMappings&&NoOtherControlDrafts&&!HasPendingFrameControlEdit&&!HasPendingAnimationReturn&&StateMappingError.Length==0&&!document!.Project!.Model.States.Any(s=>s.Name.Equals(StateNameText,StringComparison.OrdinalIgnoreCase)));
        RemoveStateCommand=new(()=>
        {
            var states=document!.Project!.Model.States.ToList();states.RemoveAt(controlStateIndex);
            RunControlEdit(()=>ProjectControlEditing.SetStates(document.Project.Model,history!,states),"Remove state mapping");
        },()=>CanEditStateMappings&&NoOtherControlDrafts&&!HasPendingFrameControlEdit&&!HasPendingAnimationReturn&&ControlState!=null);
        StateUpCommand=new(()=>MoveStateMapping(-1),()=>CanEditStateMappings&&NoOtherControlDrafts&&!HasPendingControlEdit&&controlStateIndex>0);
        StateDownCommand=new(()=>MoveStateMapping(1),()=>CanEditStateMappings&&NoOtherControlDrafts&&!HasPendingControlEdit&&controlStateIndex>=0&&controlStateIndex<EditableStates.Length-1);
        RevertControlDraftsCommand=new(LoadControlDrafts,()=>CanEditControlProject&&HasPendingControlEdit);
    }
    void LoadControlDrafts()
    {
        loadingControlDrafts=true;
        try
        {
            var model=document?.Project?.Model;var frame=EditableFrame;var animation=ControlAnimation;
            FrameSoundChoices=[new(null,-1,"No sound"),new(null,-2,"Silent marker (stops sound)"),..model?.Sounds.Select(s=>new EditorSoundChoice(s.Id,-1,s.Id))??[]];
            if(frame!=null&&frame.SoundId==null&&frame.SoundSentinel is not (-1 or -2))FrameSoundChoices=[..FrameSoundChoices,new(null,frame.SoundSentinel,$"Unsupported source marker ({frame.SoundSentinel})")];
            Changed(nameof(FrameSoundChoices));
            // Sounds can be added and removed (also by Undo/Redo): keep the asset list and its chosen sound current.
            Changed(nameof(AssetSoundIds));if(!AssetSoundIds.Contains(replacementSound))ReplacementSoundId=frame?.SoundId??AssetSoundIds.FirstOrDefault()??"";
            Changed(nameof(SelectedSoundUsageText));Changed(nameof(CanRemoveSoundAsset));Changed(nameof(RemoveSoundHint));
            SelectedFrameSound=FrameSoundChoices.FirstOrDefault(s=>s.Id==frame?.SoundId&&s.Sentinel==(frame?.SoundSentinel??-1))??FrameSoundChoices[0];
            FrameTargetChoices=animation?.Frames.Select((f,i)=>new EditorControlChoice(i,$"Frame {i+1}  ({f.DurationTicks} ticks)")).ToArray()??[];
            ExitTargetChoices=[new(-2,"Continue in order (default)"),new(-1,"End the animation"),..FrameTargetChoices];
            if(frame!=null&&(frame.ExitFrame< -2||frame.ExitFrame>=animation!.Frames.Count))ExitTargetChoices=[..ExitTargetChoices,new(frame.ExitFrame,$"Unsupported source target ({frame.ExitFrame})")];
            Changed(nameof(FrameTargetChoices));Changed(nameof(ExitTargetChoices));
            ControlExitTarget=frame?.ExitFrame??-2;
            for(int i=0;i<BranchDrafts.Length;i++)
            {
                uint value=frame!=null&&i<frame.Branches.Length?frame.Branches[i]:0;
                BranchDrafts[i].Enabled=frame!=null&&i<frame.Branches.Length;
                BranchDrafts[i].Target=(int)(value&65535);BranchDrafts[i].Probability=(value>>16).ToString(CultureInfo.InvariantCulture);
            }
            ReturnModeChoices=[new(0,"Named animation"),new(1,"Exit path"),new(2,"None")];
            if(animation?.ReturnType>2)ReturnModeChoices=[..ReturnModeChoices,new(animation.ReturnType,$"Unsupported source mode ({animation.ReturnType})")];
            Changed(nameof(ReturnModeChoices));Changed(nameof(ReturnAnimationNames));
            AnimationReturnMode=animation?.ReturnType??2;AnimationReturnName=animation?.ReturnName??"";
            EditableStates=model?.States.Select((s,i)=>new EditorStateRow(i,s.Name)).ToArray()??[];
            Changed(nameof(EditableStates));
            controlStateIndex=EditableStates.Length==0?-1:Math.Clamp(controlStateIndex,0,EditableStates.Length-1);Changed(nameof(SelectedEditableStateIndex));LoadStateControlDraft();
            Changed(nameof(SelectedEditableState));
            Changed(nameof(BranchDrafts));
        }
        finally {loadingControlDrafts=false;RefreshControlCommands();}
    }
    void LoadStateControlDraft()
    {StateNameText=ControlState?.Name??"";StateAnimationsText=string.Join("\n",ControlState?.Animations??[]);RefreshControlCommands();}
    void ApplyStateMapping(bool add)
    {
        if(!TryStateAnimations(out var references,out _))return;
        var states=document!.Project!.Model.States.ToList();var updated=new ProjectState{Name=StateNameText,Animations=references.ToList()};
        if(add)states.Add(updated);else states[controlStateIndex]=updated;
        RunControlEdit(()=>ProjectControlEditing.SetStates(document.Project.Model,history!,states),"State mapping",add?states.Count-1:null);
    }
    void MoveStateMapping(int delta)
    {
        int next=controlStateIndex+delta;
        var states=document!.Project!.Model.States.ToList();var item=states[controlStateIndex];states.RemoveAt(controlStateIndex);states.Insert(next,item);
        RunControlEdit(()=>ProjectControlEditing.SetStates(document.Project.Model,history!,states),"State order",next);
    }
    void RunControlEdit(Func<bool> edit,string label,int? preferredState=null)
    {
        try {if(edit()){if(preferredState.HasValue)controlStateIndex=preferredState.Value;IsDirty=history!.IsDirty;document!.RefreshCharacter();LoadStates(document.Character);EditorTask=FinishControlEditAsync(label);}}
        catch(Exception ex)when(IsExpected(ex)||ex is InvalidOperationException){ControlEditStatus=ex.Message;}
    }
    async Task FinishControlEditAsync(string label)
    {var source=document;await RefreshEditedVisualsAsync(Math.Max(0,selectedFrame),Math.Max(0,selectedLayer));if(ReferenceEquals(source,document))ControlEditStatus=label+" applied.";}
    bool TryControlBranches(out ProjectBranchEdit[] branches,out string error)
    {
        var result=new List<ProjectBranchEdit>();int count=ControlAnimation?.Frames.Count??0;
        foreach(var draft in BranchDrafts.Where(b=>b.Enabled))
        {
            if(draft.Target<0||draft.Target>=count||!int.TryParse(draft.Probability,NumberStyles.None,CultureInfo.InvariantCulture,out int probability)||probability is <0 or >100)
            {branches=[];error="Each enabled branch needs an existing frame and 0..100 percent.";return false;}
            result.Add(new(draft.Target,probability));
        }
        branches=result.ToArray();error=result.Sum(b=>b.Probability)>100?"Combined branch probability must not exceed 100 percent.":"";return error.Length==0;
    }
    static string NormalizeLines(string value)=>value.Replace("\r\n","\n").Replace('\r','\n');
    bool TryStateAnimations(out string[] references,out string error)
    {
        string text=NormalizeLines(StateAnimationsText);references=text.Length==0?[]:text.Split('\n');
        error=references.Any(string.IsNullOrWhiteSpace)?"Enter one animation per line without blank lines.":"";return error.Length==0;
    }
    void RefreshControlCommands()
    {
        if(loadingControlDrafts)return;
        foreach(var command in new[]{ApplyFrameControlsCommand,ApplyReturnCommand,ApplyStatesCommand,AddStateCommand,RemoveStateCommand,StateUpCommand,StateDownCommand,RevertControlDraftsCommand})command?.Refresh();
        foreach(string property in new[]{nameof(CanEditFrameControls),nameof(CanAddFrameSound),nameof(AddFrameSoundHint),nameof(CanEditAnimationReturn),nameof(CanChooseReturnAnimation),nameof(CanEditStateMappings),nameof(FrameControlError),nameof(AnimationReturnError),nameof(StateMappingError),nameof(ControlDraftGuidance),nameof(HasPendingControlEdit),nameof(HasPendingEdits),nameof(PendingEditNotice)})Changed(property);
        SaveProjectCommand?.Refresh();SaveAsCommand?.Refresh();CompileCommand?.Refresh();ExportAcdCommand?.Refresh();RefreshMappingCommands();
    }
}
