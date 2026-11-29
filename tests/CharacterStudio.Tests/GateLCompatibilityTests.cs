using System.Buffers.Binary;
using System.Text.Json;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

/// <summary>Gate L: native layer order, lossless preservation, palette/metadata editing and authoring diagnostics.</summary>
public sealed class GateLCompatibilityTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-gatel-"+Guid.NewGuid().ToString("N"));
    public GateLCompatibilityTests()=>Directory.CreateDirectory(root);
    public void Dispose()=>Directory.Delete(root,true);
    static string Corpus(params string[] parts)=>Path.Combine([Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!,..parts]);

    /// <summary>Two overlapping solid squares plus a mouth image: palette 0 key, 1 red, 2 blue, 3 green, 4 yellow.</summary>
    static ProjectDocument Probe(out ProjectEditHistory history)
    {
        var p=ProjectDocument.CreateCharacter(new("Probe","Layer probe",8,8,[0xFF00FF,0xFF0000,0x0000FF,0x00FF00,0xFFFF00],0,"RestPose"));
        history=new ProjectEditHistory(p.Model);
        string red=p.AddIndexedImage(history,4,4,Enumerable.Repeat((byte)1,16).ToArray()),blue=p.AddIndexedImage(history,4,4,Enumerable.Repeat((byte)2,16).ToArray());
        string green=p.AddIndexedImage(history,2,2,Enumerable.Repeat((byte)3,4).ToArray());
        var frame=p.Model.Animations[0].Frames[0];frame.Layers=[new(){ImageId=red,X=0,Y=0},new(){ImageId=blue,X=2,Y=2}];
        p.Model.States=[new(){Name="Showing",Animations=["RestPose"]},new(){Name="Hiding",Animations=["RestPose"]},new(){Name="Speaking",Animations=["RestPose"]}];
        p.Validate();history=new ProjectEditHistory(p.Model);_=green;return p;
    }
    static uint Pixel(RgbaBitmap b,int x,int y){var a=b.ToArray();int at=(y*b.Width+x)*4;return (uint)(a[at]<<16|a[at+1]<<8|a[at+2]);}

    [Fact] public void FrameLayerZeroIsDrawnInFrontAsTheNativeRuntimeDoes()
    {
        var p=Probe(out _);var frame=p.DecodeAnimation(0).Frames[0];
        // Overlap (2..3,2..3): red layer 0 in front, matching the Double Agent capture in artifacts/gate-l/native-probe.
        Assert.Equal(0xFF0000u,Pixel(frame,3,3));Assert.Equal(0x0000FFu,Pixel(frame,5,5));
        string acs=Path.Combine(root,"probe.acs");AcsCompiler.Compile(p,acs);
        Assert.Equal(0xFF0000u,Pixel(AcsDocument.Open(acs).DecodeAnimation(0).Frames[0],3,3));
    }

    [Fact] public void MultiLayerMouthEditingUsesNativeOrderAndReplaceBodyHidesLayerZero()
    {
        var p=Probe(out _);string green=p.Model.Images[2].Id;
        p.SetMouthOverlay(0,0,MouthShape.Closed,green,2,2,replace:false);
        var shown=p.DecodeMouthFrame(0,0,MouthShape.Closed).Bitmap;
        Assert.Equal(0x00FF00u,Pixel(shown,2,2));Assert.Equal(0xFF0000u,Pixel(shown,0,0));
        p.SetMouthOverlay(0,0,MouthShape.Closed,green,2,2,replace:true);
        var replaced=p.DecodeMouthFrame(0,0,MouthShape.Closed).Bitmap;
        // Replace Body skips layer 0 (red); layer 1 (blue) and the overlay remain.
        Assert.Equal(0u,(uint)replaced.ToArray()[3]);Assert.Equal(0x00FF00u,Pixel(replaced,3,3));Assert.Equal(0x0000FFu,Pixel(replaced,5,5));
        string acs=Path.Combine(root,"mouth.acs");AcsCompiler.Compile(p,acs);var doc=AcsDocument.Open(acs);
        Assert.Equal(replaced.ToArray(),doc.DecodeMouthFrame(0,0,MouthShape.Closed).Bitmap.ToArray());
        Assert.True(CompilationComparison.Compare(p,acs).Equal);
    }

    [Fact] public void PaletteColorAndNamesEditAreAtomicUndoableAndNeverTouchIndices()
    {
        var p=Probe(out var h);var indices=p.Model.Images.Select(i=>p.ReadBlob(i.Indices)).ToArray();uint reserved=p.Model.Metadata.Palette[1]&0xFF000000;
        Assert.True(p.SetPaletteColors(h,new Dictionary<int,uint>{[1]=0x112233,[2]=0x445566}));
        Assert.Equal(reserved|0x112233u,p.Model.Metadata.Palette[1]);Assert.Equal(0x112233u,Pixel(p.DecodeAnimation(0).Frames[0],0,0));
        Assert.Equal(indices,p.Model.Images.Select(i=>p.ReadBlob(i.Indices)).ToArray());
        Assert.Throws<ArgumentOutOfRangeException>(()=>p.SetPaletteColors(h,new Dictionary<int,uint>{[9]=0}));
        h.Undo();Assert.Equal(0xFF0000u,p.Model.Metadata.Palette[1]&0xFFFFFF);h.Redo();Assert.Equal(0x112233u,p.Model.Metadata.Palette[1]&0xFFFFFF);
        Assert.True(p.SetLocalizedNames(h,[new(1033,"Probe","English",""),new(1029,"Sonda","Česky","extra")]));
        Assert.Throws<ArgumentException>(()=>p.SetLocalizedNames(h,[new(1033,"A","",""),new(1033,"B","","")]));
        Assert.Throws<ArgumentException>(()=>p.SetLocalizedNames(h,[new(1033," padded","","")]));
        Assert.Equal(2,p.Model.Metadata.Names.Count);
        string saved=Path.Combine(root,"saved");p.Save(saved);var reopened=ProjectDocument.Open(saved);
        Assert.Equal(p.Model.Metadata.Palette,reopened.Model.Metadata.Palette);Assert.Equal(p.Model.Metadata.Names,reopened.Model.Metadata.Names);
        string acs=Path.Combine(root,"meta.acs");AcsCompiler.Compile(reopened,acs);var c=AcsReader.ReadFile(acs);
        Assert.Equal(p.Model.Metadata.Palette,c.Palette);Assert.Equal(p.Model.Metadata.Names,c.Names);Assert.True(CompilationComparison.Compare(reopened,acs).Equal);
        h.Undo();Assert.Single(p.Model.Metadata.Names);
    }

    [Fact] public void PaletteRemapPreviewsDifferencesRefusesSilentTransparencyAndAppliesAtomically()
    {
        var p=Probe(out var h);var before=p.Model.Images.Select(i=>p.ReadBlob(i.Indices)).ToArray();
        // Red (1) -> yellow (4): 16 red pixels change color; nothing becomes transparent.
        var preview=p.PreviewPaletteRemap(ProjectDocument.RedirectIndex(1,4));
        Assert.True(preview.CanApply);Assert.Equal(16,preview.ChangedPixels);Assert.Equal(0,preview.BecomeTransparent);Assert.Equal(255,preview.MaxColorDifference);
        Assert.Equal(before,p.Model.Images.Select(i=>p.ReadBlob(i.Indices)).ToArray());
        // Visible -> key needs explicit consent; key -> visible is never allowed.
        var hide=p.PreviewPaletteRemap(ProjectDocument.RedirectIndex(2,0));Assert.False(hide.CanApply);Assert.Equal(16,hide.BecomeTransparent);
        Assert.True(p.PreviewPaletteRemap(ProjectDocument.RedirectIndex(2,0),allowNewTransparency:true).CanApply);
        Assert.False(p.PreviewPaletteRemap(ProjectDocument.RedirectIndex(0,1)).CanApply);
        Assert.Throws<InvalidOperationException>(()=>p.ApplyPaletteRemap(h,ProjectDocument.RedirectIndex(2,0)));
        Assert.Equal(before,p.Model.Images.Select(i=>p.ReadBlob(i.Indices)).ToArray());
        Assert.True(p.ApplyPaletteRemap(h,ProjectDocument.RedirectIndex(1,4)));
        Assert.Equal(0xFFFF00u,Pixel(p.DecodeAnimation(0).Frames[0],0,0));
        h.Undo();Assert.Equal(before,p.Model.Images.Select(i=>p.ReadBlob(i.Indices)).ToArray());h.Redo();
        string acs=Path.Combine(root,"remap.acs");AcsCompiler.Compile(p,acs);Assert.True(CompilationComparison.Compare(p,acs).Equal);
    }

    [Fact] public void DiagnosticsSeparateBlockingErrorsWarningsAndRuntimeConcernsWithNavigation()
    {
        var p=Probe(out var h);
        Assert.DoesNotContain(ProjectDiagnostics.Analyze(p),d=>d.Severity==DiagnosticSeverity.Error);
        p.Model.States=[];p.Model.Animations[0].Frames[0].DurationTicks=40000;
        p.Model.Animations.Add(new(){Name="Branchy",StoredName="Branchy",ReturnType=0,ReturnName="Nowhere",Frames=[
            new(){DurationTicks=10,ExitFrame=-1,Branches=[0x00640002]},new(){DurationTicks=10,ExitFrame=-1},new(){DurationTicks=10,ExitFrame=-1,Branches=[0x00320009]}]});
        var d=ProjectDiagnostics.Analyze(p);
        Assert.Contains(d,x=>x.Code=="showing-state"&&x.Severity==DiagnosticSeverity.RuntimeConcern&&x.Target=="states");
        Assert.Contains(d,x=>x.Code=="duration-native"&&x.Animation==0&&x.Frame==0);
        Assert.Contains(d,x=>x.Code=="return-name"&&x.Animation==1);
        Assert.Contains(d,x=>x.Code=="unreachable-frame"&&x.Animation==1&&x.Frame==1);
        // Phase 8 (7D A3/A4): an out-of-range branch target is informational (its interval continues sequentially) and compiles verbatim.
        Assert.DoesNotContain(d,x=>x.BlocksCompilation);
        var branch=Assert.Single(d,x=>x.Code=="branch-target");Assert.Equal(DiagnosticSeverity.RuntimeConcern,branch.Severity);Assert.Equal((1,2),(branch.Animation,branch.Frame));
        AcsCompiler.Compile(p,Path.Combine(root,"branch-target.acs"));
        // A palette entry equal to the key color renders transparent natively when pixels use it.
        p.Model.Animations[1].Frames[2].Branches=[];p.Model.Metadata.Palette[4]=0xFF00FF;
        var twin=p.PreviewPaletteRemap(ProjectDocument.RedirectIndex(1,4));_=twin;
        Assert.DoesNotContain(ProjectDiagnostics.Analyze(p),x=>x.Code=="palette-key-twin");
        p.Model.Metadata.Palette[1]=0xFF00FF;
        Assert.Contains(ProjectDiagnostics.Analyze(p),x=>x.Code=="palette-key-twin"&&x.Target=="palette");
        Assert.DoesNotContain(ProjectDiagnostics.Analyze(p),x=>x.BlocksCompilation);_=h;
    }

    [CorpusFact] public void RealCorpusDecompileSaveCompilePreservesStructuresTheEditorCannotEdit()
    {
        // Victor/BillG: multi-layer mouth frames; Ben: undecodable images; simon: trailing block; BonziBuddy: exit past end; PLANY: unresolved state.
        foreach(var path in new[]{Corpus("Best","Victor.acs"),Corpus("Best","BillG.acs"),Corpus("classic-ms-agents","Ben.acs"),Corpus("classic-ms-agents","simon.acs"),
            Corpus("Characters","BonziBuddy.acs"),Corpus("classic-ms-agents","PLANY.ACS")})
        {
            string name=Path.GetFileNameWithoutExtension(path),dir=Path.Combine(root,name),saved=dir+"-saved",acs=dir+".acs",second=dir+"-second";
            byte[] source=File.ReadAllBytes(path);var original=AcsReader.Read(source);
            ProjectStore.Decompile(path,dir);var p=ProjectDocument.Open(dir);p.Save(saved);var reopened=ProjectDocument.Open(saved);
            AcsCompiler.Compile(reopened,acs);var cmp=CompilationComparison.Compare(reopened,acs);Assert.True(cmp.Equal,name+": "+JsonSerializer.Serialize(cmp.Differences));
            ProjectStore.Decompile(acs,second);Assert.True(CompilationComparison.CompareProjects(reopened,ProjectDocument.Open(second)).Equal,name);
            var compiled=AcsReader.ReadFile(acs);byte[] output=File.ReadAllBytes(acs);
            for(int i=0;i<original.Images.Length;i++)
                if(reopened.Model.Images[i].Undecodable!=null)
                    Assert.Equal(source.AsSpan((int)original.Images[i].Block.Offset,(int)original.Images[i].Block.Size).ToArray(),
                        output.AsSpan((int)compiled.Images[i].Block.Offset,(int)compiled.Images[i].Block.Size).ToArray());
            Assert.Equal(original.States.Keys.Order(),compiled.States.Keys.Order());
            Assert.Equal(original.Animations.Select(a=>(a.ReturnType,a.ReturnName,string.Join(",",a.Frames.Select(f=>$"{f.ExitFrame}:{string.Join("/",f.Branches)}:{Convert.ToHexString(f.MouthOverlayBytes)}")))),
                compiled.Animations.Select(a=>(a.ReturnType,a.ReturnName,string.Join(",",a.Frames.Select(f=>$"{f.ExitFrame}:{string.Join("/",f.Branches)}:{Convert.ToHexString(f.MouthOverlayBytes)}")))));
            foreach(var kind in new[]{"file-trailer"})
                Assert.Equal(original.RetainedBlocks.Where(b=>b.Kind==kind).Select(b=>Convert.ToHexString(b.Bytes)),compiled.RetainedBlocks.Where(b=>b.Kind==kind).Select(b=>Convert.ToHexString(b.Bytes)));
            Assert.Equal(ProjectStore.Hash(source),ProjectStore.Hash(File.ReadAllBytes(path)));
        }
    }

    [CorpusFact] public void GenieRegionMouthEditCompilesWithUnrelatedBytesUnchanged()
    {
        string dir=Path.Combine(root,"Genie");ProjectStore.Decompile(Corpus("Best","Genie.acs"),dir);var p=ProjectDocument.Open(dir);var h=new ProjectEditHistory(p.Model);
        int rest=p.Model.Animations.FindIndex(a=>a.Name=="RestPose");var records=p.EditableMouthOverlays(rest,0);
        var wide=records.Single(r=>r.Type==(byte)MouthShape.Wide1);string image=p.Model.Images[wide.Image].Id;
        byte[] raw=p.ReadBlob(p.Model.Images[wide.Image].Original);Assert.True(raw.Length>10+BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(6))+8); // region-bearing mouth image
        var blobs=p.Model.Images.Select(i=>p.ReadBlob(i.Original)).ToArray();
        p.SetMouthOverlay(rest,0,MouthShape.Wide1,image,(short)(wide.X+3),(short)(wide.Y-2),replace:wide.ReplaceFlag==1);
        var after=p.EditableMouthOverlays(rest,0);Assert.Equal(records.Count,after.Count);
        Assert.All(after.Where(r=>r.Type!=(byte)MouthShape.Wide1),r=>Assert.Contains(r,records));
        Assert.Equal(blobs,p.Model.Images.Select(i=>p.ReadBlob(i.Original)).ToArray());
        string acs=Path.Combine(root,"Genie.acs");AcsCompiler.Compile(p,acs);Assert.True(CompilationComparison.Compare(p,acs).Equal);
        var shown=AcsDocument.Open(acs).DecodeMouthFrame(rest,0,MouthShape.Wide1).Bitmap.ToArray();
        Assert.Equal(p.DecodeMouthFrame(rest,0,MouthShape.Wide1).Bitmap.ToArray(),shown);_=h;
    }
}
