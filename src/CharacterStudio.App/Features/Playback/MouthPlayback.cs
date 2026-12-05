using System.Windows.Media.Imaging;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterRuntime.Wpf;

namespace CharacterStudio.App;

public sealed partial class CharacterEditorViewModel
{
    readonly VisemeTimeline visemes=new();
    readonly Dictionary<MouthShape,BitmapSource> mouthImages=new();
    CancellationTokenSource mouthWork=new();
    BitmapSource? mouthBaseImage;
    bool mouthApplied,preparingMouth;
    (int Animation,int Frame) mouthSource=(-1,-1);
    MouthShape selectedMouth=MouthShape.Wide1;
    string mouthStatus="";
    bool mouthFeatureOverride;
    string mouthBaseFeatures="";
    public MouthShape[] MouthShapes { get; }=Enum.GetValues<MouthShape>();
    public MouthShape SelectedMouthShape { get=>selectedMouth;set=>Set(ref selectedMouth,value); }
    public string MouthStatusText { get=>mouthStatus;private set=>Set(ref mouthStatus,value); }
    public RelayCommand MouthCommand { get;private set; }=null!;
    public RelayCommand MouthDemoCommand { get;private set; }=null!;
    public RelayCommand ClearMouthCommand { get;private set; }=null!;
    /// <summary>Selects the nearest frame of the selected animation that can show a mouth pose.</summary>
    public RelayCommand FindMouthFrameCommand { get;private set; }=null!;
    string? mouthFrameReason;int mouthFrameTarget=-1;
    /// <summary>Why the previewed frame cannot show mouth poses (null when it can).</summary>
    public string? MouthFrameReason { get=>mouthFrameReason; private set{if(Set(ref mouthFrameReason,value))Changed(nameof(HasMouthFrameReason));} }
    public bool HasMouthFrameReason=>mouthFrameReason!=null;
    /// <summary>Where Find mouth frame goes, or why it cannot.</summary>
    public string FindMouthFrameHint=>mouthFrameTarget>=0?$"Select frame {mouthFrameTarget+1}, the nearest frame of {AnimationName(selectedIndex)} that can show mouth poses."
        :document==null?"Open a character first.":$"No frame of {AnimationName(selectedIndex)} can show mouth poses. Speaking animations (such as Speak or RestPose) usually can.";
    /// <summary>The frame the lip-sync preview applies to, in words.</summary>
    public string MouthSourceText=>mouthPoseSource.Item1<0?"":$"Frame {mouthPoseSource.Item2+1} of {AnimationName(mouthPoseSource.Item1)}";
    /// <summary>True when Edit mouth overlays can open the Frame Editor section (editable projects only).</summary>
    public bool CanEditMouthOverlaysFromPlayback=>IsProject&&decoded!=null;
    public string EditMouthOverlaysHint=>document==null?"Open a character first."
        :!IsProject?"Original ACS files are read-only. Decompile to edit mouth overlays."
        :"Open Frame Editor › Mouth overlays for the frame shown in the preview.";
    /// <summary>Selects the frame the lip-sync preview applies to (when it belongs to the selected animation) and the active shape in the
    /// mouth overlay editor, so the Frame Editor shows exactly what Playback was showing.</summary>
    public void PrepareMouthOverlayNavigation()
    {
        var source=document==null?(-1,-1):CurrentMouthSource();
        MouthShape shape=ActiveMouthShape??SelectedMouthShape;
        if(source.Item1==selectedIndex&&source.Item2>=0&&source.Item2<FrameRows.Length&&source.Item2!=selectedFrame&&!HasPendingEdits)SelectedFrameIndex=source.Item2;
        if(!HasPendingMouthEdit)MouthEditorShape=shape;
    }
    public Task MouthTask { get;private set; }=Task.CompletedTask;
    public double PlaybackClockMs=>now();
    public Task LoadVisemeEventsAsync(IEnumerable<VisemeCue> events)
    { visemes.Load(events);return MouthTask=PrepareMouthAsync(); }
    public void ClearVisemeEvents(){ClearVisemes();Render();}
    (int Animation,int Frame) CurrentMouthSource()=>requestPresentation&&RequestScheduler is {} scheduler
        ?(scheduler.AnimationIndex,scheduler.FrameIndex):(selectedIndex,SemanticPreview?branchTimeline?.FrameIndex??0:timeline?.FrameIndex??0);
    MouthPoseOption[] mouthPoses=[];
    (int Animation,int Frame) mouthPoseSource=(-2,-2);
    CharacterRuntime.Acs.Character? mouthPoseCharacter;
    MouthShape? activeMouth;
    /// <summary>The seven ACS mouth shapes with whether the frame in the preview can show each one, and why not.</summary>
    public MouthPoseOption[] MouthPoses { get=>mouthPoses; private set=>Set(ref mouthPoses,value); }
    /// <summary>The shape currently overlaid on the preview, if any.</summary>
    public MouthShape? ActiveMouthShape { get=>activeMouth; private set{if(Set(ref activeMouth,value))RefreshMouthPoses(true);} }
    bool MouthShapeAvailable(MouthShape shape)=>MouthPoses.FirstOrDefault(p=>p.Shape==shape)?.Available==true;
    void InitializeMouth()
    {
        MouthCommand=new(()=>{visemes.Load([new(now(),SelectedMouthShape)]);MouthTask=PrepareMouthAsync();},()=>CanPreview&&!preparingMouth&&MouthShapeAvailable(SelectedMouthShape));
        MouthDemoCommand=new(()=>
        {
            // Cycle only the shapes this frame can show, 300 ms each, then clear.
            var shapes=MouthPoses.Where(p=>p.Available).Select(p=>p.Shape).ToArray();double start=now();
            visemes.Load(shapes.Select((s,i)=>new VisemeCue(start+i*300,s)).Append(new(start+shapes.Length*300,null)));
            MouthTask=PrepareMouthAsync();
        },()=>CanPreview&&!preparingMouth&&MouthPoses.Any(p=>p.Available));
        ClearMouthCommand=new(()=>{ClearVisemes();Render();},()=>!disposed&&(activeMouth!=null||visemes.HasCues));
        FindMouthFrameCommand=new(()=>
        {
            int target=mouthFrameTarget;if(target<0)return;
            if(target==selectedFrame){if(CanSeekFrame)SeekSelectedFrame();}else SelectedFrameIndex=target;
            RefreshMouthPoses(true);
            MouthStatusText=MouthFrameReason==null?$"Selected frame {target+1}; choose a pose to show it.":MouthStatusText;
        },()=>!disposed&&mouthFrameTarget>=0&&MouthFrameReason!=null);
    }
    /// <summary>Re-evaluates per-shape availability when the previewed frame changes (or always when forced).</summary>
    void RefreshMouthPoses(bool force=false)
    {
        var source=document==null||!CanPreview?(-1,-1):CurrentMouthSource();
        // Edits replace the character, so a changed character re-evaluates the same frame too.
        if(!force&&source==mouthPoseSource&&ReferenceEquals(mouthPoseCharacter,document?.Character))return;
        mouthPoseSource=source;mouthPoseCharacter=document?.Character;
        var reasons=MouthAvailability.Reasons(document?.Character,source.Item1,source.Item2);
        MouthPoses=MouthShapes.Select(s=>new MouthPoseOption(s,reasons[s]==null,reasons[s]??"",activeMouth==s)).ToArray();
        MouthFrameReason=document==null||decoded==null?null:MouthAvailability.FrameReason(document.Character,source.Item1,source.Item2);
        int from=source.Item1==selectedIndex?source.Item2:selectedFrame;
        mouthFrameTarget=MouthFrameReason==null||document==null?-1:MouthAvailability.NearestFrame(document.Character,selectedIndex,from);
        Changed(nameof(FindMouthFrameHint));Changed(nameof(MouthSourceText));Changed(nameof(CanEditMouthOverlaysFromPlayback));Changed(nameof(EditMouthOverlaysHint));
        RefreshMouthCommands();
    }
    void ClearVisemes()
    {
        RestoreMouthFeatures();
        // Only report a clear when a pose was actually shown or scheduled; otherwise there is nothing to say.
        bool wasShowing=mouthApplied||activeMouth!=null||visemes.HasCues;
        visemes.Clear();mouthWork.Cancel();mouthWork.Dispose();mouthWork=new();preparingMouth=false;
        mouthImages.Clear();mouthSource=(-1,-1);MouthStatusText=wasShowing||MouthStatusText=="Mouth pose cleared."?"Mouth pose cleared.":"";
        if(mouthApplied)CurrentImage=mouthBaseImage;
        mouthApplied=false;mouthBaseImage=null;ActiveMouthShape=null;
    }
    async Task PrepareMouthAsync()
    {
        var doc=document;var source=CurrentMouthSource();var token=mouthWork.Token;
        if(doc==null||source.Animation<0||source.Frame<0||preparingMouth)return;
        preparingMouth=true;RefreshMouthCommands();
        try
        {
            MouthPreparation.CheckBudget(doc.Character);
            // Decode only shapes this frame can show; unsupported frames are reported per shape instead of throwing.
            var available=MouthAvailability.Reasons(doc.Character,source.Animation,source.Frame).Where(p=>p.Value==null).Select(p=>p.Key).ToArray();
            if(available.Length==0){MouthStatusText="";visemes.Clear();return;}
            var prepared=await Task.Run(()=>MouthPreparation.Prepare(doc.Frames,source.Animation,source.Frame,available,token),token);
            if(token.IsCancellationRequested||!ReferenceEquals(doc,document)||source!=CurrentMouthSource())return;
            mouthImages.Clear();foreach(var pair in prepared)mouthImages.Add(pair.Key,pair.Value);mouthSource=source;
            MouthStatusText=$"{prepared.Count} of 7 mouth poses available on frame {source.Frame+1}.";
        }
        catch(OperationCanceledException){}
        catch(Exception ex)when(IsExpected(ex)){if(!token.IsCancellationRequested){MouthStatusText="Mouth unavailable: "+ex.Message;visemes.Clear();}}
        finally{if(!token.IsCancellationRequested){preparingMouth=false;RefreshMouthCommands();}}
        if(!token.IsCancellationRequested)Render();
    }
    void RenderMouth()
    {
        RefreshMouthPoses();
        MouthShape? shape=visemes.At(now());if(shape==null){RestoreMouthFeatures();ActiveMouthShape=null;if(visemes.HasCues&&visemes.IsFinished(now())){visemes.Clear();MouthStatusText="Cycle finished; no mouth pose shown.";}return;}
        if(mouthSource!=CurrentMouthSource())
        {
            if(!preparingMouth)MouthTask=PrepareMouthAsync();return;
        }
        if(mouthImages.TryGetValue(shape.Value,out var image))
        {
            CurrentImage=image;mouthApplied=true;ActiveMouthShape=shape;MouthStatusText=$"Showing mouth pose {shape} on frame {CurrentMouthSource().Frame+1}.";
            if(!mouthFeatureOverride){mouthBaseFeatures=Features;mouthFeatureOverride=true;Features="Manual ACS mouth raster / externally timestamped viseme events. Frame layers in native order (layer 0 in front; Replace Body hides layer 0), palette color-key transparency; image region data is kept but not applied, as in Double Agent. No speech synthesis or automatic text-to-phoneme synchronization. Raw sprite export is unchanged.";}
        }
    }
    void RestoreMouthFeatures(){if(mouthFeatureOverride){Features=mouthBaseFeatures;mouthFeatureOverride=false;}}
    void RefreshMouthCommands(){MouthCommand?.Refresh();MouthDemoCommand?.Refresh();ClearMouthCommand?.Refresh();FindMouthFrameCommand?.Refresh();}
}
