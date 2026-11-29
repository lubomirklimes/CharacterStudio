using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

public class AudioTests
{
    public static byte[] Pcm(int samples=800)
    {
        using var s=new MemoryStream();using var w=new BinaryWriter(s);
        w.Write("RIFF"u8);w.Write(36+samples);w.Write("WAVEfmt "u8);w.Write(16);w.Write((ushort)1);w.Write((ushort)1);
        w.Write(8000);w.Write(8000);w.Write((ushort)1);w.Write((ushort)8);w.Write("data"u8);w.Write(samples);w.Write(new byte[samples]);return s.ToArray();
    }
    sealed class Sink : IAudioSink
    {
        public int Plays,Stops;public double Offset;public bool Fail;
        public void Play(WaveAudio clip,double offset){if(Fail)throw new IOException("No device");Plays++;Offset=offset;}
        public void Stop()=>Stops++;
        public void Dispose(){}
    }
    static AnimationEvent Frame(double time,int f=0,long id=1)=>new(time,id,"frame",0,f);
    [Fact] public void PcmIsValidatedAndDetached()
    {
        byte[] bytes=Pcm();var clip=WaveAudio.Read(bytes);Assert.Equal(100,clip.DurationMs);Assert.Equal(8000,clip.SampleRate);
        bytes[0]=0;var output=clip.ToArray();output[0]=0;Assert.Equal((byte)'R',clip.ToArray()[0]);
    }
    [Fact] public void TruncatedAndUnknownCodecAreExplicitErrors()
    {
        var bytes=Pcm();foreach(int length in new[]{0,4,11,12,20,35,43,bytes.Length-1})
            Assert.ThrowsAny<Exception>(()=>WaveAudio.Read(bytes.AsSpan(0,length)));
        // Phase 5D: tag 3 (IEEE float) is now decoded, so an 8-bit "float" is malformed; an unknown tag stays unsupported (intentional test change).
        bytes[20]=3;Assert.Throws<ArgumentException>(()=>WaveAudio.Read(bytes));
        bytes[20]=0x22;Assert.Contains("codec 34",Assert.Throws<NotSupportedException>(()=>WaveAudio.Read(bytes)).Message);
        bytes=Pcm();bytes[32]=0;Assert.Throws<ArgumentException>(()=>WaveAudio.Read(bytes));
    }
    [Fact] public void LatestCatchUpCueOnlyAndLateEffectsAreSkipped()
    {
        var sink=new Sink();using var player=new AudioEventPlayer(sink,(_,_)=>0,_=>WaveAudio.Read(Pcm(8000))){Enabled=true};
        player.Process([Frame(0),Frame(10),Frame(20)],35);Assert.Equal(1,sink.Plays);Assert.Equal(15,sink.Offset);
        player.Process([Frame(100)],500);Assert.Equal(1,sink.Plays);Assert.Contains("Skipped",player.Status);
    }
    [Theory] [InlineData(-1)] [InlineData(-2)]
    public void NegativeSoundReferencesAreNotIndices(int value)
    {
        var sink=new Sink();using var player=new AudioEventPlayer(sink,(_,_)=>value,_=>throw new Exception("Must not lookup")){Enabled=true};
        player.Process([Frame(0)],0);Assert.Equal(0,sink.Plays);
    }
    [Fact] public void PauseMuteCancellationAndSilentInterruptExitDoNotLeakEffects()
    {
        var sink=new Sink();using var player=new AudioEventPlayer(sink,(_,_)=>0,_=>WaveAudio.Read(Pcm())){Enabled=true};
        player.Process([Frame(0),new(0,1,"cancelled")],0);Assert.Equal(0,sink.Plays);
        player.Process([new(0,2,"transition",Detail:"interrupt-exit"),Frame(0,id:2)],0);Assert.Equal(0,sink.Plays);
        player.Process([new(0,2,"transition",Detail:"animation"),Frame(0,id:2)],0);Assert.Equal(1,sink.Plays);
        int stops=sink.Stops;player.Process([new(5,0,"paused")],5);Assert.True(sink.Stops>stops);
        player.Enabled=false;player.Process([Frame(10)],10);Assert.Equal(1,sink.Plays);
    }
    [Fact] public void DeviceFailureDoesNotEscapePlaybackBoundary()
    {
        var sink=new Sink{Fail=true};using var player=new AudioEventPlayer(sink,(_,_)=>0,_=>WaveAudio.Read(Pcm())){Enabled=true};
        player.Process([Frame(0)],0);Assert.Contains("No device",player.Status);
    }
    [Fact] public void EnabledNominalEffectDurationDelaysRequestCompletionAndQueue()
    {
        var s=new AnimationScheduler([new("A",2,"",[new(10,-2,[])]),new("B",2,"",[new(10,-2,[])])]);
        s.EffectDurationMs=(a,_)=>a==0?100:0;long a=s.Request("A",0),b=s.Request("B",0);s.Update(99);s.DrainEvents();
        Assert.Equal(RequestStatus.Running,s.Requests.Single(r=>r.Id==a).Status);s.Update(110);
        Assert.Contains(s.DrainEvents(),e=>e.RequestId==b&&e.Kind=="frame"&&e.TimeMs==100);
    }
    [CorpusFact] public void ActualCorpusSoundContainersIncludePcmAndDecodedAdpcm()
    {
        string root=Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;int pcm=0,adpcm=0,rejected=0;
        foreach(string file in new[]{"Best/Genie.acs","Best/Merlin.acs","Best/G-Shrek Update.acs","Characters/Santa.acs"})
        {
            var doc=AcsDocument.Open(Path.Combine(root,file));for(int i=0;i<doc.Character.Sounds.Length;i++)
            {
                try{var clip=doc.ReadSound(i);Assert.True(clip.DurationMs>0);if(clip.SourceCodec==1)pcm++;else{Assert.Equal(2,clip.SourceCodec);Assert.Equal(16,clip.BitsPerSample);adpcm++;}}
                catch(ArgumentException ex)
                {
                    Assert.True((file=="Best/Merlin.acs"&&i==27)||(file=="Characters/Santa.acs"&&i==3));
                    Assert.Contains("Truncated WAVE chunk",ex.Message);rejected++;
                }
            }
        }
        Assert.Equal(85,pcm);Assert.Equal(27,adpcm);Assert.Equal(2,rejected);
    }
}
