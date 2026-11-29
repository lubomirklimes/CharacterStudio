using System.Security.Cryptography;
using System.Text.Json;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterStudio.Core;

public sealed record EditorSelection(int Animation,int Frame)
{
    public int[]? Frames {get;init;}
}
public sealed record DurationEdit(int Animation,int Frame,ushort Before,ushort After,string Description="Frame duration",bool PixelsChanged=false,
    bool StructureChanged=false,EditorSelection? BeforeSelection=null,EditorSelection? AfterSelection=null);

/// <summary>Bounded applied-edit history belonging to one detached project session, with a save checkpoint.</summary>
public sealed class ProjectEditHistory
{
    sealed record Entry(DurationEdit Edit,ProjectFrame? Identity,Action Redo,Action Undo,string Before,string After,long BeforeRevision,long AfterRevision);
    readonly CharacterProject project;
    readonly int limit;
    readonly List<Entry> entries=[];
    int cursor;
    long serial,current,saved;
    string expected;
    public bool CanUndo=>cursor>0;
    public bool CanRedo=>cursor<entries.Count;
    public bool IsDirty=>current!=saved;
    public int RetainedCount=>entries.Count;
    public long Revision=>current;
    internal void RequireProject(CharacterProject model)
    {
        if(!ReferenceEquals(project,model))throw new ArgumentException("Edit history belongs to a different project.",nameof(model));
    }
    public ProjectEditHistory(CharacterProject project,int maxEntries=256)
    {
        ArgumentNullException.ThrowIfNull(project);
        if(maxEntries is <1 or >4096)throw new ArgumentOutOfRangeException(nameof(maxEntries));
        this.project=project;limit=maxEntries;expected=Fingerprint();
    }
    public bool SetDuration(int animation,int frame,int ticks)
    {
        if(ticks is <0 or >65535)throw new ArgumentOutOfRangeException(nameof(ticks),"Duration must be 0..65535 source ticks.");
        var target=project.Animations[animation].Frames[frame];ushort before=target.DurationTicks;
        if(before==ticks)return false;
        return Apply(new(animation,frame,before,(ushort)ticks),()=>target.DurationTicks=(ushort)ticks,()=>target.DurationTicks=before);
    }

    public bool SetDurations(int animation,IEnumerable<int> frames,int ticks,EditorSelection? selection=null)
    {
        if(ticks is <0 or >65535)throw new ArgumentOutOfRangeException(nameof(ticks),"Duration must be 0..65535 source ticks (10 ms each).");
        var targets=frames.Distinct().Select(i=>project.Animations[animation].Frames[i]).ToArray();
        if(targets.Length==0)throw new ArgumentException("Select at least one frame.",nameof(frames));
        var before=targets.Select(f=>f.DurationTicks).ToArray();
        if(before.All(t=>t==ticks))return false;
        return ApplyMutation(animation,-1,"Frame durations",()=>{foreach(var f in targets)f.DurationTicks=(ushort)ticks;},
            ()=>{for(int i=0;i<targets.Length;i++)targets[i].DurationTicks=before[i];},beforeSelection:selection,afterSelection:selection);
    }

    /// <summary>Applies one reversible mutation. Use -1 indexes for project-wide edits. Callers validate input before applying.</summary>
    public bool ApplyMutation(int animation,int frame,string label,Action redo,Action undo,bool pixelsChanged=false,
        bool structureChanged=false,EditorSelection? beforeSelection=null,EditorSelection? afterSelection=null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);ArgumentNullException.ThrowIfNull(redo);ArgumentNullException.ThrowIfNull(undo);
        if(animation< -1||frame< -1||animation==-1&&frame!=-1)throw new ArgumentOutOfRangeException(nameof(animation));
        ushort ticks=frame>=0?project.Animations[animation].Frames[frame].DurationTicks:(ushort)0;
        return Apply(new(animation,frame,ticks,ticks,label,pixelsChanged,structureChanged,beforeSelection,afterSelection),redo,undo);
    }
    bool Apply(DurationEdit edit,Action redo,Action undo)
    {
        RequireCurrent();string before=expected;
        ProjectFrame? identity=edit.Frame>=0?project.Animations[edit.Animation].Frames[edit.Frame]:null;
        string after=Execute(redo,undo,before,null);
        // Equal frame bytes can still represent a real reorder of distinct frame identities.
        // Structural callers filter explicit no-ops before reaching history.
        if(after==before&&!edit.StructureChanged){_=Execute(undo,redo,before,before);return false;}
        if(cursor<entries.Count)entries.RemoveRange(cursor,entries.Count-cursor);
        long next=++serial;
        entries.Add(new(edit,identity,redo,undo,before,after,current,next));expected=after;current=next;cursor++;
        if(entries.Count>limit){entries.RemoveAt(0);cursor--;}
        return true;
    }
    void RequireCurrent()
    {
        if(Fingerprint()!=expected)throw new InvalidOperationException("Project changed outside this edit history. Reopen the edit session before applying or undoing changes.");
    }
    void RequireTarget(Entry entry)
    {
        if(entry.Identity==null)return;
        int a=entry.Edit.Animation,f=entry.Edit.Frame;
        if(a>=project.Animations.Count||f>=project.Animations[a].Frames.Count||!ReferenceEquals(project.Animations[a].Frames[f],entry.Identity))
            throw new InvalidOperationException("History frame identity changed outside this edit session.");
    }
    string Execute(Action action,Action rollback,string before,string? after)
    {
        try
        {
            action();string actual=Fingerprint();
            if(after!=null&&actual!=after)throw new InvalidOperationException("Edit command did not restore its recorded project state.");
            return actual;
        }
        catch(Exception error)
        {
            try
            {
                rollback();
                if(Fingerprint()!=before)throw new InvalidOperationException("Edit command rollback did not restore the project.");
            }
            catch(Exception recovery){throw new InvalidOperationException("Edit command failed and could not restore its previous state. Reopen the project before continuing.",new AggregateException(error,recovery));}
            throw;
        }
    }
    public DurationEdit? Undo()
    {
        if(!CanUndo)return null;var entry=entries[cursor-1];RequireCurrent();RequireTarget(entry);
        expected=Execute(entry.Undo,entry.Redo,entry.After,entry.Before);cursor--;current=entry.BeforeRevision;return entry.Edit;
    }
    public DurationEdit? Redo()
    {
        if(!CanRedo)return null;var entry=entries[cursor];RequireCurrent();RequireTarget(entry);
        expected=Execute(entry.Redo,entry.Undo,entry.Before,entry.After);cursor++;current=entry.AfterRevision;return entry.Edit;
    }
    public void MarkSaved(){RequireCurrent();saved=current;}

    // Store a digest per command, not copies of a large manifest or immutable image/audio blobs.
    string Fingerprint()
    {
        using var stream=new MetadataHashStream();JsonSerializer.Serialize(stream,project,ProjectStore.Json);return stream.Finish();
    }
    sealed class MetadataHashStream:Stream
    {
        readonly IncrementalHash hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long count;
        public string Finish()=>Convert.ToHexString(hash.GetHashAndReset());
        public override void Write(byte[] buffer,int offset,int count)=>Write(buffer.AsSpan(offset,count));
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            count=checked(count+buffer.Length);
            if(count>32*1024*1024)throw new InvalidOperationException("Project metadata exceeds the edit history budget.");
            hash.AppendData(buffer);
        }
        protected override void Dispose(bool disposing){if(disposing)hash.Dispose();base.Dispose(disposing);}
        public override bool CanRead=>false;
        public override bool CanSeek=>false;
        public override bool CanWrite=>true;
        public override long Length=>count;
        public override long Position{get=>count;set=>throw new NotSupportedException();}
        public override void Flush(){}
        public override int Read(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
        public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
        public override void SetLength(long value)=>throw new NotSupportedException();
    }
}
