using System.Text.Json;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

public sealed class CompilerRoundtripTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-roundtrip-"+Guid.NewGuid().ToString("N"));
    public CompilerRoundtripTests()=>Directory.CreateDirectory(root);
    public void Dispose()=>Directory.Delete(root,true);
    [CorpusFact] public void FourCharactersFreshDecompileCompileNormalReparseAndSecondProjectAreEquivalent()
    {
        int images=0,sounds=0,animations=0,frames=0,mouths=0,traces=0;
        foreach(string path in new[]{"Best/Genie.acs","Best/Merlin.acs","Best/G-Shrek Update.acs","Characters/Santa.acs"})
        {
            string source=Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!,path),name=Path.GetFileNameWithoutExtension(path);
            string first=Path.Combine(root,name),second=Path.Combine(root,name+"-second"),output=Path.Combine(root,name+".acs");
            string originalHash=ProjectStore.Hash(File.ReadAllBytes(source));ProjectStore.Decompile(source,first);var project=ProjectDocument.Open(first);
            var result=AcsCompiler.Compile(project,output);var repeated=AcsCompiler.Compile(project,Path.Combine(root,name+"-repeat.acs"));Assert.Equal(result.Sha256,repeated.Sha256);
            var normal=CompilationComparison.Compare(project,output);Assert.True(normal.Equal,JsonSerializer.Serialize(normal));
            ProjectStore.Decompile(output,second);var reloaded=ProjectDocument.Open(second);var check=CompilationComparison.CompareProjects(project,reloaded);Assert.True(check.Equal,JsonSerializer.Serialize(check));
            Assert.Equal(normal.SoundHashes,check.SoundHashes);Assert.Equal(originalHash,ProjectStore.Hash(File.ReadAllBytes(source)));
            images+=check.Images;sounds+=check.Sounds;animations+=check.Animations;frames+=check.Frames;mouths+=check.Mouths;traces+=check.Traces;
        }
        Assert.Equal(1885,images);Assert.Equal(114,sounds);Assert.Equal(295,animations);Assert.Equal(4914,frames);Assert.Equal(28,mouths);Assert.Equal(24,traces);
    }
    [CorpusFact] public void GeniePublicDurationEditFiveToFortyTwoCompilesUnrelatedPixelsSoundsControlsUnchanged()
    {
        string source=Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!,"Best","Genie.acs"),first=Path.Combine(root,"Genie");
        ProjectStore.Decompile(source,first);var p=ProjectDocument.Open(first);int greet=p.Model.Animations.FindIndex(a=>a.Name=="Greet");
        Assert.Equal(5,p.Model.Animations[greet].Frames[1].DurationTicks);var history=new ProjectEditHistory(p.Model);history.SetDuration(greet,1,42);
        string saved=Path.Combine(root,"Genie-edited");p.Save(saved);var edited=ProjectDocument.Open(saved);string output=Path.Combine(root,"Genie-edited.acs");AcsCompiler.Compile(edited,output);
        Assert.True(CompilationComparison.Compare(edited,output).Equal);var actual=AcsDocument.Open(output);
        Assert.Equal(42,actual.Character.Animations[greet].Frames[1].DurationTicks);
        Assert.Equal(1501,new SequentialTimeline(actual.DecodeAnimation(greet).DurationsMs).TotalMs);
        var expectedDifference=CompilationComparison.Compare(ProjectDocument.Open(first),output);Assert.False(expectedDifference.Equal);
        Assert.Contains(expectedDifference.Differences,d=>d.Path=="character.animations[34].frames[1].durationTicks");
        Assert.DoesNotContain(expectedDifference.Differences,d=>d.Path.StartsWith("images[",StringComparison.Ordinal)||d.Path.StartsWith("sounds[",StringComparison.Ordinal)||d.Path.EndsWith(".rgba",StringComparison.Ordinal));
        Assert.Equal(5,AcsReader.ReadFile(source).Animations[greet].Frames[1].DurationTicks);
    }
    [CorpusFact] public void DerivedRegionPixelsCompileButUnknownMetadataSuffixIsRefusedWithoutPublication()
    {
        string source=Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!,"Best","Genie.acs"),dir=Path.Combine(root,"Genie");ProjectStore.Decompile(source,dir);
        var p=ProjectDocument.Open(dir);var descriptor=p.Model.Images[0].Indices;byte[] changed=p.ReadBlob(descriptor);changed[0]=(byte)((changed[0]+1)%p.Model.Metadata.Palette.Length);
        File.WriteAllBytes(Path.Combine(dir,descriptor.Path),changed);descriptor.Sha256=ProjectStore.Hash(changed);
        File.WriteAllBytes(Path.Combine(dir,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(p.Model,ProjectStore.Json));p=ProjectDocument.Open(dir);
        string accepted=Path.Combine(root,"edited-region.acs");AcsCompiler.Compile(p,accepted);Assert.True(CompilationComparison.Compare(p,accepted).Equal);
        string reparsed=Path.Combine(root,"reparsed");ProjectStore.Decompile(accepted,reparsed);var edited=ProjectDocument.Open(reparsed);edited.ValidatePixelEditing(edited.Model.Images[0].Id);
        Assert.Equal(changed,edited.ReadBlob(edited.Model.Images[0].Indices));
        string output=Path.Combine(root,"refused.acs");
        // A separately valid project blob with an uninterpreted optional suffix must fail before binary writing.
        string second=Path.Combine(root,"second");ProjectStore.Decompile(source,second);p=ProjectDocument.Open(second);var tts=p.Model.Opaque.Single(o=>o.Kind=="tts").Data;
        byte[] extra=[..p.ReadBlob(tts),0x73];File.WriteAllBytes(Path.Combine(second,tts.Path),extra);tts.Bytes=extra.Length;tts.Sha256=ProjectStore.Hash(extra);
        File.WriteAllBytes(Path.Combine(second,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(p.Model,ProjectStore.Json));p=ProjectDocument.Open(second);
        Assert.Equal("compiler-unsupported",Assert.Throws<AcsFormatException>(()=>AcsCompiler.Compile(p,output)).Code);Assert.False(File.Exists(output));
    }
    [Fact] public void AuthoredChangedPixelsRoundtripAndMaterialMutationIsNotNormalized()
    {
        var p=CompilerTests.Authored(Path.Combine(root,"authored"));string output=Path.Combine(root,"authored.acs");AcsCompiler.Compile(p,output);
        Assert.True(CompilationComparison.Compare(p,output).Equal);p.Model.Animations[0].Frames[1].DurationTicks=6;
        var mismatch=CompilationComparison.Compare(p,output);Assert.False(mismatch.Equal);Assert.Contains(mismatch.Differences,d=>d.Path.EndsWith(".durationTicks",StringComparison.Ordinal));
    }
}
