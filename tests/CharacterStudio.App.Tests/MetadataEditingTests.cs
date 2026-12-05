using System.IO;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

/// <summary>Phases 5A–5C in the Properties tab: Character Style check boxes, TTS and balloon drafts, Undo/Redo, save/reopen, read-only ACS.</summary>
public sealed class MetadataEditingTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-metadata-ui-" + Guid.NewGuid().ToString("N"));
    public MetadataEditingTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    async Task<CharacterEditorViewModel> NewProjectAsync()
    {
        var vm = new CharacterEditorViewModel();
        Assert.True(await vm.CreateCharacterAsync(new("Speaker", "Metadata UI fixture.", 32, 24, PaletteBuilder.Standard(), 0, "RestPose"), Path.Combine(root, "Speaker")));
        return vm;
    }

    [UiFact] public async Task StyleCheckBoxesCreateRetainAndRestoreBlocksAsUndoSteps()
    {
        using var vm = await NewProjectAsync();
        Assert.True(vm.CanEditMetadata); Assert.False(vm.StyleTts); Assert.False(vm.StyleBalloon); Assert.Equal("0x00000110", vm.StyleText);
        Assert.False(vm.CanEditTts); Assert.Equal("Disabled · not configured", vm.TtsStateText);

        vm.StyleTts = true;
        Assert.True(vm.IsDirty); Assert.Equal("0x00000120", vm.StyleText); Assert.True(vm.CanEditTts); Assert.Equal("Enabled", vm.TtsStateText);
        Assert.Equal("{CA141FD0-AC7F-11D1-97A3-0060082730FF}", vm.TtsEngineDraft); Assert.Equal("-1", vm.TtsSpeedDraft); Assert.Equal("0x0409", vm.TtsLanguageDraft);
        Assert.Contains("English", vm.TtsLanguageName);

        vm.TtsSpeedDraft = "150"; vm.TtsStyleDraft = "Casual"; Assert.True(vm.CommitTts());
        Assert.Equal(150, vm.MetadataView!.Tts.Value!.Speed); Assert.Equal("Casual", vm.MetadataView.Tts.Value.Voice!.Style);
        vm.TtsGender = 1; Assert.Equal((ushort)1, vm.MetadataView.Tts.Value.Voice!.Gender); // pickers apply immediately

        vm.StyleTts = false;
        Assert.Equal("0x00000110", vm.StyleText); Assert.False(vm.CanEditTts); Assert.StartsWith("Disabled · configuration kept", vm.TtsStateText);
        Assert.Equal("150", vm.TtsSpeedDraft); // the retained configuration stays visible
        vm.StyleTts = true; Assert.Equal(150, vm.MetadataView!.Tts.Value!.Speed);

        // Undo walks back each step: enable, disable, gender, fields, enable.
        foreach (string expected in new[] { "0x00000110", "0x00000120", "0x00000120", "0x00000120", "0x00000110" })
        { vm.UndoCommand.Execute(null); await vm.EditorTask; Assert.Equal(expected, vm.StyleText); }
        Assert.False(vm.IsDirty); Assert.Equal(MetadataBlockState.Absent, vm.MetadataView!.Tts.State);
        for (int i = 0; i < 5; i++) { vm.RedoCommand.Execute(null); await vm.EditorTask; }
        Assert.Equal(150, vm.MetadataView!.Tts.Value!.Speed); Assert.Equal((ushort)1, vm.MetadataView.Tts.Value.Voice!.Gender);
    }

    [UiFact] public async Task BalloonDraftsValidatePreviewSaveAndReopen()
    {
        using var vm = await NewProjectAsync();
        vm.StyleBalloon = true;
        Assert.True(vm.HasBalloonPreview); Assert.Equal("2", vm.BalloonLinesDraft); Assert.Equal("28", vm.BalloonCharsDraft); Assert.Equal("#FFFFE1", vm.BalloonBackDraft);
        Assert.Equal("MS Sans Serif", vm.BalloonFontDraft); Assert.Equal("-13", vm.BalloonHeightDraft); Assert.True(vm.CanEditBalloonBold);
        Assert.Equal(2, vm.BalloonPreviewText.Split('\n').Length); Assert.All(vm.BalloonPreviewText.Split('\n'), l => Assert.True(l.Length <= 28));
        Assert.Equal(13, vm.BalloonPreviewSize);

        // Invalid drafts change nothing and explain why.
        vm.BalloonBackDraft = "yellow"; Assert.False(vm.CommitBalloon()); Assert.Contains("#RRGGBB", vm.MetadataError);
        vm.BalloonLinesDraft = "300"; vm.BalloonBackDraft = "#FFFFE1"; Assert.False(vm.CommitBalloon()); Assert.Contains("0 to 255", vm.MetadataError);
        Assert.Equal((byte)2, vm.MetadataView!.Balloon.Value!.Lines);
        vm.RevertMetadataDrafts(); Assert.Equal("2", vm.BalloonLinesDraft); Assert.Equal("", vm.MetadataError);

        vm.BalloonLinesDraft = "3"; vm.BalloonCharsDraft = "20"; vm.BalloonBackDraft = "#C0FFC0"; vm.BalloonFontDraft = "Arial"; vm.BalloonHeightDraft = "-16";
        Assert.True(vm.CommitBalloon()); vm.BalloonBold = true;
        var b = vm.MetadataView!.Balloon.Value!;
        Assert.Equal(new BalloonMetadata(3, 20, 0, 0x00C0FFC0, 0, "Arial", -16, 700, 0, 0), b);
        Assert.Equal(3, vm.BalloonPreviewText.Split('\n').Length); Assert.Equal(16, vm.BalloonPreviewSize); Assert.Equal(700, vm.BalloonPreviewWeight.ToOpenTypeWeight());
        Assert.False(vm.CommitBalloon()); // nothing pending

        Assert.True(await vm.SaveAsync()); Assert.False(vm.IsDirty);
        using var reopened = new CharacterEditorViewModel(); await reopened.OpenProjectAsync(Path.Combine(root, "Speaker"));
        Assert.True(reopened.StyleBalloon, reopened.FileStatus + " / " + reopened.StyleText + " / " + reopened.IsProject); Assert.Equal(b, reopened.MetadataView!.Balloon.Value); Assert.Equal("#C0FFC0", reopened.BalloonBackDraft);
    }

    [UiFact] public async Task OriginalAcsShowsTheSameValuesReadOnly()
    {
        using var vm = await NewProjectAsync();
        vm.StyleTts = true; vm.StyleBalloon = true; vm.StyleSizeToText = true;
        Assert.True(await vm.SaveAsync()); string acs = Path.Combine(root, "speaker.acs"); AcsCompiler.Compile(ProjectDocument.Open(Path.Combine(root, "Speaker")), acs);

        using var reader = new CharacterEditorViewModel(); await reader.OpenAsync(acs);
        Assert.False(reader.IsProject); Assert.False(reader.CanEditMetadata); Assert.False(reader.CanEditTts); Assert.False(reader.CanEditBalloon);
        Assert.Equal("0x00010220", reader.StyleText); Assert.True(reader.StyleTts); Assert.True(reader.StyleBalloon); Assert.True(reader.StyleSizeToText);
        Assert.Equal("{CA141FD0-AC7F-11D1-97A3-0060082730FF}", reader.TtsEngineDraft); Assert.Equal("MS Sans Serif", reader.BalloonFontDraft);
        // Setters are ignored for a read-only file (the check box binding reverts).
        reader.StyleTts = false; Assert.True(reader.StyleTts); Assert.Equal("0x00010220", reader.StyleText);
        Assert.False(reader.CommitTts()); Assert.False(reader.CommitBalloon());
        Assert.Contains("compiled", reader.MetadataAdvancedText); Assert.Contains("Header word after Style: 2", reader.MetadataAdvancedText);
    }

    [UiFact] public async Task RepairStyleAppearsOnlyForInvalidStyleAndIsOneUndoStep()
    {
        using var vm = await NewProjectAsync();
        Assert.False(vm.ShowRepairStyle); Assert.False(vm.RepairStyleCommand.CanExecute(null)); Assert.Equal("", vm.RepairStyleText); // 0x110: valid
        // A legacy project (Style 0, created before the authoring defaults): opening it migrates nothing.
        var project = ProjectDocument.Open(Path.Combine(root, "Speaker")); project.Model.Metadata.Style = 0x80010000; // unknown + size-to-text bits, no pair bits
        string legacy = Path.Combine(root, "Legacy"); project.Save(legacy);
        using var b = new CharacterEditorViewModel(); await b.OpenProjectAsync(legacy);
        Assert.Equal("0x80010000", b.StyleText); Assert.False(b.IsDirty);
        Assert.True(b.ShowRepairStyle); Assert.True(b.RepairStyleCommand.CanExecute(null)); Assert.Contains("0x80010000 → 0x80010110", b.RepairStyleText);
        Assert.Contains("Error: Style 0x80010000 sets neither balloon bit", b.MetadataFindingsText);

        b.RepairStyleCommand.Execute(null);
        Assert.Equal("0x80010110", b.StyleText); Assert.True(b.IsDirty); Assert.False(b.ShowRepairStyle); Assert.False(b.RepairStyleCommand.CanExecute(null));
        Assert.False(b.StyleTts); Assert.False(b.StyleBalloon); Assert.True(b.StyleSizeToText); Assert.Equal(MetadataBlockState.Absent, b.MetadataView!.Tts.State);
        Assert.DoesNotContain("neither balloon bit", b.MetadataFindingsText);
        Assert.Equal(0x80010000u, ProjectDocument.Open(legacy).Model.Metadata.Style); // nothing saved behind the user's back

        b.UndoCommand.Execute(null); await b.EditorTask;
        Assert.Equal("0x80010000", b.StyleText); Assert.False(b.IsDirty); Assert.True(b.ShowRepairStyle);
        b.RedoCommand.Execute(null); await b.EditorTask;
        Assert.Equal("0x80010110", b.StyleText); Assert.False(b.ShowRepairStyle);
        Assert.False(b.RepairStyle()); // nothing left to repair
    }

    [UiFact] public async Task InconsistentStyleIsReportedAndRepairable()
    {
        using var vm = await NewProjectAsync();
        var project = ProjectDocument.Open(Path.Combine(root, "Speaker")); project.Model.Metadata.Style = 0x00000310; // balloon claimed, no block
        string broken = Path.Combine(root, "Broken"); project.Save(broken);
        using var b = new CharacterEditorViewModel(); await b.OpenProjectAsync(broken);
        Assert.True(b.HasMetadataFindings, b.FileStatus + " / " + b.StyleText + " / " + b.IsProject); Assert.Contains("Error: Style enables the balloon but the balloon block is missing", b.MetadataFindingsText);
        Assert.Equal("Enabled in Style, but the block is missing", b.BalloonStateText);
        b.StyleBalloon = true; // enabling again creates the block in one step
        Assert.Equal("0x00000210", b.StyleText); Assert.False(b.HasMetadataFindings); Assert.True(b.CanEditBalloon);
    }
}
