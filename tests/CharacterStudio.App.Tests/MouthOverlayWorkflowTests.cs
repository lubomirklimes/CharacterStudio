using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

/// <summary>Runs only when AGENTSTUDIO_VECERNICEK names the Večerníček production export (with Speech/Explain/MouthOverlays.json); skipped otherwise.</summary>
[Xunit.Sdk.XunitTestCaseDiscoverer("CharacterStudio.App.Tests.UiFactDiscoverer", "CharacterStudio.App.Tests")]
public sealed class VecernicekUiFactAttribute : FactAttribute
{
    public static string Export => Environment.GetEnvironmentVariable("AGENTSTUDIO_VECERNICEK") ?? "";
    public VecernicekUiFactAttribute() { if (Export.Length == 0 || !File.Exists(Path.Combine(Export, "Speech", "Explain", "MouthOverlays.json"))) Skip = "Set AGENTSTUDIO_VECERNICEK to the Vecernicek production export folder."; }
}

/// <summary>Mouth overlay import, positioning, set reuse and the Image Assets PNG workflow through the real view model and windows.</summary>
public sealed class MouthOverlayWorkflowTests:IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-mouth-workflow-"+Guid.NewGuid().ToString("N"));
    static readonly uint[] Palette=[0x00FF00FF,0x00102030,0x00C04040,0x00F0F0F0];
    public MouthOverlayWorkflowTests()=>Directory.CreateDirectory(root);
    public void Dispose(){try{Directory.Delete(root,true);}catch(IOException){}}

    /// <summary>A small unrelated character: 40×30, body layer on three frames (frame 3 posed 3 px lower).</summary>
    string SyntheticProject()
    {
        var p=ProjectDocument.CreateAuthored(40,30,Palette,0);var a=p.Model.Animations[0];
        while(a.Frames.Count<3)a.Frames.Add(new(){DurationTicks=10,ExitFrame=-2});
        var h=new ProjectEditHistory(p.Model);string body=p.AddIndexedImage(h,40,30,Enumerable.Repeat((byte)3,1200).ToArray(),"Body");
        for(int f=0;f<3;f++)ProjectLayerEditing.Add(p.Model,h,0,f,body,0,f==2?3:0);
        string path=Path.Combine(root,"synthetic");p.Save(path);return path;
    }
    /// <summary>Writes a 40×30 RGBA PNG with a 6×2 mouth at (12, 20): an opaque row in <paramref name="rgb"/> and an antialiased row (alpha 160).</summary>
    string MouthPng(string name,(byte R,byte G,byte B) rgb)
    {
        var px=new byte[40*30*4];
        for(int x=12;x<18;x++){int at=(20*40+x)*4;px[at]=rgb.R;px[at+1]=rgb.G;px[at+2]=rgb.B;px[at+3]=255;at=(21*40+x)*4;px[at]=rgb.R;px[at+1]=rgb.G;px[at+2]=rgb.B;px[at+3]=160;}
        string path=Path.Combine(root,"pngs",name);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using(var file=File.Create(path))PngWriter.Write(file,new(40,30,px));return path;
    }

    [UiFact]public async Task ImageAssetsImportsSeveralPngsNamedAfterFilesInOneUndoStep()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(SyntheticProject());
        var (palette,key)=vm.ImagePalette();
        var files=new[]{MouthPng("Smile.png",(0x10,0x20,0x30)),MouthPng("Frown.png",(0xC1,0x41,0x41))}.Select(PngImportCandidate.Load).ToArray();
        // Strict mapping refuses partial alpha and the near color; the reasons are actionable.
        foreach(var c in files)c.Map(palette,key,PngMappingOptions.Strict,false);
        Assert.All(files,c=>Assert.False(c.CanApply));Assert.Contains("alpha threshold",files[0].Status);Assert.Contains("nearest",files[1].Status);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>vm.ImportImagesAsync(files,PngMappingOptions.Strict,false,palette,key));
        int before=vm.ImageAssets().Length;
        var ids=await vm.ImportImagesAsync(files,new(PngColorMatch.Nearest,PngAlphaPolicy.Threshold,128),true,palette,key);
        Assert.Equal(["Smile","Frown"],ids);Assert.Equal(before+2,vm.ImageAssets().Length);
        Assert.Equal((6,2),(vm.ImageAssets().Single(i=>i.Id=="Smile").Width,vm.ImageAssets().Single(i=>i.Id=="Smile").Height));
        Assert.All(vm.CreateAssetPixelEditorSession("Frown")!.ReadPixels(),p=>Assert.Equal(2,p)); // nearest to C04040, never the key
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.Equal(before,vm.ImageAssets().Length);
        Assert.Equal(palette,vm.ImagePalette().Palette);
    }

    [UiFact]public async Task SyntheticSetImportPositionCopyApplyClearUndoAndPersist()
    {
        string path=SyntheticProject();using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(path);
        Assert.True(vm.CanImportMouthOverlays);Assert.False(vm.CanCopyMouthSet);Assert.False(vm.CanPasteMouthSet);
        var (palette,key)=vm.MouthImportPalette();var options=new PngMappingOptions(PngColorMatch.Exact,PngAlphaPolicy.Threshold,128);
        // Generic names: "mouth_wide1", "Robot-Closed", …: shapes come from file names; positions from the trimmed offset (12, 20).
        var shapes=Enum.GetValues<MouthShape>();
        var items=shapes.Select(s=>
        {
            var c=PngImportCandidate.Load(MouthPng($"Robot-{s}.png",s==MouthShape.Closed?((byte)0x10,(byte)0x20,(byte)0x30):((byte)0xC0,(byte)0x40,(byte)0x40)));
            Assert.Equal(s,MouthOverlayMapping.Suggest(c.Path).Shape);c.Map(palette,key,options,true);
            Assert.Equal(new PixelBounds(12,20,6,2),c.Crop);
            return new MouthOverlayImportItem(s,c,(short)c.Crop.X,(short)c.Crop.Y,false);
        }).ToArray();
        var origin=vm.SuggestMouthSourceOrigin(40,30);Assert.Equal((0,0),(origin.X,origin.Y));Assert.Contains("layer 1",origin.Reason);
        int images=vm.ImageAssets().Length;
        var ids=await vm.ImportMouthOverlaysAsync(items,options,true,palette,key);
        Assert.Equal(shapes.Select(s=>$"Robot-{s}"),ids);Assert.Equal(7,vm.DefinedMouthShapeCount);Assert.Equal(images+7,vm.ImageAssets().Length);
        Assert.Equal("Robot-Closed",vm.MouthEditorImageId);Assert.Equal(("12","20"),(vm.MouthEditorX,vm.MouthEditorY));
        // Visual positioning: one Undo step, numeric fields follow.
        vm.MouthEditorShape=MouthShape.Wide2;vm.MouthPlacementMode=true;Assert.True(vm.CanPlaceMouthOnPreview);Assert.NotNull(vm.MouthPlacementGhost);
        Assert.True(await vm.PlaceMouthOverlayAsync(14,19));Assert.Equal(("14","19"),(vm.MouthEditorX,vm.MouthEditorY));vm.MouthPlacementMode=false;
        // Shared adjustment moves all seven.
        Assert.True(await vm.ShiftMouthOverlaySetAsync(1,0));vm.MouthEditorShape=MouthShape.Narrow;Assert.Equal("13",vm.MouthEditorX);
        vm.CopyMouthOverlaySet();Assert.True(vm.HasMouthClipboard);Assert.Contains("7 shape(s)",vm.MouthClipboardText);
        // Bulk: frames 2 and 3; frame 3's pose differs and is flagged for review.
        var set=vm.MouthClipboard!;var targets=vm.MouthTargetFrames(MouthTargetScope.FrameRange,1,2);Assert.Equal([1,2],targets);
        var review=vm.ReviewMouthSetTargets(set,targets,MouthOverlayApplyMode.Replace,0,0);Assert.True(review[0].SameGeometry);Assert.False(review[1].SameGeometry);
        Assert.True(await vm.ApplyMouthSetAsync(set,targets,MouthOverlayApplyMode.Replace,0,3));
        Assert.Equal(images+7,vm.ImageAssets().Length); // references, no copies
        vm.SelectedFrameIndex=2;await vm.SelectionTask;Assert.Equal(7,vm.DefinedMouthShapeCount);Assert.Equal("23",vm.MouthEditorY);
        // Undo/redo of the bulk step restores every target at once and returns to the frame where it was applied.
        vm.UndoCommand.Execute(null);await vm.EditorTask;
        Assert.Empty(vm.EditableProject!.ReadMouthOverlaySet(0,1));Assert.Empty(vm.EditableProject.ReadMouthOverlaySet(0,2));Assert.Equal(0,vm.SelectedFrameIndex);
        vm.RedoCommand.Execute(null);await vm.EditorTask;Assert.Equal(7,vm.EditableProject.ReadMouthOverlaySet(0,2).Length);
        vm.SelectedFrameIndex=2;await vm.SelectionTask;
        Assert.True(await vm.ClearMouthOverlaySetAsync());Assert.Equal(0,vm.DefinedMouthShapeCount);
        Assert.True(await vm.PasteMouthOverlaySetAsync());Assert.Equal(7,vm.DefinedMouthShapeCount);Assert.Equal("20",vm.MouthEditorY);
        Assert.True(await vm.SaveAsync());
        var reopened=ProjectDocument.Open(path);
        Assert.Equal(7,reopened.ReadMouthOverlaySet(0,1).Length);Assert.Equal(reopened.ReadMouthOverlaySet(0,0),reopened.ReadMouthOverlaySet(0,2));
        string acs=Path.Combine(root,"robot.acs");AcsCompiler.Compile(reopened,acs);var compiled=AcsDocument.Open(acs);
        var mouth=compiled.DecodeMouthFrame(0,1,MouthShape.Wide2).Bitmap.ToArray();int at=(22*40+15)*4; // Wide2 at (15, 22) on frame 2
        Assert.Equal(new byte[]{0xC0,0x40,0x40,255},mouth[at..(at+4)]);
        Assert.Equal(new byte[]{0xF0,0xF0,0xF0,255},compiled.DecodeMouthFrame(0,1,MouthShape.Wide2).Bitmap.ToArray()[..4]);
    }

    [UiFact]public async Task OverlaysOutsideTheCanvasAreReportedAndFramesWithoutLayersRefuse()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(SyntheticProject());
        Assert.Equal((true,true),vm.MouthCanvasFit(232,240,49,30));Assert.Equal((true,false),vm.MouthCanvasFit(38,28,6,2));
        vm.SelectedFrameIndex=0;await vm.SelectionTask;
        vm.MouthPlacementMode=true;vm.MouthEditorImageId="";Assert.False(vm.CanPlaceMouthOnPreview);
    }

    static string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    /// <summary>Integration: the real Večerníček Canonical overlays (512 × 512 RGBA, antialiased) into a 512 × 512 character that uses the
    /// production GIF palette. Source files are hashed before and after: they are only read.</summary>
    [VecernicekUiFact]public async Task VecernicekCanonicalOverlaySetImportsAt512WithMetadataAndCompiles()
    {
        string export=VecernicekUiFactAttribute.Export; // production assets are local-only; not committed
        string canonical=Path.Combine(export,"Speech","Explain","Canonical");
        var pngs=Directory.GetFiles(canonical,"*.png").Order().ToArray();Assert.Equal(7,pngs.Length);
        var hashes=pngs.ToDictionary(p=>p,Hash);
        using var json=JsonDocument.Parse(File.ReadAllBytes(Path.Combine(export,"Palette","GIFPalette.json")));
        uint[] palette=json.RootElement.GetProperty("rgb_entries").EnumerateArray().Select(e=>(uint)(e[0].GetInt32()<<16|e[1].GetInt32()<<8|e[2].GetInt32())).ToArray();
        byte key=(byte)json.RootElement.GetProperty("transparent_index").GetInt32();
        // The base speaking frame from SpeakingFrame.json, as a full-canvas layer.
        string baseRgba=Path.Combine(export,"Assets","3a0fd09d539e9e31cc82c26b14d1b58c5d98026a2f87586b8b438a45dafd58f6.png");hashes[baseRgba]=Hash(baseRgba);
        var options=new PngMappingOptions(PngColorMatch.Nearest,PngAlphaPolicy.Threshold,128);
        var baseCandidate=PngImportCandidate.Load(baseRgba);baseCandidate.Map(palette,key,options,false);Assert.True(baseCandidate.CanApply,baseCandidate.Status);
        var character=ProjectDocument.CreateCharacter(new("Večerníček","",512,512,palette,key,"SpeakExplain"));var h=new ProjectEditHistory(character.Model);
        string body=character.AddIndexedImage(h,512,512,baseCandidate.Visible,"SpeakExplain-base");ProjectLayerEditing.Add(character.Model,h,0,0,body);
        string path=Path.Combine(root,"vecernicek");character.Save(path);

        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(path);
        var origin=vm.SuggestMouthSourceOrigin(512,512);Assert.Equal((0,0),(origin.X,origin.Y));
        // Why the original import failed: 512 > 256 (old cap), partial alpha, colors outside the palette. Each is now explicit.
        var strict=PngImportCandidate.Load(pngs[0]);strict.Map(palette,key,PngMappingOptions.Strict,true);
        Assert.False(strict.CanApply);Assert.Equal(348,strict.Preview!.PartialAlphaPixels);Assert.True(strict.Preview.UnmatchedPixels>400);
        var items=new List<MouthOverlayImportItem>();
        foreach(string png in pngs)
        {
            var suggestion=MouthOverlayMapping.Suggest(png);Assert.Equal(MouthMappingSource.Metadata,suggestion.Source);
            Assert.Equal(Enum.Parse<MouthShape>(Path.GetFileNameWithoutExtension(png)),suggestion.Shape);Assert.False(suggestion.Replace);
            var c=PngImportCandidate.Load(png);c.Map(palette,key,options,true);Assert.True(c.CanApply,c.Status);
            Assert.Equal(512,c.SourceWidth);Assert.InRange(c.Crop.Width,40,56);Assert.InRange(c.Crop.X,228,236);Assert.InRange(c.Crop.Y,238,244);
            items.Add(new(suggestion.Shape!.Value,c,(short)(origin.X+suggestion.PlacementX+c.Crop.X),(short)(origin.Y+suggestion.PlacementY+c.Crop.Y),false));
            var fit=vm.MouthCanvasFit(items[^1].X,items[^1].Y,c.Crop.Width,c.Crop.Height);Assert.False(fit.Clipped);
        }
        var (vp,vk)=vm.MouthImportPalette();
        var ids=await vm.ImportMouthOverlaysAsync(items,options,true,vp,vk);
        Assert.Equal(["Closed","Medium","Narrow","Wide1","Wide2","Wide3","Wide4"],ids);Assert.Equal(7,vm.DefinedMouthShapeCount);
        Assert.Equal(palette,vm.MouthImportPalette().Palette); // no palette change
        Assert.True(await vm.SaveAsync());
        string acs=Path.Combine(root,"Vecernicek-SpeakExplain.acs");var reopened=ProjectDocument.Open(path);AcsCompiler.Compile(reopened,acs);
        var compiled=AcsDocument.Open(acs);Assert.Equal(7,MouthOverlayRecords.Read(compiled.Character.Animations[0].Frames[0].MouthOverlayBytes).Count);
        foreach(var item in items)
        {
            // Every opaque converted overlay pixel appears at its canvas position in the native-order mouth composite.
            var frame=compiled.DecodeMouthFrame(0,0,item.Shape).Bitmap.ToArray();var converted=item.Candidate.ConvertedCrop!.ToArray();var crop=item.Candidate.Crop;
            for(int y=0;y<crop.Height;y++)for(int x=0;x<crop.Width;x++)
            {
                int s=(y*crop.Width+x)*4;if(converted[s+3]==0)continue;int d=((item.Y+y)*512+item.X+x)*4;
                Assert.Equal(converted.AsSpan(s,4).ToArray(),frame.AsSpan(d,4).ToArray());
            }
        }
        Assert.All(hashes,p=>Assert.Equal(p.Value,Hash(p.Key))); // production artwork untouched
    }

    static void RunSta(Func<Task> test)
    {
        Exception? error=null;
        var thread=new Thread(()=>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var frame=new DispatcherFrame();
            Dispatcher.CurrentDispatcher.InvokeAsync(async()=>{try{await test();}catch(Exception ex){error=ex;}finally{frame.Continue=false;}});
            Dispatcher.PushFrame(frame);Dispatcher.CurrentDispatcher.InvokeShutdown();
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(60)),"STA test timed out.");
        if(error!=null)throw new Xunit.Sdk.XunitException(error.ToString());
    }

    [UiFact]public void ImportSetWindowReviewsMappingDuplicatesAndAppliesOneStep()=>RunSta(async()=>
    {
        string path=SyntheticProject();using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(path);
        var window=new MouthOverlayImportWindow(vm,null);
        window.AddFiles([MouthPng("Closed.png",(0x10,0x20,0x30)),MouthPng("unknown.png",(0xC0,0x40,0x40)),MouthPng("x-closed.png",(0xC0,0x40,0x40))]);
        Assert.False(window.CanApply);Assert.Contains("need attention",window.Summary);
        var rows=window.Rows;Assert.Equal(MouthShape.Closed,rows[0].Shape);Assert.Null(rows[1].Shape);Assert.Contains("Choose the mouth shape",rows[1].Status);
        rows[2].ShapeChoice=MouthImportRow.Skip;Assert.Contains("alpha threshold",rows[0].Status);rows[2].ShapeChoice=nameof(MouthShape.Closed);
        window.SetOptions(PngColorMatch.Exact,PngAlphaPolicy.Threshold);
        Assert.Contains("more than one",rows[2].Status); // duplicate Closed is never applied silently
        rows[1].ShapeChoice=nameof(MouthShape.Medium);rows[2].ShapeChoice=MouthImportRow.Skip;
        Assert.True(window.CanApply,window.Summary);Assert.Equal(("12","20"),(rows[0].XText,rows[0].YText));
        window.SetOrigin(2,-1);Assert.Equal(("14","19"),(rows[0].XText,rows[0].YText));
        rows[1].XText="5";window.SetOrigin(0,0);Assert.Equal("5",rows[1].XText); // a typed override stays
        int steps=0;vm.PropertyChanged+=(_,e)=>{if(e.PropertyName==nameof(vm.IsDirty))steps++;};
        await window.ApplyAsync();
        Assert.Equal(["Closed","unknown"],window.ImportedIds!);Assert.Equal(2,vm.DefinedMouthShapeCount);
        vm.UndoCommand.Execute(null);await vm.EditorTask;Assert.Equal(0,vm.DefinedMouthShapeCount);Assert.DoesNotContain("Closed",vm.ImageAssetIds);
        window.Close();
    });

    [UiFact]public void ApplyWindowRequiresConfirmationForDifferentPoses()=>RunSta(async()=>
    {
        string path=SyntheticProject();using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(path);
        var (palette,key)=vm.MouthImportPalette();var options=new PngMappingOptions(PngColorMatch.Exact,PngAlphaPolicy.Threshold,128);
        var c=PngImportCandidate.Load(MouthPng("Closed.png",(0x10,0x20,0x30)));c.Map(palette,key,options,true);
        await vm.ImportMouthOverlaysAsync([new(MouthShape.Closed,c,12,20,false)],options,true,palette,key);
        vm.CopyMouthOverlaySet();
        var window=new MouthOverlayApplyWindow(vm,vm.MouthClipboard!,MouthTargetScope.NextFrame);
        Assert.True(window.CanApply);Assert.False(window.NeedsConfirmation);
        window.SetScope(MouthTargetScope.EntireAnimation);Assert.True(window.NeedsConfirmation);Assert.False(window.CanApply);
        Assert.Contains("Pose differs",window.Targets.Single(t=>t.Review.Frame==2).ResultText);
        window.Confirm();Assert.True(window.CanApply);Assert.True(await window.ApplyAsync());
        Assert.All(new[]{0,1,2},f=>Assert.Single(ProjectDocumentOf(vm).ReadMouthOverlaySet(0,f)));
        vm.UndoCommand.Execute(null);await vm.EditorTask;
        Assert.Empty(ProjectDocumentOf(vm).ReadMouthOverlaySet(0,1));Assert.Single(ProjectDocumentOf(vm).ReadMouthOverlaySet(0,0));
        window.Close();
    });
    static ProjectDocument ProjectDocumentOf(CharacterEditorViewModel vm)=>vm.EditableProject!;

    [UiFact]public void FrameEditorToolbarsExposeImageAssetsAndMouthCommands()=>RunSta(async()=>
    {
        var window=new CharacterEditorWindow{Width=1400,Height=900};var vm=(CharacterEditorViewModel)window.DataContext;
        await vm.OpenProjectAsync(SyntheticProject());
        window.Measure(new Size(1400,900));window.Arrange(new Rect(0,0,1400,900));window.UpdateLayout();
        var editor=Descendants(window).OfType<FrameEditorView>().Single();
        var images=Assert.IsType<Button>(editor.FindName("ImagesButton"));Assert.Equal("Image Assets…",images.Content);
        Assert.Equal("Image Assets",System.Windows.Automation.AutomationProperties.GetName(images));Assert.NotNull(images.ToolTip);
        foreach(string name in new[]{"ImportMouthButton","ImportMouthSetButton","MouthImageAssetsButton","MouthPixelsButton","CopyMouthSetButton","PasteMouthSetButton","ApplyMouthSetButton","ClearMouthSetButton"})
        {
            var button=Assert.IsType<Button>(editor.FindName(name));Assert.NotNull(button.Tag);
            Assert.False(string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(button)));
        }
        Assert.True(Assert.IsType<Button>(editor.FindName("ImportMouthSetButton")).IsEnabled);
        Assert.False(Assert.IsType<Button>(editor.FindName("PasteMouthSetButton")).IsEnabled);
        window.Close();vm.Dispose();
    });
    static IEnumerable<DependencyObject> Descendants(DependencyObject node)
    {
        var children=new List<DependencyObject>();
        if(node is System.Windows.Media.Visual||node is System.Windows.Media.Media3D.Visual3D)for(int i=0;i<System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);i++)children.Add(System.Windows.Media.VisualTreeHelper.GetChild(node,i));
        foreach(var logical in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())if(!children.Contains(logical))children.Add(logical);
        foreach(var child in children){yield return child;foreach(var d in Descendants(child))yield return d;}
    }
}
