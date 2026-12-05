using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.App;

/// <summary>One reviewed PNG of a mouth overlay import.</summary>
public sealed class MouthImportRow:INotifyPropertyChanged
{
    public const string Unassigned="(choose shape)",Skip="Skip (do not import)";
    public static readonly string[] Choices=[Unassigned,..Enum.GetNames<MouthShape>(),Skip];
    string shapeChoice=Unassigned,xText="",yText="",status="";bool replace;Brush statusBrush=Brushes.Black;
    bool updating;
    public MouthImportRow(PngImportCandidate candidate,MouthMappingSuggestion suggestion)
    {
        Candidate=candidate;Suggestion=suggestion;shapeChoice=suggestion.Shape?.ToString()??Unassigned;replace=suggestion.Replace??false;
    }
    public PngImportCandidate Candidate {get;}
    public MouthMappingSuggestion Suggestion {get;}
    public string[] ShapeChoices=>Choices;
    public string Path=>Candidate.Path;
    public string FileName=>Candidate.FileName;
    public string MappingReason=>Suggestion.Reason;
    public MouthShape? Shape=>Enum.TryParse<MouthShape>(shapeChoice,out var s)&&Enum.IsDefined(s)?s:null;
    public bool Skipped=>shapeChoice==Skip;
    public string ShapeChoice {get=>shapeChoice;set{if(value!=null&&value!=shapeChoice){shapeChoice=value;On();Edited?.Invoke();}}}
    /// <summary>True once the user typed a position for this row; shared origin changes no longer move it.</summary>
    public bool Overridden {get;private set;}
    public string XText {get=>xText;set{if(value!=xText){xText=value;if(!updating)Overridden=true;On();if(!updating)Edited?.Invoke();}}}
    public string YText {get=>yText;set{if(value!=yText){yText=value;if(!updating)Overridden=true;On();if(!updating)Edited?.Invoke();}}}
    public bool Replace {get=>replace;set{if(value!=replace){replace=value;On();Edited?.Invoke();}}}
    public BitmapSource? SourceThumb {get;private set;}
    public BitmapSource? ConvertedThumb {get;private set;}
    public string SizeText {get;private set;}="";
    public string Status {get=>status;private set{status=value;On();}}
    public Brush StatusBrush {get=>statusBrush;private set{statusBrush=value;On();}}
    public bool HasError {get;private set;}
    public event Action? Edited;
    public event PropertyChangedEventHandler? PropertyChanged;
    void On([CallerMemberName] string? name=null)=>PropertyChanged?.Invoke(this,new(name));
    public bool TryPosition(out short x,out short y)
    {
        y=0;return short.TryParse(xText,NumberStyles.Integer,CultureInfo.InvariantCulture,out x)&short.TryParse(yText,NumberStyles.Integer,CultureInfo.InvariantCulture,out y);
    }
    public void SetComputedPosition(int x,int y)
    {
        if(Overridden)return;updating=true;try{XText=x.ToString(CultureInfo.InvariantCulture);YText=y.ToString(CultureInfo.InvariantCulture);}finally{updating=false;}
    }
    public void RefreshImages()
    {
        var c=Candidate;
        SourceThumb=c.Source!=null&&!c.Crop.IsEmpty?CharacterEditorViewModel.ImageAuthoringBitmap(CropRgba(c.Source.Rgba,c.Crop)):c.Source!=null?CharacterEditorViewModel.ImageAuthoringBitmap(c.Source.Rgba):null;
        ConvertedThumb=c.ConvertedCrop is {} converted?CharacterEditorViewModel.ImageAuthoringBitmap(converted):null;
        SizeText=c.Source==null?"Not readable":c.Trim&&!c.Crop.IsEmpty&&(c.Crop.Width!=c.SourceWidth||c.Crop.Height!=c.SourceHeight)
            ?$"{c.SourceWidth}×{c.SourceHeight} → {c.Crop.Width}×{c.Crop.Height} at ({c.Crop.X}, {c.Crop.Y})":$"{c.SourceWidth}×{c.SourceHeight}";
        On(nameof(SourceThumb));On(nameof(ConvertedThumb));On(nameof(SizeText));
    }
    public void SetStatus(string text,bool error,bool warning=false)
    {
        HasError=error;Status=text;StatusBrush=error?new SolidColorBrush(Color.FromRgb(0xA3,0x3A,0x28)):warning?new SolidColorBrush(Color.FromRgb(0x9A,0x64,0x1A)):new SolidColorBrush(Color.FromRgb(0x2E,0x6B,0x3A));
    }
    static RgbaBitmap CropRgba(RgbaBitmap source,PixelBounds crop)
    {
        var all=source.ToArray();var result=new byte[crop.Width*crop.Height*4];
        for(int y=0;y<crop.Height;y++)all.AsSpan(((crop.Y+y)*source.Width+crop.X)*4,crop.Width*4).CopyTo(result.AsSpan(y*crop.Width*4));
        return new(crop.Width,crop.Height,result);
    }
}

/// <summary>Review window for importing one mouth overlay or a whole seven-shape set onto the current frame.</summary>
public partial class MouthOverlayImportWindow:Window
{
    readonly CharacterEditorViewModel model;
    readonly List<MouthImportRow> rows=[];
    readonly MouthShape? singleShape;
    readonly uint[] palette;readonly byte key;
    readonly HashSet<MouthShape> existing;
    bool ready,busy;
    string originReason="";
    public IReadOnlyList<MouthImportRow> Rows=>rows;
    public string[]? ImportedIds {get;private set;}

    /// <param name="singleShape">Import one PNG for this shape (Import…); null imports a set (Import Set…).</param>
    public MouthOverlayImportWindow(CharacterEditorViewModel model,MouthShape? singleShape)
    {
        this.model=model;this.singleShape=singleShape;InitializeComponent();
        Width=Math.Min(Width,Math.Max(MinWidth,SystemParameters.WorkArea.Width-24));Height=Math.Min(Height,Math.Max(MinHeight,SystemParameters.WorkArea.Height-24));
        (palette,key)=model.MouthImportPalette();existing=model.DefinedMouthShapes();
        if(singleShape is {} s){HeaderText.Text=$"Import {s} mouth overlay";Title=HeaderText.Text;AddFilesButton.Content="Choose PNG…";}
        else HeaderText.Text="Import mouth overlay set";
        var (w,h)=model.CharacterCanvas;PreviewSurface.Width=Math.Max(1,w);PreviewSurface.Height=Math.Max(1,h);FramePreview.Source=model.CurrentImage;
        PreviewViewport.Width=PreviewSurface.Width;PreviewViewport.Height=PreviewSurface.Height;
        OriginXText.Text="0";OriginYText.Text="0";ready=true;Refresh();
    }

    void AddFilesClick(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFileDialog{Title=singleShape is {} s?$"Choose the PNG for {s}":"Choose mouth overlay PNG files (up to seven)",Filter="PNG image (*.png)|*.png",CheckFileExists=true,Multiselect=singleShape==null};
        if(dialog.ShowDialog(this)!=true)return;
        AddFiles(dialog.FileNames);
    }
    /// <summary>Adds PNG files to the review (also used by automation and tests).</summary>
    public void AddFiles(IEnumerable<string> paths)
    {
        if(singleShape!=null)rows.Clear();
        bool first=rows.Count==0;
        foreach(string path in paths)
        {
            if(rows.Any(r=>string.Equals(r.Path,path,StringComparison.OrdinalIgnoreCase)))continue;
            var candidate=PngImportCandidate.Load(path);
            var suggestion=singleShape is {} s?new MouthMappingSuggestion(s,MouthMappingSource.None,$"Importing for the selected shape {s}."):MouthOverlayMapping.Suggest(path);
            if(singleShape!=null&&MouthOverlayMapping.FromMetadata(path,out _) is {} meta)suggestion=suggestion with{PlacementX=meta.PlacementX,PlacementY=meta.PlacementY,Replace=meta.Replace,
                Reason=meta.Shape==singleShape?suggestion.Reason+" Metadata agrees.":meta.Shape is {} other?$"{suggestion.Reason} Note: metadata maps this file to {other}.":suggestion.Reason};
            var row=new MouthImportRow(candidate,suggestion);row.Edited+=()=>{if(ready)Validate();};rows.Add(row);
            if(singleShape!=null)break;
        }
        // The shared origin follows the first readable PNG's canvas; production metadata placement is added per row.
        if(first&&rows.FirstOrDefault(r=>r.Candidate.Source!=null) is {} lead)
        {
            var (x,y,reason)=model.SuggestMouthSourceOrigin(lead.Candidate.SourceWidth,lead.Candidate.SourceHeight);
            ready=false;OriginXText.Text=x.ToString(CultureInfo.InvariantCulture);OriginYText.Text=y.ToString(CultureInfo.InvariantCulture);ready=true;originReason=reason;
            if(rows.Any(r=>r.Suggestion.Replace==true))ReplaceAllCheck.IsChecked=rows.All(r=>r.Suggestion.Replace==true);
        }
        var metadata=rows.Select(r=>{MouthOverlayMapping.FromMetadata(r.Path,out string? m);return m;}).FirstOrDefault(m=>m!=null);
        MetadataText.Text=metadata!=null?$"Production metadata: {metadata}":rows.Count>0?"No MouthOverlays.json found; shapes are suggested from file names. Check every row.":"";
        RowList.ItemsSource=null;RowList.ItemsSource=rows;Refresh();
        if(rows.Count>0&&RowList.SelectedIndex<0)RowList.SelectedIndex=0;
    }

    PngMappingOptions Options()
    {
        byte threshold=byte.TryParse(ThresholdText.Text,NumberStyles.None,CultureInfo.InvariantCulture,out byte t)&&t>0?t:(byte)128;
        return new(NearestOption.IsChecked==true?PngColorMatch.Nearest:PngColorMatch.Exact,ThresholdOption.IsChecked==true?PngAlphaPolicy.Threshold:PngAlphaPolicy.Refuse,threshold);
    }
    void OptionChanged(object sender,RoutedEventArgs e){if(ready)Refresh();}
    void ReplaceAllClick(object sender,RoutedEventArgs e){foreach(var r in rows)r.Replace=ReplaceAllCheck.IsChecked==true;}

    /// <summary>Re-maps every PNG with the current options and recomputes default positions.</summary>
    public void Refresh()
    {
        if(!ready)return;
        var options=Options();bool trim=TrimCheck.IsChecked==true;
        foreach(var r in rows){r.Candidate.Map(palette,key,options,trim);r.RefreshImages();}
        Validate();
    }
    void Validate()
    {
        bool originOk=int.TryParse(OriginXText.Text,NumberStyles.Integer,CultureInfo.InvariantCulture,out int ox)&int.TryParse(OriginYText.Text,NumberStyles.Integer,CultureInfo.InvariantCulture,out int oy);
        OriginReason.Text=originOk?originReason+$" Character canvas {model.CharacterCanvas.Width} × {model.CharacterCanvas.Height}.":"Origin must be whole numbers.";
        foreach(var r in rows)
            if(originOk&&!r.Candidate.Crop.IsEmpty)r.SetComputedPosition(ox+r.Suggestion.PlacementX+r.Candidate.Crop.X,oy+r.Suggestion.PlacementY+r.Candidate.Crop.Y);
        var duplicates=rows.Where(r=>r.Shape!=null).GroupBy(r=>r.Shape).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
        var (cw,ch)=model.CharacterCanvas;
        foreach(var r in rows)
        {
            var c=r.Candidate;
            if(r.Skipped){r.SetStatus("Skipped; this file is not imported.",false,true);continue;}
            if(c.Source==null){r.SetStatus(c.LoadError,true);continue;}
            if(r.Shape==null){r.SetStatus("Choose the mouth shape this PNG shows, or Skip. "+r.MappingReason,true);continue;}
            if(duplicates.Contains(r.Shape)){r.SetStatus($"{r.Shape} is assigned to more than one file.",true);continue;}
            if(!c.CanApply){r.SetStatus(c.Status,true);continue;}
            if(!r.TryPosition(out short x,out short y)){r.SetStatus("X and Y must be whole numbers from -32768 to 32767.",true);continue;}
            var fit=model.MouthCanvasFit(x,y,c.Crop.Width,c.Crop.Height);
            if(fit.Outside){r.SetStatus($"At ({x}, {y}) the {c.Crop.Width}×{c.Crop.Height} overlay lies entirely outside the {cw}×{ch} character canvas and would never be visible."
                +(c.SourceWidth>cw||c.SourceHeight>ch?$" The PNG was made for a {c.SourceWidth}×{c.SourceHeight} canvas; use a character of that size instead of rescaling the artwork.":""),true);continue;}
            var notes=new List<string>();bool warning=false;
            if(fit.Clipped){notes.Add($"Partly outside the {cw}×{ch} canvas; the outside part is clipped.");warning=true;}
            if(c.Preview!.ApproximatePixels>0){notes.Add($"{c.Preview.ApproximatePixels} pixels converted (max color error {c.Preview.MaxColorError:0.#}).");warning=true;}
            if(c.Preview.ThresholdOpaquePixels+c.Preview.ThresholdTransparentPixels>0){notes.Add($"Alpha threshold resolved {c.Preview.ThresholdOpaquePixels+c.Preview.ThresholdTransparentPixels} edge pixels.");warning=true;}
            if(existing.Contains(r.Shape.Value))notes.Add($"Replaces the existing {r.Shape} overlay.");
            r.SetStatus(notes.Count==0?"Ready.":"Ready. "+string.Join(" ",notes),false,warning);
        }
        var importable=rows.Where(r=>!r.Skipped).ToArray();
        bool ok=originOk&&importable.Length>0&&importable.All(r=>!r.HasError);
        ApplyButton.IsEnabled=ok&&!busy;
        int errors=importable.Count(r=>r.HasError);
        SummaryText.Text=rows.Count==0?(singleShape!=null?"Choose a PNG to review.":"Add the PNG files of the mouth shapes (up to seven).")
            :errors>0?$"{errors} of {importable.Length} rows need attention before Apply. Nothing has been changed."
            :$"Ready: {importable.Length} image(s) → {string.Join(", ",importable.Select(r=>r.Shape))} on the current frame. One Undo step; no palette change.";
        UpdatePreview();
    }
    void RowSelectionChanged(object sender,SelectionChangedEventArgs e){RemoveRowButton.IsEnabled=RowList.SelectedItem!=null;UpdatePreview();}
    void RemoveRowClick(object sender,RoutedEventArgs e){if(RowList.SelectedItem is MouthImportRow row){rows.Remove(row);RowList.ItemsSource=null;RowList.ItemsSource=rows;Validate();}}
    void ZoomClick(object sender,RoutedEventArgs e)=>UpdatePreview();
    void UpdatePreview()
    {
        var (cw,ch)=model.CharacterCanvas;
        void Whole(){Canvas.SetLeft(PreviewSurface,0);Canvas.SetTop(PreviewSurface,0);PreviewViewport.Width=Math.Max(1,cw);PreviewViewport.Height=Math.Max(1,ch);}
        if(RowList.SelectedItem is not MouthImportRow row||row.ConvertedThumb==null||!row.TryPosition(out short x,out short y))
        {OverlayPreview.Source=null;OverlayOutline.Visibility=Visibility.Collapsed;Whole();SelectedDetail.Text=(RowList.SelectedItem as MouthImportRow)?.Candidate.Detail??"";return;}
        int ow=row.ConvertedThumb.PixelWidth,oh=row.ConvertedThumb.PixelHeight;
        OverlayPreview.Source=row.ConvertedThumb;OverlayPreview.Width=ow;OverlayPreview.Height=oh;
        Canvas.SetLeft(OverlayPreview,x);Canvas.SetTop(OverlayPreview,y);
        OverlayOutline.Width=ow;OverlayOutline.Height=oh;Canvas.SetLeft(OverlayOutline,x);Canvas.SetTop(OverlayOutline,y);OverlayOutline.Visibility=Visibility.Visible;
        if(ZoomCheck.IsChecked==true)
        {
            // Show the overlay with about two overlay sizes of surrounding frame on each side, clipped to the canvas.
            int margin=Math.Max(16,Math.Max(ow,oh));
            int left=Math.Clamp(x-margin,0,Math.Max(0,cw-1)),top=Math.Clamp(y-margin,0,Math.Max(0,ch-1));
            int right=Math.Clamp(x+ow+margin,left+1,Math.Max(left+1,cw)),bottom=Math.Clamp(y+oh+margin,top+1,Math.Max(top+1,ch));
            Canvas.SetLeft(PreviewSurface,-left);Canvas.SetTop(PreviewSurface,-top);PreviewViewport.Width=right-left;PreviewViewport.Height=bottom-top;
        }
        else Whole();
        SelectedDetail.Text=$"{row.FileName} → {row.Shape?.ToString()??"unassigned"} at ({x}, {y})\n{row.Candidate.Detail}\n{row.MappingReason}";
    }

    async void ApplyClick(object sender,RoutedEventArgs e)
    {
        if(busy)return;busy=true;ApplyButton.IsEnabled=false;
        try{await ApplyAsync();DialogResult=true;}
        catch(Exception ex)when(ex is InvalidOperationException or ArgumentException or NotSupportedException or IOException){SummaryText.Text="Not applied: "+ex.Message;}
        finally{busy=false;if(IsLoaded&&DialogResult!=true)Validate();}
    }
    /// <summary>Imports and assigns the reviewed rows (one Undo step).</summary>
    public async Task ApplyAsync()
    {
        Validate();
        var importable=rows.Where(r=>!r.Skipped).ToArray();
        if(importable.Length==0||importable.Any(r=>r.HasError))throw new InvalidOperationException("Resolve the rows marked in red first.");
        var items=importable.Select(r=>{r.TryPosition(out short x,out short y);return new MouthOverlayImportItem(r.Shape!.Value,r.Candidate,x,y,r.Replace);}).ToArray();
        ImportedIds=await model.ImportMouthOverlaysAsync(items,Options(),TrimCheck.IsChecked==true,palette,key);
    }
    // ---- automation helpers ----
    public void SetOptions(PngColorMatch color,PngAlphaPolicy alpha,byte threshold=128,bool trim=true)
    {
        ready=false;ExactOption.IsChecked=color==PngColorMatch.Exact;NearestOption.IsChecked=color==PngColorMatch.Nearest;
        RefuseAlphaOption.IsChecked=alpha==PngAlphaPolicy.Refuse;ThresholdOption.IsChecked=alpha==PngAlphaPolicy.Threshold;ThresholdText.Text=threshold.ToString(CultureInfo.InvariantCulture);
        TrimCheck.IsChecked=trim;ready=true;Refresh();
    }
    public void SetOrigin(int x,int y){ready=false;OriginXText.Text=x.ToString(CultureInfo.InvariantCulture);OriginYText.Text=y.ToString(CultureInfo.InvariantCulture);ready=true;Validate();}
    public string Summary=>SummaryText.Text;
    public bool CanApply=>ApplyButton.IsEnabled;
}
