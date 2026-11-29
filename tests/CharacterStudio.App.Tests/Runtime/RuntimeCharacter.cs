using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Tests.Baseline;
using static CharacterStudio.Tests.Baseline.SyntheticAcs;

namespace CharacterStudio.App.Tests.Runtime;

/// <summary>An original synthetic character for the phase-6A runtime services: Showing/Hiding, Speaking (looping, with mouth overlays),
/// directional Moving (looping) and Gesturing states, three idle levels, a speaking rest frame and a sound effect. Every byte is made
/// here (SyntheticAcs); all frames are 100 ms unless stated.</summary>
static class RuntimeCharacter
{
    public const int FrameMs = 100;
    static byte[] Fill(int w, int h, byte value) => Enumerable.Repeat(value, w * h).ToArray();
    static readonly byte[] AllMouths = Enumerable.Range(0, 7).SelectMany(t => Mouth(t, 1 + t % 2, 2, 2)).ToArray();

    public static byte[] Bytes(bool gestureSpelling = false, bool withStates = true)
    {
        var images = new List<byte[]>
        {
            Image(8, 6, Fill(8, 6, 1), 0, compressed: false, region: false),  // 0 body
            Image(4, 2, Fill(4, 2, 2), 0, compressed: true, region: false),   // 1 mouth A
            Image(4, 2, Fill(4, 2, 3), 0, compressed: false, region: false),  // 2 mouth B
        };
        SFrame F(short exit = -1, (int, int)[]? branches = null, byte[]? mouth = null, short sound = -1, ushort ticks = 10)
            => new(ticks, [(0, 0, 0)], sound, exit, branches, mouth);
        SAnimation Loop(string name, byte[]? mouth = null) => new(name, 2, "", [F(exit: 1, branches: [(0, 100)], mouth: mouth), F()]);
        SAnimation Simple(string name, int frames = 2) => new(name, 2, "", Enumerable.Range(0, frames).Select(_ => F()).ToArray());
        string g = gestureSpelling ? "Gesture" : "Gesturing";
        var animations = new List<SAnimation>
        {
            Simple("Greet", 3), Simple("Wave"), Simple("Appear"), Simple("Vanish"),
            Loop("Talk", AllMouths), Loop("WalkLeft"), Loop("WalkRight"), Loop("WalkUp"), Loop("WalkDown"),
            Simple("PointLeft"), Simple("PointRight"), Simple("PointUp"), Simple("PointDown"),
            Simple("Idle1a", 1), Simple("Idle1b", 1), Simple("Idle2", 1), Simple("Idle3", 1),
            new("RestPose", 2, "", [F(mouth: AllMouths)]),
            new("Chime", 2, "", [F(sound: 0), F()]),
            Loop("Forever"),
        };
        var states = withStates ? new List<(string, string[])>
        {
            ("SHOWING", ["Appear"]), ("HIDING", ["Vanish"]), ("SPEAKING", ["Talk"]),
            ("MOVINGLEFT", ["WalkLeft"]), ("MOVINGRIGHT", ["WalkRight"]), ("MOVINGUP", ["WalkUp"]), ("MOVINGDOWN", ["WalkDown"]),
            (g.ToUpperInvariant() + "LEFT", ["PointLeft"]), (g.ToUpperInvariant() + "RIGHT", ["PointRight"]),
            (g.ToUpperInvariant() + "UP", ["PointUp"]), (g.ToUpperInvariant() + "DOWN", ["PointDown"]),
            ("IDLINGLEVEL1", ["Idle1a", "Idle1b"]), ("IDLINGLEVEL2", ["Idle2"]), ("IDLINGLEVEL3", ["Idle3"]),
            ("GREETINGS", ["Greet", "Wave", "Missing"]),
        } : [];
        return Build(24, 20, 0, [0x00ff00ff, 0x00102030, 0x00c04010, 0x0020a040], states, animations, images, [Pcm(250)],
            new Guid("a5b2c3d4-0000-4000-8000-00000000600a"));
    }

    /// <summary>8 kHz 8-bit mono PCM of <paramref name="ms"/> milliseconds.</summary>
    public static byte[] Pcm(int ms)
    {
        int samples = ms * 8; var b = new byte[44 + samples];
        void U32(int at, uint v) => BitConverter.TryWriteBytes(b.AsSpan(at), v);
        void U16(int at, ushort v) => BitConverter.TryWriteBytes(b.AsSpan(at), v);
        "RIFF"u8.CopyTo(b); U32(4, (uint)(36 + samples)); "WAVE"u8.CopyTo(b.AsSpan(8)); "fmt "u8.CopyTo(b.AsSpan(12)); U32(16, 16);
        U16(20, 1); U16(22, 1); U32(24, 8000); U32(28, 8000); U16(32, 1); U16(34, 8); "data"u8.CopyTo(b.AsSpan(36)); U32(40, (uint)samples);
        b.AsSpan(44).Fill(0x80); return b;
    }

    public static AcsCharacterSource Source(bool gestureSpelling = false, bool withStates = true)
        => new(AcsDocument.Open(Bytes(gestureSpelling, withStates), "Runtime.acs"));

    public sealed class Sink(List<string> log, ManualClock clock) : IAudioSink
    {
        public void Play(WaveAudio clip, double offsetMs) => log.Add($"{clock.NowMs:0} play {clip.DurationMs:0} @{offsetMs:0}");
        public void Stop() => log.Add($"{clock.NowMs:0} stop");
        public void Dispose() => log.Add("dispose");
    }

    /// <summary>A visible agent on a manual clock with idle off (each test enables what it needs).</summary>
    public static CharacterAgent Agent(ManualClock clock, AgentOptions? options = null, ICharacterSource? source = null, bool hidden = false, bool idle = false)
    {
        options ??= new();
        return CharacterRuntime.Core.Agent.Create(source ?? Source(), options with
        {
            Clock = clock, InitialVisibility = hidden ? AgentVisibility.Hidden : AgentVisibility.Visible,
            Idle = options.Idle with { Enabled = idle },
        });
    }

    /// <summary>Advances in fixed steps until the request is terminal (bounded).</summary>
    public static List<AgentEvent> RunUntil(CharacterAgent agent, ManualClock clock, Func<bool> done, double step = 10, double max = 60_000)
    {
        var events = new List<AgentEvent>(agent.Advance());
        double end = clock.NowMs + max;
        while (!done() && clock.NowMs < end) { clock.Advance(step); events.AddRange(agent.Advance()); }
        return events;
    }
    public static List<AgentEvent> Run(CharacterAgent agent, ManualClock clock, double ms, double step = 10)
    {
        var events = new List<AgentEvent>(); double end = clock.NowMs + ms;
        events.AddRange(agent.Advance());
        while (clock.NowMs < end) { clock.Advance(Math.Min(step, end - clock.NowMs)); events.AddRange(agent.Advance()); }
        return events;
    }
    public static string Trace(IEnumerable<AgentEvent> events) => string.Join("\n", events.Select(e => e.Describe()));
}
