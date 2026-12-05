using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterRuntime.Wpf;

namespace CharacterStudio.App;

public sealed partial class CharacterEditorViewModel
{
    IAudioSink? injectedAudioSink;
    /// <summary>Sound effects of the current character (runtime <see cref="AgentAudio"/>): clip cache, effect durations and one voice.
    /// Shared by the timeline previews and Agent playback; released with the request session.</summary>
    AgentAudio audio = null!;
    bool soundEnabled;
    string audioStatus="Sound off.",backendStatus="";
    readonly HashSet<string> loggedAudioIssues=new();
    public string AudioStatusText { get=>audioStatus; private set=>Set(ref audioStatus,value); }
    public Task PreviewAudioTask { get; private set; }=Task.CompletedTask;
    /// <summary>Global sound switch: supported PCM effects in timeline preview (source order and branch test) and Agent playback.</summary>
    public bool SoundEnabled
    {
        get=>soundEnabled;
        set
        {
            if(!Set(ref soundEnabled,value))return;
            audio.Enabled=value;
            if(value)audio.EnsurePlayer();
            AudioStatusText=value?"Sound on: PCM and ADPCM effects play in timeline preview and Agent playback.":"Sound off.";
            if(value&&document!=null&&selectedIndex>=0&&!requestPresentation)PreviewAudioTask=WithPreviewAudioAsync(()=>{});
        }
    }
    void InitializeAudio()=>audio=new(()=>injectedAudioSink??new WindowsAudioSink(s=>{backendStatus=s;AudioStatusText=s;}),injectedAudioSink!=null,()=>document?.Character);
    bool SelectionAudioReady()=>document?.Character.Animations.ElementAtOrDefault(selectedIndex) is not {} a||a.Frames.Where(f=>f.Sound>=0).All(f=>audio.HasClip(f.Sound));
    /// <summary>Prepares the selected animation's PCM clips (existing cache and limits), then continues on the UI context.</summary>
    async Task WithPreviewAudioAsync(Action then)
    {
        var doc=document;var token=work.Token;int index=selectedIndex;
        if(doc==null||index<0)return;
        await PrepareAudioAsync(doc,[index],token);
        if(token.IsCancellationRequested||!ReferenceEquals(doc,document)||index!=selectedIndex||disposed)return;
        then();
    }
    /// <summary>Plays the frame's sound effect for timeline preview through the same one-voice player as Agent playback.</summary>
    void PlayPreviewSound(int frame)
    {
        if(!SoundEnabled||document?.Character.Animations.ElementAtOrDefault(selectedIndex)?.Frames.ElementAtOrDefault(frame) is not {} f||f.Sound<0||!audio.HasClip(f.Sound))return;
        var player=audio.EnsurePlayer();double at=now();
        player.Process([new AnimationEvent(at,0,"frame",selectedIndex,frame)],at);
    }
    Task PrepareAudioAsync(PreviewSource doc,IEnumerable<int> animations,CancellationToken token)=>audio.PrepareAsync(doc,animations,token,notice=>
    {
        AudioStatusText=notice.Status;
        if(notice.SkippedSound is int index&&loggedAudioIssues.Add($"{index}|{notice.Reason}"))Log($"Sound {index} skipped: {notice.Reason}","audio");
    });
    void ResetAudio(){audio.Reset();backendStatus="";}
}
