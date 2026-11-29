using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterStudio.Core;

/// <summary>
/// An editable (possibly unsaved) project as a runtime character source. Playback metadata comes from the existing neutral adapter
/// <see cref="ProjectDocument.ToPlaybackCharacter"/> (metadata only, no pixels copied); frames, sounds and mouth frames are decoded from the
/// project's own blobs. Nothing is compiled to a temporary ACS.
/// </summary>
/// <remarks>Resource identity and invalidation (phase 4): <see cref="Content"/> is an immutable snapshot of one project revision — the
/// playback metadata, a copy of the palette and color key, and for every image its (immutable, copy-on-write) index blob, size and
/// undecodable marker. <see cref="RefreshCharacter"/>, which the editor calls after every edit, Undo and Redo, publishes a new snapshot, so
/// runtime caches keyed by the old one can never show stale pixels; a worker still composing from the old snapshot produces that
/// revision's pixels and its result is not published. A revision that changed no image, palette, key or canvas (durations, layer lists,
/// branches, states...) proves it with <c>DrawsLike</c> and keeps the caches. Index blobs are shared, never copied.</remarks>
public sealed class ProjectCharacterSource : ICharacterSource
{
    long revision;
    ProjectContent content;
    public ProjectDocument Project { get; }
    public Character Character => content.Character;
    public string Source { get; private set; }
    public CharacterContent Content => content;
    public ProjectCharacterSource(ProjectDocument project, string directory)
    {
        Project = project ?? throw new ArgumentNullException(nameof(project));
        content = Snapshot(); Source = Path.Combine(directory, ProjectStore.ManifestName);
    }
    /// <summary>Re-adapts the playback metadata after the project was edited and publishes a new content revision.</summary>
    public void RefreshCharacter() => content = Snapshot();
    /// <summary>The project was saved to (or moved to) another directory.</summary>
    public void Relocate(string directory) => Source = Path.Combine(directory, ProjectStore.ManifestName);
    public DecodedAnimation DecodeAnimation(int index, CancellationToken cancellation = default) => Project.DecodeAnimation(index, cancellation);
    public WaveAudio ReadSound(int index) => WaveAudio.Read(Project.ReadSound(index));
    public MouthFrame DecodeMouthFrame(int animation, int frame, MouthShape shape, CancellationToken cancellation = default)
    { cancellation.ThrowIfCancellationRequested(); return Project.DecodeMouthFrame(animation, frame, shape); }

    ProjectContent Snapshot()
    {
        var m = Project.Model;
        var images = m.Images.Select(i => new ProjectContent.Image(i.Undecodable != null ? ReadOnlyMemory<byte>.Empty : Project.IndexBlob(i), i.Width, i.Height, i.Undecodable != null)).ToArray();
        return new(Project.ToPlaybackCharacter(), ++revision, m.Metadata.Palette.ToArray(), m.Metadata.TransparentIndex, images);
    }

    /// <summary>One project revision. Mirrors <see cref="ProjectDocument.DecodeAnimation"/> and <see cref="ProjectDocument.DecodeMouthFrame"/>
    /// (same refusals and messages) over the snapshot.</summary>
    sealed class ProjectContent(Character character, long revision, uint[] palette, byte transparent, ProjectContent.Image[] images)
        : CharacterContent(character, revision, palette, transparent, 16 * 1024 * 1024)
    {
        internal sealed record Image(ReadOnlyMemory<byte> Indices, int Width, int Height, bool Undecodable);
        readonly Image[] table = images;
        readonly int[] validated = new int[images.Length]; // 0 unknown, 1 valid (palette check of the bulk decoder done once)
        public override IndexedImage? ReadImage(uint image)
        {
            var i = table[image];
            // Like the native renderer, an undecodable image ends drawing of this frame's remaining (front) layers.
            if (i.Undecodable) return null;
            if (Volatile.Read(ref validated[image]) == 0)
            {
                AcsDocument.ValidateIndexed(i.Indices.Span, i.Width, i.Height, Palette.Span, TransparentIndex);
                Volatile.Write(ref validated[image], 1);
            }
            return IndexedImage.Share(i.Width, i.Height, i.Indices);
        }
        public override IReadOnlyList<string> CheckAnimation(int animation, Action<uint, IndexedImage>? decoded, CancellationToken cancellation)
        {
            var a = Character.Animations[animation]; bool composedAny = false;
            foreach (var f in a.Frames)
            {
                cancellation.ThrowIfCancellationRequested();
                if (f.Layers.Length > 1024) throw new AcsFormatException("layer-limit", "Project preview exceeds 1024 layers/frame.");
                if (f.Layers.Length == 0 && composedAny) continue; // Compositor.HoldsPreviousFrame
                foreach (var layer in f.Layers) _ = ReadImage(layer.Image);
                composedAny = true;
            }
            return Character.Warnings;
        }
        /// <summary>Same canvas, palette, color key and, for every image index, the same (immutable, copy-on-write) index blob object,
        /// size and undecodable marker. Blobs are never written in place (an edit stores a new array), so the same blob object is the same
        /// pixels; no pixel is compared or hashed.</summary>
        public override bool DrawsLike(CharacterContent previous)
        {
            if (previous is not ProjectContent p || p.Width != Width || p.Height != Height || p.TransparentIndex != TransparentIndex
                || p.MaxBitmapBytes != MaxBitmapBytes || !p.Palette.Span.SequenceEqual(Palette.Span) || p.table.Length != table.Length) return false;
            for (int i = 0; i < table.Length; i++)
            {
                var a = table[i]; var b = p.table[i];
                if (a.Width != b.Width || a.Height != b.Height || a.Undecodable != b.Undecodable || !a.Indices.Equals(b.Indices)) return false;
            }
            return true;
        }
        public override MouthOverlayRecord SelectMouth(int animation, int frame, MouthShape shape)
        {
            var f = Character.Animations[animation].Frames[frame]; var mouths = MouthOverlayRecords.Read(f.MouthOverlayBytes);
            // The one mouth rule (MouthEligibility.Check); this path reports every refusal with one message (DI-MOUTH-ERRORS). It feeds the
            // runtime (CharacterResources keys the overlay by the 16-bit Image), so it keeps the 16-bit image range.
            var check = MouthEligibility.Check(mouths, shape, f.Layers.Length);
            if (!check.CanDraw) throw new NotSupportedException("Project mouth preview uses the same bounded color-key contract as ACS.");
            return check.Record!;
        }
    }
}
