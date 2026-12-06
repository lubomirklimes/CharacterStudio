using System.Buffers.Binary;
using System.Text.Json;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

/// <summary>Adding, assigning, replacing and removing sound assets (V7) with synthetic WAV fixtures: history, persistence, validation
/// and the ACS compile/decompile round trip.</summary>
public sealed class ProjectSoundAuthoringTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-sound-authoring-"+Guid.NewGuid().ToString("N"));
    public ProjectSoundAuthoringTests()=>Directory.CreateDirectory(root);
    public void Dispose()=>Directory.Delete(root,true);

    /// <summary>A new authored character (no sounds) with a second frame, as the New Character workflow creates it.</summary>
    static (ProjectDocument Project,ProjectEditHistory History) NewCharacter()
    {
        var p=ProjectDocument.CreateAuthored(4,4,[0x000000,0xFF0000,0x00FF00],0);
        p.Model.Animations[0].Frames.Add(new(){DurationTicks=10,ExitFrame=-2});p.Validate();
        return(p,new(p.Model));
    }
    static byte[] Stereo16(int frames=400)
    {
        var samples=new short[frames*2];for(int i=0;i<samples.Length;i++)samples[i]=(short)(i*37);
        return WaveAudio.Pcm16(samples,2,11025);
    }
    static byte[] ALaw()
    {
        using var s=new MemoryStream();using var w=new BinaryWriter(s);
        w.Write("RIFF"u8);w.Write(36+800);w.Write("WAVEfmt "u8);w.Write(16);w.Write((ushort)6);w.Write((ushort)1);w.Write(8000);w.Write(8000);w.Write((ushort)1);w.Write((ushort)8);
        w.Write("data"u8);w.Write(800);w.Write(new byte[800]);return s.ToArray();
    }

    [Fact] public void NewCharacterGetsANamedAuthoredSoundAssignedInOneUndoStep()
    {
        var (p,history)=NewCharacter();byte[] wave=AudioTests.Pcm(800);
        string id=p.AddSound(history,wave,"Hello Beep",(0,1));
        Assert.Equal("Hello-Beep",id);
        var sound=Assert.Single(p.Model.Sounds);Assert.True(sound.IsAuthored);Assert.Equal(0u,sound.Checksum);Assert.Equal(0u,sound.SourceOffset);
        Assert.Equal("sounds/Hello-Beep.wav",sound.Original.Path);Assert.Equal(wave,p.ReadSound(0));
        Assert.Equal(id,p.Model.Animations[0].Frames[1].SoundId);Assert.Equal(-1,p.Model.Animations[0].Frames[1].SoundSentinel);
        Assert.Null(p.Model.Animations[0].Frames[0].SoundId);
        Assert.Equal([new SoundReference(0,"Greet",1)],p.SoundReferences(id));
        // One step: Undo removes the assignment and the sound; Redo restores both with the same identity and bytes.
        Assert.Equal("Add sound",history.Undo()!.Description);Assert.Empty(p.Model.Sounds);Assert.Null(p.Model.Animations[0].Frames[1].SoundId);p.Validate();
        history.Redo();Assert.Same(sound,Assert.Single(p.Model.Sounds));Assert.Equal(id,p.Model.Animations[0].Frames[1].SoundId);Assert.Equal(wave,p.ReadSound(0));
        // The same name again gets a distinct ID; an undone ID is never issued again in this session.
        string second=p.AddSound(history,Stereo16(),"Hello Beep");Assert.Equal("Hello-Beep-2",second);
        history.Undo();Assert.Equal("hello-beep-3",p.AddSound(history,Stereo16(),"hello beep"));
        Assert.StartsWith("authored-sound-",p.AddSound(history,AudioTests.Pcm(),null));
    }

    [Fact] public void AuthoredSoundSavesReopensCompilesAndDecompiles()
    {
        var (p,history)=NewCharacter();
        byte[] pcm=Stereo16(),adpcm=AdpcmTests.MsAdpcm([0,16,0,100,0,50,0,0x1F],8,4),ima=AdpcmTests.ImaAdpcm([0,0,0,0,0x10,0x32,0x54,0x76],8,9);
        string a=p.AddSound(history,pcm,"pcm",(0,0)),b=p.AddSound(history,adpcm,"ms-adpcm",(0,1)),c=p.AddSound(history,ima,"ima");
        string directory=Path.Combine(root,"saved");p.Save(directory);
        var reopened=ProjectDocument.Open(directory);
        Assert.Equal([a,b,c],reopened.Model.Sounds.Select(s=>s.Id));Assert.All(reopened.Model.Sounds,s=>Assert.True(s.IsAuthored));
        Assert.Equal(pcm,reopened.ReadSound(0));Assert.Equal(adpcm,reopened.ReadSound(1));Assert.Equal(ima,reopened.ReadSound(2));
        Assert.Equal(a,reopened.Model.Animations[0].Frames[0].SoundId);Assert.Equal(b,reopened.Model.Animations[0].Frames[1].SoundId);
        // The manifest marks only authored sounds; the flag is omitted elsewhere, so other projects are written unchanged.
        Assert.Equal(3,System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(Path.Combine(directory,ProjectStore.ManifestName)),@"""isAuthored"":\s*true").Count-1);

        string acs=Path.Combine(root,"sound.acs");var result=AcsCompiler.Compile(reopened,acs);Assert.Equal(3,result.Sounds);
        var compiled=AcsDocument.Open(acs);
        Assert.Equal(pcm,compiled.ReadSound(0).ToArray());
        Assert.Equal(0,compiled.Character.Animations[0].Frames[0].Sound);Assert.Equal(1,compiled.Character.Animations[0].Frames[1].Sound);

        string decompiled=Path.Combine(root,"decompiled");ProjectStore.Decompile(acs,decompiled);var back=ProjectDocument.Open(decompiled);
        Assert.Equal(3,back.Model.Sounds.Count);Assert.Equal(pcm,back.ReadSound(0));Assert.Equal(adpcm,back.ReadSound(1));Assert.Equal(ima,back.ReadSound(2));
        Assert.Equal(back.Model.Sounds[0].Id,back.Model.Animations[0].Frames[0].SoundId);Assert.Equal(back.Model.Sounds[1].Id,back.Model.Animations[0].Frames[1].SoundId);
    }

    public static TheoryData<string,byte[],string> Refused()
    {
        byte[] trailing=[..AudioTests.Pcm(),0,0];
        byte[] truncated=AudioTests.Pcm()[..60];
        byte[] float32=AudioTests.Pcm();BinaryPrimitives.WriteUInt16LittleEndian(float32.AsSpan(20),3);
        byte[] bits24=AudioTests.Pcm(810);BinaryPrimitives.WriteUInt16LittleEndian(bits24.AsSpan(34),24);
        return new()
        {
            {"empty",[],"empty"},
            {"not RIFF",System.Text.Encoding.ASCII.GetBytes("This is a text file, not a WAV sound."),"Not a supported WAV sound"},
            {"truncated",truncated,"Not a supported WAV sound"},
            {"trailing bytes",trailing,"exactly one RIFF envelope"},
            {"A-law codec",ALaw(),"A-law"},
            {"24-bit PCM",bits24,"Not a supported WAV sound"},
            {"too large",new byte[ProjectDocument.MaxSoundImportBytes+1],"1 MiB"},
            {"float codec",float32,"Not a supported WAV sound"},
        };
    }
    [Theory][MemberData(nameof(Refused))]
    public void UnsupportedOrMalformedWavIsRefusedWithAClearMessageAndNoChange(string label,byte[] wave,string expected)
    {
        var (p,history)=NewCharacter();string before=JsonSerializer.Serialize(p.Model,ProjectStore.Json);
        var error=Assert.Throws<ArgumentException>(()=>p.AddSound(history,wave,label,(0,0)));
        Assert.Contains(expected,error.Message,StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before,JsonSerializer.Serialize(p.Model,ProjectStore.Json));Assert.False(history.CanUndo);
        // Replacing uses the same contract.
        string id=p.AddSound(history,AudioTests.Pcm(),"ok");
        Assert.Throws<ArgumentException>(()=>p.ReplaceSoundPcm(id,wave));Assert.Equal(AudioTests.Pcm(),p.ReadSound(0));
    }

    [Fact] public void SharedSoundIsReplacedForEveryFrameAndCannotBeRemovedWhileUsed()
    {
        var (p,history)=NewCharacter();
        string shared=p.AddSound(history,AudioTests.Pcm(),"shared",(0,0));
        ProjectControlEditing.SetFrameControls(p.Model,history,0,1,shared,-1,-2,[]);
        string unused=p.AddSound(history,AudioTests.Pcm(400),"unused");
        Assert.Equal(2,p.SoundReferences(shared).Count);Assert.Equal([unused],p.UnusedSoundIds());
        // Replacing keeps the ID, so both frames play the new audio.
        byte[] louder=Stereo16();var beforeReplace=p.CaptureAssetState();ProjectAssetState? afterReplace=null;
        Assert.True(history.ApplyMutation(-1,-1,"Replace sound",()=>{if(afterReplace!=null)p.RestoreAssetState(afterReplace);else{p.ReplaceSoundPcm(shared,louder);afterReplace=p.CaptureAssetState();}},()=>p.RestoreAssetState(beforeReplace),true));
        Assert.All(p.Model.Animations[0].Frames,f=>Assert.Equal(shared,f.SoundId));Assert.Equal(louder,p.ReadSound(0));
        // Removing a used sound is refused with the frames that use it; nothing changes.
        var refusal=Assert.Throws<InvalidOperationException>(()=>p.RemoveSounds(history,[shared,unused]));
        Assert.Contains("used by 2 frames (Greet frame 1, Greet frame 2)",refusal.Message);Assert.Contains("nothing was removed",refusal.Message);
        Assert.Equal(2,p.Model.Sounds.Count);
        // An unused sound is removed in one step; Undo restores it at its position with its bytes.
        p.RemoveSounds(history,[unused]);Assert.Equal([shared],p.Model.Sounds.Select(s=>s.Id));p.Validate();
        Assert.Equal("Remove sound unused",history.Undo()!.Description);
        Assert.Equal([shared,unused],p.Model.Sounds.Select(s=>s.Id));Assert.Equal(AudioTests.Pcm(400),p.ReadSound(1));
        history.Redo();Assert.Single(p.Model.Sounds);
        Assert.Throws<ArgumentException>(()=>p.RemoveSounds(history,["missing"]));
    }

    [Fact] public void RemovingAnUnusedSourceSoundKeepsLaterReferencesAndCompiles()
    {
        string directory=Path.Combine(root,"project");var p=CompilerTests.Authored(directory);var history=new ProjectEditHistory(p.Model);
        string added=p.AddSound(history,AudioTests.Pcm(),"added",(0,0));
        // The source sound "sound" is still used by frame 2: refused. Once that frame plays the new sound, it can be removed.
        Assert.Throws<InvalidOperationException>(()=>p.RemoveSounds(history,["sound"]));
        ProjectControlEditing.SetFrameControls(p.Model,history,0,1,added,-1,p.Model.Animations[0].Frames[1].ExitFrame,
            p.Model.Animations[0].Frames[1].Branches.Select(b=>new ProjectBranchEdit((int)(b&65535),(int)(b>>16))).ToArray());
        p.RemoveSounds(history,["sound"]);
        Assert.Equal([added],p.Model.Sounds.Select(s=>s.Id));p.Validate();
        string acs=Path.Combine(root,"removed.acs");AcsCompiler.Compile(p,acs);var compiled=AcsDocument.Open(acs);
        Assert.Single(compiled.Character.Sounds);Assert.Equal(0,compiled.Character.Animations[0].Frames[1].Sound);
        Assert.Equal(AudioTests.Pcm(),compiled.ReadSound(0).ToArray());
    }

    [Fact] public void TamperedAuthoredSoundIsRejectedOnOpen()
    {
        var (p,history)=NewCharacter();p.AddSound(history,AudioTests.Pcm(),"beep",(0,0));
        string directory=Path.Combine(root,"tampered");p.Save(directory);
        // An authored sound must stay a WAV of the import contract without provenance; a source-only codec or an offset is refused.
        string manifest=Path.Combine(directory,ProjectStore.ManifestName);
        var model=JsonSerializer.Deserialize<CharacterProject>(File.ReadAllBytes(manifest),ProjectStore.Json)!;
        byte[] alaw=ALaw();File.WriteAllBytes(Path.Combine(directory,model.Sounds[0].Original.Path),alaw);
        model.Sounds[0].Original.Bytes=alaw.Length;model.Sounds[0].Original.Sha256=ProjectStore.Hash(alaw);
        File.WriteAllBytes(manifest,JsonSerializer.SerializeToUtf8Bytes(model,ProjectStore.Json));
        Assert.Contains("Authored sound",Assert.ThrowsAny<AcsFormatException>(()=>ProjectDocument.Open(directory)).Message);
        // An authored root cannot hold a source (non-authored) sound.
        var (q,qh)=NewCharacter();q.AddSound(qh,AudioTests.Pcm(),"beep");q.Model.Sounds[0].IsAuthored=false;
        Assert.ThrowsAny<AcsFormatException>(()=>q.Validate());
    }
}
