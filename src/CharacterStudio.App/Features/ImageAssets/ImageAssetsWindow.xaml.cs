using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.App;

public partial class ImageAssetsWindow : Window
{
    readonly CharacterEditorViewModel model;
    readonly List<PngImportCandidate> candidates=[];
    uint[] previewPalette=[];
    byte previewKey;
    bool busy,ready;
    readonly MouthShape? mouthShape;
    string? SelectedId=>(AssetList.SelectedItem as ImageAssetRow)?.Id;
    /// <summary>Image chosen with "Use for mouth shape" (opened from the Mouth overlays toolbar), or null.</summary>
    public string? ChosenMouthImage {get;private set;}
    public ImageAssetsWindow(CharacterEditorViewModel model):this(model,null,null){}
    /// <param name="preferredId">Image to select first (defaults to the selected layer's image).</param>
    /// <param name="mouthShape">When opened for a mouth shape, offers "Use for mouth shape" instead of changing layers.</param>
    public ImageAssetsWindow(CharacterEditorViewModel model,string? preferredId,MouthShape? mouthShape)
    {
        this.model=model;this.mouthShape=mouthShape;InitializeComponent();
        Width=Math.Min(Width,Math.Max(MinWidth,SystemParameters.WorkArea.Width-24));
        Height=Math.Min(Height,Math.Max(MinHeight,SystemParameters.WorkArea.Height-24));
        if(mouthShape is {} shape){UseForMouthButton.Visibility=Visibility.Visible;UseForMouthButton.Content=$"Use for {shape}";Title=$"Image assets · {shape} mouth";}
        var (blankWidth,blankHeight)=model.BlankImageDefaultSize(mouthShape!=null?preferredId:null);
        WidthText.Text=blankWidth.ToString(CultureInfo.InvariantCulture);HeightText.Text=blankHeight.ToString(CultureInfo.InvariantCulture);
        ready=true;RefreshAssets(preferredId??model.LayerRows.ElementAtOrDefault(model.SelectedLayerIndex)?.ImageId);
        StatusText.Text=mouthShape!=null?$"Choose or import an image, then Use for {mouthShape} to put it in that shape's draft.":"New assets leave existing references unchanged. Use on layer is an explicit separate edit.";
    }
    void RefreshAssets(string? preferred=null)
    {
        var rows=model.ImageAssets();AssetList.ItemsSource=rows;
        AssetList.SelectedItem=rows.FirstOrDefault(r=>r.Id==preferred)??rows.FirstOrDefault();
        if(AssetList.SelectedItem!=null)AssetList.ScrollIntoView(AssetList.SelectedItem);
        LibraryUndo.IsEnabled=model.UndoCommand.CanExecute(null);LibraryRedo.IsEnabled=model.RedoCommand.CanExecute(null);
        RefreshSelection();
    }
    void AssetSelectionChanged(object sender,SelectionChangedEventArgs e){if(ready&&!busy)RefreshSelection();}
    void RefreshSelection()
    {
        var row=AssetList.SelectedItem as ImageAssetRow;
        if(row==null){SelectedPreview.Source=null;SelectedDetail.Text="No image assets yet.";EditImageButton.IsEnabled=DuplicateImageButton.IsEnabled=UseImageButton.IsEnabled=UseForMouthButton.IsEnabled=false;return;}
        SelectedPreview.Source=CharacterEditorViewModel.ImageAuthoringBitmap(model.ReadAssetBitmap(row.Id));
        SelectedDetail.Text=$"{row.Id}\n{row.Width} × {row.Height} · {(row.Authored?"Authored baseline":"Original source provenance")}\n{row.Uses} layer/mouth uses";
        string reason=model.ImagePixelReason(row.Id);EditImageButton.IsEnabled=DuplicateImageButton.IsEnabled=reason.Length==0;
        EditImageButton.ToolTip=DuplicateImageButton.ToolTip=reason.Length>0?reason:"Edit this shared asset, or duplicate its current pixels into a new independent ID.";
        UseImageButton.IsEnabled=mouthShape==null;UseImageButton.Content=model.SelectedLayerIndex<0?"Add image layer":"Use on selected layer";
        UseImageButton.Visibility=mouthShape==null?Visibility.Visible:Visibility.Collapsed;UseForMouthButton.IsEnabled=true;
    }
    async Task RunAsync(Func<Task<string?>> action)
    {
        if(busy)return;busy=true;EditorRoot.IsEnabled=false;
        try{string? id=await action();RefreshAssets(id??SelectedId);}
        catch(Exception ex){StatusText.Text=ex.Message;}
        finally{busy=false;EditorRoot.IsEnabled=true;LibraryUndo.IsEnabled=model.UndoCommand.CanExecute(null);LibraryRedo.IsEnabled=model.RedoCommand.CanExecute(null);}
    }
    async void CreateBlankClick(object sender,RoutedEventArgs e)=>await RunAsync(async()=>
    {
        if(!int.TryParse(WidthText.Text,out int w)||!int.TryParse(HeightText.Text,out int h))throw new ArgumentException("Width and height must be integers from 1 to 2048.");
        string id=await model.CreateBlankImageAsync(w,h);StatusText.Text=$"Created {id} with transparent fill. Edit Pixels, then Use on layer when ready.";return id;
    });
    async void DuplicateClick(object sender,RoutedEventArgs e)
    {
        if(SelectedId is not {} source)return;
        await RunAsync(async()=>{string id=await model.DuplicateImageAsync(source);StatusText.Text=$"Copied current pixels into {id}. {source} and all layer references remain unchanged.";return id;});
    }
    async void UseClick(object sender,RoutedEventArgs e)
    {
        if(SelectedId is not {} id)return;
        await RunAsync(async()=>{await model.UseImageOnLayerAsync(id);StatusText.Text=$"Selected layer now uses {id}. Every other reference is unchanged.";return id;});
    }
    void UseForMouthClick(object sender,RoutedEventArgs e)
    {
        if(SelectedId is not {} id)return;
        ChosenMouthImage=id;DialogResult=true;
    }
    void EditPixelsClick(object sender,RoutedEventArgs e)
    {
        if(SelectedId is not {} id)return;
        try
        {
            if(model.CreateAssetPixelEditorSession(id) is {} session)new PixelEditorWindow(session){Owner=this}.ShowDialog();
            RefreshAssets(id);
            if(!model.ImageAssets().Any(row=>row.Id==id))StatusText.Text="Image creation was undone. Redo in this library to restore it.";
        }
        catch(Exception ex){StatusText.Text=ex.Message;}
    }

    // ---- PNG import: one or more files, reviewed against the live palette ----
    PngMappingOptions ImportOptions()
    {
        byte threshold=byte.TryParse(ThresholdText.Text,NumberStyles.None,CultureInfo.InvariantCulture,out byte t)&&t>0?t:(byte)128;
        return new(NearestOption.IsChecked==true?PngColorMatch.Nearest:PngColorMatch.Exact,ThresholdOption.IsChecked==true?PngAlphaPolicy.Threshold:PngAlphaPolicy.Refuse,threshold);
    }
    bool Trim=>TrimOption.IsChecked==true;
    void ChoosePngClick(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFileDialog{Title="Preview PNG import into the current palette",Filter="PNG image (*.png)|*.png",CheckFileExists=true,Multiselect=true};
        if(dialog.ShowDialog(this)!=true)return;
        LoadPngFiles(dialog.FileNames);
    }
    /// <summary>Adds PNG files to the import review (also used by automation).</summary>
    public void LoadPngFiles(IEnumerable<string> paths)
    {
        try{(previewPalette,previewKey)=model.ImagePalette();}
        catch(Exception ex){StatusText.Text=ex.Message;return;}
        foreach(string path in paths)if(!candidates.Any(c=>string.Equals(c.Path,path,StringComparison.OrdinalIgnoreCase)))candidates.Add(PngImportCandidate.Load(path));
        RemapImport();
        PngList.SelectedIndex=candidates.Count>0?Math.Max(0,PngList.SelectedIndex):-1;
    }
    void ImportOptionChanged(object sender,RoutedEventArgs e){if(ready&&candidates.Count>0)RemapImport();}
    public void SetImportOptions(PngColorMatch color,PngAlphaPolicy alpha,byte threshold=128,bool trim=false)
    {
        ready=false;ExactOption.IsChecked=color==PngColorMatch.Exact;NearestOption.IsChecked=color==PngColorMatch.Nearest;
        RefuseAlphaOption.IsChecked=alpha==PngAlphaPolicy.Refuse;ThresholdOption.IsChecked=alpha==PngAlphaPolicy.Threshold;ThresholdText.Text=threshold.ToString(CultureInfo.InvariantCulture);TrimOption.IsChecked=trim;
        ready=true;RemapImport();
    }
    void RemapImport()
    {
        var options=ImportOptions();int selected=PngList.SelectedIndex;
        foreach(var c in candidates)c.Map(previewPalette,previewKey,options,Trim);
        PngList.ItemsSource=null;PngList.ItemsSource=candidates;PngList.SelectedIndex=Math.Min(Math.Max(selected,0),candidates.Count-1);
        int ready=candidates.Count(c=>c.CanApply);
        ImportPath.Text=candidates.Count==0?"No PNG selected.":$"{candidates.Count} file(s) · {ready} ready · images will be named {string.Join(", ",candidates.Take(4).Select(c=>CharacterStudio.Core.ProjectDocument.ImageIdFromName(c.Name)??"authored-image-…"))}{(candidates.Count>4?", …":"")}";
        ApplyImportButton.IsEnabled=candidates.Count>0&&ready==candidates.Count;CancelImportButton.IsEnabled=candidates.Count>0;
        ApplyImportButton.Content=candidates.Count>1?$"Apply import ({candidates.Count})":"Apply import";
        StatusText.Text=candidates.Count==0?StatusText.Text:ready==candidates.Count?"PNG preview ready. Review before Apply; Cancel leaves the project unchanged."
            :$"{candidates.Count-ready} file(s) cannot be imported with these options; change the options or remove them. No asset, history or file was created.";
        ShowCandidate();
    }
    void PngSelectionChanged(object sender,SelectionChangedEventArgs e){RemovePngButton.IsEnabled=PngList.SelectedItem!=null;ShowCandidate();}
    void ShowCandidate()
    {
        if(PngList.SelectedItem is not PngImportCandidate c){BeforePreview.Source=AfterPreview.Source=null;return;}
        BeforePreview.Source=c.Source!=null?CharacterEditorViewModel.ImageAuthoringBitmap(c.Source.Rgba):null;
        AfterPreview.Source=c.ConvertedCrop is {} converted?CharacterEditorViewModel.ImageAuthoringBitmap(converted):null;
        ImportDiagnostics.Text=$"{c.FileName} · key {previewKey}\n{c.Detail}\n"+(c.CanApply?$"Ready: becomes '{CharacterStudio.Core.ProjectDocument.ImageIdFromName(c.Name)??"authored-image"}' ({c.Crop.Width} × {c.Crop.Height}). No layer references change."
            +(Trim&&(c.Crop.X!=0||c.Crop.Y!=0)?$" Trimmed: place it {c.Crop.X}, {c.Crop.Y} px further right/down than the PNG origin.":""):"Apply refused: "+c.Status);
    }
    void RemovePngClick(object sender,RoutedEventArgs e){if(PngList.SelectedItem is PngImportCandidate c){candidates.Remove(c);RemapImport();}}
    void ClearImport()
    {
        candidates.Clear();previewPalette=[];PngList.ItemsSource=null;BeforePreview.Source=AfterPreview.Source=null;ApplyImportButton.IsEnabled=CancelImportButton.IsEnabled=false;ApplyImportButton.Content="Apply import";
    }
    async void ApplyImportClick(object sender,RoutedEventArgs e)
    {
        if(candidates.Count==0)return;
        await RunAsync(async()=>
        {
            var ids=await model.ImportImagesAsync(candidates.ToArray(),ImportOptions(),Trim,previewPalette,previewKey);
            ClearImport();ImportPath.Text="No PNG selected.";ImportDiagnostics.Text=$"Created {string.Join(", ",ids)}. Choose more PNG files to preview.";
            StatusText.Text=mouthShape!=null?$"Imported {string.Join(", ",ids)}. Select one and Use for {mouthShape}.":$"Imported {string.Join(", ",ids)}. Use on layer explicitly when ready.";return ids[^1];
        });
    }
    void CancelImportClick(object sender,RoutedEventArgs e){ClearImport();ImportPath.Text="No PNG selected.";ImportDiagnostics.Text="Preview canceled; no image ID, edit or file was created.";StatusText.Text="PNG preview canceled.";}
    async void UndoClick(object sender,RoutedEventArgs e)=>await NavigateAsync(false);
    async void RedoClick(object sender,RoutedEventArgs e)=>await NavigateAsync(true);
    Task NavigateAsync(bool redo)=>RunAsync(async()=>
    {
        if(candidates.Count>0)throw new InvalidOperationException("Apply or cancel the PNG preview before navigating history.");
        var command=redo?model.RedoCommand:model.UndoCommand;if(command.CanExecute(null)){command.Execute(null);await model.EditorTask;}
        StatusText.Text=redo?"Global edit redone.":"Global edit undone.";return SelectedId;
    });
    void WindowClosing(object? sender,CancelEventArgs e){if(busy)e.Cancel=true;}
}
