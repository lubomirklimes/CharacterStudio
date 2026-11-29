using System.Text.Json;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;
public sealed class ProjectReloadTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-reload-"+Guid.NewGuid().ToString("N"));
    public ProjectReloadTests()=>Directory.CreateDirectory(root);
    public void Dispose()=>Directory.Delete(root,true);
    [Fact] public void SyntheticDataSurvivesMoveSourceRemovalEditSaveAndReload()
    {
        string src=Path.Combine(root,"input.acs"),dir=Path.Combine(root,"first");byte[] bytes=ProjectFixture.Create();File.WriteAllBytes(src,bytes);
        var c=AcsReader.Read(bytes);ProjectStore.Decompile(src,dir);Directory.Move(dir,Path.Combine(root,"moved"));File.Delete(src);
        var p=ProjectDocument.Open(Path.Combine(root,"moved"));var m=p.Model;var back=p.ToPlaybackCharacter();
        Assert.Equal(c.Id,back.Id);Assert.Equal(c.Palette,back.Palette);Assert.Equal((byte)2,back.TransparentIndex);Assert.Equal(c.Names,back.Names);
        Assert.Equal("Run",m.Animations[0].Name);Assert.Equal("RUN",m.Animations[0].StoredName);Assert.Equal("Return",m.Animations[0].ReturnName);
        Assert.Equal(new byte[]{0xaa,0xbb},m.Animations[0].Tail);Assert.Equal("Run",m.States[0].Animations[0]);
        foreach(int a in Enumerable.Range(0,c.Animations.Length)) foreach(int f in Enumerable.Range(0,c.Animations[a].Frames.Length))
        {
            var x=c.Animations[a].Frames[f];var y=back.Animations[a].Frames[f];
            Assert.Equal(x.Layers,y.Layers);Assert.Equal(x.Branches,y.Branches);Assert.Equal(x.DurationTicks,y.DurationTicks);Assert.Equal(x.ExitFrame,y.ExitFrame);Assert.Equal(x.Sound,y.Sound);Assert.Equal(x.MouthOverlayBytes,y.MouthOverlayBytes);
        }
        foreach(int i in Enumerable.Range(0,c.Images.Length)) Assert.Equal(bytes.AsSpan((int)c.Images[i].Block.Offset,(int)c.Images[i].Block.Size).ToArray(),p.ReadBlob(m.Images[i].Original));
        foreach(int i in Enumerable.Range(0,c.Sounds.Length)) Assert.Equal(bytes.AsSpan((int)c.Sounds[i].Block.Offset,(int)c.Sounds[i].Block.Size).ToArray(),p.ReadSound(i));
        Assert.Contains(m.Opaque,o=>o.Kind=="tts");Assert.Contains(m.Opaque,o=>o.Kind=="balloon");Assert.Contains(m.Opaque,o=>o.Kind=="file-gap");
        Assert.Equal(c.RetainedBlocks.Length,m.Opaque.Count);
        for(int i=0;i<c.RetainedBlocks.Length;i++)Assert.Equal(c.RetainedBlocks[i].Bytes,p.ReadBlob(m.Opaque[i].Data));
        Assert.Throws<NotSupportedException>(()=>AcsScheduler.Create(back)); // opaque animation tail is not executed
        var originalFrame=p.DecodeAnimation(0).Frames[0].ToArray();Assert.Contains(originalFrame,v=>v!=0);
        m.Animations[0].Frames[1].DurationTicks=42;m.Metadata.Names[0]=m.Metadata.Names[0] with { Description="Edited" };
        p.Save(Path.Combine(root,"edited"));var edited=ProjectDocument.Open(Path.Combine(root,"edited"));
        Assert.Equal(42,edited.Model.Animations[0].Frames[1].DurationTicks);Assert.Equal("Edited",edited.Model.Metadata.Names[0].Description);
        Assert.Equal(originalFrame,edited.DecodeAnimation(0).Frames[0].ToArray());
    }
    [Fact] public void EditableIndexBlobControlsRenderingRatherThanOriginalCompressedAsset()
    {
        string src=Path.Combine(root,"input.acs"),dir=Path.Combine(root,"project");File.WriteAllBytes(src,ProjectFixture.Create());ProjectStore.Decompile(src,dir);File.Delete(src);
        var p=ProjectDocument.Open(dir);var descriptor=p.Model.Images[0].Indices;byte[] indices=p.ReadBlob(descriptor);indices[1]=2;
        File.WriteAllBytes(Path.Combine(dir,descriptor.Path),indices);descriptor.Sha256=ProjectStore.Hash(indices);
        File.WriteAllBytes(Path.Combine(dir,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(p.Model,ProjectStore.Json));
        var edited=ProjectDocument.Open(dir);Assert.Equal(indices,edited.ReadBlob(edited.Model.Images[0].Indices));
        Assert.NotEqual(ProjectStore.Hash(p.DecodeAnimation(0).Frames[1].ToArray()),ProjectStore.Hash(edited.DecodeAnimation(0).Frames[1].ToArray()));
    }
    [Fact] public void SemanticDiffNamesTheEditedField()
    {
        string src=Path.Combine(root,"minimal.acs"),dir=Path.Combine(root,"project");File.WriteAllBytes(src,ReaderTests.Minimal());ProjectStore.Decompile(src,dir);
        var p=ProjectDocument.Open(dir);p.Model.Metadata.Width=129;string edited=Path.Combine(root,"edited");p.Save(edited);
        var comparison=ProjectComparison.Compare(src,edited);Assert.False(comparison.Equal);Assert.Contains(comparison.Differences,d=>d.Path=="project.metadata.width");
    }
    [CorpusFact] public void FourCharactersReloadExactlyWithNoSourceDependencyAndAllOriginalSoundBytes()
    {
        string corpus=Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        int adpcm=0,sounds=0,irregular=0;
        foreach(string relative in new[]{"Best/Genie.acs","Best/Merlin.acs","Best/G-Shrek Update.acs","Characters/Santa.acs"})
        {
            string src=Path.Combine(corpus,relative),dest=Path.Combine(root,Path.GetFileNameWithoutExtension(relative));var before=ProjectStore.Hash(File.ReadAllBytes(src));
            ProjectStore.Decompile(src,dest);var result=ProjectComparison.Compare(src,dest);Assert.True(result.Equal,JsonSerializer.Serialize(result));Assert.True(result.ComparedFrames>0);
            var doc=ProjectDocument.Open(dest);var source=AcsReader.ReadFile(src);var bytes=File.ReadAllBytes(src);
            for(int i=0;i<source.Sounds.Length;i++)
            {
                var loc=source.Sounds[i].Block;byte[] raw=doc.ReadSound(i);sounds++;
                Assert.Equal(ProjectStore.Hash(bytes.AsSpan((int)loc.Offset,(int)loc.Size)),ProjectStore.Hash(raw));
                if(raw.Length>22&&System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(20))==2)adpcm++;
                else { try { WaveAudio.Read(raw); }catch(ArgumentException) { irregular++; } }
            }
            string copy=Path.Combine(root,"copy.acs");File.Copy(src,copy);var temporary=Path.Combine(root,"detached");ProjectStore.Decompile(copy,temporary);File.Delete(copy);
            foreach(string file in Directory.GetFiles(dest,"*",SearchOption.AllDirectories)) Assert.Equal(File.ReadAllBytes(file),File.ReadAllBytes(Path.Combine(temporary,Path.GetRelativePath(dest,file))));
            var moved=Path.Combine(root,"moved");Directory.Move(temporary,moved);var standalone=ProjectDocument.Open(moved);
            int index=source.Animations.ToList().FindIndex(a=>a.Name=="Greet"||a.Name=="GestureLeft");Assert.True(standalone.DecodeAnimation(index).Frames.Count>0);
            var reference=AcsDocument.Open(src).DecodeAnimation(index);var reloaded=standalone.DecodeAnimation(index);
            int count=Math.Min(12,reference.Frames.Count);
            var sample=Enumerable.Range(0,count).Select(i=>(int)((long)i*(reference.Frames.Count-1)/Math.Max(1,count-1))).ToArray();
            using var left=new MemoryStream();using var right=new MemoryStream();
            PngWriter.Write(left,SpriteSheet.Create(sample.Select(i=>reference.Frames[i]).ToArray(),Math.Min(4,count)));
            PngWriter.Write(right,SpriteSheet.Create(sample.Select(i=>reloaded.Frames[i]).ToArray(),Math.Min(4,count)));
            Assert.Equal(ProjectStore.Hash(left.ToArray()),ProjectStore.Hash(right.ToArray()));
            Directory.Delete(moved,true);Assert.Equal(before,ProjectStore.Hash(File.ReadAllBytes(src)));
        }
        Assert.Equal(114,sounds);Assert.Equal(27,adpcm);Assert.Equal(2,irregular);
    }
}
