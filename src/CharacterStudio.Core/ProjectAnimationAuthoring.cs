using System.Text;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterStudio.Core;

/// <summary>Guarded source-order frame/name authoring. Existing media and object identities are retained.</summary>
public sealed partial class ProjectDocument
{
    sealed record FrameAuthoringState(ProjectFrame Frame,short Exit,uint[] Branches);
    static ProjectFrame BlankAuthoringFrame()=>new(){DurationTicks=10,ExitFrame=-2,SoundSentinel=-1};
    static ProjectFrame CloneAuthoringFrame(ProjectFrame source)=>new()
    {
        DurationTicks=source.DurationTicks,ExitFrame=source.ExitFrame,SoundId=source.SoundId,SoundSentinel=source.SoundSentinel,
        Layers=source.Layers.Select(l=>new ProjectLayer{ImageId=l.ImageId,X=l.X,Y=l.Y}).ToList(),
        Branches=source.Branches.ToArray(),MouthRecords=source.MouthRecords.ToArray()
    };
    static FrameAuthoringState CaptureFrameAuthoring(ProjectFrame frame)=>new(frame,frame.ExitFrame,frame.Branches);
    static void RestoreFrameAuthoring(IEnumerable<FrameAuthoringState> states)
    {foreach(var state in states){state.Frame.ExitFrame=state.Exit;state.Frame.Branches=state.Branches;}}

    void RequireAuthoringHistory(ProjectEditHistory history)
    {
        ArgumentNullException.ThrowIfNull(history);history.RequireProject(Model);Validate();
        // Opaque index tails/gaps may contain unproven structural references. Share the
        // writer's exact supported metadata/relocation boundary before changing structure.
        _=CompilerSupport.Metadata(this);
    }
    ProjectAnimation AuthoringAnimation(int animation)
    {
        if((uint)animation>=(uint)Model.Animations.Count)throw new ArgumentOutOfRangeException(nameof(animation),"Select an existing animation.");
        return Model.Animations[animation];
    }
    static void AuthoringFrameIndex(ProjectAnimation animation,int frame)
    {if((uint)frame>=(uint)animation.Frames.Count)throw new ArgumentOutOfRangeException(nameof(frame),"Select an existing source frame.");}
    void RequireKnownAnimation(ProjectAnimation animation)
    {
        string prefix=$"Animation '{animation.Name}'";
        if(animation.Name.Length==0||Model.Animations.Count(a=>a.Name.Equals(animation.Name,StringComparison.OrdinalIgnoreCase))!=1)
            throw new NotSupportedException(prefix+" is empty or ambiguous ignoring case.");
        if(animation.Tail.Length!=0)throw new NotSupportedException(prefix+" has opaque trailing data; structural references are unproven.");
        if(animation.ReturnType>2)throw new NotSupportedException(prefix+" has an unsupported return descriptor.");
        if(animation.ReturnType==0&&(Model.Animations.Count(a=>a.Name.Equals(animation.ReturnName,StringComparison.OrdinalIgnoreCase))!=1||animation.Name.Equals(animation.ReturnName,StringComparison.OrdinalIgnoreCase)))
            throw new NotSupportedException(prefix+" has an unresolved, ambiguous or self named return.");
        for(int index=0;index<animation.Frames.Count;index++)
        {
            var frame=animation.Frames[index];string owner=$"{prefix}, frame {index}";
            if(frame.ExitFrame< -2||frame.ExitFrame>=animation.Frames.Count)throw new NotSupportedException(owner+" has an unsupported exit target.");
            if(frame.Branches.Length>3||frame.Branches.Any(b=>(b&65535)>=animation.Frames.Count||(b>>16)>100)||frame.Branches.Sum(b=>(long)(b>>16))>100)
                throw new NotSupportedException(owner+" has unsupported branch targets, slots or probabilities.");
            if(frame.SoundSentinel is not (-1 or -2)||frame.SoundId!=null&&frame.SoundSentinel!=-1)
                throw new NotSupportedException(owner+" has an unsupported sound sentinel.");
            if(frame.Layers.Count>ProjectLayerEditing.MaxFrameLayers)throw new NotSupportedException(owner+" exceeds the previewable layer limit.");
            if(frame.MouthRecords.Length>0)
            {
                var mouths=MouthOverlayRecords.Read(frame.MouthRecords);
                if(frame.Layers.Count!=1||mouths.Count>7||mouths.Any(m=>m.Type>6||m.ReplaceFlag>1||m.ImageIndex>=Model.Images.Count)||mouths.Select(m=>m.Type).Distinct().Count()!=mouths.Count)
                    throw new NotSupportedException(owner+" has unsupported mouth flags, shapes or layer composition.");
            }
        }
    }
    void RequireAnimationName(string name,int except=-1)
    {
        if(string.IsNullOrWhiteSpace(name)||name.Length>128||name!=name.Trim()||name.Any(char.IsControl))
            throw new ArgumentException("Animation names must contain 1..128 characters without surrounding whitespace or control characters.",nameof(name));
        try{_ = new UnicodeEncoding(false,false,true).GetByteCount(name);}catch(EncoderFallbackException){throw new ArgumentException("Animation names require valid UTF-16.",nameof(name));}
        var catalog=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(int index=0;index<Model.Animations.Count;index++)
        {
            string old=Model.Animations[index].Name;
            if(old.Length==0||!catalog.Add(old))throw new NotSupportedException("Animation names are empty or ambiguous ignoring case; resolve the source catalog first.");
            if(index!=except&&old.Equals(name,StringComparison.OrdinalIgnoreCase))throw new ArgumentException("An animation with this name already exists ignoring case: "+name,nameof(name));
        }
        bool same=except>=0&&Model.Animations[except].Name.Equals(name,StringComparison.OrdinalIgnoreCase);
        if(!same)
        {
            foreach(var state in Model.States)if(state.Animations.Any(n=>n.Equals(name,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"State '{state.Name}' already uses unresolved name '{name}'; creation/rename would silently resolve it.");
            foreach(var animation in Model.Animations)if(animation.ReturnType==0&&animation.ReturnName.Equals(name,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Animation '{animation.Name}' already uses unresolved return name '{name}'; creation/rename would silently resolve it.");
        }
    }
    void RequireKnownNameCatalog()
    {
        foreach(var animation in Model.Animations)
        {
            if(animation.Tail.Length!=0)throw new NotSupportedException($"Animation '{animation.Name}' has opaque trailing data; catalog/name references are unproven.");
            if(animation.ReturnType>2)throw new NotSupportedException($"Animation '{animation.Name}' has an unknown return mode; its name dependencies are unproven.");
        }
    }
    void AuthoringCapacity(long extraFrames,long extraLayers,bool addAnimation=false)
    {
        if(addAnimation&&Model.Animations.Count>=limits.MaxRecords)throw new InvalidOperationException("Animation count would exceed the project record budget.");
        long frames=Model.Animations.Sum(a=>(long)a.Frames.Count),layers=Model.Animations.Sum(a=>a.Frames.Sum(f=>(long)f.Layers.Count));
        if(frames+extraFrames>limits.MaxRecords)throw new InvalidOperationException("Frame count would exceed the project record budget.");
        if(layers+extraLayers>limits.MaxLayers)throw new InvalidOperationException("Layer count would exceed the project layer budget.");
    }
    EditorSelection SelectionBefore(EditorSelection? selection,int preferredAnimation=0,int preferredFrame=0)
    {
        var result=selection??(Model.Animations.Count==0?new(-1,-1):new EditorSelection(Math.Clamp(preferredAnimation,0,Model.Animations.Count-1),
            Model.Animations[Math.Clamp(preferredAnimation,0,Model.Animations.Count-1)].Frames.Count==0?-1:Math.Clamp(preferredFrame,0,Model.Animations[Math.Clamp(preferredAnimation,0,Model.Animations.Count-1)].Frames.Count-1)));
        if(result.Animation==-1&&result.Frame==-1&&Model.Animations.Count==0)return result;
        if((uint)result.Animation>=(uint)Model.Animations.Count)throw new ArgumentException("Before-selection animation is outside the project.",nameof(selection));
        int frames=Model.Animations[result.Animation].Frames.Count;
        if(frames==0?result.Frame!=-1:(uint)result.Frame>=(uint)frames)throw new ArgumentException("Before-selection frame is outside its animation.",nameof(selection));
        return result;
    }
    bool CommitAuthoring(ProjectEditHistory history,string label,Action<ProjectDocument> candidateEdit,Action after,Action before,EditorSelection oldSelection,EditorSelection newSelection)
    {
        var candidate=Snapshot();candidateEdit(candidate);candidate.Validate();
        return history.ApplyMutation(-1,-1,label,()=>{after();Validate();},()=>{before();Validate();},true,true,oldSelection,newSelection);
    }
    bool ChangeAuthoringFrames(ProjectEditHistory history,int animation,List<ProjectFrame> afterFrames,Dictionary<ProjectFrame,int> sourceIndices,string label,EditorSelection oldSelection,EditorSelection newSelection)
    {
        var owner=Model.Animations[animation];var beforeFrames=owner.Frames;
        var beforeStates=beforeFrames.Select(CaptureFrameAuthoring).ToArray();
        var afterIndices=afterFrames.Select((f,i)=>(f,i)).ToDictionary(p=>p.f,p=>p.i);
        var newIndices=beforeFrames.Select((f,i)=>(f,i)).ToDictionary(p=>p.i,p=>afterIndices.TryGetValue(p.f,out int at)?at:-1);
        var afterStates=new List<FrameAuthoringState>(afterFrames.Count);
        foreach(var frame in afterFrames)
        {
            if(!sourceIndices.TryGetValue(frame,out _)){afterStates.Add(CaptureFrameAuthoring(frame));continue;}
            int Map(int value)
            {
                if(!newIndices.TryGetValue(value,out int mapped)||mapped<0)throw new InvalidOperationException($"Animation '{owner.Name}' still references deleted frame {value}.");return mapped;
            }
            int exit=frame.ExitFrame<0?frame.ExitFrame:Map(frame.ExitFrame);
            if(exit>short.MaxValue)throw new InvalidOperationException($"Animation '{owner.Name}' exit target {frame.ExitFrame} would become {exit}, beyond signed 32767.");
            uint[] branches=frame.Branches.Select(b=>(b&0xffff0000u)|(uint)Map((int)(b&65535))).ToArray();
            afterStates.Add(new(frame,(short)exit,branches));
        }
        return CommitAuthoring(history,label,p=>
        {
            p.Model.Animations[animation].Frames=afterStates.Select(s=>{var copy=CloneAuthoringFrame(s.Frame);copy.ExitFrame=s.Exit;copy.Branches=s.Branches.ToArray();return copy;}).ToList();
        },()=>{owner.Frames=afterFrames;RestoreFrameAuthoring(afterStates);},()=>{owner.Frames=beforeFrames;RestoreFrameAuthoring(beforeStates);},oldSelection,newSelection);
    }

    public bool InsertBlankFrame(ProjectEditHistory history,int animation,int insertAt,EditorSelection? selection=null)
    {
        RequireAuthoringHistory(history);var owner=AuthoringAnimation(animation);RequireKnownAnimation(owner);
        if(insertAt<0||insertAt>owner.Frames.Count)throw new ArgumentOutOfRangeException(nameof(insertAt));
        if(owner.Frames.Count>=ushort.MaxValue)throw new InvalidOperationException("Animation frame count cannot exceed 65535.");AuthoringCapacity(1,0);
        var before=SelectionBefore(selection,animation,insertAt);var frames=owner.Frames.ToList();frames.Insert(insertAt,BlankAuthoringFrame());
        return ChangeAuthoringFrames(history,animation,frames,owner.Frames.Select((f,i)=>(f,i)).ToDictionary(p=>p.f,p=>p.i),"Insert blank frame",before,new(animation,insertAt));
    }
    public bool DuplicateFrame(ProjectEditHistory history,int animation,int frame,EditorSelection? selection=null)
    {
        RequireAuthoringHistory(history);var owner=AuthoringAnimation(animation);RequireKnownAnimation(owner);AuthoringFrameIndex(owner,frame);
        if(owner.Frames.Count>=ushort.MaxValue)throw new InvalidOperationException("Animation frame count cannot exceed 65535.");AuthoringCapacity(1,owner.Frames[frame].Layers.Count);
        var before=SelectionBefore(selection,animation,frame);var frames=owner.Frames.ToList();var copy=CloneAuthoringFrame(owner.Frames[frame]);frames.Insert(frame+1,copy);
        var origins=owner.Frames.Select((f,i)=>(f,i)).ToDictionary(p=>p.f,p=>p.i);origins.Add(copy,frame);
        return ChangeAuthoringFrames(history,animation,frames,origins,"Duplicate frame",before,new(animation,frame+1));
    }
    public bool DeleteFrame(ProjectEditHistory history,int animation,int frame,EditorSelection? selection=null)
    {
        RequireAuthoringHistory(history);var owner=AuthoringAnimation(animation);RequireKnownAnimation(owner);AuthoringFrameIndex(owner,frame);
        if(owner.Frames.Count<=1)throw new InvalidOperationException("Keep at least one frame in the animation.");
        for(int index=0;index<owner.Frames.Count;index++)
        {
            var source=owner.Frames[index];
            // Messages use the editor's one-based frame and branch-slot numbering.
            if(source.ExitFrame==frame)throw new InvalidOperationException($"Cannot delete frame {frame+1}: the exit route of frame {index+1} in '{owner.Name}' targets it.");
            for(int slot=0;slot<source.Branches.Length;slot++)if((source.Branches[slot]&65535)==frame)
                throw new InvalidOperationException($"Cannot delete frame {frame+1}: branch {slot+1} of frame {index+1} in '{owner.Name}' targets it.");
        }
        var before=SelectionBefore(selection,animation,frame);var frames=owner.Frames.ToList();frames.RemoveAt(frame);
        return ChangeAuthoringFrames(history,animation,frames,owner.Frames.Select((f,i)=>(f,i)).ToDictionary(p=>p.f,p=>p.i),"Delete frame",before,new(animation,Math.Min(frame,frames.Count-1)));
    }
    public bool MoveFrame(ProjectEditHistory history,int animation,int frame,int destination,EditorSelection? selection=null)
    {
        RequireAuthoringHistory(history);var owner=AuthoringAnimation(animation);RequireKnownAnimation(owner);AuthoringFrameIndex(owner,frame);AuthoringFrameIndex(owner,destination);
        if(frame==destination)return false;var before=SelectionBefore(selection,animation,frame);var frames=owner.Frames.ToList();var item=frames[frame];frames.RemoveAt(frame);frames.Insert(destination,item);
        return ChangeAuthoringFrames(history,animation,frames,owner.Frames.Select((f,i)=>(f,i)).ToDictionary(p=>p.f,p=>p.i),"Move frame",before,new(animation,destination));
    }
    public int CreateAnimation(ProjectEditHistory history,string name,EditorSelection? selection=null)
    {
        RequireAuthoringHistory(history);RequireKnownNameCatalog();RequireAnimationName(name);AuthoringCapacity(1,0,true);var before=SelectionBefore(selection);int index=Model.Animations.Count;
        var item=new ProjectAnimation{Name=name,StoredName=name,ReturnType=2,Frames=[BlankAuthoringFrame()]};
        var old=Model.Animations;var after=old.Append(item).ToList();
        CommitAuthoring(history,"Create animation",p=>p.Model.Animations.Add(new(){Name=name,StoredName=name,ReturnType=2,Frames=[BlankAuthoringFrame()]}),()=>Model.Animations=after,()=>Model.Animations=old,before,new(index,0));return index;
    }
    public int DuplicateAnimation(ProjectEditHistory history,int animation,string name,EditorSelection? selection=null)
    {
        RequireAuthoringHistory(history);RequireKnownNameCatalog();var source=AuthoringAnimation(animation);RequireKnownAnimation(source);RequireAnimationName(name);
        if(source.Frames.Count==0)throw new InvalidOperationException("Cannot duplicate an animation without a usable frame.");AuthoringCapacity(source.Frames.Count,source.Frames.Sum(f=>(long)f.Layers.Count),true);
        var before=SelectionBefore(selection,animation);int index=Model.Animations.Count;
        ProjectAnimation Copy()=>new(){Name=name,StoredName=name,ReturnType=source.ReturnType,ReturnName=source.ReturnName,Frames=source.Frames.Select(CloneAuthoringFrame).ToList(),Tail=[]};
        var item=Copy();var old=Model.Animations;var after=old.Append(item).ToList();
        CommitAuthoring(history,"Duplicate animation",p=>p.Model.Animations.Add(Copy()),()=>Model.Animations=after,()=>Model.Animations=old,before,new(index,0));return index;
    }
    public bool RenameAnimation(ProjectEditHistory history,int animation,string name,EditorSelection? selection=null)
    {
        RequireAuthoringHistory(history);RequireKnownNameCatalog();var owner=AuthoringAnimation(animation);RequireKnownAnimation(owner);RequireAnimationName(name,animation);
        if(owner.Name==name)return false;
        var before=SelectionBefore(selection,animation);string oldName=owner.Name,oldStored=owner.StoredName;
        var states=Model.States.Select(s=>(State:s,Before:s.Animations,After:s.Animations.Select(n=>n.Equals(oldName,StringComparison.OrdinalIgnoreCase)?name:n).ToList())).ToArray();
        var returns=Model.Animations.Where(a=>a.ReturnType==0&&a.ReturnName.Equals(oldName,StringComparison.OrdinalIgnoreCase)).Select(a=>(Animation:a,Name:a.ReturnName)).ToArray();
        CommitAuthoring(history,"Rename animation",p=>
        {
            p.Model.Animations[animation].Name=name;p.Model.Animations[animation].StoredName=name;
            foreach(var state in p.Model.States)state.Animations=state.Animations.Select(n=>n.Equals(oldName,StringComparison.OrdinalIgnoreCase)?name:n).ToList();
            foreach(var item in p.Model.Animations)if(item.ReturnType==0&&item.ReturnName.Equals(oldName,StringComparison.OrdinalIgnoreCase))item.ReturnName=name;
        },()=>{owner.Name=name;owner.StoredName=name;foreach(var state in states)state.State.Animations=state.After;foreach(var item in returns)item.Animation.ReturnName=name;},
        ()=>{owner.Name=oldName;owner.StoredName=oldStored;foreach(var state in states)state.State.Animations=state.Before;foreach(var item in returns)item.Animation.ReturnName=item.Name;},
        before,new(animation,before.Animation==animation?before.Frame:owner.Frames.Count==0?-1:0));return true;
    }
    public bool DeleteAnimation(ProjectEditHistory history,int animation,EditorSelection? selection=null)
    {
        RequireAuthoringHistory(history);RequireKnownNameCatalog();var owner=AuthoringAnimation(animation);RequireKnownAnimation(owner);
        if(Model.Animations.Count<=1)throw new InvalidOperationException("Keep at least one animation in the project.");
        foreach(var state in Model.States)for(int slot=0;slot<state.Animations.Count;slot++)if(state.Animations[slot].Equals(owner.Name,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Cannot delete animation '{owner.Name}': mapping {slot + 1} of state '{state.Name}' references it.");
        foreach(var item in Model.Animations)if(item.ReturnType==0&&item.ReturnName.Equals(owner.Name,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Cannot delete animation '{owner.Name}': animation '{item.Name}' names it as its return.");
        var before=SelectionBefore(selection,animation);var old=Model.Animations;var after=old.Where((_,i)=>i!=animation).ToList();int selected=Math.Min(animation,after.Count-1);
        return CommitAuthoring(history,"Delete animation",p=>p.Model.Animations.RemoveAt(animation),()=>Model.Animations=after,()=>Model.Animations=old,before,new(selected,after[selected].Frames.Count==0?-1:0));
    }
}
