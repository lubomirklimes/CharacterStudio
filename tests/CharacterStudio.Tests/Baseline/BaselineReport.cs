using System.Security.Cryptography;
using System.Text;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.Tests.Baseline;

/// <summary>
/// AR-F0 regression evidence: a deterministic text report of everything observable about one character through the format,
/// runtime and editor-domain APIs (metadata, image indices, composed frames, mouth frames, indexed canvases, sounds, scheduler,
/// state, branch-diagnostic and sequential-preview traces, audio cue selection, the editable-project preview, Undo/Redo, save and
/// compile). The report is regression evidence of current CharacterStudio behavior, not a claim of Microsoft Agent compatibility.
/// The same code runs for the committed synthetic fixture and for the local corpus tier (tools/RuntimeBaseline).
/// </summary>
internal static class BaselineReport
{
    internal sealed record Options(bool Full, int MaxScenarioAnimations = 8, int MaxMouthFrames = 400)
    {
        /// <summary>The random source of every seeded trace in the report. Default: the specified runtime generator (<see cref="AgentRandom"/>).
        /// The regression tests and tools/RuntimeBaseline --legacy-random inject <see cref="LegacySystemRandom"/> to reproduce the reports captured
        /// before phase 6A byte for byte, which proves that the generator is the only cause of the seeded-trace differences.</summary>
        public Func<int, IRandomSource> Random { get; init; } = seed => new AgentRandom(seed);
    }

    static string H(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..16];
    static string H(RgbaBitmap bitmap) => $"{bitmap.Width}x{bitmap.Height}:{H(bitmap.ToArray())}";
    static string Error(Exception ex) => $"!{ex.GetType().Name}" + (ex is AcsFormatException f ? $"[{f.Code}]" : "") + ": " + ex.Message;

    /// <summary>Format, runtime and indexed-canvas observations of a compiled ACS opened from <paramref name="path"/>.</summary>
    internal static string Acs(string path, Options options)
    {
        var o = new StringBuilder();
        AcsDocument document;
        try { document = AcsDocument.Open(path); }
        catch (Exception ex) { o.AppendLine("open " + Error(ex)); return o.ToString(); }
        var c = document.Character;
        Metadata(o, c);
        o.AppendLine("## images");
        for (uint i = 0; i < c.Images.Length; i++)
        {
            string indices, rgba;
            try { var (w, h, v) = document.DecodeImageIndices(i); indices = $"{w}x{h}:{H(v)}"; } catch (Exception ex) { indices = Error(ex); }
            var block = c.Images[i].Block; var warnings = new SortedSet<string>(StringComparer.Ordinal);
            try { rgba = H(AcsDocument.DecodeImageRecord(File.ReadAllBytes(path).AsSpan((int)block.Offset, (int)block.Size), c.Palette, c.TransparentIndex, null, warnings)); }
            catch (Exception ex) { rgba = Error(ex); }
            o.AppendLine($"image {i} indices={indices} rgba={rgba} warnings=[{string.Join("|", warnings)}]");
        }
        o.AppendLine("## composed animations (AcsDocument.DecodeAnimation)");
        for (int a = 0; a < c.Animations.Length; a++) Decoded(o, a, () => document.DecodeAnimation(a));
        o.AppendLine("## mouth frames (AcsDocument.DecodeMouthFrame)");
        Mouths(o, c, options, (a, f, s) => document.DecodeMouthFrame(a, f, s));
        o.AppendLine("## indexed canvases (AcsCanvasRenderer)");
        Canvases(o, new AcsCanvasRenderer(document), c, options);
        o.AppendLine("## sounds");
        for (int s = 0; s < c.Sounds.Length; s++)
        {
            try { var w = document.ReadSound(s); o.AppendLine($"sound {s} {w.CodecName} {w.Channels}ch {w.SampleRate}Hz {w.BitsPerSample}bit {w.DurationMs:0.###}ms envelope={w.EnvelopeLength} pcm={H(w.ToArray())}"); }
            catch (Exception ex) { o.AppendLine($"sound {s} {Error(ex)}"); }
        }
        Runtime(o, c, options, i => { try { return document.ReadSound(i); } catch (Exception) { return null; } });
        return o.ToString();
    }

    static void Metadata(StringBuilder o, Character c)
    {
        o.AppendLine($"## character {c.Major}.{c.Minor} {c.Id} {c.Width}x{c.Height} key={c.TransparentIndex} style=0x{c.Style:x8} word={c.UnknownHeader}");
        o.AppendLine($"palette {c.Palette.Length} {H(c.Palette.SelectMany(BitConverter.GetBytes).ToArray())}");
        foreach (var n in c.Names) o.AppendLine($"name {n.Language} {n.Name} | {n.Description} | {n.ExtraDescription}");
        foreach (var s in c.States) o.AppendLine($"state {s.Key} -> {string.Join(",", s.Value)}");
        foreach (var w in c.Warnings) o.AppendLine("warning " + w);
        foreach (var r in c.RetainedBlocks) o.AppendLine($"retained {r.Kind} @{r.Offset} {r.Bytes.Length} {H(r.Bytes)}");
        o.AppendLine($"assets images={c.Images.Length} sounds={c.Sounds.Length} animations={c.Animations.Length}");
        foreach (var a in c.Animations)
        {
            o.AppendLine($"animation {a.Name} stored={a.StoredName} return={a.ReturnType}:{a.ReturnName} frames={a.Frames.Length} tail={a.UninterpretedTrailingBytes}");
            for (int f = 0; f < a.Frames.Length; f++)
            {
                var x = a.Frames[f];
                o.AppendLine($"  frame {f} t={x.DurationTicks} snd={x.Sound} exit={x.ExitFrame} br=[{string.Join(",", x.Branches.Select(b => $"{b & 0xffff}:{b >> 16}"))}] layers=[{string.Join(",", x.Layers.Select(l => $"{l.Image}@{l.X},{l.Y}"))}] mouth={Convert.ToHexString(x.MouthOverlayBytes)}");
            }
        }
    }

    static void Decoded(StringBuilder o, int index, Func<DecodedAnimation> decode)
    {
        try
        {
            var d = decode(); var seen = new List<RgbaBitmap>();
            var frames = d.Frames.Select(f => { int same = seen.FindIndex(s => ReferenceEquals(s, f)); seen.Add(f); return same >= 0 ? $"={same}" : H(f); });
            o.AppendLine($"decoded {index} {d.Name} durations=[{string.Join(",", d.DurationsMs)}] frames=[{string.Join(" ", frames)}]");
            foreach (var w in d.Warnings) o.AppendLine("  warning " + w);
        }
        catch (Exception ex) { o.AppendLine($"decoded {index} {Error(ex)}"); }
    }

    static void Mouths(StringBuilder o, Character c, Options options, Func<int, int, MouthShape, MouthFrame> decode)
    {
        int budget = options.MaxMouthFrames;
        for (int a = 0; a < c.Animations.Length; a++)
            for (int f = 0; f < c.Animations[a].Frames.Length; f++)
            {
                if (!options.Full && c.Animations[a].Frames[f].MouthOverlayBytes.Length == 0) continue;
                if (budget-- <= 0) return;
                var line = new StringBuilder($"mouth {a}/{f}");
                foreach (var shape in Enum.GetValues<MouthShape>())
                {
                    try { var m = decode(a, f, shape); line.Append($" {shape}={H(m.Bitmap)}"); if (m.Warnings.Count > 0) line.Append($"[{string.Join("|", m.Warnings)}]"); }
                    catch (Exception ex) { line.Append($" {shape}={Error(ex)}"); }
                }
                o.AppendLine(line.ToString());
            }
    }

    static void Canvases(StringBuilder o, IFrameCanvasSource source, Character c, Options options)
    {
        int animations = options.Full ? source.AnimationCount : Math.Min(source.AnimationCount, options.MaxScenarioAnimations);
        for (int a = 0; a < animations; a++)
            for (int f = 0; f < source.FrameCount(a); f++)
            {
                try
                {
                    var canvas = source.Render(a, f); var d = source.Details(a, f);
                    o.AppendLine($"canvas {a}/{f} src={canvas.SourceFrame} rgba={H(canvas.Raster.ToBitmap())} owner={H(canvas.Owner.SelectMany(BitConverter.GetBytes).ToArray())} limit={canvas.Limitation} key={d.LayerKey} mouth={d.HasMouthOverlays}");
                }
                catch (Exception ex) { o.AppendLine($"canvas {a}/{f} {Error(ex)}"); }
                if (c.Animations[a].Frames[f].MouthOverlayBytes.Length == 0) continue;
                var line = new StringBuilder($"canvas-mouth {a}/{f}");
                foreach (var shape in Enum.GetValues<MouthShape>())
                    foreach (bool only in new[] { false, true })
                    {
                        try { var m = source.RenderMouth(a, f, shape, only); line.Append($" {shape}{(only ? "*" : "")}={H(m.Raster.ToBitmap())}{(m.Limitation == null ? "" : "[" + m.Limitation + "]")}"); }
                        catch (Exception ex) { line.Append($" {shape}{(only ? "*" : "")}={Error(ex)}"); }
                    }
                o.AppendLine(line.ToString());
            }
    }

    sealed class RecordingSink(StringBuilder log, Func<double> clock) : IAudioSink
    {
        public void Play(WaveAudio clip, double offsetMs) => log.AppendLine($"  sink play {clip.CodecName} {clip.DurationMs:0.###}ms offset={offsetMs:0.###} at={clock():0.###}");
        public void Stop() => log.AppendLine($"  sink stop at={clock():0.###}");
        public void Dispose() => log.AppendLine("  sink dispose");
    }

    static string Event(AnimationEvent e) => $"  {e.TimeMs:0.###} #{e.RequestId} {e.Kind} a={e.AnimationIndex} f={e.FrameIndex} {e.Detail}";

    /// <summary>Scheduler, state, audio, branch-diagnostic and sequential-preview traces over the character's metadata.</summary>
    internal static void Runtime(StringBuilder o, Character c, Options options, Func<int, WaveAudio?> sound)
    {
        var names = c.Animations.Select(a => a.Name).ToArray();
        int count = options.Full ? names.Length : Math.Min(names.Length, options.MaxScenarioAnimations);
        o.AppendLine("## scheduler scenarios (AcsScheduler)");
        // Each step: time, action. Actions: r=request, i=interrupt, s=state, p=pause, u=resume, c=cancel all.
        var scenarios = new List<(string Name, int Seed, (double At, char Action, string Target)[] Steps)>();
        for (int a = 0; a < count; a++)
        {
            string next = names[(a + 1) % names.Length], third = names[(a + 2) % names.Length];
            scenarios.Add(($"queue-{a}", 0, [(0, 'r', names[a]), (1, 'r', next), (2, 'r', third)]));
            scenarios.Add(($"interrupt-{a}", 7, [(0, 'r', names[a]), (35, 'i', next), (40, 'r', third)]));
            scenarios.Add(($"pause-{a}", 3, [(0, 'r', names[a]), (20, 'p', ""), (90, 'u', ""), (95, 'r', next), (150, 'c', ""), (160, 'r', third)]));
        }
        foreach (var state in c.States.Keys.Order(StringComparer.Ordinal))
            scenarios.Add(($"state-{state}", 0, [(0, 's', state), (50, 'r', names[0]), (60, 's', state)]));
        foreach (var (name, seed, steps) in scenarios)
        {
            o.AppendLine($"scenario {name} seed={seed}");
            AnimationScheduler scheduler;
            try { scheduler = AcsScheduler.Create(c, options.Random(seed)); }
            catch (Exception ex) { o.AppendLine("  " + Error(ex)); continue; }
            double clock = 0; var catalog = new StateCatalog(c.States, names, options.Random(0).NextInt);
            var sink = new RecordingSink(o, () => clock);
            var clips = new Dictionary<int, WaveAudio?>();
            WaveAudio? Lookup(int i) { if (!clips.TryGetValue(i, out var w)) clips[i] = w = sound(i); return w; }
            int SoundOf(int a, int f) => c.Animations[a].Frames[f].Sound;
            using var audio = new AudioEventPlayer(sink, SoundOf, Lookup) { Enabled = true };
            scheduler.EffectDurationMs = (a, f) => SoundOf(a, f) is >= 0 and var i && Lookup(i) is { } w ? w.DurationMs : 0;
            int step = 0;
            for (clock = 0; clock <= 6000; clock += 5)
            {
                while (step < steps.Length && steps[step].At <= clock)
                {
                    var (_, action, target) = steps[step++];
                    try
                    {
                        long id = action switch
                        {
                            'r' => scheduler.Request(target, clock),
                            'i' => scheduler.Request(target, clock, interrupt: true),
                            's' => catalog.Select(target) is { AnimationName: not null } sel ? StateCatalog.Dispatch(scheduler, sel, clock) : -1,
                            'p' => Do(() => scheduler.Pause(clock)),
                            'u' => Do(() => scheduler.Resume(clock)),
                            _ => Do(() => scheduler.CancelAll(clock)),
                        };
                        o.AppendLine($"  @{clock} {action} {target} -> {id}");
                    }
                    catch (Exception ex) { o.AppendLine($"  @{clock} {action} {target} {Error(ex)}"); }
                }
                try
                {
                    scheduler.Update(clock); var events = scheduler.DrainEvents();
                    foreach (var e in events) o.AppendLine(Event(e));
                    audio.Process(events, clock);
                    if (events.Count > 0) o.AppendLine("  audio " + audio.Status);
                }
                catch (Exception ex) { o.AppendLine($"  update {Error(ex)}"); break; }
                if (step >= steps.Length && !scheduler.IsRunning && scheduler.QueueCount == 0 && !scheduler.IsPaused) break;
            }
            o.AppendLine($"  end clock={clock} running={scheduler.IsRunning} paused={scheduler.IsPaused} " +
                string.Join(" ", scheduler.Requests.OrderBy(r => r.Id).Select(r => $"#{r.Id}:{r.Name}:{r.Status}:{r.StateName}:{r.Detail}")));
        }
        o.AppendLine("## state selections (StateCatalog)");
        var states = new StateCatalog(c.States, names, options.Random(0).NextInt);
        foreach (var s in states.Names)
            foreach (var policy in Enum.GetValues<StateSelectionPolicy>())
            {
                var sel = states.Select(s, policy);
                o.AppendLine($"select {s} {policy} -> {sel.AnimationName} [{string.Join(",", sel.Candidates)}] {sel.Diagnostic}");
            }
        o.AppendLine("## branch diagnostic (AcsBranchPlayback / BranchTimeline)");
        for (int a = 0; a < count; a++)
            foreach (double exitAt in new[] { -1.0, 12.0 })
            {
                var line = new StringBuilder($"branch {a} exit@{exitAt}:");
                try
                {
                    var timeline = AcsBranchPlayback.Create(c.Animations[a], () => options.Random(0));
                    foreach (var e in timeline.Play(0)) line.Append($" {e.FrameIndex}@{e.DeadlineMs}:{e.Cause}");
                    for (double t = 1; t <= 4000 && timeline.State == PlaybackState.Playing; t += 1)
                    {
                        if (t == exitAt) timeline.RequestExit();
                        foreach (var e in timeline.Update(t)) line.Append($" {e.FrameIndex}@{e.DeadlineMs}:{e.Cause}");
                    }
                    line.Append($" | {timeline.State} {timeline.Termination} frame={timeline.FrameIndex} elapsed={timeline.ElapsedMs}");
                }
                catch (Exception ex) { line.Append(" " + Error(ex)); }
                o.AppendLine(line.ToString());
            }
        o.AppendLine("## sequential preview (SequentialTimeline)");
        for (int a = 0; a < count; a++)
        {
            var durations = c.Animations[a].Frames.Select(f => f.DurationTicks * 10).ToArray();
            var line = new StringBuilder($"sequential {a}:");
            try
            {
                foreach (bool loop in new[] { false, true })
                {
                    var t = new SequentialTimeline(durations) { Loop = loop }; t.Play(0);
                    line.Append(loop ? " loop" : " once").Append($" total={t.TotalMs} zero={t.ZeroDurationCount}");
                    for (double now = 0; now <= t.TotalMs * 2 + 10; now += 7) line.Append($" {t.Update(now)}{t.State.ToString()[0]}");
                }
            }
            catch (Exception ex) { line.Append(" " + Error(ex)); }
            o.AppendLine(line.ToString());
        }
    }

    static long Do(Action action) { action(); return 0; }

    /// <summary>The editable-character path: decompile, open, adapt, decode, render, edit with Undo/Redo, save, reopen and compile.</summary>
    internal static string Project(string acsPath, string workDirectory, Options options)
    {
        var o = new StringBuilder();
        string project = Path.Combine(workDirectory, "project");
        try { ProjectStore.Decompile(acsPath, project); }
        catch (Exception ex) { o.AppendLine("decompile " + Error(ex)); return o.ToString(); }
        var document = ProjectDocument.Open(project);
        var character = document.ToPlaybackCharacter();
        o.AppendLine("## playback adapter (ProjectDocument.ToPlaybackCharacter)");
        Metadata(o, character with { RetainedBlocks = [] });
        o.AppendLine("## composed animations (ProjectDocument.DecodeAnimation)");
        for (int a = 0; a < character.Animations.Length; a++) Decoded(o, a, () => document.DecodeAnimation(a));
        o.AppendLine("## mouth frames (ProjectDocument.DecodeMouthFrame)");
        Mouths(o, character, options, (a, f, s) => document.DecodeMouthFrame(a, f, s));
        o.AppendLine("## indexed canvases (ProjectCanvasRenderer)");
        Canvases(o, new ProjectCanvasRenderer(document), character, options);
        Runtime(o, character, options, i => { try { return WaveAudio.Read(document.ReadSound(i)); } catch (Exception) { return null; } });
        o.AppendLine("## undo/redo and persistence");
        var history = new ProjectEditHistory(document.Model);
        int target = Enumerable.Range(0, character.Animations.Length).FirstOrDefault(i => character.Animations[i].Frames.Length > 0);
        string Hash() { try { var d = document.DecodeAnimation(target); return string.Join(",", d.DurationsMs) + " " + string.Join(" ", d.Frames.Select(H)); } catch (Exception ex) { return Error(ex); } }
        o.AppendLine("before " + Hash());
        bool changed = history.SetDuration(target, 0, 37);
        o.AppendLine($"edit {changed} dirty={history.IsDirty} " + Hash());
        o.AppendLine($"undo {history.Undo()?.Description} dirty={history.IsDirty} " + Hash());
        o.AppendLine($"redo {history.Redo()?.Description} dirty={history.IsDirty} " + Hash());
        string saved = Path.Combine(workDirectory, "saved");
        document.Save(saved); history.MarkSaved();
        var reopened = ProjectDocument.Open(saved);
        o.AppendLine($"reopened {string.Join(",", reopened.DecodeAnimation(target).DurationsMs)} warnings={reopened.Warnings.Count}");
        o.Append(Compile(reopened, target, Path.Combine(workDirectory, "compiled.acs")));
        return o.ToString();
    }

    /// <summary>Compiles a project and reads the result back.</summary>
    internal static string Compile(ProjectDocument project, int target, string compiled)
    {
        var o = new StringBuilder();
        try
        {
            var result = AcsCompiler.Compile(project, compiled);
            o.AppendLine($"compiled bytes={result.Bytes} sha={result.Sha256[..16]} images={result.Images} sounds={result.Sounds} animations={result.Animations} notices=[{string.Join("|", result.Notices)}]");
            var back = AcsDocument.Open(compiled);
            o.AppendLine($"recompiled-read animations={back.Character.Animations.Length} first={string.Join(" ", back.DecodeAnimation(target).Frames.Select(H))}");
        }
        catch (Exception ex) { o.AppendLine("compile " + Error(ex)); }
        return o.ToString();
    }
}
