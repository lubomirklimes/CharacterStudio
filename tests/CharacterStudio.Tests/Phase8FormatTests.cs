using System.Buffers.Binary;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

/// <summary>Phase 8 format/authoring refinements from the phase 7D evidence (MicrosoftAgentDiagnostics\phase7d\FinalImplementationRecommendations.md
/// §2): F1 mouth record image index (u32), F5 Style validity and the explicit Style repair, A3/A4 informational branch/exit diagnostics.</summary>
public sealed class Phase8FormatTests : IDisposable
{
    static readonly uint[] Palette = [0x00ff00ff, 0x00102030, 0x00c04010];
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-phase8-" + Guid.NewGuid().ToString("N"));
    public Phase8FormatTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    static (ProjectDocument Project, ProjectEditHistory History) NewCharacter(int images = 1)
    {
        var p = ProjectDocument.CreateCharacter(new("Phase8", "Phase 8 fixture.", 16, 12, Palette, 0));
        var h = new ProjectEditHistory(p.Model); string image = "";
        for (int i = 0; i < images; i++) image = p.AddIndexedImage(h, 4, 3, [1, 2, 1, 2, 0, 2, 1, 1, 1, 2, 2, (byte)(i % 2 + 1)]);
        Assert.True(ProjectLayerEditing.Add(p.Model, h, 0, 0, p.Model.Images[0].Id, 2, 3));
        return (p, new ProjectEditHistory(p.Model));
    }

    // ---------------------------------------------------------------------------------------------------------------- F1

    [Fact] public void MouthRecordImageIndexIsOneLittleEndianU32AndRoundTrips()
    {
        var record = new MouthOverlayRecord(3, 1, 0x00012345u, -4, 7, 11, -12);
        byte[] bytes = new byte[14]; MouthOverlayRecords.Write(record, bytes);
        Assert.Equal(new byte[] { 3, 1, 0x45, 0x23, 0x01, 0x00, 0xFC, 0xFF, 7, 0, 11, 0, 0xF4, 0xFF }, bytes);
        Assert.Equal(record, Assert.Single(MouthOverlayRecords.Read(bytes)));
        Assert.Equal((ushort)0x2345, record.Image); // the low 16 bits (compatibility view)
        // Below 65,536 the index occupies +2/+3 only and +4/+5 stay 0, as before F1.
        var small = record with { ImageIndex = 0xFFFF }; MouthOverlayRecords.Write(small, bytes); Assert.Equal(new byte[] { 0xFF, 0xFF, 0, 0 }, bytes[2..6]);
        // The authoring path writes the u32 index and the compiler keeps the record bytes.
        var (p, _) = NewCharacter(images: 2);
        p.SetMouthOverlay(0, 0, MouthShape.Closed, p.Model.Images[1].Id, 1, 2, false);
        byte[] raw = p.Model.Animations[0].Frames[0].MouthRecords;
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(2)));
        string output = Path.Combine(root, "mouth.acs"); AcsCompiler.Compile(p, output);
        Assert.Equal(raw, AcsReader.ReadFile(output).Animations[0].Frames[0].MouthOverlayBytes);
        Assert.Equal(1u, Assert.Single(MouthOverlayRecords.Read(AcsReader.ReadFile(output).Animations[0].Frames[0].MouthOverlayBytes)).ImageIndex);
    }

    [Fact] public void MouthRecordWithByte4SetInATwoImageCharacterIsNotDrawnAndDiagnosed()
    {
        var (p, _) = NewCharacter(images: 2); Assert.Equal(2, p.Model.Images.Count);
        p.SetMouthOverlay(0, 0, MouthShape.Closed, p.Model.Images[1].Id, 1, 2, false);
        var frame = p.Model.Animations[0].Frames[0]; frame.MouthRecords[4] = 1; byte[] raw = frame.MouthRecords.ToArray(); // index 0x10001
        var record = Assert.Single(MouthOverlayRecords.Read(raw)); Assert.Equal(0x10001u, record.ImageIndex);
        // The rule: out of range for 2 images (and for the 16-bit range), so not drawn.
        var check = MouthEligibility.Check([record], MouthShape.Closed, 1, p.Model.Images.Count);
        Assert.True(check.ImageOutOfRange); Assert.False(check.CanDraw);
        Assert.False(MouthEligibility.Check([record], MouthShape.Closed, 1).CanDraw);
        Assert.False(MouthEligibility.IsRenderable(record, p.Model.Images.Count));
        Assert.Throws<NotSupportedException>(() => p.DecodeMouthFrame(0, 0, MouthShape.Closed));
        // Diagnostic, not a refusal: the record is kept and compiled unchanged.
        var d = Assert.Single(ProjectDiagnostics.Analyze(p), x => x.Code == MouthEligibility.ImageOutOfRangeCode);
        Assert.Equal("mouth-image-out-of-range", d.Code); Assert.False(d.BlocksCompilation); Assert.Equal((0, 0), (d.Animation, d.Frame));
        Assert.Contains("65537", d.Message);
        Assert.DoesNotContain(ProjectDiagnostics.Analyze(p), x => x.Code == "mouth-record");
        Assert.Throws<NotSupportedException>(() => p.EditableMouthOverlays(0, 0)); // read-only, kept verbatim
        string output = Path.Combine(root, "out-of-range.acs"); AcsCompiler.Compile(p, output);
        Assert.Equal(raw, AcsReader.ReadFile(output).Animations[0].Frames[0].MouthOverlayBytes);
        var acs = AcsDocument.Open(output);
        Assert.Throws<NotSupportedException>(() => acs.DecodeMouthFrame(0, 0, MouthShape.Closed));
        Assert.Throws<NotSupportedException>(() => new AcsCanvasRenderer(acs).RenderMouth(0, 0, MouthShape.Closed, false));
        // The same record with +4 = 0 draws: nothing else changed.
        frame.MouthRecords[4] = 0; Assert.Equal(16, p.DecodeMouthFrame(0, 0, MouthShape.Closed).Bitmap.Width);
        Assert.DoesNotContain(ProjectDiagnostics.Analyze(p), x => x.Code == MouthEligibility.ImageOutOfRangeCode);
    }

    [Fact] public void MouthIndexAboveSixteenBitsIsDrawableWhenTheCountAllowsIt()
    {
        var record = new MouthOverlayRecord(0, 0, 0x10005u, 0, 0, 0, 0);
        Assert.True(MouthEligibility.Check([record], MouthShape.Closed, 1, 65545).CanDraw);   // 7D d2: 65,545 images, +4 = 1
        Assert.False(MouthEligibility.Check([record], MouthShape.Closed, 1, 65541).CanDraw);  // index == count
        Assert.False(MouthEligibility.Check([record], MouthShape.Closed, 1).CanDraw);         // callers without the count: 16-bit range
        Assert.True(MouthEligibility.Check([record with { ImageIndex = 5 }], MouthShape.Closed, 1).CanDraw);
    }

    // ---------------------------------------------------------------------------------------------------------------- F5

    [Theory]
    [InlineData(0x00000000u, true)] [InlineData(0x00000010u, true)] [InlineData(0x00000020u, true)] // no balloon bit
    [InlineData(0x00000330u, true)]                                                                  // both balloon and both voice bits
    [InlineData(0x00000130u, true)]                                                                  // both voice bits
    [InlineData(0x00000100u, false)] [InlineData(0x00000110u, false)] [InlineData(0x80010110u, false)] // neither voice bit is fine
    public void NativeStyleRuleMatchesMicrosoftAgent61(uint style, bool refused)
    {
        Assert.Equal(refused, HeaderConventions.NativeStyleProblems(style).Count > 0);
    }

    [Fact] public void StyleRepairSetsOnlyTheMissingOffBits()
    {
        Assert.Equal(0x110u, HeaderConventions.RepairStyle(0));
        Assert.Equal(0x110u, HeaderConventions.RepairStyle(0x10));
        Assert.Equal(0x120u, HeaderConventions.RepairStyle(0x20));          // the voice bit present is kept
        Assert.Equal(0x80010110u, HeaderConventions.RepairStyle(0x80010000)); // unrelated and unknown bits are kept
        Assert.Equal(0x100u, HeaderConventions.RepairStyle(0x100));         // valid: nothing to repair
        Assert.Equal(0x330u, HeaderConventions.RepairStyle(0x330));         // both bits: not a missing-bit repair
    }

    [Fact] public void InvalidStyleBlocksCompileAndRepairIsOneUndoableStep()
    {
        var (p, _) = NewCharacter(); p.Model.Metadata.Style = 0;
        string saved = Path.Combine(root, "legacy"); p.Save(saved); var old = ProjectDocument.Open(saved); string before = Json(old);
        // Opening and analysing never migrates.
        var finding = Assert.Single(old.CharacterMetadata.Findings(), f => f.Code == "style-invalid");
        Assert.Equal(DiagnosticSeverity.Error, finding.Severity); Assert.Contains("Repair Style", finding.Message); Assert.Contains("0x00000110", finding.Message);
        Assert.Contains(ProjectDiagnostics.Analyze(old), d => d.Code == "style-invalid" && d.BlocksCompilation);
        var error = Assert.ThrowsAny<AcsFormatException>(() => AcsCompiler.Compile(old, Path.Combine(root, "refused.acs")));
        Assert.Contains("0x80070570", error.Message); Assert.False(File.Exists(Path.Combine(root, "refused.acs")));
        Assert.Equal(before, Json(old)); Assert.Equal(0u, old.Model.Metadata.Style);
        // Structure editing stays available on such a project (the check is compile-only).
        var h = new ProjectEditHistory(old.Model); old.InsertBlankFrame(h, 0, 1); h.Undo(); Assert.False(h.IsDirty);

        Assert.True(old.CanRepairStyle);
        var opaque = old.Model.Opaque.ToList();
        Assert.True(old.RepairStyle(h)); Assert.Equal(0x110u, old.Model.Metadata.Style); Assert.True(h.IsDirty);
        Assert.Equal(opaque, old.Model.Opaque); Assert.False(old.CanRepairStyle); Assert.False(old.RepairStyle(h));
        Assert.DoesNotContain(old.CharacterMetadata.Findings(), f => f.Code == "style-invalid");
        h.Undo(); Assert.Equal(0u, old.Model.Metadata.Style); Assert.False(h.IsDirty);
        h.Redo(); Assert.Equal(0x110u, old.Model.Metadata.Style);
        string output = Path.Combine(root, "repaired.acs"); AcsCompiler.Compile(old, output); Assert.Equal(0x110u, AcsReader.ReadFile(output).Style);
        // The saved original folder is untouched.
        Assert.Equal(0u, ProjectDocument.Open(saved).Model.Metadata.Style);
    }

    [Fact] public void StyleBlockAgreementAndBothBitsAreRefusedByCompile()
    {
        foreach (uint style in new uint[] { 0x130, 0x310, 0x30 })
        {
            var (p, _) = NewCharacter(); p.Model.Metadata.Style = style;
            Assert.Contains(ProjectDiagnostics.Analyze(p), d => d.BlocksCompilation && d.Code is "style-invalid" or "metadata-block");
            Assert.ThrowsAny<AcsFormatException>(() => AcsCompiler.Compile(p, Path.Combine(root, $"bad-{style:X}.acs")));
            Assert.Equal(style == 0x30, p.CanRepairStyle); // only a missing balloon bit is a documented repair
        }
        var (q, _) = NewCharacter(); q.Model.Metadata.Style = 0x100; // neither voice bit, no blocks: accepted natively (7C N10)
        Assert.DoesNotContain(ProjectDiagnostics.Analyze(q), d => d.BlocksCompilation);
        AcsCompiler.Compile(q, Path.Combine(root, "style100.acs"));
    }

    // ---------------------------------------------------------------------------------------------------------------- A3/A4

    [Fact] public void ExitAndBranchValuesTheRuntimeAcceptsAreInformationalAndCompileVerbatim()
    {
        var (p, _) = NewCharacter(); var a = p.Model.Animations[0];
        a.Frames.Add(new() { DurationTicks = 10, ExitFrame = -1 }); a.Frames.Add(new() { DurationTicks = 10, ExitFrame = -1 });
        a.Frames[0].ExitFrame = -5;                                     // below -2: ends the path like -1
        a.Frames[1].ExitFrame = 9;                                      // past the last frame: ends the path
        a.Frames[1].Branches = [(60u << 16) | 7, (70u << 16) | 0];      // out-of-range target, sum 130 %
        var d = ProjectDiagnostics.Analyze(p);
        Assert.DoesNotContain(d, x => x.BlocksCompilation);
        foreach (string code in new[] { "exit-field", "exit-target", "branch-target", "branch-total" })
            Assert.Equal(DiagnosticSeverity.RuntimeConcern, Assert.Single(d, x => x.Code == code).Severity);
        Assert.Contains("like -1", Assert.Single(d, x => x.Code == "exit-field").Message);
        Assert.Contains("ends the exit path", Assert.Single(d, x => x.Code == "exit-target").Message);
        Assert.Contains("continues sequentially", Assert.Single(d, x => x.Code == "branch-target").Message);
        Assert.Contains("only what remains of 100 %", Assert.Single(d, x => x.Code == "branch-total").Message);
        string output = Path.Combine(root, "controls.acs"); AcsCompiler.Compile(p, output);
        var c = AcsReader.ReadFile(output).Animations[0];
        Assert.Equal((short)-5, c.Frames[0].ExitFrame); Assert.Equal((short)9, c.Frames[1].ExitFrame); Assert.Equal(a.Frames[1].Branches, c.Frames[1].Branches);
    }

    static string Json(ProjectDocument p) => System.Text.Json.JsonSerializer.Serialize(p.Model, ProjectStore.Json);
}
