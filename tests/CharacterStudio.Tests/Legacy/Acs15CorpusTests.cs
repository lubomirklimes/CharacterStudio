using System.Security.Cryptography;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using Xunit;

namespace CharacterStudio.Tests.Legacy;

/// <summary>Corpus gates of phases L1–L3 (AGENTSTUDIO_CORPUS): every distinct ACS 1.5 file of the local corpus. Character files are never
/// copied or committed; the tests only read them.</summary>
public sealed class Acs15CorpusTests
{
    internal static IReadOnlyList<string> LegacyFiles()
    {
        string root = Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        var seen = new HashSet<string>(StringComparer.Ordinal); var files = new List<string>();
        foreach (string path in Directory.EnumerateFiles(root, "*.acs", new EnumerationOptions { RecurseSubdirectories = true, MatchCasing = MatchCasing.CaseInsensitive }).Order(StringComparer.OrdinalIgnoreCase))
        {
            byte[] head = new byte[8];
            using (var s = File.OpenRead(path)) if (s.Read(head) < 8 || !CompoundFile.HasSignature(head)) continue;
            if (seen.Add(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))))) files.Add(path);
        }
        return files;
    }

    static readonly string[] Damaged =
    [
        "Al.acs:Show:compression/invalid-back-reference", "cookie2.acs:Hide2:compression/invalid-back-reference",
        "EARLREV.ACS:Appear:structure/malformed-content", "EARLREV.ACS:Nervous:compression/early-end-marker",
        "OZZAR.ACS:DontRecognizeReturn:compression/early-end-marker", "OZZAR.ACS:StopListening:compression/invalid-back-reference",
        "SHARKY.ACS:MoveDownReturn:compression/invalid-back-reference",
    ];

    [CorpusFact]
    public void EveryLegacyHeaderAndIntactAnimationParsesAndTheSevenDamagedStreamsAreClassified()
    {
        var files = LegacyFiles();
        Assert.Equal(32, files.Count);
        int listed = 0, loaded = 0, frames = 0, images = 0, mouths = 0, sounds = 0, streams = 0, decodable = 0;
        var damaged = new List<string>(); var versions = new Dictionary<string, int>();
        foreach (string path in files)
        {
            var doc = Acs15Document.Open(path);
            streams += doc.File.Container.Streams.Count;
            Assert.Equal(3, doc.File.Container.MajorVersion); Assert.Equal(new Guid("BB64DF2F-88E4-11D0-9E87-00C04FD7081F"), doc.File.Container.RootClsid);
            Assert.Empty(doc.File.UnlistedStreams);
            versions[doc.Header.Version.ToString()] = versions.GetValueOrDefault(doc.Header.Version.ToString()) + 1;
            listed += doc.Header.Animations.Length; loaded += doc.Character.Animations.Length;
            frames += doc.Character.Animations.Sum(a => a.Frames.Length);
            images += doc.ImageOrigins.Count(o => o.Kind == Acs15ImageKind.Frame); mouths += doc.ImageOrigins.Count(o => o.Kind == Acs15ImageKind.Mouth);
            sounds += doc.SoundOrigins.Count;
            damaged.AddRange(doc.Unavailable.Select(u => $"{Path.GetFileName(path)}:{u.Name}:{u.Category}/{u.Kind}"));
            Assert.All(doc.Layouts.OfType<Acs15AnimationLayout>(), l => Assert.False(l.ChecksumMismatch));
            for (int i = 0; i < doc.SoundOrigins.Count; i++) { try { doc.ReadSound(i); decodable++; } catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { } }
        }
        Assert.Equal((913, 881, 874, 6786, 5870, 1271, 125), (streams, listed, loaded, frames, images, mouths, sounds));
        Assert.Equal(Damaged.Order(StringComparer.OrdinalIgnoreCase), damaged.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal(29, versions["1.31"]); Assert.Equal(3, versions["1.30"]);
        Assert.Equal(119, decodable); // the six rejected RIFF records stay rejected under the phase-5D reader (U15-17)
    }

    [CorpusFact]
    public void EveryIntactFrameAndMouthComposesAndLargeCharactersPlayInRequestMode()
    {
        foreach (string path in LegacyFiles())
        {
            var source = new Acs15CharacterSource(Acs15Document.Open(path));
            using var resources = new CharacterResources(source);
            for (int a = 0; a < source.Character.Animations.Length; a++)
            {
                Assert.NotNull(resources.CheckAnimation(a));
                var anim = source.Character.Animations[a];
                for (int f = 0; f < anim.Frames.Length; f++)
                {
                    Assert.Equal(source.Character.Width * source.Character.Height * 4, resources.ComposeFrame(a, f).ByteLength);
                    foreach (var m in MouthOverlayRecords.Read(anim.Frames[f].MouthOverlayBytes)) resources.ComposeMouthFrame(a, f, (MouthShape)m.Type);
                }
            }
        }
    }

    [CorpusFact]
    public async Task PartialCharactersStayPlayableForTheirIntactAnimations()
    {
        string path = LegacyFiles().Single(f => Path.GetFileName(f) == "OZZAR.ACS");
        var source = (Acs15CharacterSource)CharacterFile.Open(path);
        Assert.Equal(104, source.Character.Animations.Length);
        using var audio = new AgentAudio(() => new NullSink(), hostOwnsSink: false, () => source.Character);
        using var agent = Agent.Rgba(source, audio, presentation: new PresentationBudget(Lookahead: 0));
        agent.EnsureScheduler();
        long stop = agent.Request("StopListening", 0);
        Assert.StartsWith("Animation 'StopListening' is unavailable", agent.Scheduler!.Requests.Single(r => r.Id == stop).Detail);
        int greet = Array.FindIndex(source.Character.Animations, a => a.Frames.Length > 3 && a.ReturnType == 2 && a.Frames.Any(f => f.Layers.Length > 0));
        Assert.True(greet >= 0);
        Assert.True(await agent.PrepareFramesAsync(agent.RequiredAnimations(greet), () => true, CancellationToken.None));
        long id = agent.Request(source.Character.Animations[greet].Name, 1);
        int presented = 0;
        for (double t = 1; t < 60_000 && agent.Scheduler.IsRunning; t += 10)
            foreach (var e in agent.Advance(t)) if (agent.TryPresent(e, out var frame) && frame != null) presented++;
        Assert.Equal(RequestStatus.Completed, agent.Scheduler.Requests.Single(r => r.Id == id).Status);
        Assert.True(presented > 0);
    }

    [CorpusFact]
    public void AllCharactersImportCompileToAcs21AndMatchTheirLegacySource()
    {
        string root = Path.Combine(Path.GetTempPath(), "agentstudio-acs15-corpus-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            int complete = 0, partial = 0; long frameRecords = 0, distinctFrames = 0, mouthBitmaps = 0, distinctMouths = 0, soundRecords = 0, distinctSounds = 0;
            foreach (string path in LegacyFiles())
            {
                string name = Path.GetFileNameWithoutExtension(path), dir = Path.Combine(root, name), output = Path.Combine(root, name + ".acs");
                var report = CharacterStudio.Core.LegacyImport.Inspect(path);
                if (report.IsPartial)
                {
                    partial++;
                    Assert.Equal("legacy-partial", Assert.Throws<AcsFormatException>(() => CharacterStudio.Core.ProjectStore.Decompile(path, dir)).Code);
                    Assert.False(Directory.Exists(dir));
                    CharacterStudio.Core.LegacyImport.Decompile(path, dir, new(AllowPartial: true));
                }
                else { complete++; CharacterStudio.Core.ProjectStore.Decompile(path, dir); }
                var project = CharacterStudio.Core.ProjectDocument.Open(dir);
                CharacterStudio.Core.AcsCompiler.Compile(project, output);
                Assert.True(CharacterStudio.Core.CompilationComparison.Compare(project, output).Equal, name);
                Acs15ImportTests.AssertCompiledMatchesLegacy(Acs15Document.Open(path), output);
                var c = report.Counts;
                frameRecords += c.FrameImageRecords; distinctFrames += c.DistinctFrameImages; mouthBitmaps += c.MouthBitmaps;
                distinctMouths += c.DistinctMouthImages; soundRecords += c.SoundRecords; distinctSounds += c.DistinctSounds;
            }
            Assert.Equal((27, 5), (complete, partial));
            // Research counted distinct frame images by pixels only (3,357); the import identity also includes the stored region, which
            // separates four images of ant.acs whose pixels are equal but whose legacy regions differ (stale regions, U15-10).
            Assert.Equal((5870L, 3361L, 1271L, 519L, 125L, 87L), (frameRecords, distinctFrames, mouthBitmaps, distinctMouths, soundRecords, distinctSounds));
        }
        finally { Directory.Delete(root, true); }
    }

    sealed class NullSink : IAudioSink { public void Play(WaveAudio clip, double offsetMs) { } public void Stop() { } public void Dispose() { } }
}
