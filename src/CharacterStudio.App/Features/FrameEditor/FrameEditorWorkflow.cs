using System.Globalization;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterRuntime.Wpf;

namespace CharacterStudio.App;

/// <summary>One of the seven mouth shapes as a selectable button: whether the frame defines it and whether it is the shape being edited.</summary>
public sealed record MouthShapeOption(MouthShape Shape, bool Defined, bool Selected)
{
    public string ToolTip => Defined ? $"{Shape} is defined on this frame." : $"No {Shape} overlay on this frame yet.";
    public override string ToString() => Defined ? $"{Shape}, defined" : $"{Shape}, not defined";
}

// Frame Editor workflows layered on the existing drafts and commands: the compact header, adding a layer with a chosen
// image, sound assignment/preview/clear, the configured-branch list, and the mouth-shape buttons. All changes still go
// through the existing ProjectLayerEditing / ProjectControlEditing / mouth mutations, so validation and Undo/Redo are unchanged.
public sealed partial class CharacterEditorViewModel
{
    IAudioSink? previewSink;
    string soundStatus = "";

    // ---- Header ----
    /// <summary>"Frame 3 of 15" — duration and layers are shown by their own controls, not repeated here.</summary>
    public string FrameHeaderText => SelectedFrameRow is { } row ? $"Frame {row.Number} of {FrameRows.Length}" : "No frame selected";
    /// <summary>Read-only duration for original ACS files (projects edit it in place).</summary>
    public string FrameDurationText => SelectedFrameRow is { } row ? $"{row.Ticks} ticks · {row.Milliseconds} ms" : "";

    // ---- Layers ----
    /// <summary>Adds a layer that shows <paramref name="imageId"/> at 0,0 on top of the frame (one Undo step).</summary>
    public bool AddLayerWithImage(string imageId)
    {
        if (!CanAddLayer || !ImageAssetIds.Contains(imageId)) return false;
        // Layer 0 is in front natively, so a new layer is inserted first to appear on top.
        RunLayerEdit(() => ProjectLayerEditing.Add(document!.Project!.Model, history!, selectedIndex, selectedFrame, imageId, insertAt: 0), 0);
        return true;
    }
    public bool CanAddLayer => CanEditLayers && ImageAssetIds.Length > 0;
    public string AddLayerHint => !IsProject ? "Original ACS files are read-only. Decompile to edit layers."
        : ImageAssetIds.Length == 0 ? "The project has no image assets. Import one in Images first."
        : !CanEditLayers ? "Apply or revert the pending draft first." : "Add a layer showing a chosen image";

    // ---- Sound ----
    /// <summary>The sound shown in the Sound section. Choosing one applies it immediately (one Undo step) unless the transitions
    /// have unapplied changes, in which case it is applied together with them.</summary>
    public EditorSoundChoice? FrameSoundChoice
    {
        get => SelectedFrameSound;
        set
        {
            if (value == null || loadingControlDrafts || ReferenceEquals(value, SelectedFrameSound)) return;
            SelectedFrameSound = value;
            if (!HasPendingTransitionEdit && ApplyFrameControlsCommand.CanExecute(null)) ApplyFrameControlsCommand.Execute(null);
            Changed(); RefreshSoundCommands();
        }
    }
    /// <summary>Exit route or branches differ from the applied frame (sound excluded).</summary>
    public bool HasPendingTransitionEdit => IsProject && EditableFrame is { } f && f.Branches.Length <= 3 &&
        (f.ExitFrame != ControlExitTarget || !TryControlBranches(out var branches, out _) || !f.Branches.SequenceEqual(branches.Select(b => ((uint)b.Probability << 16) | (uint)b.Target)));
    public bool HasFrameSound => SelectedFrameSound is { Id: not null };
    /// <summary>The chosen sound waits for the transition draft (shown as a note only then).</summary>
    public bool SoundWaitsForTransitions => HasPendingTransitionEdit && EditableFrame is { } f && SelectedFrameSound is { } s && (s.Id != f.SoundId || s.Sentinel != f.SoundSentinel);
    public string SoundStatusText { get => soundStatus; private set => Set(ref soundStatus, value); }
    public string SoundSectionSummary => SelectedFrameSound is not { } s ? "" : s.Id ?? (s.Sentinel == -2 ? "Silent marker" : "None");
    public RelayCommand PreviewFrameSoundCommand { get; private set; } = null!;
    public RelayCommand ClearFrameSoundCommand { get; private set; } = null!;
    public string PreviewSoundHint => !HasFrameSound ? "No sound is assigned to this frame." : $"Play {SelectedFrameSound!.Id} once (independent of the Sound toggle)";
    /// <summary>Frame Editor › Sound › +: import a WAV as a new sound and assign it to this frame (one Undo step).</summary>
    public bool CanAddFrameSound => CanManageSounds && CanEditFrameControls;
    public string AddFrameSoundHint => !CanEditFrameControls ? "Original ACS files are read-only. Decompile to add sounds." : !CanManageSounds ? SoundAuthoringHint
        : $"Add sound… — import a WAV file ({ProjectDocument.SoundImportFormats}) as a new sound and play it on this frame (one Undo step)";
    public string ClearSoundHint => !CanEditFrameControls ? "Original ACS files are read-only." : !HasFrameSound ? "No sound is assigned." : "Remove the sound from this frame (one Undo step)";

    // ---- Transitions ----
    public RelayCommand AddBranchCommand { get; private set; } = null!;
    public bool HasConfiguredBranches => BranchDrafts.Any(b => b.Enabled);
    public string AddBranchHint => !CanEditFrameControls ? "Branches can be edited in editable projects with at most three branches."
        : BranchDrafts.All(b => b.Enabled) ? "ACS frames hold at most three branches." : "Add a weighted jump taken after this frame";
    /// <summary>What happens to the share of playback no branch takes.</summary>
    public string ContinuationText
    {
        get
        {
            if (EditableFrame == null || ControlAnimation == null) return "";
            string next = selectedFrame + 1 < ControlAnimation.Frames.Count ? $"frame {selectedFrame + 2}" : "the end of the animation";
            if (!HasConfiguredBranches) return $"Playback continues to {next}.";
            int sum = BranchDrafts.Where(b => b.Enabled).Sum(b => int.TryParse(b.Probability, NumberStyles.None, CultureInfo.InvariantCulture, out int p) ? p : 0);
            return sum >= 100 ? $"Every pass takes a branch; nothing continues to {next}." : $"The remaining {100 - sum}% continues to {next}.";
        }
    }
    public string TransitionsSummary
    {
        get
        {
            var f = EditableFrame; if (f == null) return "";
            string exit = f.ExitFrame switch { -2 => "", -1 => "exit ends", >= 0 => $"exit → {f.ExitFrame + 1}", _ => "exit unsupported" };
            int count = f.Branches.Count(b => b >> 16 > 0);
            return string.Join(" · ", new[] { exit, count == 0 ? "" : count == 1 ? "1 branch" : $"{count} branches" }.Where(s => s.Length > 0));
        }
    }

    // ---- Mouth overlays ----
    public MouthShapeOption[] MouthShapeOptions
    {
        get
        {
            var defined = new HashSet<byte>();
            if (EditableFrame is { } f) try { foreach (var r in MouthOverlayRecords.Read(f.MouthRecords)) defined.Add(r.Type); } catch (AcsFormatException) { }
            var next = MouthEditorShapes.Select(s => new MouthShapeOption(s, defined.Contains((byte)s), s == mouthEditorShape)).ToArray();
            // Unchanged options keep the same instance, so the bound shape buttons are not regenerated.
            if (!next.AsSpan().SequenceEqual(mouthShapeOptions)) mouthShapeOptions = next;
            return mouthShapeOptions;
        }
    }
    MouthShapeOption[] mouthShapeOptions = [];
    public int DefinedMouthShapeCount => MouthShapeOptions.Count(o => o.Defined);
    /// <summary>One line when overlays cannot be edited; the full reason is the tooltip.</summary>
    public string MouthOverlayShortReason
    {
        get
        {
            string reason = MouthOverlayUnavailableReason;
            if (reason.Length == 0) return "";
            if (EditableFrame is { Layers.Count: > 1 } f) return $"Read-only: mouth overlays need a frame with exactly one image layer; this one has {f.Layers.Count}.";
            if (reason.Contains("read-only for image", StringComparison.OrdinalIgnoreCase)) return "Read-only: this frame's image has mask or region data the editor cannot rewrite.";
            if (reason.Contains("unsupported", StringComparison.OrdinalIgnoreCase) && reason.Length > 90) return "Read-only: these overlays use features the editor does not support.";
            return reason;
        }
    }
    public bool MouthOverlaysReadOnly => MouthOverlayShortReason.Length > 0;
    public RelayCommand PreviewMouthShapeCommand { get; private set; } = null!;
    bool SelectedShapeDefined => MouthShapeOptions.Any(o => o.Shape == mouthEditorShape && o.Defined);
    public string PreviewMouthHint => !SelectedShapeDefined ? $"Add a {mouthEditorShape} overlay first."
        : HasPendingMouthEdit ? "Apply the change first; the preview shows applied overlays."
        : !MouthShapeAvailable(mouthEditorShape) ? MouthPoses.FirstOrDefault(p => p.Shape == mouthEditorShape)?.Reason ?? "This pose cannot be previewed."
        : $"Show {mouthEditorShape} on the preview";

    void InitializeFrameEditorWorkflow()
    {
        PreviewFrameSoundCommand = new(() => PreviewAudioTask = PreviewFrameSoundAsync(), () => HasFrameSound && document?.Project != null && !disposed);
        ClearFrameSoundCommand = new(() => FrameSoundChoice = FrameSoundChoices.FirstOrDefault(c => c.Id == null && c.Sentinel == -1), () => CanEditFrameControls && HasFrameSound);
        AddBranchCommand = new(AddBranch, () => CanEditFrameControls && BranchDrafts.Any(b => !b.Enabled));
        PreviewMouthShapeCommand = new(() => { SelectedMouthShape = mouthEditorShape; if (MouthCommand.CanExecute(null)) MouthCommand.Execute(null); },
            () => SelectedShapeDefined && !HasPendingMouthEdit && MouthShapeAvailable(mouthEditorShape) && MouthCommand.CanExecute(null));
        foreach (var draft in BranchDrafts) { var d = draft; d.RemoveCommand = new(() => RemoveBranch(d.Slot - 1), () => CanEditFrameControls && d.Enabled); }
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SelectedFrameRow) or nameof(FrameRows)) { Changed(nameof(FrameHeaderText)); Changed(nameof(FrameDurationText)); SoundStatusText = ""; }
            if (e.PropertyName is nameof(SelectedFrameSound) or nameof(FrameSoundChoices)) { Changed(nameof(FrameSoundChoice)); RefreshSoundCommands(); }
            if (e.PropertyName is nameof(ControlExitTarget) or nameof(BranchDrafts) or nameof(FrameControlError) or nameof(CanEditFrameControls) or nameof(SelectedFrameRow))
            { Changed(nameof(HasConfiguredBranches)); Changed(nameof(ContinuationText)); Changed(nameof(TransitionsSummary)); Changed(nameof(HasPendingTransitionEdit)); Changed(nameof(SoundWaitsForTransitions)); Changed(nameof(AddBranchHint)); AddBranchCommand.Refresh(); foreach (var b in BranchDrafts) b.RemoveCommand?.Refresh(); }
            if (e.PropertyName is nameof(MouthRecordExists) or nameof(HasPendingMouthEdit) or nameof(MouthOverlayUnavailableReason) or nameof(MouthPoses) or nameof(MouthEditorShape))
            { Changed(nameof(MouthShapeOptions)); Changed(nameof(DefinedMouthShapeCount)); Changed(nameof(MouthOverlayShortReason)); Changed(nameof(MouthOverlaysReadOnly)); Changed(nameof(PreviewMouthHint)); PreviewMouthShapeCommand.Refresh(); }
            if (e.PropertyName is nameof(LayerError) or nameof(HasPendingLayerEdit) or nameof(ImageAssetIds) or nameof(CanEditDuration)) { Changed(nameof(CanAddLayer)); Changed(nameof(AddLayerHint)); }
        };
    }
    void RefreshSoundCommands()
    {
        PreviewFrameSoundCommand?.Refresh(); ClearFrameSoundCommand?.Refresh();
        Changed(nameof(HasFrameSound)); Changed(nameof(SoundWaitsForTransitions)); Changed(nameof(SoundSectionSummary)); Changed(nameof(PreviewSoundHint)); Changed(nameof(ClearSoundHint));
    }

    void AddBranch()
    {
        var slot = BranchDrafts.FirstOrDefault(b => !b.Enabled); if (slot == null) return;
        int used = BranchDrafts.Where(b => b.Enabled).Sum(b => int.TryParse(b.Probability, NumberStyles.None, CultureInfo.InvariantCulture, out int p) ? p : 0);
        int count = ControlAnimation?.Frames.Count ?? 1;
        slot.Target = selectedFrame + 1 < count ? selectedFrame + 1 : 0;
        slot.Probability = Math.Clamp(100 - used, 0, 50).ToString(CultureInfo.InvariantCulture);
        slot.Enabled = true;
        Changed(nameof(BranchDrafts));
    }
    /// <summary>Removes the branch in <paramref name="index"/> and moves later branches up, keeping the ACS branch order.</summary>
    void RemoveBranch(int index)
    {
        for (int i = index; i < BranchDrafts.Length - 1; i++)
        { BranchDrafts[i].Enabled = BranchDrafts[i + 1].Enabled; BranchDrafts[i].Target = BranchDrafts[i + 1].Target; BranchDrafts[i].Probability = BranchDrafts[i + 1].Probability; }
        var last = BranchDrafts[^1]; last.Enabled = false; last.Target = 0; last.Probability = "0";
        Changed(nameof(BranchDrafts));
    }

    async Task PreviewFrameSoundAsync()
    {
        var doc = document; var project = doc?.Project; string? id = SelectedFrameSound?.Id;
        if (doc == null || project == null || id == null) return;
        int index = project.Model.Sounds.FindIndex(s => s.Id == id); if (index < 0) return;
        try
        {
            var clip = await Task.Run(() => doc.ReadSound(index));
            if (!ReferenceEquals(doc, document) || disposed) return;
            previewSink ??= injectedAudioSink ?? new WindowsAudioSink(s => SoundStatusText = s);
            previewSink.Stop(); previewSink.Play(clip, 0);
            SoundStatusText = $"Playing {id} · {clip.DurationMs:0} ms";
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or System.IO.IOException or AcsFormatException) { SoundStatusText = $"Cannot play {id}: {ex.Message}"; }
    }
}
