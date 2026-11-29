using System.Security.Cryptography;
using System.Text.Json;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Conformance;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

var json = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
// ACS 1.5 (phase L6): compound files are recognized by their signature; ACS 2.x keeps its reader, outputs and errors unchanged.
static bool IsLegacy(string path) { Span<byte> head = stackalloc byte[8]; using var s = File.OpenRead(path); return s.ReadAtLeast(head, 8, throwOnEndOfStream: false) == 8 && CompoundFile.HasSignature(head); }
static IAcsDocument OpenDocument(string path) => IsLegacy(path) ? Acs15Document.Open(path) : AcsDocument.Open(path);
try
{
    if(args.Length>=2&&args[0]=="verify-compiled")
    {
        string Option(string key){int at=Array.IndexOf(args,key);return at>=0&&at+1<args.Length?args[at+1]:throw new ArgumentException("Missing "+key);}
        var expected=ProjectDocument.Open(args[1]);var check=CompilationComparison.Compare(expected,Option("--acs"));
        var reloaded=args.Contains("--reloaded-project")?CompilationComparison.CompareProjects(expected,ProjectDocument.Open(Option("--reloaded-project"))):null;
        Console.WriteLine(JsonSerializer.Serialize(new{acs=check,reloadedProject=reloaded},json));return check.Equal&&(reloaded?.Equal??true)?0:2;
    }
    if(args.Length>=2&&args[0]=="compile-project")
    {
        int at=Array.IndexOf(args,"--out");if(at<0||at+1>=args.Length)throw new ArgumentException("compile-project requires --out <new-file.acs>.");
        using var cancel=new CancellationTokenSource();Console.CancelKeyPress+=(_,e)=>{e.Cancel=true;cancel.Cancel();};
        var project=ProjectDocument.Open(args[1],cancellation:cancel.Token);var result=AcsCompiler.Compile(project,args[at+1],cancel.Token);
        Console.WriteLine(JsonSerializer.Serialize(result,json));return 0;
    }
    if(args.Length>=2&&args[0]=="export-acd")
    {
        // Phase 6C: a project directory is exported directly; an ACS file is decompiled into a temporary project first (deleted afterwards).
        int at=Array.IndexOf(args,"--out");if(at<0||at+1>=args.Length)throw new ArgumentException("export-acd requires --out <new-directory>.");
        int nameAt=Array.IndexOf(args,"--name");string? name=nameAt>=0&&nameAt+1<args.Length?args[nameAt+1]:null;
        using var cancel=new CancellationTokenSource();Console.CancelKeyPress+=(_,e)=>{e.Cancel=true;cancel.Cancel();};
        string input=Path.GetFullPath(args[1]);string? temporary=null;
        // Fail before a (possibly long) decompilation; AcdExporter.Export repeats every destination check.
        string destination=Path.GetFullPath(args[at+1]);if(File.Exists(destination)||Directory.Exists(destination))throw new IOException("ACD export destination must not exist; existing files and directories are never replaced.");
        if(ProtectedLocations.Contains(destination))throw new ArgumentException("Exports cannot be written into read-only reference or corpus directories.");
        try
        {
            string projectDirectory=input;
            if(!Directory.Exists(input))
            {
                if(!File.Exists(input))throw new ArgumentException("export-acd expects a project directory or an .acs file: "+args[1]);
                temporary=Path.Combine(Path.GetTempPath(),"agentstudio-acd-source-"+Guid.NewGuid().ToString("N"));
                if(IsLegacy(input)){var report=LegacyImport.Inspect(input,cancel.Token);if(report.IsPartial&&!args.Contains("--allow-partial"))throw new ArgumentException($"{report.Unavailable.Count} damaged ACS 1.5 animation(s) would be omitted; rerun with --allow-partial. Nothing was written.");LegacyImport.Decompile(input,temporary,new(AllowPartial:report.IsPartial),cancel.Token);}
                else ProjectStore.Decompile(input,temporary,cancel.Token);
                projectDirectory=temporary;
            }
            var project=ProjectDocument.Open(projectDirectory,cancellation:cancel.Token);
            var result=AcdExporter.Export(project,args[at+1],new(name),temporary==null?projectDirectory:null,cancel.Token);
            Console.WriteLine(JsonSerializer.Serialize(new{source=input,result},json));return 0;
        }
        finally{if(temporary!=null&&Directory.Exists(temporary))Directory.Delete(temporary,true);}
    }
    if(args.Length>=2&&args[0]=="project-inspect")
    {
        var p=ProjectDocument.Open(args[1]);Console.WriteLine(JsonSerializer.Serialize(new {p.Model.SchemaVersion,p.Model.SourceSha256,
            images=p.Model.Images.Count,sounds=p.Model.Sounds.Count,animations=p.Model.Animations.Select(a=>a.Name),warnings=p.Warnings},json));return 0;
    }
    if(args.Length>=2&&args[0]=="project-export-sprite-sheet")
    {
        string Option(string key){int at=Array.IndexOf(args,key);return at>=0&&at+1<args.Length?args[at+1]:throw new ArgumentException("Missing "+key);}
        var p=ProjectDocument.Open(args[1]);string name=Option("--animation");int a=p.Model.Animations.FindIndex(x=>x.Name==name);
        if(a<0)throw new ArgumentException("Unknown project animation: "+name);
        var decoded=p.DecodeAnimation(a);var bitmap=SpriteSheet.Create(decoded.Frames,6);PngExport.Write(Option("--out"),bitmap);
        Console.WriteLine($"Exported {decoded.Frames.Count} project frames without ACS access.");return 0;
    }
    if(args.Length>=2&&args[0]=="verify-project")
    {
        int at=Array.IndexOf(args,"--project");if(at<0||at+1>=args.Length)throw new ArgumentException("verify-project requires --project <directory>.");
        var result=ProjectComparison.Compare(args[1],args[at+1]);Console.WriteLine(JsonSerializer.Serialize(result,json));return result.Equal?0:2;
    }
    if(args.Length>=2&&args[0]=="decompile")
    {
        int at=Array.IndexOf(args,"--out");if(at<0||at+1>=args.Length)throw new ArgumentException("decompile requires --out <new-directory>.");
        using var cancel=new CancellationTokenSource();Console.CancelKeyPress+=(_,e)=>{e.Cancel=true;cancel.Cancel();};
        if(IsLegacy(args[1]))
        {
            // Partial ACS 1.5 characters are imported only with --allow-partial; without it the machine-readable report is printed and exit code 3 is returned.
            var report=LegacyImport.Inspect(args[1],cancel.Token);
            if(report.IsPartial&&!args.Contains("--allow-partial")){Console.WriteLine(JsonSerializer.Serialize(new{error="legacy-partial",message=$"{report.Unavailable.Count} damaged animation(s) would be omitted; rerun with --allow-partial to import the intact animations. Nothing was written.",report},json));return 3;}
            var (legacyModel,legacyReport)=LegacyImport.Decompile(args[1],args[at+1],new(AllowPartial:report.IsPartial),cancel.Token);
            Console.WriteLine(JsonSerializer.Serialize(new { project=Path.GetFullPath(args[at+1]),legacyModel.SourceSha256,legacyModel.SourceFormat,images=legacyModel.Images.Count,sounds=legacyModel.Sounds.Count,animations=legacyModel.Animations.Count,report=legacyReport },json));return 0;
        }
        var model=ProjectStore.Decompile(args[1],args[at+1],cancel.Token);
        Console.WriteLine(JsonSerializer.Serialize(new { project=Path.GetFullPath(args[at+1]),model.SourceSha256,images=model.Images.Count,sounds=model.Sounds.Count,animations=model.Animations.Count },json));return 0;
    }
    if(args.Length>=2&&args[0]=="export-mouth")
    {
        string Option(string key){int at=Array.IndexOf(args,key);return at>=0&&at+1<args.Length?args[at+1]:throw new ArgumentException("Missing "+key);}
        var doc=OpenDocument(args[1]);string name=Option("--animation");int a=Array.FindIndex(doc.Character.Animations,x=>x.Name==name);
        if(a<0)throw new ArgumentException("Unknown animation: "+name);
        int f=int.Parse(Option("--frame"),System.Globalization.CultureInfo.InvariantCulture);
        if(!Enum.TryParse<MouthShape>(Option("--shape"),out var shape)||!Enum.IsDefined(shape))throw new ArgumentException("Unknown ACS mouth shape.");
        string output=PngExport.ValidateDestination(Option("--out"),args[1]);var result=doc.DecodeMouthFrame(a,f,shape);
        PngExport.Write(output,result.Bitmap,original:args[1]);Console.WriteLine(JsonSerializer.Serialize(new{animation=name,frame=f,shape=shape.ToString(),output,warnings=result.Warnings},json));return 0;
    }
    // Phase 11 (DI-CLI-TRACE): the trace commands run the real runtime (CharacterAgent on a manual clock) through the conformance
    // script engine and print its canonical trace; the CLI keeps no scheduler loop of its own.
    if (args.Length >= 2 && args[0] == "conformance")
    {
        // characterstudio conformance <fixture-directory> [--filter <text>] [--out <result.json>] [--full]
        string root = Path.GetFullPath(args[1]);
        if (!File.Exists(Path.Combine(root, ConformanceManifest.FileName))) throw new ArgumentException("conformance expects a fixture directory with manifest.json: " + args[1]);
        int filterAt = Array.IndexOf(args, "--filter"), outAt = Array.IndexOf(args, "--out");
        string? filter = filterAt >= 0 && filterAt + 1 < args.Length ? args[filterAt + 1] : null;
        var suite = ConformanceRunner.RunSuite(file => File.ReadAllBytes(Path.Combine(root, file.Replace('/', Path.DirectorySeparatorChar))),
            filter == null ? null : id => id.Contains(filter, StringComparison.OrdinalIgnoreCase));
        string report = suite.ToJson(args.Contains("--full"));
        if (outAt >= 0 && outAt + 1 < args.Length) File.WriteAllText(Path.GetFullPath(args[outAt + 1]), report, new System.Text.UTF8Encoding(false)); else Console.Write(report);
        foreach (var failed in suite.Fixtures.Where(f => !f.Pass)) Console.Error.WriteLine($"FAIL {failed.Id}: {failed.Difference}");
        Console.Error.WriteLine($"conformance: {suite.Passed}/{suite.Fixtures.Count} passed ({string.Join(", ", suite.ByGroup.OrderBy(g => int.Parse(g.Key[1..])).Select(g => $"{g.Key} {g.Value.Passed}/{g.Value.Total}"))}); suite {suite.SuiteSha256}; {suite.Platform}");
        return suite.Failed == 0 && suite.Fixtures.Count > 0 ? 0 : 2;
    }
    if (args.Length >= 2 && args[0] is "trace-requests" or "trace-animation" or "trace-script")
    {
        string Option(string key) { int at = Array.IndexOf(args, key); return at >= 0 && at + 1 < args.Length ? args[at + 1] : throw new ArgumentException("Missing " + key); }
        int Number(string key, int fallback, int max)
        {
            if (!args.Contains(key)) return fallback;
            int value = int.Parse(Option(key), System.Globalization.CultureInfo.InvariantCulture);
            return value >= 0 && value <= max ? value : throw new ArgumentException($"{key} must be 0..{max}.");
        }
        byte[] bytes = File.ReadAllBytes(args[1]);
        long seed = args.Contains("--seed") ? long.Parse(Option("--seed"), System.Globalization.CultureInfo.InvariantCulture) : 0;
        static SortedDictionary<string, object?> Step(string op, params (string Key, object? Value)[] more) { var step = Canonical.Obj(more); step["op"] = op; return step; }
        var steps = new List<object?>(); string scope;
        if (args[0] == "trace-script")
        {
            // A JSON list of script steps (docs/conformance/CanonicalTraceFormat.md §5.1), run against one agent "a" of this character.
            if (Canonical.Parse(File.ReadAllBytes(Option("--script"))) is not IEnumerable<object?> list) throw new ArgumentException("--script expects a JSON list of steps.");
            steps.AddRange(list); scope = "script on one agent";
        }
        else if (args[0] == "trace-requests")
        {
            string[] selected = Option("--animations").Split(',', StringSplitOptions.RemoveEmptyEntries);
            if (selected.Length is < 1 or > 32) throw new ArgumentException("Select 1..32 animation names.");
            int interruptMs = args.Contains("--interrupt-ms") ? Number("--interrupt-ms", 0, 30_000) : -1;
            foreach (string name in selected) steps.Add(Step("play", ("animation", name)));
            if (interruptMs >= 0) { steps.Add(Step("run", ("ms", (long)interruptMs), ("step", 10L))); steps.Add(Step("play", ("animation", Option("--interrupt-animation")), ("interrupt", true))); }
            steps.Add(Step("runUntilIdle", ("step", 10L), ("maxMs", 30_000L))); steps.Add(Step("stopAll", ("kinds", "all"))); steps.Add(Step("advance", ("ms", 0L)));
            scope = "FIFO Play requests" + (interruptMs >= 0 ? $", interrupting Play at {interruptMs} ms" : "") + "; bounded at 30 s (requests still running then are stopped)";
        }
        else
        {
            // One animation; --exit-ms stops it (default 1000 ms); the exit path of a stopped request plays inside the next request that
            // plays an animation (RuntimeBehaviorSpecification.md §3), so --then <animation> shows it.
            int exitMs = Number("--exit-ms", 1000, 30_000);
            steps.Add(Step("play", ("animation", Option("--animation"))));
            steps.Add(Step("run", ("ms", (long)exitMs), ("step", 10L))); steps.Add(Step("cancel", ("request", 1L)));
            if (args.Contains("--then")) steps.Add(Step("play", ("animation", Option("--then"))));
            steps.Add(Step("runUntilIdle", ("step", 10L), ("maxMs", 30_000L))); steps.Add(Step("stopAll", ("kinds", "all"))); steps.Add(Step("advance", ("ms", 0L)));
            scope = $"one Play request, stopped at {exitMs} ms when still running" + (args.Contains("--then") ? ", then a second Play request (it plays the exit path first)" : "; a pending exit path plays inside the next animation request (--then)");
        }
        var input = Canonical.Obj(("agents", Canonical.List(Canonical.Obj(("id", "a"), ("character", "file"), ("seed", seed), ("visible", true)))), ("steps", steps));
        object? trace = ConformanceRunner.Execute("script", input, _ => bytes);
        var source = CharacterFile.Open(bytes, Path.GetFileName(args[1]));
        Console.Write(Canonical.Pretty(Canonical.Obj(("command", args[0]), ("format", ConformanceFixture.Format), ("scope", scope + "; CharacterRuntime request playback on a manual clock, canonical trace (times in microseconds)"),
            ("seed", seed), ("animations", source.Character.Animations.Select((a, index) => (object?)Canonical.Obj(("index", index), ("name", a.Name))).ToList()),
            ("unavailable", Canonical.ListOf(source.UnavailableAnimations.Keys.Order(StringComparer.Ordinal))), ("steps", steps), ("trace", trace), ("traceSha256", Canonical.Hash(trace)))));
        if (trace is not IReadOnlyDictionary<string, object?> result || result.ContainsKey("error")) return 2;
        var requests = ((IEnumerable<object?>)result["requests"]!).Cast<IReadOnlyDictionary<string, object?>>().ToArray();
        // trace-requests: 0 when every request completed (as before); trace-animation and trace-script: 0 unless a request failed.
        return args[0] == "trace-requests" ? requests.All(r => (string)r["status"]! == "completed") ? 0 : 2 : requests.Any(r => (string)r["status"]! == "failed") ? 2 : 0;
    }
    if (args.Length >= 2 && args[0] == "export-sprite-sheet")
    {
        string Option(string key) { int at = Array.IndexOf(args, key); return at >= 0 && at + 1 < args.Length ? args[at + 1] : throw new ArgumentException("Missing " + key); }
        string output = PngExport.ValidateDestination(Option("--out"), args[1]), name = Option("--animation");
        int columns = args.Contains("--columns") ? int.Parse(Option("--columns"), System.Globalization.CultureInfo.InvariantCulture) : 6;
        var doc = OpenDocument(args[1]); int index = Array.FindIndex(doc.Character.Animations, a => a.Name == name);
        if (index < 0) throw new ArgumentException("Unknown animation: " + name);
        var animation = doc.DecodeAnimation(index); var sheet = SpriteSheet.Create(animation.Frames, columns);
        PngExport.Write(output, sheet, original: args[1]);
        Console.WriteLine($"Exported {animation.Frames.Count} frames of {name}: {sheet.Width}x{sheet.Height}; {output}"); return 0;
    }
    if (args.Length >= 2 && args[0] == "export-frames")
    {
        string Option(string name) { int i=Array.IndexOf(args,name); return i>=0 && i+1<args.Length?args[i+1]:throw new ArgumentException("Missing "+name); }
        string output=Path.GetFullPath(Option("--out")), name=Option("--animation");
        // Every protected root (configured corpus, AGENTSTUDIO_PROTECTED_ROOTS, workspace defaults), not only the corpus.
        if(ProtectedLocations.Contains(output)) throw new ArgumentException("Exports must be outside Libraries.");
        string HashFile() { using var stream=File.OpenRead(args[1]); return Convert.ToHexString(SHA256.HashData(stream)); }
        string before=HashFile(); var document=OpenDocument(args[1]);
        int index=Array.FindIndex(document.Character.Animations,a=>a.Name.Equals(name,StringComparison.Ordinal));
        if(index<0) throw new ArgumentException("Unknown animation: "+name);
        var animation=document.DecodeAnimation(index); Directory.CreateDirectory(output); var rows=new List<object>();
        for(int i=0;i<animation.Frames.Count;i++)
        {
            var bitmap=animation.Frames[i]; byte[] pixels=bitmap.ToArray(); int opaque=0,minX=bitmap.Width,minY=bitmap.Height,maxX=-1,maxY=-1;
            for(int y=0;y<bitmap.Height;y++) for(int x=0;x<bitmap.Width;x++) if(pixels[(y*bitmap.Width+x)*4+3]!=0) {opaque++;minX=Math.Min(minX,x);minY=Math.Min(minY,y);maxX=Math.Max(maxX,x);maxY=Math.Max(maxY,y);}
            string filename=$"frame-{i:D4}.png"; using(var stream=File.Create(Path.Combine(output,filename))) PngWriter.Write(stream,bitmap);
            rows.Add(new {index=i,filename,durationMs=animation.DurationsMs[i],width=bitmap.Width,height=bitmap.Height,sha256=Convert.ToHexString(SHA256.HashData(pixels)),opaque,bounds=new[]{minX,minY,maxX,maxY}});
        }
        int count=Math.Min(12,animation.Frames.Count), columns=Math.Min(4,count);
        if(count>0)
        {
            var samples=Enumerable.Range(0,count).Select(i=>animation.Frames[(int)((long)i*(animation.Frames.Count-1)/Math.Max(1,count-1))]).ToArray();
            var sheet=SpriteSheet.Create(samples,columns,new(MaxBytes:16*1024*1024));
            using var stream=File.Create(Path.Combine(output,"contact-sheet.png")); PngWriter.Write(stream,sheet);
        }
        string after=HashFile();
        File.WriteAllText(Path.Combine(output,"frames.json"),JsonSerializer.Serialize(new{schemaVersion=1,source=document.Source,sourceSha256Before=before,sourceSha256After=after,sourceUnchanged=before==after,animation=animation.Name,scope="color-key sequential preview; auxiliary regions not applied; no branches/returns/audio/mouth",warnings=animation.Warnings,frames=rows},json));
        Console.WriteLine($"Exported {rows.Count} frames of {name}; source unchanged={before==after}; {output}"); return before==after?0:2;
    }
    if (args.Length == 2 && args[0] == "mouth-anchors")
    {
        // Phase 5G: read-only mouth anchor inspection of an ACS file or an editable project (nothing is written).
        bool project = Directory.Exists(args[1]);
        Character character; IFrameCanvasSource renderer; Func<uint, (int, int)?> size;
        if (project) { var p = ProjectDocument.Open(args[1]); character = p.ToPlaybackCharacter(); renderer = new ProjectCanvasRenderer(p); size = i => i < p.Model.Images.Count ? (p.Model.Images[(int)i].Width, p.Model.Images[(int)i].Height) : null; }
        else
        {
            if (IsLegacy(args[1])) throw new ArgumentException("ACS 1.5 files store no mouth anchors; decompile the file and inspect the project (its synthesized records use 0,0).");
            var d = AcsDocument.Open(args[1]); character = d.Character; renderer = new AcsCanvasRenderer(d);
            size = i => { try { var x = d.DecodeIndexedImage(i); return (x.Width, x.Height); } catch (AcsFormatException) { return null; } };
        }
        var targets = character.Animations.SelectMany((a, i) => Enumerable.Range(0, a.Frames.Length).Where(f => a.Frames[f].MouthOverlayBytes.Length > 0).Select(f => (i, f)));
        var frames = MouthAnchorDiagnostics.Measure(character, targets, size, (a, f, s) => MouthAnchorDiagnostics.OpaqueBounds(renderer, a, f, s));
        var stored = frames.Where(m => !m.Zero).ToArray();
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            scope = "stored mouth anchor words vs the geometric center of the union of the overlays' opaque pixels (estimate, not the correct anchor; meaning unverified, U-04); read-only",
            frames = frames.Count, zero = frames.Count(m => m.Zero), stored = stored.Length, consistentAcrossShapes = stored.Count(m => m.Consistent), inside = stored.Count(m => m.Inside),
            within1px = stored.Count(m => Math.Abs(m.DeltaX) <= 1 && Math.Abs(m.DeltaY) <= 1), within3px = stored.Count(m => Math.Abs(m.DeltaX) <= 3 && Math.Abs(m.DeltaY) <= 3),
            maxAbsDelta = stored.Length == 0 ? 0 : stored.Max(m => Math.Max(Math.Abs(m.DeltaX), Math.Abs(m.DeltaY))),
            measurements = frames.Select(m => new { m.AnimationName, m.Frame, stored = new[] { m.Stored.X, m.Stored.Y }, center = new[] { m.CenterX, m.CenterY }, rectangle = m.MouthRectangle, imageRectangle = m.ImageRectangle, m.Consistent, m.Zero, m.Inside, m.DeltaX, m.DeltaY, shapes = m.Records.Count }),
        }, json));
        return 0;
    }
    if (args.Length == 2 && args[0] == "inspect")
    {
        if (IsLegacy(args[1]))
        {
            // ACS 1.5: the converted inspection model plus the raw legacy facts and the loading report (unavailable animations, findings, conventions).
            var legacy = Acs15Document.Open(args[1]); var h = legacy.Header;
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                format = "acs15", version = h.Version.ToString(),
                container = new { legacy.File.Container.MajorVersion, legacy.File.Container.SectorSize, rootClsid = legacy.File.Container.RootClsid, streams = legacy.File.Container.Streams.Select(s => new { s.Name, s.Length }) },
                header = new
                {
                    h.Id, h.Name, h.Description, h.ExtraDescription, h.Width, h.Height, h.TransparentIndex, h.Style, h.Tts,
                    balloon = h.Balloon == null ? null : new { h.Balloon.Lines, h.Balloon.CharactersPerLine, h.Balloon.Foreground, h.Balloon.Background, h.Balloon.Border, h.Balloon.FontName, h.Balloon.FontHeight, h.Balloon.FontWeight, tail = Convert.ToHexString(h.Balloon.Tail) },
                    paletteCount = h.Palette.Length, animations = h.Animations.Select(a => new { a.Name, a.StreamName, a.ReturnName, a.Checksum }), states = h.States,
                },
                isPartial = legacy.IsPartial, unavailable = legacy.Unavailable, findings = legacy.Findings, conventions = legacy.Conventions,
                character = legacy.Character,
            }, json));
            return 0;
        }
        Console.WriteLine(JsonSerializer.Serialize(AcsReader.ReadFile(args[1]), json)); return 0;
    }
    if (args.Length >= 2 && args[0] == "scan")
    {
        bool recursive = args.Contains("--recursive"); int outputIndex = Array.IndexOf(args, "--json");
        if (outputIndex < 0 || outputIndex + 1 >= args.Length) throw new ArgumentException("scan requires --json <path>.");
        string root = Path.GetFullPath(args[1]), output = Path.GetFullPath(args[outputIndex + 1]);
        // The scanned folder and every configured protected root (no assumption about where the CLI binary is built or installed).
        if (ProtectedLocations.Contains(output, ProtectedLocations.Roots.Append(root)))
            throw new ArgumentException("Report must be outside the scanned/protected corpus.");
        var rows = new List<object>(); int passed = 0, failed = 0, unsupported = 0;
        foreach (string path in Directory.EnumerateFiles(root, "*", recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
                     .Where(p => Path.GetExtension(p).Equals(".acs", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
        {
            string? hash = null, signature = null, candidate = null, reason = null; string outcome;
            int? animationCount = null, frameCount = null; ushort? major = null, minor = null; string[] warnings = [];
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    hash = Convert.ToHexString(SHA256.HashData(stream)); stream.Position = 0;
                    byte[] header = new byte[Math.Min(8, (int)Math.Min(stream.Length, 8))]; stream.ReadExactly(header);
                    signature = Convert.ToHexString(header);
                    candidate = signature.StartsWith("C3ABCDAB") ? "ACS2-candidate" : signature.StartsWith("C1ABCDAB") || signature.StartsWith("D0CF11E0") ? "legacy-candidate" : "unknown";
                }
                if (signature!.StartsWith("D0CF11E0"))
                {
                    // ACS 1.5: parsed by the legacy reader; damaged animations are listed as warnings (the file still parses).
                    var legacy = Acs15Document.Open(path); major = legacy.Header.Version.Major; minor = legacy.Header.Version.Minor;
                    animationCount = legacy.Character.Animations.Length; frameCount = legacy.Character.Animations.Sum(a => a.Frames.Length);
                    warnings = legacy.Unavailable.Select(u => $"Animation '{u.Name}' unavailable ({u.Category}/{u.Kind}): {u.Message}").Concat(legacy.Findings).ToArray();
                }
                else
                {
                    var c = AcsReader.ReadFile(path); major = c.Major; minor = c.Minor;
                    animationCount = c.Animations.Length; frameCount = c.Animations.Sum(a => a.Frames.Length); warnings = c.Warnings;
                }
                outcome = "parsed"; passed++;
            }
            catch (AcsFormatException ex) { outcome = ex.Code.StartsWith("unsupported") ? "unsupported" : "failed"; reason = ex.Code + ": " + ex.Message; if (outcome == "unsupported") unsupported++; else failed++; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { outcome = "failed"; reason = ex.GetType().Name + ": " + ex.Message; failed++; }
            rows.Add(new { path = Path.GetRelativePath(root, path), size = new FileInfo(path).Length, sha256 = hash, signature, candidateVersion = candidate,
                major, minor, outcome, reason, warnings, animationCount, frameCount,
                scope = "metadata,palette,states,animation-frames,asset-locators; image/audio payloads not decoded",
                parsed = outcome == "parsed", decoded = "not-tested", played = "not-tested", faithfulPlayback = "not-implemented", decompiled = "not-implemented", compiled = "not-implemented", roundtrip = "not-implemented" });
        }
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output, JsonSerializer.Serialize(new { schemaVersion = 1, total = rows.Count, parsed = passed, unsupported, failed, files = rows }, json));
        Console.WriteLine($"total={rows.Count} parsed={passed} unsupported={unsupported} failed={failed}"); return failed > 0 ? 2 : 0;
    }
    Console.Error.WriteLine("ACS 1.5 (.acs compound files) is recognized by inspect, scan, decompile [--allow-partial], export-*, trace-* and verify-project. mouth-anchors <file.acs|project> inspects mouth anchor words (read-only). Exit codes: 0 success, 1 error (JSON on stderr), 2 verification mismatch or failed request, 3 partial ACS 1.5 import needs --allow-partial (report JSON on stdout), 130 cancelled.");
    Console.Error.WriteLine("characterstudio inspect <file.acs> | scan <directory> --recursive --json <path> | export-frames <file.acs> --animation <name> --out <directory> | export-sprite-sheet <file.acs> --animation <name> --out <file.png> [--columns 6] | trace-animation <file.acs> --animation <name> [--seed 0] [--exit-ms 1000] [--then <name>] | trace-requests <file.acs> --animations <name,name> [--seed 0] [--interrupt-ms N --interrupt-animation name] | trace-script <file.acs> --script <steps.json> [--seed 0] | conformance <fixture-directory> [--filter <text>] [--out <result.json>] [--full] | export-mouth <file.acs> --animation <name> --frame <index> --shape <ACS shape> --out <file.png> | verify-compiled <project-directory> --acs <file.acs> [--reloaded-project <directory>] | compile-project <project-directory> --out <new-file.acs> | decompile <file.acs> --out <new-directory> | export-acd <project-directory|file.acs> --out <new-directory> [--name <stem>] [--allow-partial] | project-inspect <project-directory> | project-export-sprite-sheet <project-directory> --animation <name> --out <file.png> | verify-project <file.acs> --project <directory>"); return args.Length==1&&args[0]=="--help"?0:64;
}
catch (OperationCanceledException) { Console.Error.WriteLine("Operation cancelled; unpublished staging cleaned up.");return 130; }
catch (ConformanceException ex) { Console.Error.WriteLine(JsonSerializer.Serialize(new { error = ex.Code, message = ex.Message }, json)); return 1; }
catch (Exception ex) when (ex is AcsFormatException or IOException or UnauthorizedAccessException or ArgumentException or FormatException or OverflowException or NotSupportedException or JsonException)
{
    Console.Error.WriteLine(JsonSerializer.Serialize(new { error = ex is AcsFormatException f ? f.Code : ex.GetType().Name, message = ex.Message }, json)); return 1;
}
