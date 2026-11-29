using System.Buffers.Binary;
using System.Text.Json;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;
public sealed class CompilerTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-compiler-"+Guid.NewGuid().ToString("N"));
    public CompilerTests()=>Directory.CreateDirectory(root);
    public void Dispose()=>Directory.Delete(root,true);
    internal static ProjectDocument Authored(string root)
    {
        Directory.CreateDirectory(root);var m=new CharacterProject {SourceSha256=new string('0',64),SourceBytes=256,
            Metadata=new(){Major=2,Minor=1,Style=HeaderConventions.AuthoredStyle,Id=Guid.Parse("12345678-1234-5678-90ab-1234567890ab"),Width=2,Height=1,TransparentIndex=2,UnknownHeader=2,Palette=[0xaaff0000,0xbb00ff00,0xcc0000ff],Names=[new(0x405,"Synthetic","Original hand-authored fixture","")]},
            States=[new(){Name="Showing",Animations=["Run"]}],
            Animations=[new(){Name="Run",StoredName="RUN",ReturnType=0,ReturnName="Return",Frames=[new(){DurationTicks=0,ExitFrame=-2,SoundSentinel=-2,Branches=[0x00640001],Layers=[new(){ImageId="image",X=-1,Y=0},new(){ImageId="image",X=1,Y=-1}]},new(){DurationTicks=5,ExitFrame=-1,SoundId="sound",Layers=[new(){ImageId="image"}]}]},
                new(){Name="Return",StoredName="RETURN",ReturnType=2,Frames=[new(){DurationTicks=65535,ExitFrame=-1}]}]};
        byte[] original=new byte[14];original[0]=1;BinaryPrimitives.WriteUInt16LittleEndian(original.AsSpan(1),2);BinaryPrimitives.WriteUInt16LittleEndian(original.AsSpan(3),1);BinaryPrimitives.WriteUInt32LittleEndian(original.AsSpan(6),4);original[10]=1;original[11]=0;original[12]=0x91;original[13]=0x92;
        ProjectBlob Blob(string path,byte[] bytes){File.WriteAllBytes(Path.Combine(root,path),bytes);return new(){Path=path,Bytes=bytes.Length,Sha256=ProjectStore.Hash(bytes)};}
        m.Images.Add(new(){Id="image",SourceOffset=0,Checksum=123,Width=2,Height=1,Original=Blob("original.bin",original),Indices=Blob("indexed.bin",[0,1,0x93,0x94])});
        m.Sounds.Add(new(){Id="sound",SourceOffset=0,Checksum=456,Original=Blob("sound.bin",[0x52,0x49,0x46,0x46,0xff,0,2,7])});
        File.WriteAllBytes(Path.Combine(root,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(m,ProjectStore.Json));return ProjectDocument.Open(root);
    }
    [Fact] public void StandaloneAuthoredProjectCompilesEditedIndicesInsteadOfProvenance()
    {
        var p=Authored(Path.Combine(root,"project"));string output=Path.Combine(root,"new.acs");var result=AcsCompiler.Compile(p,output);
        var c=AcsReader.ReadFile(output);Assert.Equal(p.Model.Metadata.Id,c.Id);Assert.Equal(p.Model.Metadata.Palette,c.Palette);Assert.Equal((byte)2,c.TransparentIndex);
        Assert.Equal(new[]{"Run","Return"},c.Animations.Select(a=>a.Name));Assert.Equal("RUN",c.Animations[0].StoredName);Assert.Equal((byte)0,c.Animations[0].ReturnType);Assert.Equal("Return",c.Animations[0].ReturnName);
        Assert.Equal(-2,c.Animations[0].Frames[0].ExitFrame);Assert.Equal(-2,c.Animations[0].Frames[0].Sound);Assert.Equal(0x00640001u,c.Animations[0].Frames[0].Branches[0]);Assert.Equal(65535,c.Animations[1].Frames[0].DurationTicks);
        Assert.Equal(2,c.Animations[0].Frames[0].Layers.Length);Assert.Equal(-1,c.Animations[0].Frames[0].Layers[0].X);Assert.Equal(0u,c.Images[0].Checksum);Assert.Equal(0u,c.Sounds[0].Checksum);
        var raw=File.ReadAllBytes(output);var image=c.Images[0].Block;int at=(int)image.Offset;int n=BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(at+6));
        Assert.Equal(1,raw[at+5]);Assert.Equal(new byte[]{0,1,0x93,0x94},ImageCompression.Decode(raw.AsSpan(at+10,n).ToArray(),4));
        Assert.Equal(p.ReadSound(0),raw.AsSpan((int)c.Sounds[0].Block.Offset,(int)c.Sounds[0].Block.Size).ToArray());
        string second=Path.Combine(root,"second.acs");Assert.Equal(result.Sha256,AcsCompiler.Compile(p,second).Sha256);Assert.Equal(File.ReadAllBytes(output),File.ReadAllBytes(second));
        var preview=AcsDocument.Open(output).DecodeAnimation(0);Assert.Equal(new byte[]{255,0,0,255,0,255,0,255},preview.Frames[1].ToArray());
        string detached=Path.Combine(root,"decompiled");ProjectStore.Decompile(output,detached);Assert.Equal(p.ReadBlob(p.Model.Images[0].Indices),ProjectDocument.Open(detached).ReadBlob(ProjectDocument.Open(detached).Model.Images[0].Indices));
    }
    [Fact] public void ExistingDestinationAndFailureCancellationLeaveNoPartialOutput()
    {
        var p=Authored(Path.Combine(root,"project"));string output=Path.Combine(root,"new.acs");File.WriteAllBytes(output,[1,2,3]);Assert.Throws<IOException>(()=>AcsCompiler.Compile(p,output));Assert.Equal(new byte[]{1,2,3},File.ReadAllBytes(output));
        string failed=Path.Combine(root,"failed.acs");Assert.Throws<AcsFormatException>(()=>AcsCompiler.Compile(p,failed,policy:new(MaxOutputBytes:40)));Assert.False(File.Exists(failed));Assert.Empty(Directory.GetFiles(root,".agentstudio-compile-*"));
        using var cancel=new CancellationTokenSource();cancel.Cancel();Assert.Throws<OperationCanceledException>(()=>AcsCompiler.Compile(p,failed,cancel.Token));Assert.False(File.Exists(failed));
        if(OperatingSystem.IsWindows())Assert.Throws<ArgumentException>(()=>AcsCompiler.Compile(p,"C:/Agent/Libraries/compiler-forbidden.acs"));
    }
    // Phase 8 (7D A3/A4): "branch" (out-of-range target, weight above 100 %) and "exit" (below -2) moved here from the refusal theory below.
    [Theory] [InlineData("state")] [InlineData("return")] [InlineData("exit-past-end")] [InlineData("branch")] [InlineData("exit")]
    public void UnresolvedNamesAndExitPastEndAreKeptVerbatimAndReportedNotRefused(string type)
    {
        var p=Authored(Path.Combine(root,"project"));
        switch(type)
        {
            case "state":p.Model.States[0].Animations=["missing"];break;
            case "return":p.Model.Animations[0].ReturnType=0;p.Model.Animations[0].ReturnName="missing";break;
            case "exit-past-end":p.Model.Animations[0].Frames[0].ExitFrame=99;break;
            case "branch":p.Model.Animations[0].Frames[0].Branches=[uint.MaxValue];break;
            case "exit":p.Model.Animations[0].Frames[0].ExitFrame=-3;break;
        }
        string output=Path.Combine(root,"kept.acs");AcsCompiler.Compile(p,output);var c=AcsReader.ReadFile(output);
        Assert.True(CompilationComparison.Compare(p,output).Equal);
        Assert.Contains(ProjectDiagnostics.Analyze(p),d=>d.Severity==DiagnosticSeverity.RuntimeConcern);
        if(type=="state")Assert.Equal(["missing"],c.States[p.Model.States[0].Name]);
        if(type=="return")Assert.Equal("missing",c.Animations[0].ReturnName);
        if(type=="exit-past-end")Assert.Equal(99,c.Animations[0].Frames[0].ExitFrame);
        if(type=="branch")Assert.Equal([uint.MaxValue],c.Animations[0].Frames[0].Branches);
        if(type=="exit")Assert.Equal(-3,c.Animations[0].Frames[0].ExitFrame);
    }
    [Theory] [InlineData("unknown-opaque")] [InlineData("animation-tail")]
    public void UnsafeOrInvalidStructuresAreRejectedRatherThanNormalized(string type)
    {
        var p=Authored(Path.Combine(root,"project"));
        switch(type)
        {
            case "unknown-opaque":
                byte[] data=[7,8];string directory=Path.Combine(root,"project");File.WriteAllBytes(Path.Combine(directory,"opaque.bin"),data);
                p.Model.Opaque.Add(new(){Id="opaque",Kind="file-gap",SourceOffset=0,Data=new(){Path="opaque.bin",Bytes=data.Length,Sha256=ProjectStore.Hash(data)}});
                File.WriteAllBytes(Path.Combine(directory,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(p.Model,ProjectStore.Json));p=ProjectDocument.Open(directory);break;
            case "animation-tail":p.Model.Animations[0].Tail=[1];break;
        }
        Assert.Throws<AcsFormatException>(()=>AcsCompiler.Compile(p,Path.Combine(root,"bad.acs")));Assert.False(File.Exists(Path.Combine(root,"bad.acs")));
    }
    [CorpusFact] public void GenieAndMerlinRealRegionsAndOptionalMetadataCompile()
    {
        foreach(string name in new[]{"Genie","Merlin"})
        {
            string source=Path.Combine(Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!,"Best",name+".acs"),dir=Path.Combine(root,name);ProjectStore.Decompile(source,dir);
            var p=ProjectDocument.Open(dir);string output=Path.Combine(root,name+".acs");AcsCompiler.Compile(p,output);
            var c=AcsReader.ReadFile(output);Assert.Equal(p.Model.Images.Count,c.Images.Length);Assert.Equal(p.Model.Animations.Count,c.Animations.Length);Assert.Equal(p.Model.Metadata.Names,c.Names);
        }
    }
}
