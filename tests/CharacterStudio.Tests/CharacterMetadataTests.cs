using System.Buffers.Binary;
using System.Text.Json;
using Xunit;
using CharacterRuntime.Acs;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

/// <summary>Phases 5A–5C: typed TTS/balloon blocks, Character Style editing with atomic blocks, retained disabled configuration, Undo/Redo,
/// persistence, compilation and decompilation (docs/architecture/CharacterMetadataVerification.md).</summary>
public sealed class CharacterMetadataTests : IDisposable
{
    static readonly uint[] Palette = [0x00ff00ff, 0x00102030, 0x00c04010];
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-metadata-" + Guid.NewGuid().ToString("N"));
    public CharacterMetadataTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    static (ProjectDocument Project, ProjectEditHistory History) NewCharacter()
    {
        var p = ProjectDocument.CreateCharacter(new("Metadata", "Metadata fixture.", 16, 12, Palette, 0));
        var h = new ProjectEditHistory(p.Model); string image = p.AddIndexedImage(h, 4, 3, [1, 2, 1, 2, 0, 2, 1, 1, 1, 2, 2, 2]);
        Assert.True(ProjectLayerEditing.Add(p.Model, h, 0, 0, image, 2, 3));
        return (p, new ProjectEditHistory(p.Model));
    }
    static string Json(ProjectDocument p) => JsonSerializer.Serialize(p.Model, ProjectStore.Json);
    static readonly TtsMetadata SampleTts = new(new("CA141FD0-AC7F-11D1-97A3-0060082730FF"), new("CA141FD0-AC7F-11D1-97A3-006008273002"), 150, 110,
        new(0x0809, "US English", 1, 30, "Casual"));
    static readonly BalloonMetadata SampleBalloon = new(3, 32, 0x000000FF, 0x00E1FFFF, 0x00646464, "Comic Sans MS", -16, 700, 0, 1);

    // ---- Codec ----

    [Fact] public void TtsBlockFieldsHaveTheDocumentedOffsetsAndRoundTripExactly()
    {
        byte[] b = CharacterMetadataCodec.Write(SampleTts);
        Assert.Equal(SampleTts.Engine, new Guid(b.AsSpan(0, 16))); Assert.Equal(SampleTts.Mode, new Guid(b.AsSpan(16, 16)));
        Assert.Equal(150, BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(32))); Assert.Equal(110, BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(36)));
        Assert.Equal(1, b[38]); Assert.Equal(0x0809, BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(39)));
        Assert.Equal(10u, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(41))); // "US English": count, 20 bytes, terminator
        int after = 45 + 20 + 2; Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(after))); Assert.Equal(30, BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(after + 2)));
        Assert.Equal(6u, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(after + 4))); Assert.Equal(after + 8 + 12 + 2, b.Length);
        // GUID text is the ACD form (Victor: TTSEngineID = {CA141FD0-AC7F-11D1-97A3-0060082730FF}); bytes are Windows GUID memory order.
        Assert.Equal("D01F14CA7FACD11197A30060082730FF", Convert.ToHexString(b.AsSpan(0, 16)));
        Assert.True(CharacterMetadataCodec.TryReadTts(b, out var back, out var problem)); Assert.Null(problem); Assert.Equal(SampleTts, back);
        Assert.Equal(b, CharacterMetadataCodec.Write(back!));
        // Without the optional part (flag 0): 39 bytes.
        var bare = SampleTts with { Voice = null }; byte[] short39 = CharacterMetadataCodec.Write(bare);
        Assert.Equal(39, short39.Length); Assert.Equal(0, short39[38]);
        Assert.True(CharacterMetadataCodec.TryReadTts(short39, out var bareBack, out _)); Assert.Equal(bare, bareBack);
        // Empty strings are a zero count without terminator (ACS STR).
        byte[] empty = CharacterMetadataCodec.Write(SampleTts with { Voice = SampleTts.Voice! with { LanguageText = "", Style = "" } });
        Assert.Equal(39 + 2 + 4 + 2 + 2 + 4, empty.Length);
    }

    [Fact] public void BalloonBlockFieldsHaveTheDocumentedOffsetsAndRoundTripExactly()
    {
        byte[] b = CharacterMetadataCodec.Write(SampleBalloon);
        Assert.Equal(3, b[0]); Assert.Equal(32, b[1]);
        Assert.Equal(0x000000FFu, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(2))); Assert.Equal(0x00E1FFFFu, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(6)));
        Assert.Equal(0x00646464u, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(10)));
        Assert.Equal(13u, BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(14))); int at = 18 + 26 + 2;
        Assert.Equal(-16, BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at))); Assert.Equal(700, BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at + 4)));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at + 6))); Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at + 8)));
        Assert.Equal(at + 10, b.Length);
        Assert.True(CharacterMetadataCodec.TryReadBalloon(b, out var back, out _)); Assert.Equal(SampleBalloon, back); Assert.Equal(b, CharacterMetadataCodec.Write(back!));
        // COLORREF is 0x00BBGGRR: ACD BackColor 00e1ffff is light yellow (R 255, G 255, B 225); the reserved byte is kept on color edits.
        Assert.Equal("#FFFFE1", CharacterMetadataCodec.ColorText(0x00E1FFFF)); Assert.Equal(((byte)255, (byte)255, (byte)225), CharacterMetadataCodec.Rgb(0x00E1FFFF));
        Assert.Equal(0x7F0000FFu, CharacterMetadataCodec.ColorRef(255, 0, 0, 0x7F123456));
    }

    [Fact] public void MalformedBlocksAreReportedAndNeverGuessed()
    {
        byte[] tts = CharacterMetadataCodec.Write(SampleTts), balloon = CharacterMetadataCodec.Write(SampleBalloon);
        foreach (int length in new[] { 0, 16, 38, 39, 44, tts.Length - 1 }) Assert.False(CharacterMetadataCodec.TryReadTts(tts.AsSpan(0, length), out _, out var p) || p == null);
        Assert.False(CharacterMetadataCodec.TryReadTts([.. tts, 0], out _, out var trailing)); Assert.Contains("unknown bytes", trailing);
        var flag2 = tts.ToArray(); flag2[38] = 2; Assert.False(CharacterMetadataCodec.TryReadTts(flag2, out _, out var flag)); Assert.Contains("flag 2", flag);
        var noNul = balloon.ToArray(); noNul[18 + 26] = 1; Assert.False(CharacterMetadataCodec.TryReadBalloon(noNul, out _, out var nul)); Assert.Contains("NUL", nul);
        var surrogate = balloon.ToArray(); surrogate[18] = 0x00; surrogate[19] = 0xD8; Assert.False(CharacterMetadataCodec.TryReadBalloon(surrogate, out _, out var unpaired)); Assert.Contains("unpaired", unpaired);
        foreach (int length in new[] { 0, 1, 13, 17, balloon.Length - 1 }) Assert.False(CharacterMetadataCodec.TryReadBalloon(balloon.AsSpan(0, length), out _, out _));
        Assert.Throws<ArgumentException>(() => CharacterMetadataCodec.Write(SampleBalloon with { FontName = "\uD800" }));
    }

    [Fact] public void StyleHelpersChangeOnlyTheirOwnBits()
    {
        uint victor = 0x00110220 | 0x80000000; // plus an unknown bit
        Assert.Equal(0x80110210u, CharacterStyle.WithTts(victor, false)); Assert.Equal(victor, CharacterStyle.WithTts(victor, true));
        Assert.Equal(0x80110120u, CharacterStyle.WithBalloon(victor, false)); Assert.Equal(0x80100220u, CharacterStyle.WithFlag(victor, CharacterStyle.SizeToText, false));
        Assert.Equal(0x20u, CharacterStyle.WithTts(0x30, true)); Assert.Equal(0x10u, CharacterStyle.WithTts(0, false)); // both or neither → exactly one
        Assert.Equal(0x80000000u, CharacterStyle.UnknownBits(victor));
    }

    // ---- Every combination: edit, save, reopen, compile, decompile ----

    public static TheoryData<bool, bool> Combinations => new() { { false, false }, { true, false }, { false, true }, { true, true } };

    [Theory, MemberData(nameof(Combinations))]
    public void EveryCombinationSavesReopensCompilesAndDecompiles(bool tts, bool balloon)
    {
        var (p, h) = NewCharacter();
        Assert.Equal(tts, p.SetTtsEnabled(h, tts)); Assert.Equal(balloon, p.SetBalloonEnabled(h, balloon));
        if (tts) Assert.True(p.SetTts(h, SampleTts));
        if (balloon) Assert.True(p.SetBalloon(h, SampleBalloon));
        uint style = (tts ? 0x20u : 0x10u) | (balloon ? 0x200u : 0x100u);
        Assert.Equal(style, p.Model.Metadata.Style);
        Assert.Empty(p.CharacterMetadata.Findings());
        Assert.DoesNotContain(ProjectDiagnostics.Analyze(p), d => d.Code.StartsWith("metadata", StringComparison.Ordinal) || d.Code == "header-convention");

        string saved = Path.Combine(root, "saved"); p.Save(saved); var reopened = ProjectDocument.Open(saved);
        Assert.Equal(Json(p), Json(reopened)); Assert.Equal(p.CharacterMetadata, reopened.CharacterMetadata);

        string acs = Path.Combine(root, "c.acs"); AcsCompiler.Compile(reopened, acs);
        var c = AcsReader.ReadFile(acs); var view = CharacterMetadataView.From(c);
        Assert.Equal(style, c.Style); Assert.Equal(2u, c.UnknownHeader);
        Assert.Equal(tts ? SampleTts : null, view.Tts.Value); Assert.Equal(balloon ? SampleBalloon : null, view.Balloon.Value);
        Assert.Equal(tts, c.RetainedBlocks.Any(b => b.Kind == "tts")); Assert.Equal(balloon, c.RetainedBlocks.Any(b => b.Kind == "balloon"));
        Assert.True(CompilationComparison.Compare(reopened, acs).Equal);

        // Decompile and compile again: identical metadata, identical ACS bytes.
        string project = Path.Combine(root, "decompiled"); ProjectStore.Decompile(acs, project); var d = ProjectDocument.Open(project);
        Assert.All(d.Model.Opaque, o => Assert.False(o.IsAuthored)); // imported blocks: the manifest omits the new member (older versions open it)
        Assert.DoesNotContain("isAuthored", JsonSerializer.Serialize(d.Model.Opaque, ProjectStore.Json));
        Assert.Equal(view, d.CharacterMetadata with { Tts = d.CharacterMetadata.Tts with { IsAuthored = false }, Balloon = d.CharacterMetadata.Balloon with { IsAuthored = false } });
        string again = Path.Combine(root, "again.acs"); AcsCompiler.Compile(d, again);
        Assert.Equal(File.ReadAllBytes(acs), File.ReadAllBytes(again));
    }

    [Fact] public void EveryTransitionIsOneAtomicUndoStep()
    {
        var states = new[] { (false, false), (true, false), (false, true), (true, true) };
        foreach (var from in states)
            foreach (var to in states)
            {
                var (p, h) = NewCharacter(); p.SetTtsEnabled(h, from.Item1); p.SetBalloonEnabled(h, from.Item2);
                string before = Json(p); int undo = 0;
                if (p.SetTtsEnabled(h, to.Item1)) undo++;
                if (p.SetBalloonEnabled(h, to.Item2)) undo++;
                Assert.Equal((from.Item1 != to.Item1 ? 1 : 0) + (from.Item2 != to.Item2 ? 1 : 0), undo);
                var v = p.CharacterMetadata;
                Assert.Equal(to.Item1, v.TtsEnabled); Assert.Equal(to.Item2, v.BalloonEnabled);
                Assert.Equal(to.Item1, v.Tts.State == MetadataBlockState.Active); Assert.Equal(to.Item2, v.Balloon.State == MetadataBlockState.Active);
                if (from.Item1 && !to.Item1) Assert.Equal(MetadataBlockState.Disabled, v.Tts.State);
                Assert.True(HeaderConventions.HasOneBitOfEachStylePair(p.Model.Metadata.Style));
                AcsCompiler.Compile(p, Path.Combine(root, Guid.NewGuid().ToString("N") + ".acs"));
                string after = Json(p);
                for (int i = 0; i < undo; i++) Assert.NotNull(h.Undo());
                Assert.Equal(before, Json(p));
                for (int i = 0; i < undo; i++) Assert.NotNull(h.Redo());
                Assert.Equal(after, Json(p));
            }
    }

    [Fact] public void DisablingRetainsTheConfigurationAndEnablingRestoresIt()
    {
        var (p, h) = NewCharacter();
        Assert.Equal(MetadataBlockState.Absent, p.CharacterMetadata.Tts.State);
        Assert.True(p.SetTtsEnabled(h, true));
        // Enabling without a block creates the corpus default in the same step.
        Assert.Equal(CharacterMetadataDefaults.Tts, p.CharacterMetadata.Tts.Value); Assert.True(p.CharacterMetadata.Tts.IsAuthored);
        Assert.True(p.SetTts(h, CharacterMetadataDefaults.Tts with { Speed = 150 }));
        Assert.True(p.SetTtsEnabled(h, false));
        Assert.Equal(0x110u, p.Model.Metadata.Style);
        var retained = p.CharacterMetadata.Tts; Assert.Equal(MetadataBlockState.Disabled, retained.State); Assert.Equal(150, retained.Value!.Speed);
        Assert.Contains(p.Model.Opaque, o => o.Kind == ProjectDocument.DisabledTtsKind);
        Assert.Throws<InvalidOperationException>(() => p.SetTts(h, SampleTts)); // disabled configuration is not edited

        // Compiled ACS: no TTS block; the editable project keeps it across save and reopen.
        string acs = Path.Combine(root, "off.acs"); AcsCompiler.Compile(p, acs);
        Assert.DoesNotContain(AcsReader.ReadFile(acs).RetainedBlocks, b => b.Kind.StartsWith("tts", StringComparison.Ordinal));
        string saved = Path.Combine(root, "saved"); p.Save(saved); var reopened = ProjectDocument.Open(saved); var h2 = new ProjectEditHistory(reopened.Model);
        Assert.Equal(150, reopened.CharacterMetadata.Tts.Value!.Speed);
        Assert.True(reopened.SetTtsEnabled(h2, true));
        Assert.Equal(150, reopened.CharacterMetadata.Tts.Value!.Speed); Assert.Equal(0x120u, reopened.Model.Metadata.Style);
        Assert.Equal(MetadataBlockState.Active, reopened.CharacterMetadata.Tts.State);
        // Disabling again supersedes nothing that would be lost: the only block is the one being disabled.
        Assert.True(reopened.SetTtsEnabled(h2, false)); Assert.Single(reopened.Model.Opaque, o => o.Kind.StartsWith("tts", StringComparison.Ordinal));
        Assert.False(reopened.SetTtsEnabled(h2, false));
    }

    [Fact] public void FieldEditsAreUndoableMarkTheProjectModifiedAndKeepUnknownFields()
    {
        var (p, h) = NewCharacter(); p.SetBalloonEnabled(h, true); p.SetTtsEnabled(h, true); h.MarkSaved();
        var b = p.CharacterMetadata.Balloon.Value! with { UnknownWord2 = 1 };
        // The editor never changes unknown words itself; a value that already has them keeps them.
        Assert.True(p.SetBalloon(h, b)); Assert.True(h.IsDirty);
        Assert.True(p.SetBalloon(h, p.CharacterMetadata.Balloon.Value! with { FontName = "Arial", FontHeight = -11 }));
        Assert.Equal((ushort)1, p.CharacterMetadata.Balloon.Value!.UnknownWord2);
        Assert.False(p.SetBalloon(h, p.CharacterMetadata.Balloon.Value!)); // unchanged → no Undo step
        var tts = p.CharacterMetadata.Tts.Value!;
        Assert.True(p.SetTts(h, tts with { Voice = tts.Voice! with { Gender = 1, Language = 0x0405 } }));
        Assert.Equal("", p.CharacterMetadata.Tts.Value!.Voice!.LanguageText);
        Assert.Equal("Edit text-to-speech", h.Undo()!.Description); Assert.Equal(tts, p.CharacterMetadata.Tts.Value);
        Assert.Equal("Edit word balloon", h.Undo()!.Description); Assert.Equal("MS Sans Serif", p.CharacterMetadata.Balloon.Value!.FontName);
        h.Undo(); Assert.False(h.IsDirty);
        h.Redo(); h.Redo(); h.Redo(); Assert.Equal("Arial", p.CharacterMetadata.Balloon.Value!.FontName); Assert.Equal((ushort)1, p.CharacterMetadata.Tts.Value!.Voice!.Gender);
        Assert.Throws<ArgumentException>(() => p.SetBalloon(h, b with { FontName = new string('x', 32) }));
        Assert.Throws<ArgumentException>(() => p.SetTts(h, tts with { Voice = tts.Voice! with { Style = "a\0b" } }));
    }

    [Fact] public void StyleFlagsEditOnlyTheirBit()
    {
        var (p, h) = NewCharacter(); p.Model.Metadata.Style |= 0x80000000; h = new ProjectEditHistory(p.Model);
        Assert.True(p.SetStyleFlag(h, CharacterStyle.SizeToText, true)); Assert.Equal(0x80010110u, p.Model.Metadata.Style);
        Assert.True(p.SetStyleFlag(h, CharacterStyle.SystemCharacter, true)); Assert.False(p.SetStyleFlag(h, CharacterStyle.SystemCharacter, true));
        Assert.Throws<ArgumentException>(() => p.SetStyleFlag(h, CharacterStyle.NoAutoHide, true));
        Assert.Throws<ArgumentException>(() => p.SetStyleFlag(h, CharacterStyle.VoiceTts, true));
        h.Undo(); h.Undo(); Assert.Equal(0x80000110u, p.Model.Metadata.Style);
        Assert.Contains(p.CharacterMetadata.Findings(), f => f.Code == "style-unknown-bits");
    }

    [Fact] public void ExistingProjectsAreNeitherNormalizedNorBlockedFromRepair()
    {
        // A project authored before the header conventions (Style 0): opening and inspecting changes nothing.
        var (p, _) = NewCharacter(); p.Model.Metadata.Style = 0;
        string saved = Path.Combine(root, "old"); p.Save(saved); var old = ProjectDocument.Open(saved); string json = Json(old);
        _ = old.CharacterMetadata; _ = old.CharacterMetadata.Findings(); _ = ProjectDiagnostics.Analyze(old);
        Assert.Equal(json, Json(old)); Assert.False(old.CharacterMetadata.TtsEnabled);
        // An explicit edit sets exactly one bit of each pair it touches.
        var h = new ProjectEditHistory(old.Model);
        Assert.True(old.SetTtsEnabled(h, false)); Assert.Equal(0x10u, old.Model.Metadata.Style);
        // A project whose Style claims a balloon without a block (hand-edited): compile is refused, the check explains it, enabling repairs it.
        var (q, _) = NewCharacter(); q.Model.Metadata.Style = 0x310; var hq = new ProjectEditHistory(q.Model);
        Assert.Contains(ProjectDiagnostics.Analyze(q), d => d.Code == "metadata-block" && d.BlocksCompilation);
        Assert.ThrowsAny<AcsFormatException>(() => AcsCompiler.Compile(q, Path.Combine(root, "bad.acs")));
        Assert.True(q.SetBalloonEnabled(hq, true)); Assert.Equal(0x210u, q.Model.Metadata.Style);
        AcsCompiler.Compile(q, Path.Combine(root, "repaired.acs"));
    }

    [Fact] public void ProjectValidationGuardsAuthoredAndDisabledBlocks()
    {
        var (p, h) = NewCharacter(); p.SetTtsEnabled(h, true);
        // A block CharacterStudio wrote carries the new member; imported blocks never do (see the decompile assertions above).
        Assert.Contains("\"isAuthored\": true", Json(p));
        var bad = p.Snapshot(); bad.Model.Opaque.Add(new() { Id = "x", Kind = ProjectDocument.DisabledTtsKind, Data = bad.Model.Opaque[0].Data });
        Assert.ThrowsAny<AcsFormatException>(() => bad.Validate()); // duplicate path or coexisting active/disabled block
        var icon = p.Snapshot(); icon.Model.Opaque[0].Kind = "icon"; Assert.ThrowsAny<AcsFormatException>(() => icon.Validate()); // authored blocks are metadata only
        var offset = p.Snapshot(); offset.Model.Opaque[0].SourceOffset = 7; Assert.ThrowsAny<AcsFormatException>(() => offset.Validate());
    }

    [CorpusFact] public void EveryCorpusTtsAndBalloonBlockReadsAndWritesBackExactly()
    {
        string corpus = Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        var seen = new HashSet<string>(StringComparer.Ordinal); int tts = 0, balloon = 0, unreadable = 0;
        foreach (string file in Directory.EnumerateFiles(corpus, "*.acs", SearchOption.AllDirectories))
        {
            byte[] bytes = File.ReadAllBytes(file); if (!seen.Add(ProjectStore.Hash(bytes))) continue;
            Character c; try { c = AcsReader.Read(bytes); } catch (AcsFormatException) { continue; }
            foreach (var block in c.RetainedBlocks)
            {
                if (block.Kind == "tts") { tts++; if (CharacterMetadataCodec.TryReadTts(block.Bytes, out var v, out _)) Assert.Equal(block.Bytes, CharacterMetadataCodec.Write(v!)); else unreadable++; }
                if (block.Kind == "balloon") { balloon++; if (CharacterMetadataCodec.TryReadBalloon(block.Bytes, out var v, out _)) Assert.Equal(block.Bytes, CharacterMetadataCodec.Write(v!)); else unreadable++; }
            }
            Assert.Equal(CharacterStyle.HasTts(c.Style), c.RetainedBlocks.Any(b => b.Kind == "tts"));
            Assert.Equal(CharacterStyle.HasBalloon(c.Style), c.RetainedBlocks.Any(b => b.Kind == "balloon"));
        }
        // The research scanner's counts (docs/research/AcsFormatSpecification.md §3.2–3.3: 728 TTS, 761 balloon blocks) plus one unique
        // character added to the corpus root on 2026-11-29 (Maltin.acs, one TTS and one balloon block).
        Assert.Equal(729, tts); Assert.Equal(762, balloon); Assert.Equal(0, unreadable);
    }

    [CorpusFact] public void VictorValuesEqualTheIndependentAcdAndAnEditChangesOnlyItsBlock()
    {
        string corpus = Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        string victor = Directory.EnumerateFiles(corpus, "Victor.acs", SearchOption.AllDirectories).First();
        var v = CharacterMetadataView.From(AcsReader.ReadFile(victor));
        // Victor.acd (third-party decompiler): Style = TTS | ROUNDRECT | SIZETOTEXT | SYSTEM_CHAR; TTS IDs, LANGID, gender, age, style;
        // balloon NumLines 2, CharsPerLine 28, MS Sans Serif, FontHeight 13, ForeColor 00000000, BackColor 00e1ffff, BorderColor 00000000.
        Assert.Equal(0x00110220u, v.Style);
        Assert.Equal(new Guid("CA141FD0-AC7F-11D1-97A3-0060082730FF"), v.Tts.Value!.Engine); Assert.Equal(new Guid("CA141FD0-AC7F-11D1-97A3-006008273000"), v.Tts.Value.Mode);
        Assert.Equal(new TtsVoice(0x0409, "", 2, 30, "Business"), v.Tts.Value.Voice);
        Assert.Equal(new BalloonMetadata(2, 28, 0, 0x00E1FFFF, 0, "MS Sans Serif", -13, 400, 0, 0), v.Balloon.Value);

        string project = Path.Combine(root, "victor"); ProjectStore.Decompile(victor, project); var p = ProjectDocument.Open(project); var h = new ProjectEditHistory(p.Model);
        string unchanged = Path.Combine(root, "unchanged.acs"); AcsCompiler.Compile(p, unchanged);
        Assert.True(p.SetBalloon(h, p.CharacterMetadata.Balloon.Value! with { FontName = "Arial", Lines = 3 }));
        string edited = Path.Combine(root, "edited.acs"); AcsCompiler.Compile(p, edited);
        var a = AcsReader.ReadFile(unchanged); var b = AcsReader.ReadFile(edited);
        // Unchanged compilation keeps the imported blocks byte-exact.
        Assert.Equal(AcsReader.ReadFile(victor).RetainedBlocks.Single(x => x.Kind == "balloon").Bytes, a.RetainedBlocks.Single(x => x.Kind == "balloon").Bytes);
        Assert.Equal(AcsReader.ReadFile(victor).RetainedBlocks.Single(x => x.Kind == "tts").Bytes, a.RetainedBlocks.Single(x => x.Kind == "tts").Bytes);
        // The edit changes exactly the balloon block (header grows by the longer name) and nothing else.
        var before = CharacterMetadataView.From(a).Balloon.Value!; var after = CharacterMetadataView.From(b).Balloon.Value!;
        Assert.Equal(before with { FontName = "Arial", Lines = 3 }, after);
        Assert.Equal(a.Sections[0].Size - 2 * ("MS Sans Serif".Length - "Arial".Length), b.Sections[0].Size);
        Assert.True(("MS Sans Serif".Length - "Arial".Length) > 0);
        Assert.Equal(a.RetainedBlocks.Where(x => x.Kind != "balloon").Select(x => Convert.ToHexString(x.Bytes)), b.RetainedBlocks.Where(x => x.Kind != "balloon").Select(x => Convert.ToHexString(x.Bytes)));
        Assert.Equal(a.Animations.Length, b.Animations.Length); Assert.Equal(a.Names, b.Names); Assert.Equal(a.Palette, b.Palette); Assert.Equal(a.Style, b.Style);
        for (int i = 0; i < a.Images.Length; i++) Assert.Equal(a.Images[i].Block.Size, b.Images[i].Block.Size);
        Assert.True(CompilationComparison.Compare(p, edited).Equal);
    }
}
