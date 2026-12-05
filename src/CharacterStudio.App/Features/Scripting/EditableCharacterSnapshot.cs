using System.Runtime.ExceptionServices;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App;

/// <summary>
/// A frozen runtime character source over the character opened in the Character workspace, taken when a script run starts. Edits made
/// in the editor during the run apply to the next run; the authored project is never written and the Playback tab's agent is never used.
/// </summary>
/// <remarks>
/// What is frozen: <see cref="Character"/>, <see cref="Content"/> (the source's immutable content revision: metadata, palette, color key
/// and images; a project publishes a new revision object on every edit and never mutates an old one), <see cref="Source"/> and
/// <see cref="UnavailableAnimations"/>. The runtime agent reads exactly these plus <see cref="ReadSound"/>:
/// frames are composed from <see cref="Content"/> through the agent's own <see cref="CharacterResources"/>.
/// <para>Sounds: a <see cref="ProjectCharacterSource"/> reads sound bytes from the live project, so the snapshot copies every sound of
/// the project when it is taken (decoded on first use); a failure to read a sound is kept and reported when that sound is played. A
/// compiled ACS (2.x or 1.5) never changes, so its sounds are read from the source.</para>
/// <para><see cref="DecodeAnimation"/> (not used by the runtime agent) is composed from the frozen <see cref="Content"/> for a source that can
/// change; <see cref="DecodeMouthFrame"/> (also not used by the agent, which composes mouths from <see cref="Content"/>) is delegated to
/// the captured source and therefore reflects a project's current state.</para>
/// </remarks>
public sealed class EditableCharacterSnapshot : ICharacterSource
{
    readonly ICharacterSource source;
    readonly bool immutable;
    readonly byte[]?[]? soundBytes;
    readonly ExceptionDispatchInfo?[]? soundFailures;
    readonly WaveAudio?[]? sounds;
    readonly object gate = new();
    CharacterResources? resources;

    public EditableCharacterSnapshot(ICharacterSource source)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        Content = source.Content;
        Character = Content.Character;
        Source = source.Source;
        UnavailableAnimations = new Dictionary<string, string>(source.UnavailableAnimations, StringComparer.OrdinalIgnoreCase);
        immutable = source is AcsCharacterSource or Acs15CharacterSource or EditableCharacterSnapshot;
        if (source is ProjectCharacterSource project)
        {
            int count = project.Project.Model.Sounds.Count;
            soundBytes = new byte[]?[count]; soundFailures = new ExceptionDispatchInfo?[count]; sounds = new WaveAudio?[count];
            for (int i = 0; i < count; i++)
            {
                try { soundBytes[i] = project.Project.ReadSound(i); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { soundFailures[i] = ExceptionDispatchInfo.Capture(ex); }
            }
        }
    }

    /// <summary>The playback metadata of the captured revision.</summary>
    public Character Character { get; }
    public string Source { get; }
    /// <summary>The captured immutable content revision.</summary>
    public CharacterContent Content { get; }
    public IReadOnlyDictionary<string, string> UnavailableAnimations { get; }
    /// <summary>The source the snapshot was taken from (diagnostics; the snapshot never reads its metadata again).</summary>
    public ICharacterSource Captured => source;

    public DecodedAnimation DecodeAnimation(int index, CancellationToken cancellation = default)
    {
        if (immutable) return source.DecodeAnimation(index, cancellation);
        CharacterResources r;
        lock (gate) r = resources ??= new CharacterResources(this);
        return r.OpenAnimation(index, cancellation);
    }

    public WaveAudio ReadSound(int index)
    {
        if (soundBytes is null) return source.ReadSound(index);
        if ((uint)index >= (uint)soundBytes.Length) throw new ArgumentOutOfRangeException(nameof(index));
        soundFailures![index]?.Throw();
        lock (gate) return sounds![index] ??= WaveAudio.Read(soundBytes[index]!);
    }

    public MouthFrame DecodeMouthFrame(int animation, int frame, MouthShape shape, CancellationToken cancellation = default)
        => source.DecodeMouthFrame(animation, frame, shape, cancellation);

    public override string ToString() => $"snapshot of {Source} (revision {Content.Revision})";
}
