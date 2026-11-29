using System.Windows.Media.Imaging;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Wpf;
using CharacterStudio.Core;

namespace CharacterStudio.App;

/// <summary>The character the editor opened, as one session handle: the runtime character source it plays (a compiled ACS through
/// <see cref="AcsCharacterSource"/>, or an editable project through <see cref="ProjectCharacterSource"/>) plus the editor's view of it
/// (the editable project or the read-only ACS, and project-only operations). Decoding and playback belong to the runtime sources.</summary>
/// <remarks>Resources (phase 4): the handle owns the character's one <see cref="CharacterResources"/> (decoded images and composed frames,
/// byte-bounded) and one <see cref="FramePresenter{TFrame}"/> of frozen WPF bitmaps, shared by the sequential and branching previews,
/// request playback and mouth poses, so an animation that is both selected and requested is composed and converted once. Disposing the
/// handle (another character opened, window closed) releases them.</remarks>
internal sealed class PreviewSource : ICharacterSource, IDisposable
{
    public PreviewSource(ICharacterSource runtime, ResourceBudget? resources = null, PresentationBudget? presentation = null)
    {
        Runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        Resources = new(runtime, resources); Frames = new(Resources, RgbaFrames.ToBitmapSource, presentation);
    }
    /// <summary>The runtime character source.</summary>
    public ICharacterSource Runtime { get; }
    /// <summary>Decoded images and composed frames of this character (portable, byte-bounded).</summary>
    public CharacterResources Resources { get; }
    /// <summary>Presented WPF frames of this character (bounded; separate from the portable caches).</summary>
    public FramePresenter<BitmapSource> Frames { get; }
    public CharacterContent Content => Runtime.Content;
    /// <summary>The editable project, or null for a directly opened ACS.</summary>
    public ProjectDocument? Project => (Runtime as ProjectCharacterSource)?.Project;
    /// <summary>The directly opened read-only ACS, or null for a project.</summary>
    public AcsDocument? Acs => (Runtime as AcsCharacterSource)?.Document;
    /// <summary>The directly opened read-only ACS 1.5 character, or null.</summary>
    public Acs15Document? Legacy => (Runtime as Acs15CharacterSource)?.Document;
    public Character Character => Runtime.Character;
    public IReadOnlyDictionary<string, string> UnavailableAnimations => Runtime.UnavailableAnimations;
    public string Source => Runtime.Source;
    /// <summary>Re-adapts playback metadata after an edit (projects only; an ACS never changes).</summary>
    public void RefreshCharacter() { if (Runtime is ProjectCharacterSource project) project.RefreshCharacter(); }
    /// <summary>The project was saved to another directory.</summary>
    public void RelocateProject(string directory)
    {
        if (Runtime is not ProjectCharacterSource project) throw new InvalidOperationException("Only project locations can change.");
        project.Relocate(directory);
    }
    public DecodedAnimation DecodeAnimation(int index, CancellationToken cancellation = default) => Runtime.DecodeAnimation(index, cancellation);
    public WaveAudio ReadSound(int index) => Runtime.ReadSound(index);
    public MouthFrame DecodeMouthFrame(int animation, int frame, MouthShape shape, CancellationToken cancellation = default) => Runtime.DecodeMouthFrame(animation, frame, shape, cancellation);
    public void Dispose() { Frames.Dispose(); Resources.Dispose(); }
}
