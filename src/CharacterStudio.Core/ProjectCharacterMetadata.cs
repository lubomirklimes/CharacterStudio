using CharacterRuntime.Acs;

namespace CharacterStudio.Core;

/// <summary>Where a TTS or balloon block lives: absent, active (compiled; Style has its "on" bit) or disabled (kept in the editable project
/// only, never compiled, restored when the feature is enabled again).</summary>
public enum MetadataBlockState { Absent, Active, Disabled }

/// <summary>One optional header block and its typed view. <see cref="Value"/> is null when the block is absent or not well formed
/// (<see cref="Problem"/> explains why; the bytes are still preserved verbatim).</summary>
public sealed record MetadataBlock<T>(MetadataBlockState State,T? Value,string? Problem,int Length,bool IsAuthored) where T:class
{
    public static MetadataBlock<T> Absent { get; }=new(MetadataBlockState.Absent,null,null,0,false);
    public bool IsEditable=>State!=MetadataBlockState.Absent&&Value!=null;
}

/// <summary>One finding about the character metadata. Error: Compile ACS refuses it. Warning: compiles; outside the examined corpus or
/// probably unintended.</summary>
public sealed record MetadataFinding(DiagnosticSeverity Severity,string Code,string Message);

/// <summary>Character Style, TTS block and balloon block of an ACS character or an editable project (phases 5A–5C).</summary>
public sealed record CharacterMetadataView(uint Style,uint HeaderWord,MetadataBlock<TtsMetadata> Tts,MetadataBlock<BalloonMetadata> Balloon)
{
    public bool TtsEnabled=>CharacterStyle.HasTts(Style);
    public bool BalloonEnabled=>CharacterStyle.HasBalloon(Style);

    /// <summary>The read-only view of an inspected ACS file (its blocks are the reader's retained <c>tts</c>/<c>balloon</c> blocks).</summary>
    public static CharacterMetadataView From(Character character)
    {
        ArgumentNullException.ThrowIfNull(character);
        MetadataBlock<T> Block<T>(string kind,Func<byte[],(T?,string?)> read) where T:class
        {
            var block=character.RetainedBlocks.FirstOrDefault(b=>b.Kind==kind);
            if(block==null)return MetadataBlock<T>.Absent;
            var (value,problem)=read(block.Bytes);return new(MetadataBlockState.Active,value,problem,block.Bytes.Length,false);
        }
        return new(character.Style,character.UnknownHeader,
            Block<TtsMetadata>("tts",b=>CharacterMetadataCodec.TryReadTts(b,out var v,out var p)?(v,null):(null,p)),
            Block<BalloonMetadata>("balloon",b=>CharacterMetadataCodec.TryReadBalloon(b,out var v,out var p)?(v,null):(null,p)));
    }

    /// <summary>Everything that is inconsistent, unreadable or outside the examined corpus. Pure; nothing is corrected.</summary>
    public IReadOnlyList<MetadataFinding> Findings()
    {
        var list=new List<MetadataFinding>();
        // Phase 7D F5: Microsoft Agent 6.1 refuses these Style words at Load (0x80070570); Compile ACS refuses them too.
        if(HeaderConventions.NativeStyleProblems(Style) is {Count:>0} problems)
            list.Add(new(DiagnosticSeverity.Error,"style-invalid",$"{string.Join("; ",problems)}. Microsoft Agent 6.1 refuses such a character (0x80070570), so Compile ACS refuses it. "
                +(HeaderConventions.RepairStyle(Style)!=Style
                    ?$"Use Repair Style in Properties › Character Style: it sets only the missing \"off\" bits (0x{Style:X8} → 0x{HeaderConventions.RepairStyle(Style):X8}, balloon off{((Style&(HeaderConventions.VoiceNone|HeaderConventions.VoiceTts))==0?", text-to-speech off":"")}) as one Undo step."
                    :"Choose exactly one setting with the Text-to-speech and Word balloon check boxes in Character Style.")));
        void Pair(string feature,bool on,MetadataBlockState state,string? problem)
        {
            if(on&&state!=MetadataBlockState.Active)list.Add(new(DiagnosticSeverity.Error,"metadata-block",$"Style enables the {feature} but the {feature} block is missing; enable it again in Character Style to create or restore the block."));
            if(!on&&state==MetadataBlockState.Active)list.Add(new(DiagnosticSeverity.Error,"metadata-block",$"Style disables the {feature} but a {feature} block is present; compiled characters must not carry it."));
            if(problem!=null)list.Add(new(DiagnosticSeverity.Warning,"metadata-unreadable",$"The {feature} block cannot be read ({problem}). Its bytes are kept and compiled unchanged; it cannot be edited."));
        }
        Pair("TTS",TtsEnabled,Tts.State,Tts.Problem);
        Pair("balloon",BalloonEnabled,Balloon.State,Balloon.Problem);
        if(Tts.Value is {} t&&Tts.State==MetadataBlockState.Active)foreach(var m in CharacterMetadataRules.Check(t))list.Add(m);
        if(Balloon.Value is {} b&&Balloon.State==MetadataBlockState.Active)foreach(var m in CharacterMetadataRules.Check(b))list.Add(m);
        if(CharacterStyle.UnknownBits(Style) is var unknown and not 0)
            list.Add(new(DiagnosticSeverity.RuntimeConcern,"style-unknown-bits",$"Style bits 0x{unknown:X8} have no known meaning (never set in the examined corpus); they are kept and compiled unchanged."));
        return list;
    }
}

/// <summary>Value checks of the typed blocks against the examined corpus (warnings only: none of these ranges is a verified Microsoft Agent limit).</summary>
public static class CharacterMetadataRules
{
    public static IEnumerable<MetadataFinding> Check(TtsMetadata t)
    {
        if(t.Engine==Guid.Empty)yield return new(DiagnosticSeverity.Warning,"tts-value","The TTS engine ID is empty; every examined character names an engine.");
        if(t.Mode==Guid.Empty)yield return new(DiagnosticSeverity.Warning,"tts-value","The TTS mode ID is empty; every examined character names a mode.");
        if(t.Speed!=-1&&t.Speed is <50 or >400)yield return new(DiagnosticSeverity.Warning,"tts-value",$"TTS speed {t.Speed} is outside the examined values (−1 or 100–241).");
        if(t.Pitch!=-1&&t.Pitch is <20 or >600)yield return new(DiagnosticSeverity.Warning,"tts-value",$"TTS pitch {t.Pitch} is outside the examined values (−1 or 50–400).");
        if(t.Voice is {} v&&v.Gender>2)yield return new(DiagnosticSeverity.Warning,"tts-value",$"TTS gender {v.Gender} is not 0 (neutral), 1 (female) or 2 (male).");
    }
    public static IEnumerable<MetadataFinding> Check(BalloonMetadata b)
    {
        if(b.Lines==0)yield return new(DiagnosticSeverity.Warning,"balloon-value","The balloon has 0 lines; every examined character uses 1–10.");
        if(b.CharsPerLine==0)yield return new(DiagnosticSeverity.Warning,"balloon-value","The balloon has 0 characters per line; every examined character uses 8 or more.");
        if(b.FontName.Length==0)yield return new(DiagnosticSeverity.Warning,"balloon-value","The balloon font name is empty.");
        if(b.FontHeight==0)yield return new(DiagnosticSeverity.Warning,"balloon-value","The balloon font height is 0.");
        if(b.FontHeight>0)yield return new(DiagnosticSeverity.Warning,"balloon-value",$"The balloon font height is positive ({b.FontHeight}); every examined character stores a negative (character-height) value.");
        foreach(var (name,c) in new[]{("text",b.ForeColor),("background",b.BackColor),("border",b.BorderColor)})
            if((c&0xFF000000)!=0)yield return new(DiagnosticSeverity.Warning,"balloon-value",$"The balloon {name} color has a nonzero high byte (0x{c:X8}); it is kept, but it is 0 in every examined character.");
    }
}

/// <summary>Corpus-derived defaults used only when a feature is enabled on a character that has no block for it (never applied to an
/// existing block, never used to repair one). Each value is the most frequent value of the 728 TTS / 761 balloon blocks in the 815 examined
/// ACS 2.1 characters (docs/architecture/CharacterMetadataVerification.md §4). They describe a historical SAPI 4 voice; nothing is
/// substituted by a modern Windows voice.</summary>
public static class CharacterMetadataDefaults
{
    /// <summary>Engine and mode of the most frequent pair (133 files; engine {CA141FD0-AC7F-11D1-97A3-0060082730FF} in 476 files, also in the
    /// independent Victor ACD); speed and pitch −1 (538 and 325 files), LANGID 0x0409 (684), empty language text (508), male (534), age 30
    /// (724), style "Business" (508).</summary>
    public static TtsMetadata Tts { get; }=new(new("CA141FD0-AC7F-11D1-97A3-0060082730FF"),new("CA141FD0-AC7F-11D1-97A3-006008273000"),-1,-1,
        new(0x0409,"",2,30,"Business"));
    /// <summary>2 lines (699) of 28 characters (671), black text (496) on 0x00E1FFFF (371, light yellow), black border (328), "MS Sans Serif"
    /// (604) with height −13 (699, ACD FontHeight 13), weight 400 (695), unknown words 0 (761 and 740).</summary>
    public static BalloonMetadata Balloon { get; }=new(2,28,0x00000000,0x00E1FFFF,0x00000000,"MS Sans Serif",-13,400,0,0);
}

/// <summary>Phases 5A–5C: Character Style editing with atomic TTS/balloon blocks, and typed TTS/balloon field editing.</summary>
/// <remarks>
/// Storage: the blocks stay the project's opaque blobs (kinds <c>tts</c>, <c>balloon</c>), so an unedited imported block is compiled
/// byte-for-byte. Disabling a feature keeps its block under the kind <c>tts-disabled</c> / <c>balloon-disabled</c> (never compiled) and
/// enabling it again restores exactly that block; a block created or rewritten by CharacterStudio is marked <see cref="ProjectOpaque.IsAuthored"/>.
/// Every change is one Undo step that changes Style and the block together; nothing is changed when a project is opened.
/// </remarks>
public sealed partial class ProjectDocument
{
    public const string TtsKind="tts",BalloonKind="balloon",DisabledTtsKind="tts-disabled",DisabledBalloonKind="balloon-disabled";
    internal static bool IsMetadataKind(string kind)=>kind is TtsKind or BalloonKind or DisabledTtsKind or DisabledBalloonKind;

    /// <summary>The Style, TTS and balloon state of this project.</summary>
    public CharacterMetadataView CharacterMetadata
    {
        get
        {
            MetadataBlock<T> Block<T>(string active,string disabled,Func<byte[],(T?,string?)> read) where T:class
            {
                var o=Model.Opaque.FirstOrDefault(x=>x.Kind==active)??Model.Opaque.FirstOrDefault(x=>x.Kind==disabled);
                if(o==null||!blobs.TryGetValue(o.Data.Path,out var bytes))return MetadataBlock<T>.Absent;
                var (value,problem)=read(bytes);
                return new(o.Kind==active?MetadataBlockState.Active:MetadataBlockState.Disabled,value,problem,bytes.Length,o.IsAuthored);
            }
            return new(Model.Metadata.Style,Model.Metadata.UnknownHeader,
                Block<TtsMetadata>(TtsKind,DisabledTtsKind,b=>CharacterMetadataCodec.TryReadTts(b,out var v,out var p)?(v,null):(null,p)),
                Block<BalloonMetadata>(BalloonKind,DisabledBalloonKind,b=>CharacterMetadataCodec.TryReadBalloon(b,out var v,out var p)?(v,null):(null,p)));
        }
    }

    /// <summary>Enables or disables text-to-speech: sets exactly one bit of the voice pair and, in the same Undo step, activates the
    /// retained block, creates the corpus-default block (<see cref="CharacterMetadataDefaults.Tts"/>) or retains the active block as
    /// disabled. Returns false when nothing changes.</summary>
    public bool SetTtsEnabled(ProjectEditHistory history,bool enabled)=>SetFeature(history,enabled,TtsKind,DisabledTtsKind,
        s=>CharacterStyle.WithTts(s,enabled),()=>CharacterMetadataCodec.Write(CharacterMetadataDefaults.Tts),enabled?"Enable text-to-speech":"Disable text-to-speech");

    /// <summary>Enables or disables the word balloon, like <see cref="SetTtsEnabled"/>.</summary>
    public bool SetBalloonEnabled(ProjectEditHistory history,bool enabled)=>SetFeature(history,enabled,BalloonKind,DisabledBalloonKind,
        s=>CharacterStyle.WithBalloon(s,enabled),()=>CharacterMetadataCodec.Write(CharacterMetadataDefaults.Balloon),enabled?"Enable word balloon":"Disable word balloon");

    /// <summary>Sets or clears <see cref="CharacterStyle.SizeToText"/> or <see cref="CharacterStyle.SystemCharacter"/> (the flags with
    /// corroborated names that need no block). Every other bit is kept.</summary>
    public bool SetStyleFlag(ProjectEditHistory history,uint flag,bool set)
    {
        if(flag is not (CharacterStyle.SizeToText or CharacterStyle.SystemCharacter))throw new ArgumentException("Only the size-to-text and system-character flags are edited directly.",nameof(flag));
        RequireMetadataHistory(history);uint before=Model.Metadata.Style,after=CharacterStyle.WithFlag(before,flag,set);
        if(before==after)return false;
        return ApplyMetadata(history,flag==CharacterStyle.SizeToText?"Balloon size to text":"System character",after,Model.Opaque.ToList(),[]);
    }

    /// <summary>True when the Style has no balloon bit, so the documented repair (<see cref="HeaderConventions.RepairStyle"/>) applies.</summary>
    public bool CanRepairStyle=>HeaderConventions.RepairStyle(Model.Metadata.Style)!=Model.Metadata.Style;

    /// <summary>Phase 7D F5: the explicit Style repair. Sets only the missing "off" bits (<see cref="HeaderConventions.RepairStyle"/>: balloon
    /// off, and text-to-speech off when no voice bit is set; Style 0 → 0x110) as one Undo step. No block, no other bit and no other
    /// metadata changes. Never applied automatically. Returns false when the Style needs no such repair.</summary>
    public bool RepairStyle(ProjectEditHistory history)
    {
        RequireMetadataHistory(history);
        uint before=Model.Metadata.Style,after=HeaderConventions.RepairStyle(before);
        if(before==after)return false;
        return ApplyMetadata(history,"Repair Style",after,Model.Opaque.ToList(),[]);
    }

    /// <summary>Replaces the active TTS block with <paramref name="value"/> (one Undo step). Requires an active, readable block.</summary>
    public bool SetTts(ProjectEditHistory history,TtsMetadata value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if(value.Voice is {} v){RequireText(v.LanguageText,"TTS language text");RequireText(v.Style,"TTS style");}
        return SetBlock(history,TtsKind,CharacterMetadata.Tts,CharacterMetadataCodec.Write(value),"Edit text-to-speech");
    }

    /// <summary>Replaces the active balloon block with <paramref name="value"/> (one Undo step). Requires an active, readable block.</summary>
    public bool SetBalloon(ProjectEditHistory history,BalloonMetadata value)
    {
        ArgumentNullException.ThrowIfNull(value);RequireText(value.FontName,"Balloon font name");
        if(value.FontName.Length>LfFaceSize-1)throw new ArgumentException($"Balloon font names are limited to {LfFaceSize-1} characters (LOGFONT face name).",nameof(value));
        return SetBlock(history,BalloonKind,CharacterMetadata.Balloon,CharacterMetadataCodec.Write(value),"Edit word balloon");
    }
    /// <summary>LOGFONT lfFaceName holds 32 characters including the terminator (LF_FACESIZE).</summary>
    public const int LfFaceSize=32;

    static void RequireText(string text,string what)
    {
        ArgumentNullException.ThrowIfNull(text);
        if(text.Length>256||text.Contains('\0'))throw new ArgumentException(what+" is limited to 256 characters without null characters.");
    }
    void RequireMetadataHistory(ProjectEditHistory history)
    {
        ArgumentNullException.ThrowIfNull(history);history.RequireProject(Model);Validate();
    }

    bool SetBlock<T>(ProjectEditHistory history,string kind,MetadataBlock<T> current,byte[] bytes,string label) where T:class
    {
        RequireMetadataHistory(history);
        if(current.State!=MetadataBlockState.Active)throw new InvalidOperationException($"Enable the feature in Character Style before editing its {kind} block.");
        if(current.Value==null)throw new InvalidOperationException($"The {kind} block cannot be read ({current.Problem}); it is preserved and cannot be edited.");
        var old=Model.Opaque.Single(o=>o.Kind==kind);
        if(blobs.TryGetValue(old.Data.Path,out var existing)&&existing.AsSpan().SequenceEqual(bytes))return false;
        var (replacement,path)=NewMetadataBlock(kind,bytes);
        var list=Model.Opaque.Select(o=>ReferenceEquals(o,old)?replacement:o).ToList();
        return ApplyMetadata(history,label,Model.Metadata.Style,list,new(){[path]=bytes});
    }

    bool SetFeature(ProjectEditHistory history,bool enabled,string active,string disabled,Func<uint,uint> style,Func<byte[]> create,string label)
    {
        RequireMetadataHistory(history);
        uint before=Model.Metadata.Style,after=style(before);
        var list=Model.Opaque.ToList();var added=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        var on=list.FindIndex(o=>o.Kind==active);var off=list.FindIndex(o=>o.Kind==disabled);
        if(enabled&&on<0)
        {
            // Restore the retained block exactly (same blob, same provenance), or create the corpus default.
            if(off>=0)list[off]=Retyped(list[off],active);
            else{var (block,path)=NewMetadataBlock(active,create());list.Add(block);added[path]=create();}
        }
        else if(!enabled&&on>=0)
        {
            // A previously retained disabled block is superseded by the block being disabled now (the Undo step restores it).
            if(off>=0)list.RemoveAt(off);
            list[list.FindIndex(o=>o.Kind==active)]=Retyped(list.Single(o=>o.Kind==active),disabled);
        }
        if(before==after&&added.Count==0&&list.SequenceEqual(Model.Opaque))return false;
        return ApplyMetadata(history,label,after,list,added);
    }

    static ProjectOpaque Retyped(ProjectOpaque o,string kind)=>new()
    { Id=o.Id,Kind=kind,SourceOffset=o.SourceOffset,IsAuthored=o.IsAuthored,Data=new(){Path=o.Data.Path,Bytes=o.Data.Bytes,Sha256=o.Data.Sha256} };

    (ProjectOpaque Block,string Path) NewMetadataBlock(string kind,byte[] bytes)
    {
        var used=new HashSet<string>(Model.Images.Select(i=>i.Id).Concat(Model.Sounds.Select(s=>s.Id)).Concat(Model.Opaque.Select(o=>o.Id)),StringComparer.OrdinalIgnoreCase);
        var paths=new HashSet<string>(blobs.Keys.Concat(ProjectValidation.Blobs(Model).Select(b=>b.Path)),StringComparer.OrdinalIgnoreCase);
        string root=kind.StartsWith("tts",StringComparison.Ordinal)?"metadata-tts":"metadata-balloon";
        for(int n=1;;n++)
        {
            string id=$"{root}-{n:D4}",path=$"opaque/{id}.bin";
            if(used.Contains(id)||paths.Contains(path))continue;
            return (new(){Id=id,Kind=kind,SourceOffset=0,IsAuthored=true,Data=new(){Path=path,Bytes=bytes.LongLength,Sha256=ProjectStore.Hash(bytes)}},path);
        }
    }

    /// <summary>One Undo step: Style and the opaque block list change together. New blobs are added (never overwriting a path); the
    /// previous blobs stay available for Undo.</summary>
    bool ApplyMetadata(ProjectEditHistory history,string label,uint style,List<ProjectOpaque> opaque,Dictionary<string,byte[]> added)
    {
        uint oldStyle=Model.Metadata.Style;var oldOpaque=Model.Opaque;
        foreach(var path in added.Keys)if(blobs.ContainsKey(path))throw new InvalidOperationException("Metadata block path already exists: "+path);
        // Validate the result on a detached candidate before touching this document.
        var candidate=Snapshot();candidate.Model.Metadata.Style=style;candidate.Model.Opaque=opaque.Select(o=>Retyped(o,o.Kind)).ToList();
        foreach(var (path,bytes) in added)candidate.blobs[path]=bytes;
        candidate.Validate();_=CompilerSupport.Metadata(candidate,allowInconsistentStyle:true);
        return history.ApplyMutation(-1,-1,label,
            ()=>{foreach(var (path,bytes) in added)blobs[path]=bytes;Model.Metadata.Style=style;Model.Opaque=opaque.ToList();Validate();},
            ()=>{Model.Metadata.Style=oldStyle;Model.Opaque=oldOpaque;foreach(var path in added.Keys)blobs.Remove(path);Validate();});
    }
}
