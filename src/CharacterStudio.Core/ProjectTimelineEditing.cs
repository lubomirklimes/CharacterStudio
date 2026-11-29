using CharacterRuntime.Acs;
using CharacterRuntime.Core;
namespace CharacterStudio.Core;

public sealed partial class ProjectDocument
{
    int[] TimelineIndices(ProjectEditHistory history,int animation,IEnumerable<int> indices)
    {
        RequireAuthoringHistory(history);var owner=AuthoringAnimation(animation);RequireKnownAnimation(owner);
        var selected=indices.Distinct().Order().ToArray();
        if(selected.Length==0)throw new ArgumentException("Select at least one frame.",nameof(indices));
        foreach(int index in selected)AuthoringFrameIndex(owner,index);
        return selected;
    }

    /// <summary>Moves a stable source-ordered group to an insertion boundary in the original list.</summary>
    public bool MoveFrames(ProjectEditHistory history,int animation,IEnumerable<int> indices,int boundary,EditorSelection? selection=null)
    {
        var selected=TimelineIndices(history,animation,indices);var owner=Model.Animations[animation];
        if(boundary<0||boundary>owner.Frames.Count)throw new ArgumentOutOfRangeException(nameof(boundary));
        var picked=selected.ToHashSet();var frames=owner.Frames.Where((_,i)=>!picked.Contains(i)).ToList();
        int at=boundary-selected.Count(i=>i<boundary);frames.InsertRange(at,selected.Select(i=>owner.Frames[i]));
        if(frames.SequenceEqual(owner.Frames))return false;
        return ChangeAuthoringFrames(history,animation,frames,owner.Frames.Select((f,i)=>(f,i)).ToDictionary(p=>p.f,p=>p.i),
            "Move frames",selection??new(animation,selected[0]),new(animation,at){Frames=Enumerable.Range(at,selected.Length).ToArray()});
    }
    /// <summary>Copies selected frames after the last selected frame. Explicit targets keep their original logical identity.</summary>
    public bool DuplicateFrames(ProjectEditHistory history,int animation,IEnumerable<int> indices,EditorSelection? selection=null)
    {
        var selected=TimelineIndices(history,animation,indices);var owner=Model.Animations[animation];
        if(owner.Frames.Count+selected.Length>ushort.MaxValue)throw new InvalidOperationException("Animation frame count cannot exceed 65535.");
        AuthoringCapacity(selected.Length,selected.Sum(i=>(long)owner.Frames[i].Layers.Count));
        var frames=owner.Frames.ToList();var origins=owner.Frames.Select((f,i)=>(f,i)).ToDictionary(p=>p.f,p=>p.i);
        var copies=selected.Select(i=>{var copy=CloneAuthoringFrame(owner.Frames[i]);origins.Add(copy,i);return copy;}).ToArray();
        int at=selected[^1]+1;frames.InsertRange(at,copies);
        return ChangeAuthoringFrames(history,animation,frames,origins,"Duplicate frames",selection??new(animation,selected[0]),
            new(animation,at){Frames=Enumerable.Range(at,selected.Length).ToArray()});
    }
    public bool DeleteFrames(ProjectEditHistory history,int animation,IEnumerable<int> indices,EditorSelection? selection=null)
    {
        var selected=TimelineIndices(history,animation,indices);var owner=Model.Animations[animation];var removed=selected.ToHashSet();
        if(selected.Length==owner.Frames.Count)throw new InvalidOperationException("Keep at least one frame in the animation.");
        for(int i=0;i<owner.Frames.Count;i++)
        {
            if(removed.Contains(i))continue;var f=owner.Frames[i];
            if(f.ExitFrame>=0&&removed.Contains(f.ExitFrame))throw new InvalidOperationException($"Cannot delete selection: exit route of frame {i+1} targets frame {f.ExitFrame+1}.");
            for(int slot=0;slot<f.Branches.Length;slot++)if(removed.Contains((int)(f.Branches[slot]&65535)))
                throw new InvalidOperationException($"Cannot delete selection: branch {slot+1} of frame {i+1} targets a selected frame.");
        }
        var frames=owner.Frames.Where((_,i)=>!removed.Contains(i)).ToList();
        return ChangeAuthoringFrames(history,animation,frames,owner.Frames.Select((f,i)=>(f,i)).ToDictionary(p=>p.f,p=>p.i),
            "Delete frames",selection??new(animation,selected[0]),new(animation,Math.Min(selected[0],frames.Count-1)));
    }
}
