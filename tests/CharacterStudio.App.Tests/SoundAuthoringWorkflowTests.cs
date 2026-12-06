using System.IO;
using System.Windows.Controls;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

/// <summary>Adding sounds to an editable character (V7) through the editor session: Frame Editor › Sound › + (add and assign) and
/// Properties › Assets (Add WAV…, Replace with WAV…, Remove), with Undo/Redo, preview, save and compile.</summary>
public sealed class SoundAuthoringWorkflowTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-sound-ui-"+Guid.NewGuid().ToString("N"));
    readonly string projectDirectory;
    sealed class Sink : IAudioSink
    {
        public readonly List<WaveAudio> Played=[];
        public void Play(WaveAudio clip,double offsetMs)=>Played.Add(clip);
        public void Stop(){}
        public void Dispose(){}
    }
    /// <summary>Synthetic 8-bit mono PCM WAV.</summary>
    internal static byte[] Pcm(int samples=800,byte value=128)
    {
        using var stream=new MemoryStream();using var w=new BinaryWriter(stream);
        w.Write("RIFF"u8);w.Write(36+samples);w.Write("WAVEfmt "u8);w.Write(16);w.Write((ushort)1);w.Write((ushort)1);w.Write(8000);w.Write(8000);w.Write((ushort)1);w.Write((ushort)8);
        w.Write("data"u8);w.Write(samples);w.Write(Enumerable.Repeat(value,samples).ToArray());return stream.ToArray();
    }
    public SoundAuthoringWorkflowTests()
    {
        // A new character as the New Character wizard creates it: authored, no sounds, two frames.
        Directory.CreateDirectory(root);projectDirectory=Path.Combine(root,"panda");
        var p=ProjectDocument.CreateAuthored(4,4,[0x000000,0xFF0000,0x00FF00],0);
        p.Model.Animations[0].Frames.Add(new(){DurationTicks=10,ExitFrame=-2});p.Save(projectDirectory);
    }
    public void Dispose()=>Directory.Delete(root,true);

    [UiFact] public async Task FrameEditorAddsAWavAsANewSoundAssignsItPreviewsUndoesSavesAndCompiles()
    {
        var sink=new Sink();using var vm=new CharacterEditorViewModel(audioSink:sink);await vm.OpenProjectAsync(projectDirectory);
        Assert.Equal(["No sound","Silent marker (stops sound)"],vm.FrameSoundChoices.Select(c=>c.Label));Assert.Empty(vm.AssetSoundIds);
        Assert.True(vm.CanAddFrameSound);Assert.Contains("PCM",vm.AddFrameSoundHint);
        vm.SelectedFrameIndex=1;
        Assert.Equal("Beep",await vm.AddSoundAssetAsync(Pcm(),"Beep",true));
        Assert.True(vm.IsDirty);Assert.Equal("Beep",vm.FrameSoundChoice!.Id);Assert.Equal("Beep",vm.SoundSectionSummary);Assert.Equal(["Beep"],vm.AssetSoundIds);
        Assert.Contains(vm.FrameSoundChoices,c=>c.Id=="Beep");Assert.Equal("Added sound Beep and assigned it to frame 2.",vm.SoundStatusText);
        Assert.Equal("Beep",vm.ReplacementSoundId);Assert.Equal("Used by 1 frame",vm.SelectedSoundUsageText);
        Assert.False(vm.CanRemoveSoundAsset);Assert.Contains("used by 1 frame (Greet frame 2)",vm.RemoveSoundHint);
        // Preview plays the new sound.
        Assert.True(vm.PreviewFrameSoundCommand.CanExecute(null));vm.PreviewFrameSoundCommand.Execute(null);await vm.PreviewAudioTask;
        Assert.Equal(100,Assert.Single(sink.Played).DurationMs);
        // One Undo step removes the sound and the assignment; Redo restores them.
        vm.UndoCommand.Execute(null);await vm.EditorTask;
        Assert.False(vm.IsDirty);Assert.Empty(vm.AssetSoundIds);Assert.Equal(2,vm.FrameSoundChoices.Length);Assert.Null(vm.FrameSoundChoice!.Id);
        vm.RedoCommand.Execute(null);await vm.EditorTask;
        Assert.True(vm.IsDirty);Assert.Equal(["Beep"],vm.AssetSoundIds);Assert.Equal("Beep",vm.FrameSoundChoice!.Id);
        // Save and reopen.
        Assert.True(await vm.SaveAsync());Assert.False(vm.IsDirty);
        var saved=ProjectDocument.Open(projectDirectory);Assert.True(Assert.Single(saved.Model.Sounds).IsAuthored);
        Assert.Equal(Pcm(),saved.ReadSound(0));Assert.Equal("Beep",saved.Model.Animations[0].Frames[1].SoundId);
        using(var reopened=new CharacterEditorViewModel()){await reopened.OpenProjectAsync(projectDirectory);reopened.SelectedFrameIndex=1;Assert.Equal("Beep",reopened.FrameSoundChoice!.Id);}
        // Compile, then a second compile to the same file is refused before it starts (never overwritten).
        string acs=Path.Combine(root,"panda.acs");
        Assert.True(await vm.CompileAsync(acs));var compiled=AcsDocument.Open(acs);
        Assert.Equal(Pcm(),compiled.ReadSound(0).ToArray());Assert.Equal(0,compiled.Character.Animations[0].Frames[1].Sound);
        byte[] first=File.ReadAllBytes(acs);
        Assert.False(await vm.CompileAsync(acs));
        Assert.Equal("Compile not started: panda.acs already exists. Compile never replaces an existing file; choose a new file name.",vm.FileStatus);
        Assert.Equal(first,File.ReadAllBytes(acs));
    }

    [UiFact] public async Task PropertiesAddsReplacesAndRemovesAnUnusedSound()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(projectDirectory);
        using var properties=new PropertiesViewModel(vm);var raised=new List<string?>();properties.PropertyChanged+=(_,e)=>raised.Add(e.PropertyName);
        Assert.True(vm.CanManageSounds);Assert.Contains("one Undo step",vm.SoundAuthoringHint);
        Assert.Equal("0 sounds",properties.SoundsText);
        Assert.Equal("Click",await vm.AddSoundAssetAsync(Pcm(),"Click",false));
        Assert.Contains(nameof(PropertiesViewModel.SoundsText),raised);Assert.Equal("1 sound",properties.SoundsText);   // the Assets count follows an Add
        Assert.Null(vm.FrameSoundChoice!.Id);Assert.Equal("Click",vm.ReplacementSoundId);Assert.Equal("Not used by any frame",vm.SelectedSoundUsageText);
        Assert.Contains("Choose it in Frame Editor › Sound",vm.AssetEditStatus);Assert.Contains(vm.FrameSoundChoices,c=>c.Id=="Click");
        // Replace keeps the ID; it is one more Undo step.
        Assert.True(vm.CanReplaceSoundAsset);Assert.True(await vm.ReplaceSoundAssetAsync("Click",Pcm(400,200)));
        Assert.Equal(Pcm(400,200),Project(vm).ReadSound(0));
        Assert.True(vm.CanRemoveSoundAsset);Assert.Contains("Remove the unused sound 'Click'",vm.RemoveSoundHint);
        Assert.True(await vm.RemoveSoundAssetAsync("Click"));Assert.Empty(vm.AssetSoundIds);Assert.Equal("Removed sound Click. Undo restores it.",vm.AssetEditStatus);
        Assert.Equal(2,vm.FrameSoundChoices.Length);
        vm.UndoCommand.Execute(null);await vm.EditorTask;
        Assert.Equal(["Click"],vm.AssetSoundIds);Assert.Equal(Pcm(400,200),Project(vm).ReadSound(0));
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.Equal(Pcm(),Project(vm).ReadSound(0));
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.Empty(vm.AssetSoundIds);Assert.False(vm.IsDirty);
    }

    [UiFact] public async Task ReplacingASoundKeepsItSelectedInAssets()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(projectDirectory);
        Assert.Equal("First",await vm.AddSoundAssetAsync(Pcm(),"First",false));
        Assert.Equal("Second",await vm.AddSoundAssetAsync(Pcm(300,100),"Second",false));
        vm.ReplacementSoundId="Second";
        Assert.True(await vm.ReplaceSoundAssetAsync("Second",Pcm(400,200)));
        Assert.Equal("Second",vm.ReplacementSoundId);Assert.Equal("Not used by any frame",vm.SelectedSoundUsageText);Assert.True(vm.CanRemoveSoundAsset);
        // Undo reverts the replacement: the Assets status no longer claims it was applied.
        Assert.Contains("applied",vm.AssetEditStatus);
        vm.UndoCommand.Execute(null);await vm.EditorTask;
        Assert.Equal("",vm.AssetEditStatus);
    }

    [UiFact] public async Task UnsupportedOrMalformedWavIsRefusedWithAClearMessage()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(projectDirectory);
        Assert.Null(await vm.AddSoundAssetAsync(System.Text.Encoding.ASCII.GetBytes("not a sound"),"notes",true));
        Assert.StartsWith("Not a supported WAV sound:",vm.SoundStatusText);Assert.Contains("8/16-bit PCM or Microsoft/IMA ADPCM",vm.SoundStatusText);
        Assert.Equal(vm.SoundStatusText,vm.AssetEditStatus);Assert.False(vm.IsDirty);Assert.Empty(vm.AssetSoundIds);
        byte[] alaw=Pcm();alaw[20]=6;
        Assert.Null(await vm.AddSoundAssetAsync(alaw,"alaw",false));Assert.Contains("A-law",vm.AssetEditStatus);
        Assert.Null(await vm.AddSoundAssetAsync(new byte[ProjectDocument.MaxSoundImportBytes+1],"big",false));Assert.Contains("1 MiB",vm.AssetEditStatus);
        Assert.False(vm.IsDirty);
        // A pending draft blocks sound management with the reason.
        vm.DurationTicksText="77";Assert.False(vm.CanManageSounds);Assert.False(vm.CanAddFrameSound);Assert.Contains("pending drafts",vm.AddFrameSoundHint);
        Assert.Null(await vm.AddSoundAssetAsync(Pcm(),"late",true));Assert.Empty(vm.AssetSoundIds);
    }

    [UiFact] public async Task OriginalAcsIsReadOnlyForSounds()
    {
        string acs=Path.Combine(root,"original.acs");AcsCompiler.Compile(ProjectDocument.Open(projectDirectory),acs);
        using var vm=new CharacterEditorViewModel();await vm.OpenAsync(acs);
        Assert.False(vm.CanManageSounds);Assert.False(vm.CanAddFrameSound);Assert.Contains("Decompile",vm.SoundAuthoringHint);
        Assert.Null(await vm.AddSoundAssetAsync(Pcm(),"x",false));
    }

    [Fact] public void CompileDestinationRefusesExistingFilesAndSuggestsAFreeName()
    {
        string existing=Path.Combine(root,"done.acs");File.WriteAllBytes(existing,[1]);
        Assert.Equal("done.acs already exists. Compile never replaces an existing file; choose a new file name.",CharacterEditorViewModel.CompileDestinationProblem(existing));
        Directory.CreateDirectory(Path.Combine(root,"folder.acs"));Assert.Contains("already exists",CharacterEditorViewModel.CompileDestinationProblem(Path.Combine(root,"folder.acs")));
        Assert.Equal("Choose a file name ending in .acs.",CharacterEditorViewModel.CompileDestinationProblem(Path.Combine(root,"new.txt")));
        Assert.Null(CharacterEditorViewModel.CompileDestinationProblem(Path.Combine(root,"new.acs")));
        Assert.Equal(Path.Combine(root,"done-2.acs"),CharacterEditorViewModel.SuggestFreeCompileName(existing));
        File.WriteAllBytes(Path.Combine(root,"done-2.acs"),[1]);Assert.Equal(Path.Combine(root,"done-3.acs"),CharacterEditorViewModel.SuggestFreeCompileName(existing));
        Assert.Equal(Path.Combine(root,"new.acs"),CharacterEditorViewModel.SuggestFreeCompileName(Path.Combine(root,"new.acs")));
    }

    [UiFact] public void SoundControlsArePlacedWhereSoundsAreManaged()
    {
        var editor=new AssetEditor();
        Assert.Equal("Add WAV…",Assert.IsType<Button>(editor.FindName("AddSoundButton")).Content);
        Assert.Equal("Replace with WAV…",Assert.IsType<Button>(editor.FindName("ReplaceSoundButton")).Content);
        var remove=Assert.IsType<Button>(editor.FindName("RemoveSoundButton"));Assert.Equal("Remove",remove.Content);Assert.True(ToolTipService.GetShowOnDisabled(remove));
        Assert.Equal("Sound asset",System.Windows.Automation.AutomationProperties.GetName(Assert.IsType<ComboBox>(editor.FindName("SoundPicker"))));
        var frameEditor=new FrameEditorView();
        var add=Assert.IsType<Button>(frameEditor.FindName("AddFrameSoundButton"));
        Assert.Equal("Add sound from WAV to this frame",System.Windows.Automation.AutomationProperties.GetName(add));Assert.True(ToolTipService.GetShowOnDisabled(add));
        Assert.Same(Assert.IsType<ComboBox>(frameEditor.FindName("FrameSoundPicker")).Parent,((FrameworkElementParent(add))));
    }
    static ProjectDocument Project(CharacterEditorViewModel vm)=>Assert.IsType<ProjectCharacterSource>(vm.ScriptCharacterSource).Project;
    static System.Windows.DependencyObject? FrameworkElementParent(System.Windows.FrameworkElement element)=>((System.Windows.FrameworkElement)element.Parent).Parent;
}
