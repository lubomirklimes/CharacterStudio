using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

/// <summary>Mouth overlay set authoring, PNG import options and the 2048-pixel authoring policy (generic, synthetic characters).</summary>
public sealed class MouthOverlaySetTests:IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-mouth-sets-"+Guid.NewGuid().ToString("N"));
    // Index 0 is the key; 1 and 2 are distinct; 3 duplicates 1's RGB.
    static readonly uint[] Palette=[0x00FF00FF,0x00102030,0x00C04040,0x00102030,0x00F0F0F0];
    public MouthOverlaySetTests()=>Directory.CreateDirectory(root);
    public void Dispose(){try{Directory.Delete(root,true);}catch(IOException){}}

    static (ProjectDocument Project,ProjectEditHistory History) Character(int width=40,int height=30,int frames=3,int bare=-1)
    {
        var p=ProjectDocument.CreateAuthored(width,height,Palette,0);var a=p.Model.Animations[0];
        while(a.Frames.Count<frames)a.Frames.Add(new(){DurationTicks=10,ExitFrame=-2});
        var h=new ProjectEditHistory(p.Model);
        string body=p.AddIndexedImage(h,width,height,Enumerable.Repeat((byte)4,width*height).ToArray(),"Body");
        for(int f=0;f<frames;f++)if(f!=bare)Assert.True(ProjectLayerEditing.Add(p.Model,h,0,f,body,0,f==2?3:0));
        return (p,h);
    }
    static MouthOverlayImageImport Shape(MouthShape shape,byte color,int x,int y,int w=4,int h=2)=>
        new(shape,w,h,Enumerable.Repeat(color,w*h).ToArray(),(short)x,(short)y,false,"Mouth "+shape);

    [Fact]public void ImageIdsComeFromFileNamesAndArePathSafe()
    {
        Assert.Equal("Vecernicek-Closed",ProjectDocument.ImageIdFromName("Večerníček Closed"));
        Assert.Equal("Wide1",ProjectDocument.ImageIdFromName("Wide1"));
        Assert.Equal("CON-image",ProjectDocument.ImageIdFromName("CON"));Assert.Equal("con-image",ProjectDocument.ImageIdFromName("con.png"[..3]));
        Assert.Equal("COM1-image",ProjectDocument.ImageIdFromName("COM1"));
        Assert.Null(ProjectDocument.ImageIdFromName("—"));Assert.Null(ProjectDocument.ImageIdFromName("  "));
        var (p,h)=Character();
        string a=p.AddIndexedImage(h,1,1,[1],"Closed"),b=p.AddIndexedImage(h,1,1,[1],"closed");
        Assert.Equal("Closed",a);Assert.Equal("closed-2",b);Assert.Equal("images/Closed.bin",p.Model.Images.Single(i=>i.Id=="Closed").Original.Path);
        // Unnamed images keep the serial scheme.
        Assert.StartsWith("authored-image-",p.AddBlankImage(h,2,2));
    }

    [Fact]public void SingleOverlayImportCreatesAndAssignsInOneUndoStep()
    {
        var (p,h)=Character();int images=p.Model.Images.Count;
        var ids=p.ImportMouthOverlays(h,0,0,[Shape(MouthShape.Wide2,2,10,12)]);
        Assert.Equal("Mouth-Wide2",Assert.Single(ids));Assert.Equal(images+1,p.Model.Images.Count);
        var set=p.ReadMouthOverlaySet(0,0);Assert.Equal(new MouthOverlaySetEntry(MouthShape.Wide2,"Mouth-Wide2",10,12,false),Assert.Single(set));
        Assert.True(h.CanUndo);h.Undo();
        Assert.Equal(images,p.Model.Images.Count);Assert.Empty(p.Model.Animations[0].Frames[0].MouthRecords);
        h.Redo();Assert.Equal(set,p.ReadMouthOverlaySet(0,0));Assert.Equal(images+1,p.Model.Images.Count);
        p.Validate();
    }

    [Fact]public void SevenShapeSetImportIsOneStepAndRefusesDuplicatesAtomically()
    {
        var (p,h)=Character();int images=p.Model.Images.Count;
        var items=Enum.GetValues<MouthShape>().Select((s,i)=>Shape(s,(byte)(1+i%2),5+i,6)).ToArray();
        Assert.Throws<ArgumentException>(()=>p.ImportMouthOverlays(h,0,0,[items[0],items[0]]));
        Assert.Equal(images,p.Model.Images.Count);
        int before=h.RetainedCount;var ids=p.ImportMouthOverlays(h,0,0,items);
        Assert.Equal(7,ids.Length);Assert.Equal(before+1,h.RetainedCount);
        var set=p.ReadMouthOverlaySet(0,0);Assert.Equal(Enum.GetValues<MouthShape>(),set.Select(e=>e.Shape));
        Assert.Equal(Enumerable.Range(0,7).Select(i=>(short)(5+i)),set.Select(e=>e.X));
        h.Undo();Assert.Equal(images,p.Model.Images.Count);Assert.Empty(p.ReadMouthOverlaySet(0,0));
    }

    [Fact]public void FramesWithoutLayersRefuseImportWithoutCreatingImages()
    {
        var (p,h)=Character(frames:4,bare:3);
        int images=p.Model.Images.Count,steps=h.RetainedCount;
        Assert.Throws<NotSupportedException>(()=>p.ImportMouthOverlays(h,0,3,[Shape(MouthShape.Closed,1,0,0)]));
        Assert.Equal(images,p.Model.Images.Count);Assert.Equal(steps,h.RetainedCount);
    }

    [Fact]public void CopiedSetAppliesToSeveralFramesByReferenceAsOneUndoStep()
    {
        var (p,h)=Character(frames:3);
        p.ImportMouthOverlays(h,0,0,Enum.GetValues<MouthShape>().Select((s,i)=>Shape(s,1,8+i,9)).ToArray());
        int images=p.Model.Images.Count;var set=p.ReadMouthOverlaySet(0,0);
        // Frame 2 has a different pose (its layer is offset by 3 px) and an existing overlay that would be replaced.
        p.ImportMouthOverlays(h,0,2,[Shape(MouthShape.Closed,2,1,1)]);images++;
        var review=p.ReviewMouthOverlayTargets(0,0,[1,2],set);
        Assert.True(p.ReviewMouthOverlayTargets(0,0,[1],set,sourceAnimation:0)[0].SameGeometry);
        Assert.True(review[0].SameGeometry);Assert.False(review[0].ExistingDiffers);
        Assert.False(review[1].SameGeometry);Assert.True(review[1].ExistingDiffers);Assert.Equal(1,review[1].ExistingShapes);
        int steps=h.RetainedCount;
        Assert.True(p.ApplyMouthOverlaySet(h,0,[1,2],set,MouthOverlayApplyMode.Replace));
        Assert.Equal(steps+1,h.RetainedCount);Assert.Equal(images,p.Model.Images.Count); // no image duplicated
        Assert.Equal(set,p.ReadMouthOverlaySet(0,1));Assert.Equal(set,p.ReadMouthOverlaySet(0,2));
        h.Undo();Assert.Empty(p.ReadMouthOverlaySet(0,1));Assert.Equal(MouthShape.Closed,Assert.Single(p.ReadMouthOverlaySet(0,2)).Shape);
        h.Redo();Assert.Equal(set,p.ReadMouthOverlaySet(0,2));
        // Merge keeps shapes the set does not define; shift moves the applied copy only.
        h.Undo();
        Assert.True(p.ApplyMouthOverlaySet(h,0,[2],[set[1]],MouthOverlayApplyMode.Merge,dx:2,dy:-1));
        var merged=p.ReadMouthOverlaySet(0,2);Assert.Equal([MouthShape.Closed,MouthShape.Wide1],merged.Select(e=>e.Shape));
        Assert.Equal((short)(set[1].X+2),merged[1].X);Assert.Equal((short)(set[1].Y-1),merged[1].Y);
        // Identical paste is not a history step.
        Assert.False(p.ApplyMouthOverlaySet(h,0,[0],set,MouthOverlayApplyMode.Replace));
    }

    [Fact]public void ClearAndSharedShiftAreSingleStepsAndKeepImages()
    {
        var (p,h)=Character();p.ImportMouthOverlays(h,0,0,[Shape(MouthShape.Closed,1,3,4),Shape(MouthShape.Narrow,2,5,6)]);
        int images=p.Model.Images.Count;
        Assert.True(p.OffsetMouthOverlays(h,0,0,-2,3));
        Assert.Equal([(1,7),(3,9)],p.ReadMouthOverlaySet(0,0).Select(e=>((int)e.X,(int)e.Y)));
        Assert.True(p.ClearMouthOverlays(h,0,[0]));Assert.Empty(p.ReadMouthOverlaySet(0,0));Assert.Equal(images,p.Model.Images.Count);
        h.Undo();Assert.Equal(2,p.ReadMouthOverlaySet(0,0).Length);h.Undo();Assert.Equal((short)3,p.ReadMouthOverlaySet(0,0)[0].X);
    }

    [Fact]public void CanvasFitReportsClippedAndInvisibleOverlays()
    {
        var (p,_)=Character(40,30);
        Assert.Equal((false,false),p.OverlayCanvasFit(0,0,40,30));
        Assert.Equal((true,false),p.OverlayCanvasFit(38,0,4,2));
        Assert.Equal((true,true),p.OverlayCanvasFit(232,240,49,30)); // a 512-canvas mouth position on a small character
    }

    [Fact]public void SaveReopenCompileAndReadBackKeepSetsAndNativeComposition()
    {
        var (p,h)=Character(frames:2);
        p.ImportMouthOverlays(h,0,0,Enum.GetValues<MouthShape>().Select((s,i)=>Shape(s,(byte)(1+i%2),4+i,5)).ToArray());
        var set=p.ReadMouthOverlaySet(0,0);
        Assert.True(p.ApplyMouthOverlaySet(h,0,[1],set,MouthOverlayApplyMode.Replace,dx:1));
        string saved=Path.Combine(root,"saved");p.Save(saved);
        var reopened=ProjectDocument.Open(saved);
        Assert.Equal(set,reopened.ReadMouthOverlaySet(0,0));
        Assert.Equal(set.Select(e=>e with{X=(short)(e.X+1)}),reopened.ReadMouthOverlaySet(0,1));
        Assert.Contains(reopened.Model.Images,i=>i.Id=="Mouth-Wide3");
        string acs=Path.Combine(root,"mouths.acs");AcsCompiler.Compile(reopened,acs);
        var compiled=AcsDocument.Open(acs);var records=MouthOverlayRecords.Read(compiled.Character.Animations[0].Frames[0].MouthOverlayBytes);
        Assert.Equal(7,records.Count);Assert.Equal(set.Select(e=>((byte)e.Shape,e.X,e.Y)),records.OrderBy(r=>r.Type).Select(r=>(r.Type,r.X,r.Y)));
        // Wide1 (color 2) is drawn on top of the body at (5, 5) in the compiled character.
        var mouth=compiled.DecodeMouthFrame(0,0,MouthShape.Wide1).Bitmap;var pixels=mouth.ToArray();int at=(5*mouth.Width+5)*4;
        Assert.Equal(new byte[]{0xC0,0x40,0x40,255},pixels[at..(at+4)]);
        Assert.True(CompilationComparison.Compare(reopened,acs).Equal);
    }

    [Fact]public void ProductionSizedCharacterAndOverlaysAreAuthorableAndCompile()
    {
        // 512 × 512: ACS stores 16-bit dimensions; 282 of 816 distinct corpus characters exceed 256 px.
        var p=ProjectDocument.CreateCharacter(new("Big","",512,512,Palette,0));var h=new ProjectEditHistory(p.Model);
        string body=p.AddIndexedImage(h,512,512,Enumerable.Repeat((byte)4,512*512).ToArray(),"Body512");
        Assert.True(ProjectLayerEditing.Add(p.Model,h,0,0,body));
        p.ImportMouthOverlays(h,0,0,[Shape(MouthShape.Closed,1,232,240,49,30)]);
        string acs=Path.Combine(root,"big.acs");AcsCompiler.Compile(p,acs);
        var compiled=AcsDocument.Open(acs);Assert.Equal((512,512),((int)compiled.Character.Width,(int)compiled.Character.Height));
        var mouth=compiled.DecodeMouthFrame(0,0,MouthShape.Closed).Bitmap.ToArray();int at=(250*512+250)*4;
        Assert.Equal(new byte[]{0x10,0x20,0x30,255},mouth[at..(at+4)]);
        string saved=Path.Combine(root,"big");p.Save(saved);Assert.Equal(512,ProjectDocument.Open(saved).Model.Images.Single(i=>i.Id=="Body512").Width);
    }

    // ---- PNG import subset ----
    static uint Crc(ReadOnlySpan<byte> bytes){uint crc=0xffffffff;foreach(byte value in bytes){crc^=value;for(int bit=0;bit<8;bit++)crc=crc>>1^((crc&1)!=0?0xedb88320u:0);}return ~crc;}
    static byte[] Chunk(string type,byte[] payload)
    {
        byte[] result=new byte[payload.Length+12];BinaryPrimitives.WriteInt32BigEndian(result,payload.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(result,4);payload.CopyTo(result,8);
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(result.Length-4),Crc(result.AsSpan(4,result.Length-8)));return result;
    }
    static byte[] Png(int width,int height,int colorType,int depth,byte[] rows,params byte[][] chunks)
    {
        byte[] header=new byte[13];BinaryPrimitives.WriteInt32BigEndian(header,width);BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4),height);header[8]=(byte)depth;header[9]=(byte)colorType;
        using var compressed=new MemoryStream();using(var z=new ZLibStream(compressed,CompressionLevel.Fastest,true))z.Write(rows);
        return new byte[]{137,80,78,71,13,10,26,10}.Concat(Chunk("IHDR",header)).Concat(chunks.SelectMany(c=>c)).Concat(Chunk("IDAT",compressed.ToArray())).Concat(Chunk("IEND",[])).ToArray();
    }
    [Fact]public void InspectAcceptsIndexedGrayAndSafeMetadataWithNotices()
    {
        var indexed=PngImport.Inspect(Png(3,1,3,8,[0,0,1,2],Chunk("PLTE",[0,0,0,16,32,48,192,64,64]),Chunk("tRNS",[0])));
        Assert.True(indexed.IsIndexed);Assert.True(indexed.HasTransparencyChunk);Assert.Equal(1,indexed.Channels);
        Assert.Equal(4,PngImport.Inspect(Png(9,1,3,4,[0,1,2,3,4,5],Chunk("PLTE",new byte[48]))).BitDepth);
        Assert.Equal(2,PngImport.Inspect(Png(1,1,4,8,[0,9,255])).Channels);
        Assert.Equal(1,PngImport.Inspect(Png(1,1,0,8,[0,9])).Channels);
        byte[] gamma=new byte[4];BinaryPrimitives.WriteUInt32BigEndian(gamma,45455);
        var info=PngImport.Inspect(Png(1,1,6,8,[0,1,2,3,255],Chunk("sRGB",[0]),Chunk("gAMA",gamma),Chunk("tEXt",Encoding.ASCII.GetBytes("Software\0x")),Chunk("pHYs",new byte[9])));
        Assert.Contains(info.Notices,n=>n.Contains("sRGB"));Assert.Contains(info.Notices,n=>n.Contains("tEXt")&&n.Contains("pHYs"));
        Assert.Contains(PngImport.Inspect(Png(1,1,6,8,[0,1,2,3,255],Chunk("prVt",[1]))).Notices,n=>n.Contains("prVt"));
    }
    [Fact]public void InspectRefusalsAreSpecificAndActionable()
    {
        byte[] gamma=new byte[4];BinaryPrimitives.WriteUInt32BigEndian(gamma,100000);
        Assert.Contains("not sRGB-equivalent",Assert.Throws<ArgumentException>(()=>PngImport.Inspect(Png(1,1,6,8,[0,1,2,3,255],Chunk("gAMA",gamma)))).Message);
        Assert.Contains("ICC",Assert.Throws<ArgumentException>(()=>PngImport.Inspect(Png(1,1,6,8,[0,1,2,3,255],Chunk("iCCP",[1,0,0])))).Message);
        Assert.Contains("16 bits",Assert.Throws<ArgumentException>(()=>PngImport.Inspect(Png(1,1,6,16,new byte[9]))).Message);
        Assert.Contains("interlaced",Assert.Throws<ArgumentException>(()=>{var png=Png(1,1,6,8,[0,1,2,3,255]);png[28]=1;BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(29),Crc(png.AsSpan(12,17)));PngImport.Inspect(png);}).Message);
        Assert.Contains("512 × 4096",Assert.Throws<ArgumentException>(()=>PngImport.Inspect(Png(512,4096,6,8,[]))).Message);
        Assert.Contains("PLTE",Assert.Throws<ArgumentException>(()=>PngImport.Inspect(Png(1,1,3,8,[0,0]))).Message);
    }
    [Fact]public void NearestConversionNeverUsesKeyAndReportsError()
    {
        // (17,33,49) is near index 1; (250,250,250) near 4; the key's magenta is never chosen.
        var rgba=new byte[]{17,33,49,255, 250,250,250,255, 255,0,255,255, 0,0,0,0};
        Assert.False(PngImport.Map(new(4,1,rgba),Palette,0).CanApply);
        var p=PngImport.Map(new PngImportSource(new(4,1,rgba)),Palette,0,new(PngColorMatch.Nearest));
        Assert.True(p.CanApply);Assert.Equal(new byte[]{1,4,2,0},p.Indices);Assert.Equal(3,p.ApproximatePixels);Assert.True(p.MaxColorError>100);
        Assert.Equal(new byte[]{0x10,0x20,0x30,255},p.ConvertedRGBA.ToArray()[..4]);Assert.Equal(Palette,new uint[]{0x00FF00FF,0x00102030,0x00C04040,0x00102030,0x00F0F0F0});
    }
    [Fact]public void AlphaThresholdIsExplicitAndTrimmingKeepsPixelsUnresampled()
    {
        // 4×3: an antialiased 2×1 mouth at (1,1): one opaque, one alpha 200 pixel; an alpha 40 halo at (3,1).
        var rgba=new byte[4*3*4];void Put(int x,int y,byte r,byte g,byte b,byte a){int at=(y*4+x)*4;rgba[at]=r;rgba[at+1]=g;rgba[at+2]=b;rgba[at+3]=a;}
        Put(1,1,0x10,0x20,0x30,255);Put(2,1,0xC0,0x40,0x40,200);Put(3,1,0xC0,0x40,0x40,40);
        var refused=PngImport.Map(new PngImportSource(new(4,3,rgba)),Palette,0,PngMappingOptions.Strict);
        Assert.Equal(2,refused.PartialAlphaPixels);Assert.Contains("alpha threshold",refused.RefusalReason);
        var thresholded=PngImport.Map(new PngImportSource(new(4,3,rgba)),Palette,0,new(PngColorMatch.Exact,PngAlphaPolicy.Threshold,128));
        Assert.True(thresholded.CanApply);Assert.Equal(1,thresholded.ThresholdOpaquePixels);Assert.Equal(1,thresholded.ThresholdTransparentPixels);
        Assert.Equal(new PixelBounds(1,1,2,1),thresholded.OpaqueBounds);Assert.Equal(new byte[]{1,2},thresholded.Crop(thresholded.OpaqueBounds));
        Assert.Equal(2,thresholded.UsedColors);
    }
    [Fact]public void IndexedSourcesKeepExactIndicesIncludingDuplicateColors()
    {
        // Index 3 duplicates index 1's RGB. RGB mapping alone would pick 1; the indexed source keeps 3.
        var rgba=new byte[]{0x10,0x20,0x30,255, 0x10,0x20,0x30,255, 0,0,0,0};
        var source=new PngImportSource(new(3,1,rgba),[3,1,0],Palette.Select(c=>c|0xFF000000).ToArray());
        var p=PngImport.Map(source,Palette,0,PngMappingOptions.Strict);
        Assert.Equal(new byte[]{3,1,0},p.Indices);Assert.Equal(2,p.IndexPreservedPixels);Assert.Equal(0,p.DuplicateColorPixels);
        Assert.Equal(new byte[]{1,1,0},PngImport.Map(new(3,1,rgba),Palette,0).Indices);
    }

    // ---- mapping suggestions ----
    [Theory]
    [InlineData("Closed.png",MouthShape.Closed)][InlineData("mouth_wide2.png",MouthShape.Wide2)][InlineData("Genie-Narrow.PNG",MouthShape.Narrow)]
    [InlineData("WIDE4.png",MouthShape.Wide4)][InlineData("x_medium_v2.png",MouthShape.Medium)][InlineData("Mouth3.png",MouthShape.Wide3)]
    public void FileNamesSuggestShapes(string file,MouthShape expected)=>Assert.Equal(expected,MouthOverlayMapping.FromFileName(file).Shape);
    [Theory][InlineData("open.png")][InlineData("closed-to-wide1.png")][InlineData("mouth9.png")][InlineData("frame3.png")]
    public void AmbiguousOrUnknownFileNamesNeedAChoice(string file)=>Assert.Null(MouthOverlayMapping.FromFileName(file).Shape);
    [Fact]public void ProductionMetadataOverridesFileNamesAndCarriesPlacement()
    {
        string export=Path.Combine(root,"Export"),pngs=Path.Combine(export,"Speech","Explain","Canonical");Directory.CreateDirectory(pngs);
        File.WriteAllText(Path.Combine(export,"Speech","Explain","MouthOverlays.json"),
            """{"positions":[{"position":"Wide1","acs_overlay_type":1,"canonical_full_rgba":"Speech/Explain/Canonical/Closed.png","placement":[3,-2],"replace_flag":1}]}""");
        string png=Path.Combine(pngs,"Closed.png");File.WriteAllBytes(png,[0]);
        var meta=MouthOverlayMapping.FromMetadata(png,out string? source)!;
        Assert.Equal(MouthShape.Wide1,meta.Shape);Assert.Equal(MouthMappingSource.Metadata,meta.Source);Assert.Equal((3,-2),(meta.PlacementX,meta.PlacementY));Assert.True(meta.Replace);
        Assert.EndsWith("MouthOverlays.json",source);Assert.Equal(MouthShape.Wide1,MouthOverlayMapping.Suggest(png).Shape);
        Assert.Null(MouthOverlayMapping.FromMetadata(Path.Combine(pngs,"Other.png"),out _));
    }
}
