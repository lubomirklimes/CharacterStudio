using System.Text.Json;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterStudio.Core;

internal static class ProjectValidation
{
    internal static void Require(bool condition,string message)
    { if(!condition) throw new AcsFormatException("project-validation",message); }
    static void Text(string? s) => Require(s!=null&&s.Length<=65536,"Missing or excessive string.");
    internal static IEnumerable<ProjectBlob> Blobs(CharacterProject m) => m.Images.SelectMany(i=>new[]{i.Original,i.Indices})
        .Concat(m.Sounds.Select(s=>s.Original)).Concat(m.Opaque.Select(o=>o.Data));
    internal static void Validate(CharacterProject m,IReadOnlyDictionary<string,byte[]> blobs,ProjectLimits l,CancellationToken ct)
    {
        Require(m.SchemaVersion==1,"Unsupported project schema version.");Text(m.ToolVersion);
        Require(m.IsAuthored?m.SourceBytes==0&&m.SourceSha256=="":m.SourceBytes is >=36 and <=AcsReader.MaxFileBytes&&IsHash(m.SourceSha256),"Invalid source provenance.");
        Require(m.Metadata!=null&&m.States!=null&&m.Animations!=null&&m.Images!=null&&m.Sounds!=null&&m.Opaque!=null,"Missing required project collections.");
        var meta=m.Metadata!;
        Require(meta.Major==2&&meta.Width>0&&meta.Height>0&&meta.Width<=l.MaxDimension&&meta.Height<=l.MaxDimension,"Invalid or unsupported ACS canvas/version.");
        Require(meta.Palette!=null&&meta.Palette.Length<=256&&meta.Names!=null&&meta.Names.Count<=l.MaxRecords,"Invalid palette or localized names.");
        foreach(var n in meta.Names!) { Require(n!=null,"Null localized name.");Text(n!.Name);Text(n.Description);Text(n.ExtraDescription); }
        Require(m.Images!.Count<=l.MaxImages&&m.Sounds!.Count<=l.MaxRecords&&m.Animations!.Count<=l.MaxRecords&&m.States!.Count<=l.MaxRecords&&m.Opaque!.Count<=l.MaxRecords,"Project record count exceeds policy.");
        // Authored projects may hold only TTS/balloon blocks that CharacterStudio wrote; never source provenance.
        if(m.IsAuthored)Require(m.Sounds!.All(s=>s!=null&&s.IsAuthored)&&m.Opaque!.All(o=>o!=null&&o.IsAuthored&&ProjectDocument.IsMetadataKind(o.Kind)),"Original-free authored projects cannot claim source sound/opaque provenance.");
        // ACS 1.5 imports: provenance lives in Legacy (decoded-stream offsets), never in the ACS 2.x SourceOffset fields.
        bool legacy=m.SourceFormat!=null;
        Require(m.SourceFormat is null or LegacyImport.SourceFormat&&(m.Legacy!=null)==legacy&&!(legacy&&m.IsAuthored),"Invalid source format or legacy provenance.");
        if(m.Legacy!=null)Legacy(m.Legacy,l);
        if(m.RegionPresets!=null)RegionPresets(m.RegionPresets,l);
        if(m.Diagnostics!=null)Diagnostics(m.Diagnostics);
        var ids=new HashSet<string>(StringComparer.Ordinal);var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total=0,indexTotal=0;
        foreach(var b in Blobs(m))
        {
            ct.ThrowIfCancellationRequested();Require(b!=null,"Null asset descriptor.");
            ProjectPaths.Relative(b!.Path);
            Require(paths.Add(b.Path)&&b.Path!=ProjectStore.ManifestName&&b.Path!="decompile-report.json","Duplicate/reserved asset path.");
            Require(b.Bytes>=0&&b.Bytes<=l.BlobBytes&&IsHash(b.Sha256),"Invalid asset size/hash.");
            total+=b.Bytes;Require(total<=l.TotalBlobBytes,"Aggregate binary budget exceeded.");
            Require(blobs.TryGetValue(b.Path,out var data)&&data.LongLength==b.Bytes&&ProjectStore.Hash(data)==b.Sha256,"Missing/changed asset: "+b.Path);
        }
        void Id(string? id) { Text(id);Require(!string.IsNullOrEmpty(id)&&ids.Add(id),"Missing/duplicate asset ID."); }
        foreach(var i in m.Images!)
        {
            Require(i!=null,"Null image.");Id(i!.Id);Require(i.Width>0&&i.Height>0&&i.Width<=l.MaxDimension&&i.Height<=l.MaxDimension,"Image dimensions exceed policy.");
            Require(i.Indices.Bytes==(long)((i.Width+3)&~3)*i.Height,"Index blob size does not match dimensions.");
            indexTotal+=i.Indices.Bytes;Require(indexTotal<=l.TotalIndexBytes,"Aggregate indexed output budget exceeded.");
            // Verify raw envelope independently, without forcing edited indices to equal old compressed pixels.
            var raw=blobs[i.Original.Path];var pixels=blobs[i.Indices.Path];int stride=(i.Width+3)&~3;
            if(i.Undecodable!=null)
            {
                // Damaged source blocks are kept byte-exact; only an all-transparent placeholder may stand in for their pixels.
                Require(!i.IsAuthored&&i.Undecodable.Length is >0 and <=1024,"Invalid undecodable image marker.");
                Require(pixels.AsSpan().IndexOfAnyExcept(meta.TransparentIndex)<0,"Undecodable image placeholder must stay transparent: "+i.Id);
                Require((ulong)i.SourceOffset+(ulong)i.Original.Bytes<=(ulong)m.SourceBytes,"Image source provenance outside source.");
                continue;
            }
            Require(raw.Length>=10,"Truncated original image block.");
            var (w,h,seed)=ProjectStore.ReadIndices(raw,l);Require(w==i.Width&&h==i.Height,"Original/image dimensions differ.");
            for(int y=0;y<i.Height;y++) for(int x=0;x<i.Width;x++)
                Require(pixels[y*stride+x]==meta.TransparentIndex||pixels[y*stride+x]<meta.Palette!.Length,"Pixel index outside palette.");
            if(i.IsAuthored)ProjectDocument.ValidateAuthoredImageSeed(i,raw,seed,meta);
            else
            {
                Require(!m.IsAuthored,"An authored root cannot claim an original source image.");
                if(legacy)Require(i.SourceOffset==0,"Imported ACS 1.5 images carry no file offset (provenance is in legacy origins).");
                else Require((ulong)i.SourceOffset+(ulong)i.Original.Bytes<=(ulong)m.SourceBytes,"Image source provenance outside source.");
            }
        }
        // Offset/checksum describe the imported source. Editable sound bytes can grow independently.
        foreach(var s in m.Sounds!)
        {
            Require(s!=null,"Null sound.");Id(s!.Id);
            // Authored sounds (Add sound) carry no provenance and hold a WAV of the import contract; source sounds keep their earlier rule.
            if(s.IsAuthored)Require(s.SourceOffset==0&&s.Checksum==0&&ProjectDocument.IsAuthoredSoundBlob(blobs[s.Original.Path]),"Authored sound is not a supported WAV without source provenance: "+s.Id);
            else Require(legacy?s.SourceOffset==0:s.SourceOffset<=m.SourceBytes,"Sound provenance offset outside source.");
        }
        foreach(var o in m.Opaque!)
        {
            Require(o!=null,"Null opaque block.");Id(o!.Id);Text(o.Kind);
            if(!o.IsAuthored)Require(!legacy&&(ulong)o.SourceOffset+(ulong)o.Data.Bytes<=(ulong)m.SourceBytes,"Opaque provenance outside source.");
            else
            {
                // Written by CharacterStudio: only TTS/balloon blocks, and they must be well formed (the editor never writes anything else).
                Require(ProjectDocument.IsMetadataKind(o.Kind)&&o.SourceOffset==0,"Only TTS and balloon blocks can be authored metadata.");
                var data=blobs[o.Data.Path];
                Require(o.Kind.StartsWith("tts",StringComparison.Ordinal)?CharacterMetadataCodec.TryReadTts(data,out _,out _):CharacterMetadataCodec.TryReadBalloon(data,out _,out _),"Authored metadata block is not well formed: "+o.Id);
            }
        }
        // A feature has at most one block: active or retained disabled. Other kinds keep their earlier rules.
        foreach(var (active,disabled) in new[]{(ProjectDocument.TtsKind,ProjectDocument.DisabledTtsKind),(ProjectDocument.BalloonKind,ProjectDocument.DisabledBalloonKind)})
            if(m.Opaque.Any(o=>o.Kind==disabled))Require(m.Opaque.Count(o=>o.Kind==disabled)==1&&!m.Opaque.Any(o=>o.Kind==active),"A disabled "+active+" block cannot coexist with another "+active+" block.");
        var imageIds=m.Images.Select(i=>i.Id).ToHashSet(StringComparer.Ordinal);var soundIds=m.Sounds.Select(i=>i.Id).ToHashSet(StringComparer.Ordinal);
        int frames=0,layers=0;
        foreach(var a in m.Animations!)
        {
            ct.ThrowIfCancellationRequested();Require(a!=null,"Null animation.");Text(a!.Name);Text(a.StoredName);Text(a.ReturnName);
            Require(a.Frames!=null&&a.Frames.Count<=ushort.MaxValue&&a.Tail!=null&&a.Tail.Length<=l.BlobBytes,"Invalid animation frames/tail.");
            frames=checked(frames+a.Frames!.Count);Require(frames<=l.MaxRecords,"Total frame budget exceeded.");
            foreach(var f in a.Frames)
            {
                Require(f!=null&&f.Layers!=null&&f.Branches!=null&&f.MouthRecords!=null,"Missing frame data.");
                Require(f!.Layers!.Count<=ushort.MaxValue&&f.Branches!.Length<=255&&f.MouthRecords!.Length%14==0&&f.MouthRecords.Length/14<=255,"Invalid source frame counts.");
                layers=checked(layers+f.Layers.Count);Require(layers<=l.MaxLayers,"Total layer budget exceeded.");
                foreach(var layer in f.Layers) Require(layer!=null&&imageIds.Contains(layer.ImageId),"Missing layer image ID.");
                Require(f.SoundSentinel<0&&(f.SoundId==null||soundIds.Contains(f.SoundId)),"Invalid sound ID/sentinel.");
                Require(f.SoundId==null||f.SoundSentinel==-1,"A sound reference cannot also carry a negative sentinel other than the inactive -1 placeholder.");
                if(f.SoundId!=null) Require(m.Sounds.FindIndex(s=>s.Id==f.SoundId)<=short.MaxValue,"Sound index cannot be represented in ACS frame.");
                foreach(var mouth in MouthOverlayRecords.Read(f.MouthRecords!)) Require(mouth.Image<m.Images.Count,"Missing mouth image index.");
            }
        }
        var states=new HashSet<string>(StringComparer.Ordinal);
        foreach(var s in m.States!) { Require(s!=null,"Null state.");Text(s!.Name);Require(states.Add(s.Name)&&s.Animations!=null&&s.Animations.Count<=ushort.MaxValue,"Duplicate/invalid state.");foreach(string n in s.Animations!) Text(n); }
    }
    internal static bool IsHash(string? h)=>h is {Length:64}&&h.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    internal static string[] Warnings(CharacterProject m)
    {
        var w=new SortedSet<string>(StringComparer.Ordinal) { "Image region/mask bytes are kept verbatim and not applied (Double Agent ignores them too); optional metadata meanings are unverified.",
            "ACS compilation supports the documented subset; source layout/checksums remain provenance. ACD recovery is unavailable.",
            "Sound bytes are preserved without codec validation or repair; preview plays PCM, decodes Microsoft/IMA ADPCM, A-law, µ-law and IEEE float, and hands MPEG Layer-3 to the platform decoder; other codecs are kept but not played." };
        int Resolve(string name)=>m.Animations.Count(a=>a.Name.Equals(name,StringComparison.OrdinalIgnoreCase));
        foreach(var s in m.States) foreach(string name in s.Animations) if(Resolve(name)!=1) w.Add($"State '{s.Name}' unresolved/ambiguous animation '{name}'; preserved.");
        foreach(var a in m.Animations)
        {
            if(a.Tail.Length>0)w.Add($"Animation '{a.Name}' opaque tail retained; request execution unsupported.");
            if(a.ReturnType>2||(a.ReturnType==0&&Resolve(a.ReturnName)!=1))w.Add($"Animation '{a.Name}' unsupported/unresolved return; preserved.");
            for(int i=0;i<a.Frames.Count;i++)
            {
                var f=a.Frames[i];
                if(f.ExitFrame>=a.Frames.Count||f.ExitFrame< -2||f.Branches.Any(b=>(b&65535)>=a.Frames.Count||(b>>16)>100)||f.Branches.Sum(b=>(long)(b>>16))>100)
                    w.Add($"Animation '{a.Name}' frame {i} has exit values below -2, out-of-range targets or branch weights above 100 %; retained (they end paths or continue sequentially).");
                if(f.SoundSentinel< -1)w.Add($"Negative sound sentinel {f.SoundSentinel} retained.");
            }
        }
        return w.ToArray();
    }
    /// <summary>ACS 1.5 provenance: bounded counts and strings, known kinds, origins and unknown values inside a listed stream's decoded
    /// size. Origins may name assets that later edits removed (provenance of the import, kept).</summary>
    internal static void Legacy(ProjectLegacySource g,ProjectLimits l)
    {
        static void Short(string? s,int max=256)=>Require(s!=null&&s.Length<=max,"Missing or too long legacy provenance text.");
        Short(g.Version,16);Short(g.RootClsid,64);Short(g.BalloonTail,16);
        Require(g.Version is "1.30" or "1.31"&&g.ContainerVersion is 3 or 4&&g.HeaderDecodedBytes>=0,"Unsupported legacy version or container.");
        Require(g.Streams!=null&&g.Origins!=null&&g.UnknownValues!=null&&g.Conventions!=null&&g.Findings!=null,"Missing legacy provenance collections.");
        Require(g.Streams!.Count<=ushort.MaxValue&&g.Origins!.Count<=2*l.MaxRecords&&g.UnknownValues!.Count<=2*l.MaxRecords&&g.Conventions!.Count<=256&&g.Findings!.Count<=l.MaxRecords,"Legacy provenance exceeds policy.");
        var streams=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        foreach(var s in g.Streams!)
        {
            Require(s!=null,"Null legacy stream.");Short(s!.Name,64);Short(s.Animation,65536);Short(s.Error,4096);
            Require(s.Status is "imported" or "omitted"&&(s.Status=="omitted")==(s.Error.Length>0)&&s.StreamBytes>=0&&s.DecodedBytes>=0&&streams.TryAdd(s.Name,s.DecodedBytes),"Invalid legacy stream record.");
        }
        foreach(var o in g.Origins!){Require(o!=null,"Null legacy origin.");Short(o!.AssetId,64);Require(o.Kind is "frame-image" or "mouth-image" or "sound"&&streams.TryGetValue(o.Stream??"",out int size)&&o.DecodedOffset>=0&&o.DecodedOffset<size,"Invalid legacy origin.");}
        foreach(var v in g.UnknownValues!){Require(v!=null,"Null legacy value.");Short(v!.Field,64);Require(streams.TryGetValue(v.Stream??"",out int size)&&v.DecodedOffset>=0&&v.DecodedOffset<size,"Invalid legacy value.");}
        foreach(string c in g.Conventions!)Short(c,4096);
        foreach(string f in g.Findings!)Short(f,4096);
    }
    /// <summary>Largest number of region presets and of mask runs per preset (bounded editor metadata).</summary>
    public const int MaxRegionPresets=256,MaxRegionRuns=1<<20;
    /// <summary>Editor-only region presets: bounded counts, unique IDs, a nonempty name, a canvas size within policy, and exactly one of
    /// a rectangle inside that canvas or mask runs covering exactly that canvas. A preset of another canvas size is valid and preserved.</summary>
    internal static void RegionPresets(List<ProjectRegionPreset> presets,ProjectLimits l)
    {
        Require(presets.Count<=MaxRegionPresets,"Too many region presets.");var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(var p in presets)
        {
            Require(p!=null,"Null region preset.");Text(p!.Id);Text(p.Name);if(p.Description!=null)Require(p.Description.Length<=4096,"Region preset description is too long.");
            Require(p.Id.Length is >0 and <=64&&ids.Add(p.Id),"Missing or duplicate region preset ID.");
            Require(p.Name.Trim().Length is >0 and <=80,"Region preset names must be 1–80 characters.");
            Require(p.CanvasWidth>0&&p.CanvasHeight>0&&p.CanvasWidth<=l.MaxDimension&&p.CanvasHeight<=l.MaxDimension,"Region preset canvas size exceeds policy.");
            Require((p.Rectangle==null)!=(p.Runs==null),"A region preset needs either a rectangle or mask runs.");
            if(p.Rectangle is {} r)Require(r.Length==4&&r[0]>=0&&r[1]>=0&&r[2]>0&&r[3]>0&&(long)r[0]+r[2]<=p.CanvasWidth&&(long)r[1]+r[3]<=p.CanvasHeight,"Region preset rectangle is outside its canvas.");
            if(p.Runs is {} runs)
            {
                Require(runs.Length is >0 and <=MaxRegionRuns,"Region preset mask has too many runs.");long total=0;
                foreach(int run in runs){Require(run>=0,"Negative region preset run.");total+=run;}
                Require(total==(long)p.CanvasWidth*p.CanvasHeight,"Region preset mask does not cover its canvas.");
            }
        }
    }
    public const int MaxDiagnosticProfiles=64,MaxDiagnosticExpectations=512,MaxDiagnosticSuppressions=4096;
    /// <summary>Editor-only diagnostic configuration: bounded counts, known rule IDs, modes and policies, finite thresholds and short strings.
    /// References to regions, animations or frames that no longer exist are kept (they are reported by the diagnostics, not refused here).</summary>
#pragma warning disable CS8602 // members are checked with Require before use (deserialized data may hold nulls)
    internal static void Diagnostics(ProjectDiagnosticSettings d)
    {
        Require(d.Version==1,"Unsupported diagnostic settings version.");Require(d.Profiles!=null&&d.Suppressions!=null,"Missing diagnostic collections.");
        Require(d.Profiles!.Count<=MaxDiagnosticProfiles&&d.Suppressions!.Count<=MaxDiagnosticSuppressions,"Too many diagnostic profiles or suppressions.");
        static void Short(string? s,bool required=false){Require(required?!string.IsNullOrWhiteSpace(s)&&s.Length<=128:s==null||s.Length<=128,"Missing or too long diagnostic text.");}
        static void Rule(string? id)=>Require(id!=null&&DiagnosticCatalog.Rules.Any(r=>r.Id==id),"Unknown diagnostic rule: "+id);
        static void Reference(FrameReferenceData? f){if(f==null)return;Require(DiagnosticCatalog.ReferencePolicies.Contains(f.Policy),"Unknown reference policy.");Short(f.Animation);Short(f.Fingerprint);Require(f.Frame is >=0 and <=65535,"Invalid reference frame.");}
        if(d.ActiveProfileId!=null)Short(d.ActiveProfileId);
        var ids=new HashSet<string>(StringComparer.Ordinal);
        foreach(var p in d.Profiles)
        {
            Require(p!=null&&p.Rules!=null&&p.Regions!=null&&p.Sequences!=null,"Incomplete diagnostic profile.");Short(p!.Id,true);Short(p.Name,true);Short(p.BasedOn);
            Require(ids.Add(p.Id)&&!DiagnosticCatalog.IsBuiltIn(p.Id),"Duplicate or reserved diagnostic profile ID.");
            Require(p.Rules.Count<=DiagnosticCatalog.Rules.Count&&p.Regions.Count<=MaxDiagnosticExpectations&&p.Sequences.Count<=MaxDiagnosticExpectations,"Too many diagnostic profile entries.");
            foreach(var r in p.Rules){Require(r!=null,"Null rule setting.");Rule(r!.RuleId);Short(r.RegionId);if(r.Settings!=null){Require(r.Settings.Count<=32,"Too many rule settings.");foreach(var (k,v) in r.Settings){Short(k,true);Require(double.IsFinite(v)&&Math.Abs(v)<=1e7,"Invalid rule threshold.");}}}
            foreach(var e in p.Regions){Require(e!=null,"Null region expectation.");Short(e!.RegionId,true);Require(DiagnosticCatalog.RegionModes.Contains(e.Mode),"Unknown region mode.");Reference(e.Reference);
                Require(e.Animations==null||e.Animations.Count<=4096&&e.Animations.All(a=>a!=null&&a.Length<=128),"Invalid region expectation animations.");Require(e.Tolerance is >=0 and <=255&&e.MaxChangedPixels is >=0 and <=4194304,"Invalid region thresholds.");}
            foreach(var s in p.Sequences){Require(s!=null,"Null sequence expectation.");Require(DiagnosticCatalog.SequenceKinds.Contains(s!.Kind),"Unknown sequence kind.");Short(s.Animation,true);Short(s.RegionId);Reference(s.Target);
                Require(s.FromFrame>=-1&&s.ToFrame>=-1&&s.Tolerance is >=0 and <=255&&s.MaxChangedPixels is >=0 and <=4194304,"Invalid sequence thresholds.");}
        }
        foreach(var s in d.Suppressions){Require(s!=null,"Null suppression.");Rule(s!.RuleId);Short(s.Animation);Short(s.RegionId);Require(s.FindingKey==null||s.FindingKey.Length<=512,"Suppression key too long.");Short(s.Fingerprint);Require(s.Note==null||s.Note.Length<=1024,"Suppression note too long.");}
    }
#pragma warning restore CS8602
    internal static void CheckJson(JsonElement e)
    {
        if(e.ValueKind==JsonValueKind.Object)
        {
            var names=new HashSet<string>(StringComparer.Ordinal);
            foreach(var p in e.EnumerateObject()) { Require(names.Add(p.Name),"Duplicate JSON member: "+p.Name);Require(p.Value.ValueKind!=JsonValueKind.Null||p.Name=="soundId","Null project field: "+p.Name);CheckJson(p.Value); }
        }
        else if(e.ValueKind==JsonValueKind.Array) foreach(var child in e.EnumerateArray()) { Require(child.ValueKind!=JsonValueKind.Null,"Null array member.");CheckJson(child); }
    }
}
