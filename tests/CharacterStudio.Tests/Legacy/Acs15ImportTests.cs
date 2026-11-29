using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;
using Xunit;

namespace CharacterStudio.Tests.Legacy;

/// <summary>Phases L4–L5 on synthetic fixtures: ACS 1.5 → editable project (schema, dedupe, synthesized records, provenance, report,
/// partial-import confirmation) → ACS 2.1 with the unchanged compiler, checked against the legacy source.</summary>
public sealed class Acs15ImportTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-acs15-" + Guid.NewGuid().ToString("N"));
    public Acs15ImportTests() => Directory.CreateDirectory(root);
    public void Dispose() => Directory.Delete(root, true);
    string Write(string name, byte[] bytes) { string path = Path.Combine(root, name); File.WriteAllBytes(path, bytes); return path; }
    static string H(RgbaBitmap b) => Convert.ToHexString(SHA256.HashData(b.ToArray()));

    [Fact]
    public void ImportFollowsTheConventionsAndDeduplicatesByExactContent()
    {
        var c = Acs15Fixtures.Full131();
        string source = Write("fixture131.acs", Acs15Fixtures.File(c)), dir = Path.Combine(root, "project");
        var model = ProjectStore.Decompile(source, dir); // the normal decompile entry point recognizes ACS 1.5
        var p = ProjectDocument.Open(dir); var m = p.Model;
        Assert.Equal("acs15", m.SourceFormat); Assert.Equal(ProjectStore.Hash(File.ReadAllBytes(source)), m.SourceSha256); Assert.Equal(new FileInfo(source).Length, m.SourceBytes);
        Assert.Equal((2, 1, 2u, c.Style), (m.Metadata.Major, m.Metadata.Minor, m.Metadata.UnknownHeader, m.Metadata.Style));
        Assert.Equal(new LocalizedName(0x0409, c.Name, c.Description, ""), Assert.Single(m.Metadata.Names));
        Assert.Equal("1.31", m.Legacy!.Version); Assert.Equal(c.Style, m.Legacy.Style); Assert.Equal("00000100", m.Legacy.BalloonTail);
        Assert.Equal(7, m.Legacy.Streams.Count); Assert.All(m.Legacy.Streams, s => Assert.Equal("imported", s.Status));
        // 10 frame image records → 7 distinct; 13 mouth bitmaps → 7 distinct; 3 sound records → 2 distinct
        Assert.Equal(14, m.Images.Count); Assert.Equal(2, m.Sounds.Count);
        Assert.Equal(9, m.Legacy.Origins.Count(o => o.Kind == "frame-image")); Assert.Equal(13, m.Legacy.Origins.Count(o => o.Kind == "mouth-image")); Assert.Equal(3, m.Legacy.Origins.Count(o => o.Kind == "sound"));
        Assert.Contains(m.Legacy.UnknownValues, v => v.Field == "empty-mouth-record" && v.Value == 6);
        Assert.All(m.Images, i => Assert.Equal(0u, i.SourceOffset));
        var show = m.Animations[0]; var idle = m.Animations[2];
        Assert.Equal(show.Frames[0].Layers[0].ImageId, idle.Frames[0].Layers[0].ImageId); // the image shared between two streams
        Assert.Equal(idle.Frames[0].Layers[0].ImageId, idle.Frames[1].Layers[0].ImageId); // and duplicated within one
        Assert.Equal(show.Frames[2].SoundId, idle.Frames[2].SoundId);
        Assert.Equal(((byte)0, "IdleReturn"), (idle.ReturnType, idle.ReturnName)); Assert.Equal((byte)2, show.ReturnType);
        Assert.All(m.Animations.SelectMany(a => a.Frames), f => Assert.Equal(-1, f.ExitFrame));
        Assert.Empty(m.Animations[4].Frames[1].Layers);
        Assert.Empty(m.Animations[6].Frames);
        var mouths = MouthOverlayRecords.Read(m.Animations[1].Frames[0].MouthRecords);
        Assert.Equal(7, mouths.Count); Assert.All(mouths, r => Assert.Equal((0, 0, 0), (r.UnknownX, r.UnknownY, r.ReplaceFlag)));
        // Synthesized ACS 2.x image records decode to exactly the indices; frame images carry the legacy RGNDATA verbatim.
        var legacy = Acs15Document.Open(File.ReadAllBytes(source), "x");
        foreach (var image in m.Images)
        {
            var (w, h, indices) = ProjectStore.ReadIndices(p.ReadBlob(image.Original), new());
            Assert.Equal(p.ReadBlob(image.Indices), indices);
        }
        var frameImage = m.Images[0]; byte[] record = p.ReadBlob(frameImage.Original);
        ImageRecordFormat.TryReadHeader(record, out var header); byte[] suffix = ImageRecordFormat.Suffix(record, header).ToArray();
        Assert.Equal(legacy.ReadRegion(0), ImageCompression.Decode(suffix[8..], BinaryPrimitives.ReadInt32LittleEndian(suffix.AsSpan(4))));
        // Converted metadata blocks
        var tts = p.CharacterMetadata.Tts.Value!; Assert.Null(tts.Voice);
        var balloon = p.CharacterMetadata.Balloon.Value!; Assert.Equal((ushort)1, balloon.UnknownWord2);
        Assert.All(m.Opaque, o => Assert.True(o.IsAuthored));
        // The report travels with the project and the decompile report.
        var report = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir, "decompile-report.json")));
        Assert.Equal("acs15", report.RootElement.GetProperty("sourceFormat").GetString());
        Assert.Equal("1.31", report.RootElement.GetProperty("legacy").GetProperty("version").GetString());
        Assert.Contains(m.Legacy.Conventions, s => s.Contains("0x0409"));
        Assert.Contains(m.Legacy.Findings, s => s.Contains("'Wave' returns to 'Missing'"));
        Assert.Contains(p.Warnings, w => w.Contains("State 'Idling' unresolved/ambiguous animation 'Missing'"));
        Assert.Equal(model.SourceSha256, m.SourceSha256);
    }

    [Fact]
    public void Version130ClearsTheLegacyStyleBitAndExtendsTheBalloonTail()
    {
        string source = Write("fixture130.acs", Acs15Fixtures.File(Acs15Fixtures.Legacy130())), dir = Path.Combine(root, "p130");
        ProjectStore.Decompile(source, dir); var p = ProjectDocument.Open(dir);
        Assert.Equal(0x220u, p.Model.Metadata.Style); Assert.Equal(0x1220u, p.Model.Legacy!.Style); Assert.Equal("000000", p.Model.Legacy.BalloonTail);
        var balloon = p.CharacterMetadata.Balloon.Value!;
        Assert.Equal(((ushort)0, (ushort)0), (balloon.UnknownWord1, balloon.UnknownWord2));
        Assert.Contains(p.Model.Legacy.Conventions, s => s.Contains("0x1000"));
        var plain = Path.Combine(root, "plain"); ProjectStore.Decompile(Write("plain.acs", Acs15Fixtures.File(Acs15Fixtures.Plain131())), plain);
        var q = ProjectDocument.Open(plain); Assert.Empty(q.Model.Opaque); Assert.Equal(0x110u, q.Model.Metadata.Style);
    }

    [Fact]
    public void PartialImportRequiresExplicitConfirmationAndReportsEveryOmission()
    {
        string source = Write("damaged.acs", Acs15Fixtures.File(Acs15Fixtures.Damaged131())), dir = Path.Combine(root, "partial");
        var refused = Assert.Throws<AcsFormatException>(() => ProjectStore.Decompile(source, dir));
        Assert.Equal("legacy-partial", refused.Code); Assert.Contains("Show, MoveReturn, Broken, Flagged", refused.Message);
        Assert.False(Directory.Exists(dir));
        var report = LegacyImport.Inspect(source);
        Assert.True(report.IsPartial); Assert.False(Directory.Exists(dir));
        Assert.Equal(["Move", "Checked", "Fine"], report.ImportedAnimations);
        Assert.Equal(4, report.Unavailable.Count);
        Assert.Contains(report.MissingStateTargets, s => s.Contains("'Show'") && s.Contains("damaged"));
        Assert.Contains(report.MissingReturnTargets, s => s.Contains("'Move' returns to 'MoveReturn'"));
        Assert.Contains(report.UnknownValues, v => v.Field == "frame-word-6" && v.Value == 3);
        Assert.Contains(report.UnknownValues, v => v.Field == "mouth-flag" && v.Value == 1);
        Assert.Contains(report.Findings, f => f.Contains("0xDEADBEEF"));
        var (model, _) = LegacyImport.Decompile(source, dir, new(AllowPartial: true));
        Assert.Equal(4, model.Legacy!.Streams.Count(s => s.Status == "omitted"));
        Assert.Contains(model.Legacy.Findings, f => f.StartsWith("Partial import confirmed"));
        var p = ProjectDocument.Open(dir);
        Assert.Equal(["Showing", "Moving"], p.Model.States.Select(s => s.Name)); Assert.Equal(["Show"], p.Model.States[0].Animations); // kept verbatim
        string output = Path.Combine(root, "partial.acs"); AcsCompiler.Compile(p, output);
        Assert.Equal(["Move", "Checked", "Fine"], AcsReader.ReadFile(output).Animations.Select(a => a.Name));
    }

    /// <summary>The L5 comparison: every field and pixel of the legacy source against the compiled ACS 2.1 file, with each approved
    /// conversion convention accounted for explicitly.</summary>
    internal static void AssertCompiledMatchesLegacy(Acs15Document legacy, string compiled)
    {
        var acs = AcsDocument.Open(compiled); var a2 = acs.Character; var a1 = legacy.Character;
        Assert.Equal((2, 1, 2u, Acs15Conversion.ConvertedStyle(legacy.Header.Style)), (a2.Major, a2.Minor, a2.UnknownHeader, a2.Style)); // conventions
        Assert.Equal((a1.Width, a1.Height, a1.TransparentIndex, a1.Id), (a2.Width, a2.Height, a2.TransparentIndex, a2.Id));
        Assert.Equal(a1.Names, a2.Names); Assert.Equal(a1.Palette, a2.Palette);
        Assert.Equal(legacy.Header.States.Select(s => s.Name + ":" + string.Join(",", s.Animations)), a2.States.Select(s => s.Key + ":" + string.Join(",", s.Value)));
        Assert.Equal(a1.RetainedBlocks.Select(b => (b.Kind, Convert.ToHexString(b.Bytes))), a2.RetainedBlocks.Where(b => b.Kind is "tts" or "balloon").Select(b => (b.Kind, Convert.ToHexString(b.Bytes))));
        Assert.Equal(a1.Animations.Select(x => x.Name), a2.Animations.Select(x => x.Name));
        using var r1 = new CharacterResources(new Acs15CharacterSource(legacy)); using var r2 = new CharacterResources(new AcsCharacterSource(acs));
        for (int i = 0; i < a1.Animations.Length; i++)
        {
            var x = a1.Animations[i]; var y = a2.Animations[i];
            Assert.Equal((x.Name, x.ReturnType, x.ReturnName, x.Frames.Length), (y.StoredName, y.ReturnType, y.ReturnName, y.Frames.Length));
            for (int f = 0; f < x.Frames.Length; f++)
            {
                var fx = x.Frames[f]; var fy = y.Frames[f];
                Assert.Equal((fx.DurationTicks, fx.ExitFrame, fx.Layers.Length), (fy.DurationTicks, fy.ExitFrame, fy.Layers.Length));
                Assert.Equal(fx.Branches, fy.Branches);
                Assert.Equal(H(r1.ComposeFrame(i, f)), H(r2.ComposeFrame(i, f)));
                Assert.Equal(fx.Sound < 0, fy.Sound < 0);
                if (fx.Sound >= 0) Assert.Equal(legacy.ReadSoundBytes(fx.Sound), acs.ReadSoundBytesForTest(fy.Sound, compiled));
                var mx = MouthOverlayRecords.Read(fx.MouthOverlayBytes); var my = MouthOverlayRecords.Read(fy.MouthOverlayBytes);
                Assert.Equal(mx.Select(m => (m.Type, m.X, m.Y, m.UnknownX, m.UnknownY, m.ReplaceFlag)), my.Select(m => (m.Type, m.X, m.Y, m.UnknownX, m.UnknownY, m.ReplaceFlag)));
                foreach (var m in mx)
                {
                    Assert.Equal(H(legacy.DecodeImage(m.Image)), H(acs.DecodeImage(my.Single(n => n.Type == m.Type).Image)));
                    Assert.Equal(H(r1.ComposeMouthFrame(i, f, (MouthShape)m.Type)), H(r2.ComposeMouthFrame(i, f, (MouthShape)m.Type)));
                }
            }
        }
    }

    [Theory]
    [InlineData("fixture131")]
    [InlineData("fixture130")]
    [InlineData("plain131")]
    [InlineData("fixture131-cfb4")]
    [InlineData("fixture131-difat")]
    public void CompiledAcs21MatchesTheLegacySource(string fixture)
    {
        byte[] bytes = Acs15Fixtures.All().Single(f => f.Name == fixture + ".acs").Bytes;
        string source = Write(fixture + ".acs", bytes), dir = Path.Combine(root, fixture), output = Path.Combine(root, fixture + "-21.acs");
        ProjectStore.Decompile(source, dir); var p = ProjectDocument.Open(dir);
        var result = AcsCompiler.Compile(p, output);
        Assert.True(CompilationComparison.Compare(p, output).Equal);
        AssertCompiledMatchesLegacy(Acs15Document.Open(bytes, source), output);
        // Deterministic and independent of the source file after import.
        Assert.Equal(result.Sha256, AcsCompiler.Compile(ProjectDocument.Open(dir), Path.Combine(root, fixture + "-again.acs")).Sha256);
        var verify = ProjectComparison.Compare(source, dir); Assert.True(verify.Equal, JsonSerializer.Serialize(verify.Differences));
    }

    [Fact]
    public void ImportedProjectsEditSaveReopenUndoAndRecompile()
    {
        string source = Write("fixture131.acs", Acs15Fixtures.File(Acs15Fixtures.Full131())), dir = Path.Combine(root, "edit");
        ProjectStore.Decompile(source, dir); var p = ProjectDocument.Open(dir); var history = new ProjectEditHistory(p.Model);
        // frame duration, metadata, palette, pixels, mouth position, then Undo/Redo
        Assert.True(history.SetDuration(0, 1, 33));
        Assert.True(p.SetBalloon(history, p.CharacterMetadata.Balloon.Value! with { Lines = 3 }));
        Assert.True(p.SetPaletteColors(history, new Dictionary<int, uint> { [20] = 0x00123456 }));
        var image = p.Model.Images[0]; var before = p.CaptureAssetState();
        p.ValidatePixelEditing(image.Id); p.SetIndexedPixel(image.Id, 11, 9, 25); var after = p.CaptureAssetState(); p.RestoreAssetState(before);
        Assert.True(history.ApplyMutation(0, 0, "Pixel", () => p.RestoreAssetState(after), () => p.RestoreAssetState(before), pixelsChanged: true));
        Assert.True(p.OffsetMouthOverlays(history, 1, 0, 1, 0));
        string saved = Path.Combine(root, "edit-saved"); p.Save(saved);
        var reopened = ProjectDocument.Open(saved);
        Assert.Equal("acs15", reopened.Model.SourceFormat); Assert.Equal(JsonSerializer.Serialize(p.Model.Legacy), JsonSerializer.Serialize(reopened.Model.Legacy));
        string output = Path.Combine(root, "edited.acs"); AcsCompiler.Compile(reopened, output);
        Assert.True(CompilationComparison.Compare(reopened, output).Equal);
        var compiled = AcsDocument.Open(output);
        Assert.Equal(33, compiled.Character.Animations[0].Frames[1].DurationTicks);
        Assert.Equal(3, CharacterMetadataCodec.Balloon(compiled.Character, out _)!.Lines);
        Assert.Equal(0x00123456u, compiled.Character.Palette[20]);
        Assert.Equal(9, MouthOverlayRecords.Read(compiled.Character.Animations[1].Frames[0].MouthOverlayBytes)[0].X);
        // The edited image got a regenerated canonical region that matches its new silhouette.
        byte[] record = File.ReadAllBytes(output); var block = compiled.Character.Images[0].Block;
        var raw = record.AsSpan((int)block.Offset, (int)block.Size); ImageRecordFormat.TryReadHeader(raw, out var header);
        var indices = reopened.ReadBlob(reopened.Model.Images[0].Indices);
        AuxiliaryImageRegion.ValidateSource(ImageRecordFormat.Suffix(raw, header).ToArray(), indices, header.Width, header.Height, compiled.Character.TransparentIndex);
        // Undo everything: the project returns to the imported state and compiles to the same bytes as the unedited import.
        while (history.CanUndo) history.Undo();
        string undone = Path.Combine(root, "undone.acs"), fresh = Path.Combine(root, "fresh.acs");
        AcsCompiler.Compile(p, undone); AcsCompiler.Compile(ProjectDocument.Open(dir), fresh);
        Assert.Equal(ProjectStore.Hash(File.ReadAllBytes(fresh)), ProjectStore.Hash(File.ReadAllBytes(undone)));
        while (history.CanRedo) history.Redo();
        Assert.Equal(33, p.Model.Animations[0].Frames[1].DurationTicks);
    }

    [Fact]
    public void UnchangedAcs2ProjectsHaveNoLegacyMembers()
    {
        string source = Write("baseline.acs", Baseline.SyntheticAcs.Character(clean: true)), dir = Path.Combine(root, "acs2");
        ProjectStore.Decompile(source, dir);
        string manifest = File.ReadAllText(Path.Combine(dir, ProjectStore.ManifestName)), report = File.ReadAllText(Path.Combine(dir, "decompile-report.json"));
        Assert.DoesNotContain("sourceFormat", manifest); Assert.DoesNotContain("legacy", manifest, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("legacy", report, StringComparison.OrdinalIgnoreCase); Assert.DoesNotContain("sourceFormat", report);
    }

    [Fact]
    public void ManipulatedLegacyProvenanceIsRefusedOnOpen()
    {
        string source = Write("plain.acs", Acs15Fixtures.File(Acs15Fixtures.Plain131())), dir = Path.Combine(root, "tamper");
        ProjectStore.Decompile(source, dir);
        string path = Path.Combine(dir, ProjectStore.ManifestName); string json = File.ReadAllText(path);
        foreach (var (from, to) in new[] { ("\"sourceFormat\": \"acs15\"", "\"sourceFormat\": \"acs9\""), ("\"version\": \"1.31\"", "\"version\": \"1.29\""), ("\"status\": \"imported\"", "\"status\": \"guessed\"") })
        {
            Assert.Contains(from, json);
            File.WriteAllText(path, json.Replace(from, to));
            Assert.Equal("project-validation", Assert.Throws<AcsFormatException>(() => ProjectDocument.Open(dir)).Code);
        }
        File.WriteAllText(path, json); ProjectDocument.Open(dir);
    }
}

static class CompiledSounds
{
    /// <summary>The sound bytes of a compiled ACS 2.x file (the record bytes are the sound file).</summary>
    public static byte[] ReadSoundBytesForTest(this AcsDocument document, int index, string path)
    {
        var block = document.Character.Sounds[index].Block;
        return File.ReadAllBytes(path).AsSpan((int)block.Offset, (int)block.Size).ToArray();
    }
}
