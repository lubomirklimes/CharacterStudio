using System.IO;
using CharacterStudio.App;
using CharacterStudio.Core;
using CharacterStudio.Tests.Legacy;
using Xunit;

namespace CharacterStudio.App.Tests;

/// <summary>The normal Open ACS and Decompile workflows with ACS 1.5 files (synthetic fixtures).</summary>
public sealed class Acs15WorkflowTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "agentstudio-acs15-app-" + Guid.NewGuid().ToString("N"));
    public Acs15WorkflowTests() => Directory.CreateDirectory(root);
    public void Dispose() => Directory.Delete(root, true);
    string Write(string name, byte[] bytes) { string path = Path.Combine(root, name); File.WriteAllBytes(path, bytes); return path; }

    [UiFact]
    public async Task OpenRecognizesLegacyFilesAndPlaysThemReadOnly()
    {
        string path = Write("fixture131.acs", Acs15Fixtures.File(Acs15Fixtures.Full131()));
        string before = ProjectStore.Hash(File.ReadAllBytes(path));
        double time = 0;
        using var vm = new CharacterEditorViewModel((_, _) => throw new InvalidOperationException("ACS 2.x loader must not be used for ACS 1.5"), () => time);
        await vm.OpenPathAsync(path);
        Assert.False(vm.IsProject); Assert.Equal("Original ACS 1.31", vm.SourceModeText);
        Assert.Contains("Original ACS 1.31 opened (read-only)", vm.FileStatus);
        Assert.True(vm.HasLegacySource); Assert.False(vm.HasLegacyWarning);
        Assert.Equal("1.31 · ACS 1.5 (1.31) · read-only", vm.Properties.VersionText);
        // Character Style and the converted TTS/balloon blocks are shown read-only (Style 0x10220: TTS, balloon, size-to-text).
        Assert.True(vm.StyleTts && vm.StyleBalloon && vm.StyleSizeToText); Assert.False(vm.StyleSystemCharacter); Assert.False(vm.CanEditMetadata);
        Assert.Equal("0x00010220", vm.StyleText); Assert.Equal(1, vm.MetadataView!.Balloon.Value!.UnknownWord2);
        Assert.Equal(["Show", "Speak", "Idle", "IdleReturn", "Wave", "Hide", "Empty"], vm.AnimationNames);
        Assert.NotNull(vm.CurrentImage); // sequential preview of the first animation
        Assert.Contains("Loaded animations (7)", vm.LegacyReportText);
        // Runtime request playback and a state request
        vm.RequestAnimationIndex = 2; vm.RequestCommand.Execute(null); await vm.RequestTask;
        Assert.Equal(PreviewMode.AgentPlayback, vm.ActivePreviewMode);
        for (int i = 0; i < 100; i++) { time += 30; vm.Tick(); }
        Assert.Contains("finished", vm.PreviewSubjectText);
        Assert.Contains("Showing", vm.StateNames);
        // Mouth overlay preview on Speak frame 0
        vm.StopCommand.Execute(null);
        vm.SelectedAnimationIndex = 1; await vm.SelectionTask;
        Assert.True(vm.MouthShapes.Length == 7);
        Assert.Equal(before, ProjectStore.Hash(File.ReadAllBytes(path))); // the legacy file is never written
    }

    [UiFact]
    public async Task PartialCharactersShowACompactWarningAndNeedAnExplicitImportDecision()
    {
        string path = Write("damaged.acs", Acs15Fixtures.File(Acs15Fixtures.Damaged131()));
        using var vm = new CharacterEditorViewModel();
        await vm.OpenPathAsync(path);
        Assert.True(vm.HasLegacyWarning); Assert.Equal("⚠ 4 damaged animations unavailable", vm.LegacyWarningText);
        Assert.Contains("1.31", vm.SourceModeText);
        string report = vm.LegacyReportText;
        Assert.Contains("Unavailable animations (damaged streams) (4)", report); Assert.Contains("Show — anim1.aaf: compression/invalid-back-reference", report);
        string? title = null; vm.LegacyReportRequested += (t, _) => title = t; vm.ShowLegacyReportCommand.Execute(null);
        Assert.Equal("ACS 1.5 loading report", title);

        // Declined: nothing is written and the session stays.
        string destination = Path.Combine(root, "partial-project");
        string? asked = null;
        vm.PartialImportPrompt = r => { asked = CharacterEditorViewModel.PartialImportQuestion(r); return Task.FromResult(false); };
        await vm.DecompileAsync(path, destination);
        Assert.Contains("Show (compression: invalid-back-reference)", asked); Assert.False(Directory.Exists(destination));
        Assert.False(vm.IsProject); Assert.Contains("declined", vm.FileStatus);
        // Accepted: the intact animations are imported, the project opens, the warning names the omissions, the project compiles.
        vm.PartialImportPrompt = _ => Task.FromResult(true);
        await vm.DecompileAsync(path, destination);
        Assert.True(vm.IsProject); Assert.Equal(["Move", "Checked", "Fine"], vm.AnimationNames);
        Assert.Equal("⚠ 4 damaged animations omitted", vm.LegacyWarningText);
        Assert.Contains("ACS 1.5 (1.31) imported · compiles to ACS 2.1", vm.Properties.VersionText);
        Assert.Contains("Omitted animations (damaged streams) (4)", vm.LegacyReportText);
        string output = Path.Combine(root, "partial.acs");
        AcsCompiler.Compile(ProjectDocument.Open(destination), output);
        Assert.Equal(["Move", "Checked", "Fine"], CharacterRuntime.Acs.AcsReader.ReadFile(output).Animations.Select(a => a.Name));
    }

    [UiFact]
    public async Task IntactLegacyDecompileNeedsNoPromptAndSavesAndReopens()
    {
        string path = Write("fixture130.acs", Acs15Fixtures.File(Acs15Fixtures.Legacy130()));
        using var vm = new CharacterEditorViewModel();
        vm.PartialImportPrompt = _ => throw new InvalidOperationException("No prompt for an intact character");
        string destination = Path.Combine(root, "p130");
        await vm.DecompileAsync(path, destination);
        Assert.True(vm.IsProject); Assert.False(vm.HasLegacyWarning); Assert.True(vm.HasLegacySource);
        vm.DurationTicksText = "42"; vm.ApplyDurationCommand.Execute(null); Assert.True(vm.IsDirty);
        await vm.SaveAsAsync(Path.Combine(root, "p130-saved"));
        var reopened = ProjectDocument.Open(Path.Combine(root, "p130-saved"));
        Assert.Equal("acs15", reopened.Model.SourceFormat); Assert.Equal(42, reopened.Model.Animations[0].Frames[0].DurationTicks);
        Assert.Equal("1.30", reopened.Model.Legacy!.Version);
    }
}
