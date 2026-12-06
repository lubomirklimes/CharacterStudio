using System.Globalization;
using System.Windows;
using System.Windows.Media;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App;

public sealed record MouthTargetRow(MouthOverlayTargetReview Review,bool SourceFrame)
{
    public string FrameText=>(Review.Frame+1).ToString(CultureInfo.InvariantCulture)+(SourceFrame?" (source)":"");
    public override string ToString()=>"Frame "+FrameText;
    public string LayersText=>Review.LayerCount.ToString(CultureInfo.InvariantCulture);
    public string GeometryText=>!Review.Editable?"—":SourceFrame||Review.SameGeometry?"Same layers and offsets":"Different layers/offsets";
    public string ExistingText=>Review.ExistingShapes==0?"None":Review.ExistingDiffers?$"{Review.ExistingShapes} shape(s), will change":$"{Review.ExistingShapes} shape(s), unchanged";
    public bool NeedsAttention=>Review.Editable&&(!Review.SameGeometry&&!SourceFrame||Review.ExistingDiffers||Review.ClippedShapes>0);
    public string ResultText=>!Review.Editable?"Refused: "+Review.Reason:
        string.Join(" ",new[]{!Review.SameGeometry&&!SourceFrame?"Pose differs: check the mouth position on this frame.":"",
            Review.ExistingDiffers?"Existing overlays are overwritten.":"",Review.ClippedShapes>0?$"{Review.ClippedShapes} shape(s) partly off canvas.":""}.Where(s=>s.Length>0)) is {Length:>0} t?t:"OK";
    public Brush ResultBrush=>!Review.Editable?Brushes.Firebrick:NeedsAttention?new SolidColorBrush(Color.FromRgb(0x9A,0x64,0x1A)):new SolidColorBrush(Color.FromRgb(0x2E,0x6B,0x3A));
}

/// <summary>Reviews and applies a copied mouth overlay set to several frames of the selected animation as one Undo step.
/// Frames whose pose (layers/offsets) differs or whose overlays would be overwritten require an explicit confirmation.</summary>
public partial class MouthOverlayApplyWindow:Window
{
    readonly CharacterEditorViewModel model;readonly MouthOverlayClipboard set;bool ready,busy;
    MouthTargetRow[] rows=[];
    public MouthOverlayApplyWindow(CharacterEditorViewModel model,MouthOverlayClipboard set,MouthTargetScope scope=MouthTargetScope.NextFrame)
    {
        this.model=model;this.set=set;InitializeComponent();
        SourceText.Text=$"Set: {set.Label} — {string.Join(", ",set.Entries.Select(e=>$"{e.Shape} = {e.ImageId} at ({e.X}, {e.Y}){(e.Replace?", replace body":"")}"))}. Images are shared by reference; nothing is duplicated. One Undo step.";
        int count=model.SelectedAnimationFrameCount;FromText.Text="1";ToText.Text=count.ToString(CultureInfo.InvariantCulture);
        ready=true;SetScope(scope);
    }
    public void SetScope(MouthTargetScope scope)
    {
        ready=false;
        (scope switch{MouthTargetScope.CurrentFrame=>CurrentOption,MouthTargetScope.NextFrame=>NextOption,MouthTargetScope.SelectedFrames=>SelectedOption,MouthTargetScope.FrameRange=>RangeOption,_=>AllOption}).IsChecked=true;
        ready=true;Review();
    }
    public void SetRange(int firstOneBased,int lastOneBased){ready=false;RangeOption.IsChecked=true;FromText.Text=firstOneBased.ToString(CultureInfo.InvariantCulture);ToText.Text=lastOneBased.ToString(CultureInfo.InvariantCulture);ready=true;Review();}
    MouthTargetScope Scope=>CurrentOption.IsChecked==true?MouthTargetScope.CurrentFrame:NextOption.IsChecked==true?MouthTargetScope.NextFrame:SelectedOption.IsChecked==true?MouthTargetScope.SelectedFrames:
        RangeOption.IsChecked==true?MouthTargetScope.FrameRange:MouthTargetScope.EntireAnimation;
    MouthOverlayApplyMode Mode=>MergeModeOption.IsChecked==true?MouthOverlayApplyMode.Merge:MouthOverlayApplyMode.Replace;
    int[] Frames()
    {
        int.TryParse(FromText.Text,NumberStyles.Integer,CultureInfo.InvariantCulture,out int from);int.TryParse(ToText.Text,NumberStyles.Integer,CultureInfo.InvariantCulture,out int to);
        return model.MouthTargetFrames(Scope,from-1,to-1);
    }
    bool Shift(out int dx,out int dy){dy=0;return int.TryParse(ShiftXText.Text,NumberStyles.Integer,CultureInfo.InvariantCulture,out dx)&int.TryParse(ShiftYText.Text,NumberStyles.Integer,CultureInfo.InvariantCulture,out dy);}
    void ScopeChanged(object sender,RoutedEventArgs e){if(ready)Review();}
    void ConfirmClick(object sender,RoutedEventArgs e)=>UpdateButton();
    public IReadOnlyList<MouthTargetRow> Targets=>rows;
    public string Summary=>SummaryText.Text;
    public bool NeedsConfirmation=>ConfirmCheck.Visibility==Visibility.Visible;
    public void Confirm(){ConfirmCheck.IsChecked=true;UpdateButton();}
    void Review()
    {
        var frames=Frames();bool shiftOk=Shift(out int dx,out int dy);
        rows=shiftOk?model.ReviewMouthSetTargets(set,frames,Mode,dx,dy).Select(r=>new MouthTargetRow(r,set.Animation==model.SelectedAnimationIndex&&r.Frame==set.Frame)).ToArray():[];
        TargetList.ItemsSource=rows;
        int refused=rows.Count(r=>!r.Review.Editable),attention=rows.Count(r=>r.NeedsAttention);
        ConfirmCheck.Visibility=attention>0?Visibility.Visible:Visibility.Collapsed;ConfirmCheck.IsChecked=false;
        SummaryText.Text=!shiftOk?"Shift must be whole numbers.":frames.Length==0?"No target frames for this choice.":refused>0?$"{refused} frame(s) cannot hold mouth overlays; remove them from the targets.":
            attention>0?$"{rows.Length} frame(s). {attention} need attention: one overlay position does not fit every pose. Review, confirm and Apply, or narrow the targets.":
            $"{rows.Length} frame(s) will use the set. One Undo step.";
        UpdateButton();
    }
    void UpdateButton()=>ApplyButton.IsEnabled=!busy&&rows.Length>0&&rows.All(r=>r.Review.Editable)&&(ConfirmCheck.Visibility!=Visibility.Visible||ConfirmCheck.IsChecked==true);
    public bool CanApply=>ApplyButton.IsEnabled;
    async void ApplyClick(object sender,RoutedEventArgs e)
    {
        if(busy)return;busy=true;UpdateButton();
        try{if(await ApplyAsync())DialogResult=true;else SummaryText.Text=model.AssetEditStatus;}
        finally{busy=false;if(IsLoaded&&DialogResult!=true)UpdateButton();}
    }
    public async Task<bool> ApplyAsync()
    {
        if(!CanApply||!Shift(out int dx,out int dy))return false;
        return await model.ApplyMouthSetAsync(set,rows.Select(r=>r.Review.Frame).ToArray(),Mode,dx,dy);
    }
}
