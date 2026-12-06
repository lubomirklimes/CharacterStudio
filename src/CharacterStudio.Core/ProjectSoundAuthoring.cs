using System.Buffers.Binary;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterStudio.Core;

/// <summary>A frame that plays a sound: animation index and name, and the zero-based frame index.</summary>
public sealed record SoundReference(int Animation,string AnimationName,int Frame);

/// <summary>Authored sound assets: adding a validated WAV as a new stable sound ID (optionally assigned to one frame) and removing sounds no
/// frame uses, each as one history step. Sound bytes are stored and compiled verbatim, exactly like a replaced sound
/// (<see cref="ReplaceSoundPcm"/>); nothing is re-encoded.</summary>
public sealed partial class ProjectDocument
{
    readonly HashSet<string> issuedSoundIds=new(StringComparer.OrdinalIgnoreCase);
    long authoredSoundSerial;

    /// <summary>Largest WAV file the editor imports as a new or replacement sound.</summary>
    public const int MaxSoundImportBytes=1024*1024;
    /// <summary>Human-readable form of the sound import contract (shared by Add and Replace).</summary>
    public const string SoundImportFormats="8/16-bit PCM or Microsoft/IMA ADPCM, mono or stereo, up to 1 MiB";

    /// <summary>The codecs the editor imports: PCM (1), Microsoft ADPCM (2) and IMA ADPCM (17), the formats that preview, Agent playback
    /// and the documented ACS sound contract support. Other codecs already in a source character are kept, never imported.</summary>
    public static bool IsImportableSoundCodec(int tag)=>tag is 1 or 2 or 0x11;

    /// <summary>Validates one WAV file for import as a new or replacement sound. Throws <see cref="ArgumentException"/> with a message for
    /// the user when the file is empty, too large, not a well-formed RIFF/WAVE envelope, uses another codec or carries trailing bytes.</summary>
    public static WaveAudio ValidateSoundImport(ReadOnlySpan<byte> wave)
    {
        if(wave.Length==0)throw new ArgumentException("The file is empty. Choose a WAV sound ("+SoundImportFormats+").");
        if(wave.Length>MaxSoundImportBytes)throw new ArgumentException("Sound import is limited to 1 MiB in this editor.");
        WaveAudio audio;
        try{audio=WaveAudio.Read(wave);}
        catch(Exception ex)when(ex is ArgumentException or NotSupportedException or AcsFormatException or InvalidDataException or IndexOutOfRangeException or OverflowException)
        {throw new ArgumentException("Not a supported WAV sound: "+ex.Message+" Use "+SoundImportFormats+".",ex);}
        if(!IsImportableSoundCodec(audio.SourceCodec)||audio.Channels is <1 or >2)
            throw new ArgumentException($"{audio.CodecName} ({audio.Channels} channels) cannot be imported. Use {SoundImportFormats}.");
        if(audio.EnvelopeLength!=wave.Length)throw new ArgumentException("Sound must contain exactly one RIFF envelope without trailing bytes.");
        return audio;
    }

    /// <summary>Cheap structural check of an authored sound blob (run on every validation): the import contract's size, exact RIFF envelope,
    /// codec and channel count, without decoding samples.</summary>
    internal static bool IsAuthoredSoundBlob(ReadOnlySpan<byte> data)
    {
        if(data.Length is <12 or >MaxSoundImportBytes||8L+BinaryPrimitives.ReadUInt32LittleEndian(data[4..])!=data.Length)return false;
        var info=WaveAudio.Inspect(data);
        return info.Problem==null&&IsImportableSoundCodec(info.Tag)&&info.Channels is 1 or 2&&info.DataBytes>0;
    }

    /// <summary>Frames that play <paramref name="soundId"/>, in animation and frame order.</summary>
    public IReadOnlyList<SoundReference> SoundReferences(string soundId)
    {
        var result=new List<SoundReference>();
        for(int a=0;a<Model.Animations.Count;a++)
        {
            var animation=Model.Animations[a];
            for(int f=0;f<animation.Frames.Count;f++)if(animation.Frames[f].SoundId==soundId)result.Add(new(a,animation.Name,f));
        }
        return result;
    }

    /// <summary>Adds <paramref name="wave"/> as a new authored sound named after <paramref name="name"/> (a file stem) and, when
    /// <paramref name="assignTo"/> is given, makes that frame play it. One history step; Undo removes the assignment and the sound.</summary>
    /// <returns>The new sound ID.</returns>
    public string AddSound(ProjectEditHistory history,ReadOnlySpan<byte> wave,string? name=null,(int Animation,int Frame)? assignTo=null,string label="Add sound")
    {
        ArgumentNullException.ThrowIfNull(history);history.RequireProject(Model);
        ValidateSoundImport(wave);byte[] bytes=wave.ToArray();
        ProjectFrame? frame=null;
        if(assignTo is {} target)
        {
            if((uint)target.Animation>=(uint)Model.Animations.Count||(uint)target.Frame>=(uint)Model.Animations[target.Animation].Frames.Count)
                throw new ArgumentOutOfRangeException(nameof(assignTo),"Choose an existing frame for the new sound.");
            frame=Model.Animations[target.Animation].Frames[target.Frame];
        }
        var (id,path,serial)=NewSoundIdentity(name);
        var sound=new ProjectSound{Id=id,IsAuthored=true,Original=new(){Path=path,Bytes=bytes.LongLength,Sha256=ProjectStore.Hash(bytes)}};
        // Validate a detached candidate before issuing the ID, changing live blobs or entering history.
        var candidate=Snapshot();candidate.Model.Sounds.Add(sound);candidate.blobs.Add(path,bytes);
        if(assignTo is {} c){var f=candidate.Model.Animations[c.Animation].Frames[c.Frame];f.SoundId=id;f.SoundSentinel=-1;}
        candidate.Validate();
        int position=Model.Sounds.Count;string? beforeId=frame?.SoundId;short beforeSentinel=frame?.SoundSentinel??-1;
        void Attach()
        {
            if(Model.Sounds.Count!=position||Model.Sounds.Any(s=>s.Id.Equals(id,StringComparison.OrdinalIgnoreCase))||blobs.ContainsKey(path))
                throw new InvalidOperationException("Sound asset set changed outside its history.");
            Model.Sounds.Add(sound);blobs.Add(path,bytes);
            if(frame!=null){frame.SoundId=id;frame.SoundSentinel=-1;}
            try{Validate();}
            catch
            {
                if(frame!=null){frame.SoundId=beforeId;frame.SoundSentinel=beforeSentinel;}
                Model.Sounds.RemoveAt(position);blobs.Remove(path);throw;
            }
        }
        void Detach()
        {
            if(Model.Sounds.Count!=position+1||!ReferenceEquals(Model.Sounds[position],sound))throw new InvalidOperationException("Sound asset identity changed outside its history.");
            if(frame!=null){frame.SoundId=beforeId;frame.SoundSentinel=beforeSentinel;}
            if(SoundReferences(id).Count>0)
            {
                if(frame!=null){frame.SoundId=id;frame.SoundSentinel=-1;}
                throw new InvalidOperationException("Undo the frames' use of '"+id+"' before undoing its creation.");
            }
            Model.Sounds.RemoveAt(position);blobs.Remove(path);
        }
        int animation=assignTo?.Animation??-1,frameIndex=assignTo?.Frame??-1;
        if(!history.ApplyMutation(animation,frameIndex,label,Attach,Detach,true))throw new InvalidOperationException("Adding the sound did not change the project.");
        issuedSoundIds.Add(id);authoredSoundSerial=Math.Max(authoredSoundSerial,serial);return id;
    }

    /// <summary>Removes sounds that no frame plays, as one history step (Undo restores them at their positions with the same bytes).
    /// A sound that is still used is refused with the frames that use it; nothing is removed then.</summary>
    public void RemoveSounds(ProjectEditHistory history,IReadOnlyCollection<string> soundIds,string? label=null)
    {
        ArgumentNullException.ThrowIfNull(history);history.RequireProject(Model);ArgumentNullException.ThrowIfNull(soundIds);
        if(soundIds.Count==0)throw new ArgumentException("Choose a sound to remove.",nameof(soundIds));
        var targets=new List<(int Position,ProjectSound Sound,byte[] Bytes)>();
        foreach(string id in soundIds.Distinct(StringComparer.Ordinal))
        {
            int position=Model.Sounds.FindIndex(s=>s.Id==id);
            if(position<0)throw new ArgumentException("Sound '"+id+"' does not exist.",nameof(soundIds));
            var uses=SoundReferences(id);
            if(uses.Count>0)throw new InvalidOperationException(SoundInUseMessage(id,uses));
            targets.Add((position,Model.Sounds[position],blobs[Model.Sounds[position].Original.Path]));
        }
        targets.Sort((a,b)=>a.Position.CompareTo(b.Position));
        var candidate=Snapshot();foreach(var t in targets.AsEnumerable().Reverse()){candidate.Model.Sounds.RemoveAt(t.Position);candidate.blobs.Remove(t.Sound.Original.Path);}
        candidate.Validate();
        void Remove()
        {
            foreach(var t in targets)if(t.Position>=Model.Sounds.Count||!ReferenceEquals(Model.Sounds[t.Position],t.Sound))throw new InvalidOperationException("Sound asset set changed outside its history.");
            if(targets.Any(t=>SoundReferences(t.Sound.Id).Count>0))throw new InvalidOperationException("A sound to remove is used by a frame.");
            foreach(var t in targets.AsEnumerable().Reverse()){Model.Sounds.RemoveAt(t.Position);blobs.Remove(t.Sound.Original.Path);}
        }
        void Restore()
        {
            foreach(var t in targets)
            {
                if(Model.Sounds.Any(s=>s.Id.Equals(t.Sound.Id,StringComparison.OrdinalIgnoreCase))||blobs.ContainsKey(t.Sound.Original.Path))
                    throw new InvalidOperationException("Sound asset set changed outside its history.");
                Model.Sounds.Insert(t.Position,t.Sound);blobs.Add(t.Sound.Original.Path,t.Bytes);
            }
        }
        string text=label??(targets.Count==1?"Remove sound "+targets[0].Sound.Id:$"Remove {targets.Count} unused sounds");
        if(!history.ApplyMutation(-1,-1,text,Remove,Restore,true))throw new InvalidOperationException("Removing the sound did not change the project.");
    }

    /// <summary>IDs of the sounds no frame plays, in project order.</summary>
    public string[] UnusedSoundIds()
    {
        var used=Model.Animations.SelectMany(a=>a.Frames).Select(f=>f.SoundId).Where(id=>id!=null).ToHashSet(StringComparer.Ordinal);
        return Model.Sounds.Where(s=>!used.Contains(s.Id)).Select(s=>s.Id).ToArray();
    }

    /// <summary>The refusal shown when a sound to remove is still played by frames.</summary>
    public static string SoundInUseMessage(string soundId,IReadOnlyList<SoundReference> uses)
    {
        string list=string.Join(", ",uses.Take(3).Select(u=>$"{u.AnimationName} frame {u.Frame+1}"))+(uses.Count>3?$" and {uses.Count-3} more":"");
        return $"Sound '{soundId}' is used by {uses.Count} frame{(uses.Count==1?"":"s")} ({list}). Choose another sound or No sound for {(uses.Count==1?"that frame":"those frames")} first; nothing was removed.";
    }

    (string Id,string Path,long Serial) NewSoundIdentity(string? name)
    {
        long serial=authoredSoundSerial;
        bool Used(string value)=>issuedSoundIds.Contains(value)||issuedImageIds.Contains(value)||Model.Images.Any(i=>i.Id.Equals(value,StringComparison.OrdinalIgnoreCase))
            ||Model.Sounds.Any(s=>s.Id.Equals(value,StringComparison.OrdinalIgnoreCase))||Model.Opaque.Any(o=>o.Id.Equals(value,StringComparison.OrdinalIgnoreCase));
        bool PathUsed(string path)=>ProjectValidation.Blobs(Model).Any(b=>b.Path.Equals(path,StringComparison.OrdinalIgnoreCase));
        if(ImageIdFromName(name) is {} stem)
        {
            if(stem.EndsWith("-image",StringComparison.Ordinal)&&!(name??"").Contains("image",StringComparison.OrdinalIgnoreCase))stem=stem[..^6]+"-sound";
            for(int n=1;;n++)
            {
                string id=n==1?stem:$"{stem}-{n}",path=$"sounds/{id}.wav";
                if(!Used(id)&&!PathUsed(path))return(id,path,serial);
            }
        }
        while(true)
        {
            serial=checked(serial+1);string id=$"authored-sound-{serial:D6}",path=$"sounds/{id}.wav";
            if(!Used(id)&&!PathUsed(path))return(id,path,serial);
        }
    }
}
