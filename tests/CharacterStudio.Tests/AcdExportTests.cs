using System.Globalization;
using System.Text;
using CharacterRuntime.Acs;
using CharacterStudio.Core;
using CharacterStudio.Tests.Baseline;
using Xunit;

namespace CharacterStudio.Tests;

/// <summary>Phase 6C: ACD export. The exported text is read back by <see cref="AcdTestParser"/> (independent of the exporter) and compared
/// with the source project: metadata, animations, frames, durations, exits, branches, images (BMP pixels vs project indices), mouths, sounds
/// and states. Interoperability with the historical Microsoft Agent Character Editor is recorded in docs/architecture/AcdExportVerification.md.</summary>
public sealed class AcdExportTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-acd-" + Guid.NewGuid().ToString("N"));
    public AcdExportTests() => Directory.CreateDirectory(root);
    public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }

    ProjectDocument Decompiled(byte[] acs, string name)
    {
        string file = Path.Combine(root, name + ".acs"), project = Path.Combine(root, name + "-project");
        File.WriteAllBytes(file, acs); ProjectStore.Decompile(file, project); return ProjectDocument.Open(project);
    }

    static readonly (string Keyword, uint Bit)[] StyleKeywords = [("AXS_VOICE_NONE", 0x10), ("AXS_VOICE_TTS", 0x20), ("AXS_BALLOON_NONE", 0x100), ("AXS_BALLOON_ROUNDRECT", 0x200),
        ("AXS_BALLOON_SIZETOTEXT", 0x10000), ("AXS_BALLOON_NOAUTOHIDE", 0x20000), ("AXS_BALLOON_NOAUTOPACE", 0x40000), ("AXS_SYSTEM_CHAR", 0x100000)];

    /// <summary>Exports, parses the text independently and compares everything the format carries with the project.</summary>
    /// <summary>An ACD-relative path (backslashes, as written in the definition and the report) on the local file system.</summary>
    static string Local(string relative) => relative.Replace('\\', Path.DirectorySeparatorChar);
    static (AcdTestParser.Definition Definition, AcdExportReport Report) RoundTrip(ProjectDocument p, string destination)
    {
        var report = AcdExporter.Export(p, destination);
        var files = Directory.EnumerateFiles(destination, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(destination, f).Replace(Path.DirectorySeparatorChar, '\\')).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(report.Files.Order(StringComparer.Ordinal), files);
        byte[] text = File.ReadAllBytes(report.Acd); var d = AcdTestParser.Parse(text);
        byte[] Read(string relative) => File.ReadAllBytes(Path.Combine(destination, Local(relative)));
        var m = p.Model; var meta = m.Metadata;
        Assert.Equal($"{meta.Major}.{meta.Minor}", d.Version);
        // Character.
        Assert.Equal(meta.Names.Select(n => (n.Language, n.Name, n.Description, n.ExtraDescription)),
            d.Infos.Select(i => (i.Language, i.Name ?? "", i.Description ?? "", i.ExtraData ?? "")));
        Assert.Equal(meta.Id, Guid.Parse(d.Character["GUID"]));
        Assert.Equal(meta.Width.ToString(CultureInfo.InvariantCulture), d.Character["Width"]);
        Assert.Equal(meta.Height.ToString(CultureInfo.InvariantCulture), d.Character["Height"]);
        Assert.Equal(meta.TransparentIndex.ToString(CultureInfo.InvariantCulture), d.Character["Transparency"]);
        uint style = d.Character["Style"].Split(" | ").Aggregate(0u, (s, k) => s | StyleKeywords.Single(x => x.Keyword == k).Bit);
        Assert.Equal(meta.Style & CharacterStyle.NamedBits, style);
        var color = AcdTestParser.ReadBmp(Read(d.Character["ColorTable"].Trim('"')));
        Assert.Equal((256, 1), (color.Width, color.Height)); Assert.Equal(Enumerable.Range(0, 256).Select(i => (byte)i), color.Rows);
        uint[] palette = new uint[256]; meta.Palette.CopyTo(palette, 0); Assert.Equal(palette, color.Palette);
        var md = p.CharacterMetadata;
        if (md.Tts is { State: MetadataBlockState.Active, Value: { } tts })
        {
            Assert.Equal(tts.Engine, Guid.Parse(d.Character["TTSEngineID"])); Assert.Equal(tts.Mode, Guid.Parse(d.Character["TTSModeID"]));
            Assert.Equal(tts.Speed == -1 ? null : tts.Speed.ToString(CultureInfo.InvariantCulture), d.Character.GetValueOrDefault("TTSSpeed"));
            Assert.Equal(tts.Pitch == -1 ? null : tts.Pitch.ToString(CultureInfo.InvariantCulture), d.Character.GetValueOrDefault("TTSPitch"));
            Assert.Equal($"0x{tts.Voice!.Language:X4}", d.Character["TTSLangID"]); Assert.Equal(tts.Voice.Gender.ToString(CultureInfo.InvariantCulture), d.Character["TTSGender"]);
            Assert.Equal(tts.Voice.Age.ToString(CultureInfo.InvariantCulture), d.Character["TTSAge"]); Assert.Equal('"' + tts.Voice.Style + '"', d.Character.GetValueOrDefault("TTSStyle", "\"\""));
            Assert.Equal('"' + tts.Voice.LanguageText + '"', d.Character.GetValueOrDefault("TTSLangDialect", "\"\""));
        }
        else Assert.DoesNotContain(d.Character.Keys, k => k.StartsWith("TTS", StringComparison.Ordinal));
        if (md.Balloon is { State: MetadataBlockState.Active, Value: { } b })
        {
            var balloon = d.Balloon!;
            Assert.Equal(b.Lines.ToString(CultureInfo.InvariantCulture), balloon["NumLines"]); Assert.Equal(b.CharsPerLine.ToString(CultureInfo.InvariantCulture), balloon["CharsPerLine"]);
            Assert.Equal('"' + b.FontName + '"', balloon["FontName"]);
            Assert.Equal(((int)Math.Round(-b.FontHeight * 72.0 / 96, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture), balloon["FontHeight"]);
            Assert.Equal((b.ForeColor, b.BackColor, b.BorderColor), (Convert.ToUInt32(balloon["ForeColor"], 16), Convert.ToUInt32(balloon["BackColor"], 16), Convert.ToUInt32(balloon["BorderColor"], 16)));
            var fontStyle = balloon.GetValueOrDefault("FontStyle", "").Split(" | ", StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(b.FontWeight == 700, fontStyle.Contains("BOLD")); Assert.Equal(b.UnknownWord2 == 1, fontStyle.Contains("ITALIC"));
        }
        else Assert.Null(d.Balloon);
        // Animations and frames.
        Assert.Equal(m.Animations.Select(a => a.Name), d.Animations.Select(a => a.Name));
        var images = new Dictionary<string, (int Width, int Height, byte[] Rows)>(StringComparer.Ordinal);
        (int, int, byte[]) Bmp(string file)
        {
            if (!images.TryGetValue(file, out var x)) { var bmp = AcdTestParser.ReadBmp(Read(file)); Assert.Equal(palette, bmp.Palette); images[file] = x = (bmp.Width, bmp.Height, bmp.Rows); }
            return x;
        }
        (int, int, byte[]) Project(string imageId) { var i = m.Images.Single(x => x.Id == imageId); return (i.Width, i.Height, p.ReadBlob(i.Indices)); }
        for (int ai = 0; ai < m.Animations.Count; ai++)
        {
            var a = m.Animations[ai]; var x = d.Animations[ai];
            if (a.ReturnType == 0) { Assert.Null(x.TransitionType); Assert.Equal(a.ReturnName, x.Return); }
            else { Assert.Equal(a.ReturnType, x.TransitionType); Assert.Null(x.Return); }
            Assert.Equal(a.Frames.Count, x.Frames.Count);
            for (int fi = 0; fi < a.Frames.Count; fi++)
            {
                var f = a.Frames[fi]; var g = x.Frames[fi];
                Assert.Equal(f.DurationTicks, g.Duration);
                Assert.Equal(f.ExitFrame >= 0 ? f.ExitFrame + 1 : null, g.Exit);
                Assert.Equal(f.Branches.Select(v => ((int)(v & 0xffff) + 1, (int)(v >> 16))), g.Branches);
                if (f.SoundId == null) Assert.Null(g.Sound); else Assert.Equal(p.ReadSound(m.Sounds.FindIndex(s => s.Id == f.SoundId)), Read(g.Sound!));
                Assert.Equal(f.Layers.Count, g.Images.Count);
                for (int li = 0; li < f.Layers.Count; li++)
                {
                    Assert.Equal((f.Layers[li].X, f.Layers[li].Y), ((short)g.Images[li].X, (short)g.Images[li].Y));
                    var (w, h, rows) = Bmp(g.Images[li].File); var (pw, ph, prows) = Project(f.Layers[li].ImageId);
                    Assert.Equal((pw, ph), (w, h)); Assert.Equal(prows, rows);
                }
                var mouths = MouthOverlayRecords.Read(f.MouthRecords).Where(r => r.Type <= 6 && r.ImageIndex < m.Images.Count).ToArray();
                Assert.Equal(mouths.Length, g.Mouths.Count);
                for (int mi = 0; mi < mouths.Length; mi++)
                {
                    var r = mouths[mi]; var q = g.Mouths[mi];
                    Assert.Equal(new[] { "Closed", "OpenWide1", "OpenWide2", "OpenWide3", "OpenWide4", "OpenMedium", "OpenNarrow" }[r.Type], q.Type);
                    Assert.Equal((r.X, r.Y, (int)r.ReplaceFlag), ((short)q.X, (short)q.Y, q.Replace));
                    Assert.Equal(Project(m.Images[(int)r.ImageIndex].Id).Item3, Bmp(q.File).Item3);
                }
            }
        }
        // States (ACS stores upper case; ACE upper-cases on build).
        Assert.Equal(m.States.Select(s => s.Name.ToUpperInvariant()), d.States.Select(s => s.Name.ToUpperInvariant()));
        Assert.Equal(m.States.Select(s => string.Join(",", s.Animations).ToUpperInvariant()), d.States.Select(s => string.Join(",", s.Animations).ToUpperInvariant()));
        return (d, report);
    }

    [Fact] public void SyntheticCharacterRoundTripsThroughTheIndependentParser()
    {
        var p = Decompiled(SyntheticAcs.Character(clean: true), "synthetic");
        var (d, report) = RoundTrip(p, Path.Combine(root, "out"));
        Assert.Equal(p.Model.Animations.Count, d.Animations.Count);
        Assert.Contains(d.Animations.SelectMany(a => a.Frames).SelectMany(f => f.Mouths), x => x.Replace == 1);
        Assert.Contains(d.Animations, a => a.Return == "Rest");
        var codes = report.Lossy.Select(l => l.Code).ToHashSet();
        // Known lossy features of this character, each reported.
        Assert.Contains("image-undecodable", codes); Assert.Contains("mouth-anchor", codes); Assert.Contains("state-animation-missing", codes);
        Assert.Contains("image-region", codes);
        Assert.DoesNotContain("text-unrepresentable", codes);
        Assert.True(File.Exists(Path.Combine(root, "out", "export-report.json")));
    }

    [Fact] public void ExportIsDeterministicCrlfAnsiAndUsesSafeRelativePaths()
    {
        var p = Decompiled(SyntheticAcs.Character(clean: true), "det");
        var a = AcdExporter.Export(p, Path.Combine(root, "a")); var b = AcdExporter.Export(p, Path.Combine(root, "b"));
        Assert.Equal(a.Sha256, b.Sha256); Assert.Equal(a.Files, b.Files);
        foreach (string f in a.Files) Assert.Equal(File.ReadAllBytes(Path.Combine(root, "a", Local(f))), File.ReadAllBytes(Path.Combine(root, "b", Local(f))));
        byte[] text = File.ReadAllBytes(a.Acd);
        Assert.DoesNotContain(text.Select((x, i) => (x, i)), t => t.x == 10 && (t.i == 0 || text[t.i - 1] != 13));
        Assert.All(text, x => Assert.True(x is 9 or 10 or 13 || x >= 32, "control byte " + x));
        string ansi = Encoding.Latin1.GetString(text);
        Assert.StartsWith("//-------------------------------------------------------------------//\r\n//\r\n//\tMicrosoft Agent Character Description\r\n//\r\n//\tCharacter Version 2.1\r\n", ansi);
        Assert.DoesNotContain(":\\", ansi); Assert.DoesNotContain("..\\", ansi); Assert.DoesNotContain("/", ansi.Split("\r\n").Where(l => l.Contains("Filename") || l.Contains("SoundEffect")).Aggregate("", (s, l) => s + l));
        Assert.Empty(Directory.GetDirectories(root, ".agentstudio-acd-*"));
    }

    [Fact] public void ExistingProtectedAndOriginalDestinationsAreRefusedWithoutWriting()
    {
        var p = Decompiled(SyntheticAcs.Character(clean: true), "safe");
        string existing = Path.Combine(root, "existing"); Directory.CreateDirectory(existing); File.WriteAllText(Path.Combine(existing, "keep.txt"), "x");
        Assert.Throws<IOException>(() => AcdExporter.Export(p, existing)); Assert.Equal(["keep.txt"], Directory.GetFiles(existing).Select(Path.GetFileName));
        string file = Path.Combine(root, "file"); File.WriteAllText(file, "x"); Assert.Throws<IOException>(() => AcdExporter.Export(p, file)); Assert.Equal("x", File.ReadAllText(file));
        string project = Path.Combine(root, "safe-project");
        Assert.Throws<ArgumentException>(() => AcdExporter.Export(p, Path.Combine(project, "inside"), original: project));
        Assert.False(Directory.Exists(Path.Combine(project, "inside")));
        if (OperatingSystem.IsWindows())
        {
            Assert.Throws<ArgumentException>(() => AcdExporter.Export(p, "C:/Agent/Libraries/acd-forbidden"));
            Assert.Throws<ArgumentException>(() => AcdExporter.Export(p, "C:/Agent/Src/acd-forbidden"));
        }
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => AcdExporter.Export(p, Path.Combine(root, "cancelled"), cancellation: cancel.Token));
        Assert.False(Directory.Exists(Path.Combine(root, "cancelled"))); Assert.Empty(Directory.GetDirectories(root, ".agentstudio-acd-*"));
    }

    [Fact] public void UnrepresentableFeaturesAreReportedNotDropped()
    {
        var p = Decompiled(SyntheticAcs.Character(clean: true), "lossy");
        var m = p.Model;
        m.Animations[0].StoredName = "Different";
        m.Animations[0].Frames[0].DurationTicks = 700;
        m.Animations[0].Frames[1].SoundSentinel = -2;
        m.Animations[0].Tail = [1, 2];
        m.Metadata.Style |= 0x1;
        m.Metadata.Names[0] = m.Metadata.Names[0] with { Name = "Say \"hi\"", Description = "Ω" };
        m.Metadata.Names.Add(new(0x0405, "Džin ěščřžýáíé", "", ""));
        var package = AcdExporter.Build(p);
        var codes = package.Lossy.ToDictionary(l => l.Code);
        foreach (string code in new[] { "animation-stored-name", "frame-duration-range", "frame-sound-sentinel", "animation-tail", "style-unknown-bits", "text-unrepresentable" })
            Assert.True(codes.ContainsKey(code), "missing lossy item " + code);
        Assert.Equal(2, codes["text-unrepresentable"].Count); // the quote (name) and Omega (not in Windows-1252)
        // Czech text is written in Windows-1250, the ANSI code page of LANGID 0x0405 (ACE decodes each DefineInfo with its language's code page).
        var d = AcdTestParser.Parse(package.Text);
        Assert.Equal("Džin ěščřžýáíé", d.Infos.Single(i => i.Language == 0x0405).Name);
        Assert.Equal("Say ?hi?", d.Infos[0].Name);
        Assert.Equal(700, d.Animations[0].Frames[0].Duration);
    }

    [Fact] public void ExitSentinelPredictionFollowsTheObservedAceRule()
    {
        ProjectAnimation A(byte type, params (short Exit, uint[] Branches)[] frames) =>
            new() { Name = "A", StoredName = "A", ReturnType = type, Frames = frames.Select(f => new ProjectFrame { ExitFrame = f.Exit, Branches = f.Branches }).ToList() };
        Assert.Equal([-1, -1], AcdExporter.ExitSentinels(A(2, (-2, []), (-2, []))));                       // no exit branch: −1
        Assert.Equal([-2, -2, -2], AcdExporter.ExitSentinels(A(1, (-1, []), (2, []), (-1, [0x00640000])))); // TransitionType 1: −2
        // −1 where playback can loop before it reaches an exit frame (frame 1 branches back to 0), −2 otherwise; branches of the last frame are not loops.
        Assert.Equal([-1, -1, -2, -2], AcdExporter.ExitSentinels(A(2, (-1, []), (-1, [0x00320000]), (3, []), (-1, [0x00140000]))));
        // Several forward branches that all reach an exit frame or the end keep −2 (GENIUS Greeting).
        Assert.Equal([-2, -2, -2, -2], AcdExporter.ExitSentinels(A(2, (-1, [0x00190002, 0x00190003]), (-1, []), (3, []), (-1, []))));
    }

    [Fact] public void MetadataBlocksAreExportedWithTheKeywordsAceAccepts()
    {
        var p = Decompiled(SyntheticAcs.Character(clean: true), "meta"); var history = new ProjectEditHistory(p.Model);
        Assert.True(p.SetTtsEnabled(history, true)); Assert.True(p.SetBalloonEnabled(history, true));
        Assert.True(p.SetTts(history, CharacterMetadataDefaults.Tts with { Speed = 150, Pitch = 120, Voice = CharacterMetadataDefaults.Tts.Voice! with { LanguageText = "US English", Style = "Casual", Gender = 1, Age = 31 } }));
        Assert.True(p.SetBalloon(history, CharacterMetadataDefaults.Balloon with { FontWeight = 700, UnknownWord2 = 1, FontHeight = -16, ForeColor = 0xC0, BackColor = 0x00FFE0C0 }));
        var (d, report) = RoundTrip(p, Path.Combine(root, "meta-out"));
        Assert.Equal("150", d.Character["TTSSpeed"]); Assert.Equal("\"US English\"", d.Character["TTSLangDialect"]);
        Assert.Equal("BOLD | ITALIC", d.Balloon!["FontStyle"]); Assert.Equal("12", d.Balloon["FontHeight"]); Assert.Equal("000000c0", d.Balloon["ForeColor"]);
        Assert.Contains(report.Lossy, l => l.Code == "balloon-font-height");
    }

    [Fact] public void TheTestParserIsStrict()
    {
        byte[] text = AcdExporter.Build(Decompiled(SyntheticAcs.Character(clean: true), "strict")).Text;
        string valid = Encoding.Latin1.GetString(text);
        AcdTestParser.Parse(text);
        foreach (string broken in new[] { valid.Replace("\r\n", "\n"), valid.Replace("\t\tDuration", "\t\t Duration"), valid.Replace("\tEndFrame", "\t\tEndFrame"),
                     valid.Replace("TransitionType", "Transition"), valid.Replace("\"Images\\", "\"C:\\Images\\"), valid.Replace("\"Images\\", "\"..\\Images\\"), valid[..^1] })
            Assert.Throws<FormatException>(() => AcdTestParser.Parse(Encoding.Latin1.GetBytes(broken)));
    }

    /// <summary>Writes the synthetic characters as ACS files for tools/AcdInterop (ACE builds); skipped unless the variable names a folder.</summary>
    [Fact] public void WritesSyntheticInteropFixturesWhenRequested()
    {
        if (Environment.GetEnvironmentVariable("AGENTSTUDIO_ACD_FIXTURE_OUT") is not { Length: > 0 } output) return;
        Directory.CreateDirectory(output);
        File.WriteAllBytes(Path.Combine(output, "synthetic.acs"), SyntheticAcs.Character(clean: true));
        var p = Decompiled(SyntheticAcs.Character(clean: true), "fixture-meta"); var history = new ProjectEditHistory(p.Model);
        p.SetTtsEnabled(history, true); p.SetBalloonEnabled(history, true);
        p.SetTts(history, CharacterMetadataDefaults.Tts with { Speed = 150, Pitch = 120, Voice = CharacterMetadataDefaults.Tts.Voice! with { LanguageText = "US English", Style = "Casual" } });
        p.SetBalloon(history, CharacterMetadataDefaults.Balloon with { FontWeight = 700, UnknownWord2 = 1 });
        p.Model.Metadata.Names.Add(new(0x0405, "Džin ěščřžýáíé", "Česky", "")); p.Model.Metadata.Names.Add(new(0x0411, "魔人", "", ""));
        string target = Path.Combine(output, "synthetic-meta.acs"); if (File.Exists(target)) File.Delete(target);
        AcsCompiler.Compile(p, target);
    }

    static string Corpus(string name) => Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!, "Best", name + ".acs");

    [CorpusFact] public void GenieAndMerlinRoundTripThroughTheIndependentParser()
    {
        foreach (string name in new[] { "Genie", "Merlin" })
        {
            string project = Path.Combine(root, name); ProjectStore.Decompile(Corpus(name), project); var p = ProjectDocument.Open(project);
            var (d, report) = RoundTrip(p, Path.Combine(root, name + "-acd"));
            Assert.Equal(p.Model.Animations.Sum(a => a.Frames.Count), d.Animations.Sum(a => a.Frames.Count));
            // Every localized name fits the ANSI code page of its language; nothing structural is lossy.
            Assert.DoesNotContain(report.Lossy, l => l.Code is "text-unrepresentable" or "names-code-page" or "image-unreferenced" or "image-order" or "sound-order" or "animation-stored-name" or "frame-duration-range");
            Assert.Equal(p.Model.Images.Count, report.Lossy.Single(l => l.Code == "image-region").Count);
        }
    }

    /// <summary>The Victor ACD of the corpus was written by an independent decompiler from Victor.acs. The export of the same ACS equals it
    /// except for two documented points: FontHeight (the corpus file writes the pixel height 13; ACD FontHeight is a point size, ACE turns 13
    /// into −22 at 120 DPI) and the ColorTable.bmp header (the corpus file's bfOffBits points into its palette).</summary>
    [CorpusFact] public void VictorExportEqualsTheCorpusVictorAcdExceptFontHeightAndColorTableHeader()
    {
        string realDirectory = Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!, "Best", "Victor ACS Decompiled");
        string project = Path.Combine(root, "victor"); ProjectStore.Decompile(Corpus("Victor"), project);
        string output = Path.Combine(root, "victor-acd"); var report = AcdExporter.Export(ProjectDocument.Open(project), output);
        byte[] real = File.ReadAllBytes(Path.Combine(realDirectory, "Victor.acd")), exported = File.ReadAllBytes(report.Acd);
        string[] a = Encoding.Latin1.GetString(real).Split("\r\n"), b = Encoding.Latin1.GetString(exported).Split("\r\n");
        Assert.Equal(a.Length, b.Length);
        var differences = Enumerable.Range(0, a.Length).Where(i => a[i] != b[i]).Select(i => (a[i], b[i])).ToArray();
        Assert.Equal([("\tFontHeight = 13", "\tFontHeight = 10")], differences);
        var realFiles = Directory.EnumerateFiles(realDirectory, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(realDirectory, f)).Where(f => f != "Victor.acd").Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(realFiles, report.Files.Where(f => f is not ("Victor.acd" or "export-report.json")).Order(StringComparer.Ordinal));
        foreach (string f in realFiles.Where(f => f != "Images\\ColorTable.bmp"))
            Assert.True(File.ReadAllBytes(Path.Combine(realDirectory, f)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(output, f))), f);
        var realTable = AcdTestParser.ReadBmpPaletteOnly(File.ReadAllBytes(Path.Combine(realDirectory, "Images", "ColorTable.bmp")));
        Assert.Equal(realTable, AcdTestParser.ReadBmp(File.ReadAllBytes(Path.Combine(output, "Images", "ColorTable.bmp"))).Palette);
    }
}
