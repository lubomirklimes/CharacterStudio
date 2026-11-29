using CharacterRuntime.Acs;
using CharacterRuntime.Core;
namespace CharacterStudio.Core;

/// <summary>A logical branch slot; the packed ACS representation stays at the persistence boundary.</summary>
public sealed record ProjectBranchEdit(int Target,int Probability);

/// <summary>Guarded control edits for the compiler/scheduler subset. Unedited source fields remain exact.</summary>
public static class ProjectControlEditing
{
    public static IReadOnlyList<ProjectBranchEdit> ReadBranches(ProjectFrame frame) =>
        Array.AsReadOnly(frame.Branches.Select(b=>new ProjectBranchEdit((int)(b&65535),(int)(b>>16))).ToArray());

    public static bool SetFrameControls(CharacterProject project,ProjectEditHistory history,int animation,int frame,
        string? soundId,short soundSentinel,short exitFrame,IEnumerable<ProjectBranchEdit> branches)
    {
        ArgumentNullException.ThrowIfNull(project);ArgumentNullException.ThrowIfNull(history);ArgumentNullException.ThrowIfNull(branches);
        history.RequireProject(project);
        var owner=project.Animations[animation];var target=owner.Frames[frame];
        if(exitFrame< -2||exitFrame>=owner.Frames.Count)
            throw new ArgumentException("Choose Continue (-2), End path (-1), or an existing source frame for the exit target.",nameof(exitFrame));
        if(soundSentinel is not (-1 or -2)||soundId!=null&&soundSentinel!= -1)
            throw new ArgumentException("Sound must be an existing entry or the supported -1 / -2 sentinel.",nameof(soundSentinel));
        if(soundId!=null)
        {
            int index=project.Sounds.FindIndex(s=>s.Id==soundId);
            if(index<0||index>short.MaxValue)throw new ArgumentException("Sound reference is missing or cannot be represented in ACS.",nameof(soundId));
        }
        // Three logical slots are the request scheduler's supported subset. Do not silently trim source data.
        var slots=branches.Take(4).ToArray();
        if(slots.Length>3)throw new ArgumentException("The editor supports at most three ordered branch slots.",nameof(branches));
        if(slots.Any(b=>b==null||b.Target<0||b.Target>=owner.Frames.Count||b.Probability is <0 or >100)||slots.Sum(b=>(long)b.Probability)>100)
            throw new ArgumentException("Every branch needs an existing source frame and 0..100 percent; the total must not exceed 100.",nameof(branches));
        uint[] packed=slots.Select(b=>((uint)b.Probability<<16)|(uint)b.Target).ToArray();
        string? oldSound=target.SoundId;short oldSentinel=target.SoundSentinel,oldExit=target.ExitFrame;uint[] oldBranches=target.Branches;
        if(oldSound==soundId&&oldSentinel==soundSentinel&&oldExit==exitFrame&&oldBranches.SequenceEqual(packed))return false;
        return history.ApplyMutation(animation,frame,"Frame controls",
            ()=>{target.SoundId=soundId;target.SoundSentinel=soundSentinel;target.ExitFrame=exitFrame;target.Branches=packed;},
            ()=>{target.SoundId=oldSound;target.SoundSentinel=oldSentinel;target.ExitFrame=oldExit;target.Branches=oldBranches;});
    }

    public static bool SetAnimationReturn(CharacterProject project,ProjectEditHistory history,int animation,byte mode,string name)
    {
        ArgumentNullException.ThrowIfNull(project);ArgumentNullException.ThrowIfNull(history);Text(name,"Return name");
        history.RequireProject(project);
        var target=project.Animations[animation];
        if(mode>2)throw new ArgumentException("Choose Named animation (0), Exit path (1), or None (2).",nameof(mode));
        if(mode==0)
        {
            int index=Resolve(project,name);
            if(index==animation)throw new ArgumentException("An animation cannot name itself as its return.",nameof(name));
        }
        byte oldMode=target.ReturnType;string oldName=target.ReturnName;
        if(oldMode==mode&&oldName==name)return false;
        // An ignored name in modes1/2 is deliberately preserved, not normalized to an empty string.
        return history.ApplyMutation(animation,-1,"Animation return",()=>{target.ReturnType=mode;target.ReturnName=name;},()=>{target.ReturnType=oldMode;target.ReturnName=oldName;});
    }

    public static bool SetStates(CharacterProject project,ProjectEditHistory history,IReadOnlyList<ProjectState> states)
    {
        ArgumentNullException.ThrowIfNull(project);ArgumentNullException.ThrowIfNull(history);ArgumentNullException.ThrowIfNull(states);
        history.RequireProject(project);
        if(states.Count>ushort.MaxValue)throw new ArgumentException("Too many state mappings.",nameof(states));
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var after=new List<ProjectState>(states.Count);
        var animations=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        foreach(var animation in project.Animations)
        {animations.TryGetValue(animation.Name,out int count);animations[animation.Name]=count+1;}
        long textCharacters=0,references=0;
        foreach(var state in states)
        {
            if(state==null)throw new ArgumentException("A state mapping is missing.",nameof(states));
            Text(state.Name,"State name");
            if(state.Name.Length==0||!names.Add(state.Name))throw new ArgumentException("State names must be nonempty and unique ignoring case.",nameof(states));
            if(state.Animations==null||state.Animations.Count>ushort.MaxValue)throw new ArgumentException("Invalid state animation list.",nameof(states));
            references+=state.Animations.Count;textCharacters+=state.Name.Length;
            if(references>100_000)throw new ArgumentException("State mappings exceed the bounded reference budget.",nameof(states));
            foreach(string name in state.Animations)
            {
                Text(name,"State animation");textCharacters+=name.Length;
                if(textCharacters>16*1024*1024)throw new ArgumentException("State mappings exceed the bounded text budget.",nameof(states));
                if(!animations.TryGetValue(name,out int count)||count!=1)
                    throw new ArgumentException("State animation reference is missing or ambiguous ignoring case: "+name,nameof(states));
            }
            after.Add(new(){Name=state.Name,Animations=state.Animations.ToList()});
        }
        var before=project.States;
        if(before.Count==after.Count&&before.Zip(after).All(p=>p.First.Name==p.Second.Name&&p.First.Animations.SequenceEqual(p.Second.Animations)))return false;
        return history.ApplyMutation(-1,-1,"State mappings",()=>project.States=after,()=>project.States=before);
    }

    static void Text(string? text,string label)
    {if(text==null||text.Length>65535||text.Contains('\0'))throw new ArgumentException(label+" is missing, too long, or contains a null character.");}
    static int Resolve(CharacterProject project,string name)
    {
        int index=-1;
        for(int i=0;i<project.Animations.Count;i++)if(project.Animations[i].Name.Equals(name,StringComparison.OrdinalIgnoreCase))
        {if(index>=0)throw new ArgumentException("Animation reference is ambiguous ignoring case: "+name);index=i;}
        return index<0?throw new ArgumentException("Animation reference does not exist: "+name):index;
    }
}
