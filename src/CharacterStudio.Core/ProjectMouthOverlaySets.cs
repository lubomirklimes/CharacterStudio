using System.Buffers.Binary;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.Core;

/// <summary>One shape of a mouth overlay set: a shared image (by ID, never copied) placed at a character-canvas offset.
/// ACS mouth offsets use the same canvas coordinates as frame layer offsets (Double Agent CAgentFile::GetFrameBits draws the
/// overlay last at its own offset, clipped to the canvas); Replace body hides frame layer 0 while the shape shows.</summary>
public sealed record MouthOverlaySetEntry(MouthShape Shape,string ImageId,short X,short Y,bool Replace);

/// <summary>A new image created for a shape during overlay import (visible top-down indices).</summary>
public sealed record MouthOverlayImageImport(MouthShape Shape,int Width,int Height,byte[] Visible,short X,short Y,bool Replace,string? Name=null);

public enum MouthOverlayApplyMode
{
    /// <summary>The target frame ends with exactly the set's shapes.</summary>
    Replace,
    /// <summary>The set's shapes are set; other shapes already on the target frame are kept.</summary>
    Merge,
}

/// <summary>How a target frame differs from the frame the set was copied from (for review before bulk application).</summary>
public sealed record MouthOverlayTargetReview(int Frame,bool Editable,string Reason,int LayerCount,bool SameGeometry,int ExistingShapes,bool ExistingDiffers,int ClippedShapes);

public sealed partial class ProjectDocument
{
    /// <summary>The frame's mouth records as image IDs, in shape order.</summary>
    public MouthOverlaySetEntry[] ReadMouthOverlaySet(int animation,int frame)
    {
        var records=EditableMouthOverlays(animation,frame);
        return records.OrderBy(r=>r.Type).Select(r=>new MouthOverlaySetEntry((MouthShape)r.Type,Model.Images[(int)r.ImageIndex].Id,r.X,r.Y,r.ReplaceFlag==1)).ToArray();
    }

    /// <summary>Compares each target with the source frame: layer geometry (image IDs and offsets), existing overlays and clipping.</summary>
    public MouthOverlayTargetReview[] ReviewMouthOverlayTargets(int animation,int sourceFrame,IReadOnlyList<int> frames,IReadOnlyList<MouthOverlaySetEntry> entries,
        MouthOverlayApplyMode mode=MouthOverlayApplyMode.Replace,int dx=0,int dy=0,int sourceAnimation=-1)
    {
        var a=Model.Animations[animation];var sa=Model.Animations.ElementAtOrDefault(sourceAnimation<0?animation:sourceAnimation);
        var source=sa!=null&&sourceFrame>=0&&sourceFrame<sa.Frames.Count?sa.Frames[sourceFrame]:null;
        var result=new List<MouthOverlayTargetReview>();
        foreach(int index in frames.Distinct().Order())
        {
            if(index<0||index>=a.Frames.Count){result.Add(new(index,false,"Frame does not exist.",0,false,0,false,0));continue;}
            var f=a.Frames[index];bool same=source!=null&&f.Layers.Count==source.Layers.Count&&f.Layers.Zip(source.Layers).All(p=>p.First.ImageId==p.Second.ImageId&&p.First.X==p.Second.X&&p.First.Y==p.Second.Y);
            try
            {
                var existing=EditableMouthOverlays(animation,index);
                var after=MergedRecords(existing,entries,mode,dx,dy);
                bool differs=existing.Count>0&&!existing.OrderBy(r=>r.Type).Select(r=>(r.Type,r.ImageIndex,r.X,r.Y,r.ReplaceFlag)).SequenceEqual(after.Select(r=>(r.Type,r.ImageIndex,r.X,r.Y,r.ReplaceFlag)));
                int clipped=after.Count(r=>Clipped(r));
                result.Add(new(index,true,"",f.Layers.Count,same,existing.Count,differs,clipped));
            }
            catch(Exception ex)when(ex is NotSupportedException or ArgumentException or AcsFormatException)
            {result.Add(new(index,false,ex.Message,f.Layers.Count,same,0,false,0));}
        }
        return result.ToArray();
    }
    bool Clipped(MouthOverlayRecord r)
    {
        var image=Model.Images[(int)r.ImageIndex];int w=Model.Metadata.Width,h=Model.Metadata.Height;
        return r.X<0||r.Y<0||r.X+image.Width>w||r.Y+image.Height>h;
    }
    /// <summary>Whether an overlay of the given size at (x, y) is partly (Clipped) or entirely (Outside) off the character canvas.</summary>
    public (bool Clipped,bool Outside) OverlayCanvasFit(int x,int y,int width,int height)
    {
        int w=Model.Metadata.Width,h=Model.Metadata.Height;
        bool outside=x>=w||y>=h||x+width<=0||y+height<=0;
        return (outside||x<0||y<0||x+width>w||y+height>h,outside);
    }

    List<MouthOverlayRecord> MergedRecords(IReadOnlyList<MouthOverlayRecord> existing,IReadOnlyList<MouthOverlaySetEntry> entries,MouthOverlayApplyMode mode,int dx,int dy)
    {
        var byShape=new SortedDictionary<byte,MouthOverlayRecord>();
        if(mode==MouthOverlayApplyMode.Merge)foreach(var r in existing)byShape[r.Type]=r;
        foreach(var e in entries)
        {
            if(!Enum.IsDefined(e.Shape))throw new ArgumentOutOfRangeException(nameof(entries),"Unknown mouth shape.");
            int image=Model.Images.FindIndex(i=>i.Id==e.ImageId);
            if(image<0)throw new ArgumentException($"Mouth image '{e.ImageId}' does not exist in this project.",nameof(entries));
            RequireMouthImageSubset(image);
            int x=e.X+dx,y=e.Y+dy;
            if(x is <short.MinValue or >short.MaxValue||y is <short.MinValue or >short.MaxValue)throw new ArgumentOutOfRangeException(nameof(dx),"Mouth offsets must stay within -32768..32767.");
            // Opaque position words (offsets 10/12) are kept when the same shape already exists on the target.
            var old=existing.FirstOrDefault(r=>r.Type==(byte)e.Shape);
            byShape[(byte)e.Shape]=new((byte)e.Shape,(byte)(e.Replace?1:0),(uint)image,(short)x,(short)y,old?.UnknownX??0,old?.UnknownY??0);
        }
        return byShape.Values.ToList();
    }
    static byte[] EncodeMouthRecords(IReadOnlyList<MouthOverlayRecord> records)
    {
        var bytes=new byte[records.Count*14];
        for(int i=0;i<records.Count;i++)
        {
            var r=records[i];var b=bytes.AsSpan(i*14,14);b[0]=r.Type;b[1]=r.ReplaceFlag;BinaryPrimitives.WriteUInt32LittleEndian(b[2..],r.ImageIndex);
            BinaryPrimitives.WriteInt16LittleEndian(b[6..],r.X);BinaryPrimitives.WriteInt16LittleEndian(b[8..],r.Y);
            BinaryPrimitives.WriteInt16LittleEndian(b[10..],r.UnknownX);BinaryPrimitives.WriteInt16LittleEndian(b[12..],r.UnknownY);
        }
        return bytes;
    }

    /// <summary>Writes the set to frames without entering history (used inside a larger history step). Validates every target first.</summary>
    public void WriteMouthOverlaySet(int animation,IReadOnlyList<int> frames,IReadOnlyList<MouthOverlaySetEntry> entries,MouthOverlayApplyMode mode,int dx=0,int dy=0)
    {
        var a=Model.Animations[animation];var targets=frames.Distinct().Order().ToArray();
        if(targets.Length==0)throw new ArgumentException("Choose at least one target frame.",nameof(frames));
        var planned=new List<(ProjectFrame Frame,byte[] Before,byte[] After)>();
        foreach(int index in targets)
        {
            if(index<0||index>=a.Frames.Count)throw new ArgumentOutOfRangeException(nameof(frames),$"Frame {index+1} does not exist.");
            List<MouthOverlayRecord> after;
            try{after=MergedRecords(EditableMouthOverlays(animation,index),entries,mode,dx,dy);}
            catch(NotSupportedException ex){throw new NotSupportedException($"Frame {index+1}: {ex.Message}",ex);}
            if(after.Count>7)throw new InvalidOperationException("A frame holds at most seven mouth shapes.");
            planned.Add((a.Frames[index],a.Frames[index].MouthRecords,EncodeMouthRecords(after)));
        }
        foreach(var p in planned)p.Frame.MouthRecords=p.After;
        try{Validate();}catch{foreach(var p in planned)p.Frame.MouthRecords=p.Before;throw;}
    }

    /// <summary>Applies one set to several frames as ONE history step. Image references are reused; no image is duplicated.</summary>
    public bool ApplyMouthOverlaySet(ProjectEditHistory history,int animation,IReadOnlyList<int> frames,IReadOnlyList<MouthOverlaySetEntry> entries,
        MouthOverlayApplyMode mode,int dx=0,int dy=0,string label="Apply mouth overlay set",EditorSelection? selection=null)
    {
        ArgumentNullException.ThrowIfNull(history);history.RequireProject(Model);ArgumentNullException.ThrowIfNull(entries);
        var targets=frames.Distinct().Order().Select(i=>Model.Animations[animation].Frames[i]).ToArray();
        var before=targets.Select(f=>f.MouthRecords).ToArray();byte[][]? after=null;
        return history.ApplyMutation(animation,-1,label,()=>
        {
            if(after!=null){for(int i=0;i<targets.Length;i++)targets[i].MouthRecords=after[i];return;}
            WriteMouthOverlaySet(animation,frames,entries,mode,dx,dy);after=targets.Select(f=>f.MouthRecords).ToArray();
        },()=>{for(int i=0;i<targets.Length;i++)targets[i].MouthRecords=before[i];},true,beforeSelection:selection,afterSelection:selection);
    }

    /// <summary>Removes every mouth record of the frames as ONE history step. Images stay in the library.</summary>
    public bool ClearMouthOverlays(ProjectEditHistory history,int animation,IReadOnlyList<int> frames,EditorSelection? selection=null)
    {
        ArgumentNullException.ThrowIfNull(history);history.RequireProject(Model);
        var targets=frames.Distinct().Order().ToArray();
        foreach(int f in targets)
        {
            try{EditableMouthOverlays(animation,f);}
            catch(NotSupportedException ex){throw new NotSupportedException($"Frame {f+1}: {ex.Message}",ex);}
        }
        var frameObjects=targets.Select(i=>Model.Animations[animation].Frames[i]).ToArray();var before=frameObjects.Select(f=>f.MouthRecords).ToArray();
        return history.ApplyMutation(animation,-1,"Clear mouth overlays",()=>{foreach(var f in frameObjects)f.MouthRecords=[];Validate();},
            ()=>{for(int i=0;i<frameObjects.Length;i++)frameObjects[i].MouthRecords=before[i];},true,beforeSelection:selection,afterSelection:selection);
    }

    /// <summary>Moves every shape on the frame by the same amount (shared position adjustment) as ONE history step.</summary>
    public bool OffsetMouthOverlays(ProjectEditHistory history,int animation,int frame,int dx,int dy)
    {
        var entries=ReadMouthOverlaySet(animation,frame);
        if(entries.Length==0||dx==0&&dy==0)return false;
        return ApplyMouthOverlaySet(history,animation,[frame],entries,MouthOverlayApplyMode.Replace,dx,dy,"Move mouth overlay set");
    }

    /// <summary>Creates the images and assigns each to its shape on one frame as ONE history step (undo removes both).</summary>
    public string[] ImportMouthOverlays(ProjectEditHistory history,int animation,int frame,IReadOnlyList<MouthOverlayImageImport> items,
        MouthOverlayApplyMode mode=MouthOverlayApplyMode.Merge,EditorSelection? selection=null)
    {
        ArgumentNullException.ThrowIfNull(items);
        if(items.Count is <1 or >7||items.Select(i=>i.Shape).Distinct().Count()!=items.Count)throw new ArgumentException("Import one to seven distinct mouth shapes.",nameof(items));
        EditableMouthOverlays(animation,frame);
        return AddAuthoredImages(history,items.Select(i=>new AuthoredImageRequest(i.Width,i.Height,i.Visible,i.Name)).ToArray(),
            items.Count==1?$"Import {items[0].Shape} mouth overlay":"Import mouth overlay set",
            ids=>WriteMouthOverlaySet(animation,[frame],items.Select((item,n)=>new MouthOverlaySetEntry(item.Shape,ids[n],item.X,item.Y,item.Replace)).ToArray(),mode),
            animation,selection,selection);
    }
}
