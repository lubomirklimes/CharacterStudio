using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.Core;

/// <summary>Error: Compile ACS refuses the project. Warning: compiles, but the character is probably not what the author intends.
/// RuntimeConcern: compiles and is kept verbatim, but Microsoft Agent/Double Agent may ignore it or behave unexpectedly.</summary>
public enum DiagnosticSeverity { Error, Warning, RuntimeConcern }

/// <summary>Where a diagnostic points. Animation/Frame are zero-based indexes, -1 when not applicable.
/// Target names the Properties area for character-wide findings: "states", "palette", "character", "image:&lt;id&gt;", "sound:&lt;id&gt;".</summary>
public sealed record ProjectDiagnostic(DiagnosticSeverity Severity,string Code,string Message,int Animation=-1,int Frame=-1,string? Target=null)
{
    public bool BlocksCompilation=>Severity==DiagnosticSeverity.Error;
}

/// <summary>Authoring checks over an editable project. Pure and read-only; it never changes the model.
/// Errors mirror the compiler's preflight so the list explains a refused Compile before it happens.</summary>
public static class ProjectDiagnostics
{
    /// <summary>Double Agent reads frame durations as signed 16-bit values (AgentStreamInfo.cpp, "(long)(short)Duration"),
    /// so longer frames become negative; a Gate L native probe with 60000 ticks showed an empty window.</summary>
    public const int MaxNativeDurationTicks=short.MaxValue;
    public const int MaxDiagnostics=500;

    public static IReadOnlyList<ProjectDiagnostic> Analyze(ProjectDocument project,CancellationToken cancellation=default)
    {
        ArgumentNullException.ThrowIfNull(project);
        var m=project.Model;var list=new List<ProjectDiagnostic>();
        void Add(ProjectDiagnostic d){if(list.Count<MaxDiagnostics)list.Add(d);}
        var names=m.Animations.Select(a=>a.Name).ToList();
        int Resolve(string name)=>names.Count(n=>n.Equals(name,StringComparison.OrdinalIgnoreCase));

        // ---- Character ----
        if(m.Metadata.Names.Count==0||string.IsNullOrWhiteSpace(m.Metadata.Names[0].Name))
            Add(new(DiagnosticSeverity.Warning,"character-name","The character has no name; Microsoft Agent applications show an empty name.",Target:"character"));
        if(m.Metadata.Major!=2||m.Metadata.Minor>1)Add(new(DiagnosticSeverity.Error,"version",$"Header version {m.Metadata.Major}.{m.Metadata.Minor} cannot be compiled; only 2.0/2.1 are supported.",Target:"character"));
        if(m.Animations.Count==0)Add(new(DiagnosticSeverity.Error,"no-animations","The character has no animations."));
        // Observation, not an error: the values are kept and compiled unchanged (no silent migration). Projects authored before the
        // corpus-backed defaults (Style 0, header word 0) are the expected case.
        if(HeaderConventions.Deviations(m.Metadata.Style,m.Metadata.UnknownHeader) is {Count:>0} deviations)
            Add(new(DiagnosticSeverity.RuntimeConcern,"header-convention",$"Character header outside the conventions of all 815 examined ACS 2.1 characters: {string.Join("; ",deviations)}. The values are kept and compiled unchanged; Double Agent ignores them and their effect in Microsoft Agent is unknown. New characters use Style 0x00000110 and header word 2.",Target:"character"));

        // ---- Character Style, TTS and balloon blocks (phases 5A–5C): Style/block disagreement blocks compilation; values only warn ----
        foreach(var finding in project.CharacterMetadata.Findings())Add(new(finding.Severity,finding.Code,finding.Message,Target:"metadata"));

        // ---- States ----
        var showing=m.States.FirstOrDefault(s=>s.Name.Equals("Showing",StringComparison.OrdinalIgnoreCase));
        if(showing==null||!showing.Animations.Any(n=>Resolve(n)==1))
            Add(new(DiagnosticSeverity.RuntimeConcern,"showing-state","No Showing state maps to an animation. Double Agent shows a character through its Showing state, so Show leaves the window empty until the first Play.",Target:"states"));
        if(!m.States.Any(s=>s.Name.Equals("Hiding",StringComparison.OrdinalIgnoreCase)&&s.Animations.Any(n=>Resolve(n)==1)))
            Add(new(DiagnosticSeverity.Warning,"hiding-state","No Hiding state maps to an animation; Hide removes the character without an animation.",Target:"states"));
        bool hasMouths=m.Animations.Any(a=>a.Frames.Any(f=>f.MouthRecords.Length>0));
        if(hasMouths&&!m.States.Any(s=>s.Name.Equals("Speaking",StringComparison.OrdinalIgnoreCase)&&s.Animations.Any(n=>Resolve(n)==1)))
            Add(new(DiagnosticSeverity.Warning,"speaking-state","Frames define mouth overlays but no Speaking state maps to an animation, so lip-sync has nothing to play on.",Target:"states"));
        foreach(var s in m.States)
            foreach(string n in s.Animations)
            {
                int count=Resolve(n);
                if(count!=1)Add(new(DiagnosticSeverity.RuntimeConcern,"state-animation",$"State '{s.Name}' lists '{n}', which {(count==0?"is not an animation":"matches several animations")}; it is kept and the runtime skips it.",Target:"states"));
            }

        // ---- Animations and frames ----
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(int a=0;a<m.Animations.Count;a++)
        {
            cancellation.ThrowIfCancellationRequested();var anim=m.Animations[a];
            if(anim.Name.Length==0||!seen.Add(anim.Name))Add(new(DiagnosticSeverity.Error,"animation-name",$"Animation name '{anim.Name}' is empty or used twice (names ignore case).",a));
            if(anim.Tail.Length>0)Add(new(DiagnosticSeverity.Error,"animation-tail",$"'{anim.Name}' carries {anim.Tail.Length} unknown trailing bytes; they are kept, but relocating them is unproven, so Compile refuses.",a));
            if(anim.Frames.Count==0)Add(new(DiagnosticSeverity.Warning,"empty-animation",$"'{anim.Name}' has no frames.",a));
            if(anim.ReturnType>2)Add(new(DiagnosticSeverity.Error,"return-type",$"'{anim.Name}' has unknown return type {anim.ReturnType}.",a));
            else if(anim.ReturnType==0)
            {
                if(Resolve(anim.ReturnName)!=1)Add(new(DiagnosticSeverity.RuntimeConcern,"return-name",$"'{anim.Name}' returns to '{anim.ReturnName}', which is not a single animation; the runtime will not return.",a));
                else if(anim.ReturnName.Equals(anim.Name,StringComparison.OrdinalIgnoreCase))Add(new(DiagnosticSeverity.RuntimeConcern,"return-self",$"'{anim.Name}' returns to itself.",a));
            }
            for(int f=0;f<anim.Frames.Count;f++)
            {
                var frame=anim.Frames[f];string at=$"'{anim.Name}' frame {f+1}";
                // Phase 8 (7C N5, 7D A3/A4): informational, not refusals. Microsoft Agent 6.1 and CharacterRuntime accept these values.
                if(frame.ExitFrame< -2)Add(new(DiagnosticSeverity.RuntimeConcern,"exit-field",$"{at} has exit value {frame.ExitFrame}; it is kept and ends the exit path like -1.",a,f));
                else if(frame.ExitFrame>=anim.Frames.Count)Add(new(DiagnosticSeverity.RuntimeConcern,"exit-target",$"{at} exits to frame {frame.ExitFrame+1}, past the last frame; it is kept and ends the exit path.",a,f));
                if(frame.SoundSentinel is not (-1 or -2))Add(new(DiagnosticSeverity.Error,"sound-sentinel",$"{at} has an unsupported sound value {frame.SoundSentinel}.",a,f));
                long weights=0;
                foreach(uint b in frame.Branches)
                {
                    int target=(int)(b&65535),weight=(int)(b>>16);weights+=weight;
                    if(target>=anim.Frames.Count)Add(new(DiagnosticSeverity.RuntimeConcern,"branch-target",$"{at} branches to frame {target+1}, which does not exist; it is kept and its probability interval continues sequentially.",a,f));
                    if(weight>100)Add(new(DiagnosticSeverity.RuntimeConcern,"branch-weight",$"{at} has a branch probability of {weight}%; it is kept, and later records get only what remains of 100 %.",a,f));
                }
                if(weights>100)Add(new(DiagnosticSeverity.RuntimeConcern,"branch-total",$"{at} branch probabilities add up to {weights}%; they are kept, and later records get only what remains of 100 %.",a,f));
                if(frame.DurationTicks>MaxNativeDurationTicks)Add(new(DiagnosticSeverity.RuntimeConcern,"duration-native",$"{at} lasts {frame.DurationTicks} ticks. Double Agent reads durations above {MaxNativeDurationTicks} ticks (327 s) as negative.",a,f));
                MouthChecks(project,list,a,f,at);
            }
            foreach(int f in Unreachable(anim))Add(new(DiagnosticSeverity.Warning,"unreachable-frame",$"'{anim.Name}' frame {f+1} is never played: no sequence, branch or exit route reaches it.",a,f));
        }

        // ---- Images, palette and sounds ----
        PaletteChecks(project,list);
        foreach(var image in m.Images.Where(i=>i.Undecodable!=null))
            Add(new(DiagnosticSeverity.Warning,"image-undecodable",$"Image {image.Id} cannot be decoded ({image.Undecodable}). Its original bytes are kept and compiled unchanged; the preview draws nothing for it (CharacterRuntime rule; not verified against Microsoft Agent).",Target:"image:"+image.Id));
        for(int i=0;i<m.Sounds.Count;i++)
        {
            try{WaveAudio.Read(project.ReadSound(i));}
            catch(NotSupportedException ex){Add(new(DiagnosticSeverity.Warning,"sound-codec",$"Sound {m.Sounds[i].Id}: {ex.Message} The bytes compile unchanged; the preview does not play it.",Target:"sound:"+m.Sounds[i].Id));}
            catch(ArgumentException ex){Add(new(DiagnosticSeverity.RuntimeConcern,"sound-malformed",$"Sound {m.Sounds[i].Id} has an irregular RIFF layout ({ex.Message}). It compiles unchanged but may not play natively.",Target:"sound:"+m.Sounds[i].Id));}
        }

        // ---- Compiler preflight (anything the checks above did not explain) ----
        if(!list.Any(d=>d.BlocksCompilation))
        {
            try{CompilerSupport.Controls(m);CompilerSupport.Metadata(project);foreach(var image in m.Images.Where(i=>i.Undecodable==null))CompilerSupport.ImageSuffix(project,image,project.ReadBlob(image.Indices),cancellation);}
            catch(AcsFormatException ex){Add(new(DiagnosticSeverity.Error,"compiler",ex.Message));}
        }
        return list.OrderBy(d=>d.Severity).ThenBy(d=>d.Animation).ThenBy(d=>d.Frame).ToArray();
    }

    static void MouthChecks(ProjectDocument project,List<ProjectDiagnostic> list,int a,int f,string at)
    {
        var frame=project.Model.Animations[a].Frames[f];if(frame.MouthRecords.Length==0)return;
        IReadOnlyList<MouthOverlayRecord> records;
        try{records=MouthOverlayRecords.Read(frame.MouthRecords);}catch(AcsFormatException){list.Add(new(DiagnosticSeverity.Error,"mouth-record",$"{at} has unreadable mouth records.",a,f));return;}
        if(records.Count>7||records.Any(r=>r.Type>6||r.ReplaceFlag>1)||records.Select(r=>r.Type).Distinct().Count()!=records.Count)
            list.Add(new(DiagnosticSeverity.Error,"mouth-record",$"{at} has mouth records outside the seven documented shapes (duplicates, unknown types or reserved flags). They are kept and read-only, and Compile refuses them.",a,f));
        if(frame.Layers.Count==0)list.Add(new(DiagnosticSeverity.RuntimeConcern,"mouth-no-layer",$"{at} has mouth overlays but no image layer; the runtime draws nothing for this frame.",a,f));
        // Phase 7D F1: bytes +2…+5 are one 32-bit image index; Microsoft Agent 6.1 skips a record whose index is out of range.
        foreach(var r in records.Where(r=>!MouthEligibility.IsImageInRange(r,project.Model.Images.Count)))
            list.Add(new(DiagnosticSeverity.RuntimeConcern,MouthEligibility.ImageOutOfRangeCode,$"{at}: the {(MouthShape)Math.Min((int)r.Type,6)} mouth refers to image index {r.ImageIndex} (bytes +2…+5 of the record), but the character has {project.Model.Images.Count} images; the record is kept and compiled unchanged, and it is not drawn (as in Microsoft Agent 6.1).",a,f));
        foreach(var r in records.Where(r=>r.ImageIndex<project.Model.Images.Count&&project.Model.Images[(int)r.ImageIndex].Undecodable!=null))
            list.Add(new(DiagnosticSeverity.Warning,"mouth-image",$"{at}: the {(MouthShape)Math.Min((int)r.Type,6)} mouth uses image {project.Model.Images[(int)r.ImageIndex].Id}, which cannot be decoded.",a,f));
    }

    /// <summary>Frames that neither sequential playback, branches nor exit routes can reach from frame 1.</summary>
    internal static IEnumerable<int> Unreachable(ProjectAnimation anim)
    {
        int n=anim.Frames.Count;if(n<2)yield break;var reached=new bool[n];var queue=new Queue<int>();reached[0]=true;queue.Enqueue(0);
        while(queue.Count>0)
        {
            int f=queue.Dequeue();var frame=anim.Frames[f];long weights=0;
            void Visit(int t){if(t>=0&&t<n&&!reached[t]){reached[t]=true;queue.Enqueue(t);}}
            foreach(uint b in frame.Branches){weights+=b>>16;Visit((int)(b&65535));}
            if(weights<100)Visit(f+1);
            if(frame.ExitFrame>=0)Visit(frame.ExitFrame);else if(frame.ExitFrame==-2)Visit(f+1);
        }
        for(int i=0;i<n;i++)if(!reached[i])yield return i;
    }

    static void PaletteChecks(ProjectDocument project,List<ProjectDiagnostic> list)
    {
        var meta=project.Model.Metadata;
        if(meta.Palette.Length==0){list.Add(new(DiagnosticSeverity.Error,"palette-empty","The palette is empty.",Target:"palette"));return;}
        if(meta.TransparentIndex>=meta.Palette.Length)
            list.Add(new(DiagnosticSeverity.Warning,"palette-key",$"Transparent index {meta.TransparentIndex} is outside the {meta.Palette.Length}-color palette.",Target:"palette"));
        else
        {
            // Double Agent's 32-bit renderer also treats any index whose palette color equals the key color as transparent (CAgentFile::GetFrameBits).
            uint key=meta.Palette[meta.TransparentIndex]&0xFFFFFF;
            var twins=Enumerable.Range(0,meta.Palette.Length).Where(i=>i!=meta.TransparentIndex&&(meta.Palette[i]&0xFFFFFF)==key).ToHashSet();
            if(twins.Count>0)
            {
                var used=PaletteUsage.UsedIndices(project);
                var visible=twins.Where(i=>used[i]).Order().ToArray();
                if(visible.Length>0)list.Add(new(DiagnosticSeverity.RuntimeConcern,"palette-key-twin",
                    $"Palette {(visible.Length==1?"entry":"entries")} {string.Join(", ",visible)} {(visible.Length==1?"has":"have")} the same color as the transparent key; Double Agent draws those pixels transparent although CharacterStudio shows them.",Target:"palette"));
            }
        }
    }
}

public static class PaletteUsage
{
    /// <summary>Which palette indexes appear as visible (non-key) pixels in any decodable image.</summary>
    public static bool[] UsedIndices(ProjectDocument project)
    {
        var used=new bool[256];var meta=project.Model.Metadata;
        foreach(var image in project.Model.Images.Where(i=>i.Undecodable==null))
        {
            byte[] data=project.ReadBlob(image.Indices);int stride=(image.Width+3)&~3;
            for(int y=0;y<image.Height;y++){var row=data.AsSpan(y*stride,image.Width);foreach(byte b in row)used[b]=true;}
        }
        used[meta.TransparentIndex]=false;return used;
    }
}
