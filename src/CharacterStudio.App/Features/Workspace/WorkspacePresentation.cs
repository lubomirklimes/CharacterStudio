using System.IO;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App;

public sealed partial class MainWindowViewModel
{
    public const string SupportedOpenFilter = "All supported|*.acs;agentstudio.project.json|ACS characters (*.acs)|*.acs|CharacterStudio projects (agentstudio.project.json)|agentstudio.project.json";

    public Task OpenPathAsync(string path)
    {
        // The normal readers validate contents before replacing the active session.
        if(Path.GetFileName(path).Equals(ProjectStore.ManifestName,StringComparison.OrdinalIgnoreCase))
            return OpenProjectAsync(path);
        if(Path.GetExtension(path).Equals(".acs",StringComparison.OrdinalIgnoreCase))
            return OpenAsync(path);
        if(!disposed) FileStatus="Cannot open this file. Choose an ACS character (.acs) or agentstudio.project.json project manifest.";
        return Task.CompletedTask;
    }

    public bool HasDocument => document != null;
    public string FrameModeChip => document == null ? "" : IsProject ? "Editable" : "Read-only ACS";
    /// <summary>Collapsed header of the branch editor: the applied branches in words.</summary>
    public string BranchSummaryText => "Branches: " + SelectedFrameBranchText;
    public string FrameModeHint => document == null ? "" : IsProject ? "Editable project · exact source durations" : "Read-only ACS · Decompile to edit";
    public bool IsPreviewPlaying => Position.Contains(" · Playing",StringComparison.Ordinal);
    public bool IsPreviewPaused => Position.Contains(" · Paused",StringComparison.Ordinal);

    // Preview mode indicator. Derived on demand from the engine that actually renders the preview
    // (request scheduler, branch diagnostic or sequential timeline); it keeps no state of its own
    // except the latest scheduler transition cause, which the scheduler reports only as an event.
    string agentTransitionCause = "";
    public PreviewMode ActivePreviewMode => requestPresentation ? PreviewMode.AgentPlayback
        : decoded == null ? PreviewMode.None : SemanticPreview ? PreviewMode.FollowBranches : PreviewMode.SourceOrder;
    public string PreviewModeLabel => ActivePreviewMode switch
    {
        PreviewMode.SourceOrder => "Source order",
        PreviewMode.FollowBranches => "With branching",
        PreviewMode.AgentPlayback => "Agent playback",
        _ => ""
    };
    public string PreviewModeHint => ActivePreviewMode switch
    {
        PreviewMode.SourceOrder => "Source order: frames of the selected animation play one after another, ignoring branches, exits and returns.",
        PreviewMode.FollowBranches => "Preview with branching: the selected animation follows its weighted branches (fixed seed 0) and, after Test exit route, its exit routes. Switch back under Playback › Branch & exit.",
        PreviewMode.AgentPlayback => "Agent playback: Request, Queue, Interrupt and state requests from the Playback tab, including automatic exits and returns. Stop or select a frame to return to Source order.",
        _ => ""
    };
    int DisplayedAnimationIndex => requestPresentation ? RequestScheduler?.AnimationIndex ?? -1 : decoded == null ? -1 : selectedIndex;
    string AnimationName(int index) => document?.Character.Animations.ElementAtOrDefault(index)?.Name ?? "";
    /// <summary>The animation whose pixels the preview currently shows, which can differ from the left selection in Agent playback.</summary>
    public string DisplayedAnimationName => AnimationName(DisplayedAnimationIndex);
    public string PreviewSubjectText
    {
        get
        {
            if (ActivePreviewMode != PreviewMode.AgentPlayback) return DisplayedAnimationName;
            if (RequestScheduler == null || RequestScheduler.AnimationIndex < 0) return preparingRequest ? "Preparing request…" : "Waiting for a request";
            string shown = DisplayedAnimationName, paused = RequestScheduler.IsPaused ? " · paused" : "";
            if (!RequestScheduler.IsRunning) return $"{shown} · finished{paused}";
            long id = RequestScheduler.ActiveRequestId;
            string target = RequestScheduler.Requests.FirstOrDefault(r => r.Id == id)?.Name ?? "";
            string queued = RequestScheduler.QueueCount > 0 ? $" · {RequestScheduler.QueueCount} queued" : "";
            if (agentTransitionCause == "animation" || target.Length == 0) return $"{shown} · request #{id}{queued}{paused}";
            string how = agentTransitionCause switch { "interrupt-exit" => "exit route (interrupted)", "exit-return" => "exit route (return)", "named-return" => "return animation", _ => agentTransitionCause };
            return $"{shown} · {how}, then {target} (#{id}){queued}{paused}";
        }
    }
    /// <summary>True when Agent playback shows a different animation than the one selected on the left,
    /// whose frames the timeline and Frame Editor continue to show.</summary>
    public bool IsShowingOtherAnimation => requestPresentation && DisplayedAnimationIndex >= 0 && DisplayedAnimationIndex != selectedIndex;
    public string SelectionMismatchText => IsShowingOtherAnimation
        ? $"Timeline and Frame Editor show the selected animation, {AnimationName(selectedIndex)}."
        : "";

    /// <summary>Read-only summary of the configured transitions that the branch/exit diagnostic follows for the selected frame.</summary>
    public string SelectedFrameBehaviorText
    {
        get
        {
            var animation = document?.Character.Animations.ElementAtOrDefault(selectedIndex);
            var frame = animation?.Frames.ElementAtOrDefault(selectedFrame);
            if (animation == null || frame == null) return "Select an animation frame in the timeline.";
            string branches = frame.Branches.Length == 0 ? "none"
                : string.Join(", ", frame.Branches.Select(b => $"frame {(b & 0xFFFF) + 1} {b >> 16}%"));
            string after = animation.ReturnType switch { 0 => $"return animation {animation.ReturnName}", 1 => "exit route", 2 => "nothing", _ => $"unsupported ({animation.ReturnType})" };
            return $"Frame {selectedFrame + 1}: exit route → {EditorFrameRow.ExitText(frame.ExitFrame)} · branches: {branches}\nAfter {animation.Name} finishes: {after}";
        }
    }
    /// <summary>Selected frame's configured exit route, in words.</summary>
    public string SelectedFrameExitText => SelectedFrameControls() is { } p ? p.Frame.ExitFrame switch
    {
        -2 => "Continues to the next frame", -1 => "Ends the animation", >= 0 when p.Frame.ExitFrame < p.Animation.Frames.Length => $"Jumps to frame {p.Frame.ExitFrame + 1}",
        >= 0 => $"Frame {p.Frame.ExitFrame + 1} does not exist: the exit route ends there (like -1)", _ => $"Value {p.Frame.ExitFrame} ends the exit route like -1"
    } : "—";
    /// <summary>Selected frame's configured weighted branches, in words.</summary>
    public string SelectedFrameBranchText => SelectedFrameControls() is { } p
        ? p.Frame.Branches.Length == 0 ? "None — always continues in order"
          : string.Join(" · ", p.Frame.Branches.Select(b => $"{b >> 16}% → frame {(b & 0xFFFF) + 1}")) + p.Frame.Branches.Sum(b => (long)(b >> 16)) switch { > 100 and var total => $" · probabilities add up to {total}%: later branches get only what remains of 100%", var total => $" · {100 - total}% continues" }
        : "—";
    /// <summary>What the scheduler plays after the selected animation completes, before the next request.</summary>
    public string AnimationReturnText => document?.Character.Animations.ElementAtOrDefault(selectedIndex) is { } a ? a.ReturnType switch
    {
        0 => $"Plays {a.ReturnName}", 1 => "Leaves through the frames' exit routes", 2 => "Nothing (stays on its last frame)", _ => $"Unsupported return type {a.ReturnType}"
    } : "—";
    /// <summary>Selected frame's sound entry, in words (read-only view).</summary>
    public string SelectedFrameSoundText => SelectedFrameControls() is { } p ? p.Frame.Sound switch { -1 => "None", -2 => "Silent marker", < 0 => $"Unsupported marker {p.Frame.Sound}", _ => $"Sound {p.Frame.Sound + 1}" } : "—";
    public string SelectedFrameLabel => SelectedFrameControls() is { } p ? $"Frame {selectedFrame + 1} of {p.Animation.Name}" : "No frame selected";
    (CharacterRuntime.Acs.Animation Animation, CharacterRuntime.Acs.Frame Frame)? SelectedFrameControls()
        => document?.Character.Animations.ElementAtOrDefault(selectedIndex) is { } a && a.Frames.ElementAtOrDefault(selectedFrame) is { } f ? (a, f) : null;
    /// <summary>Plain status of the branch/exit test preview.</summary>
    public string BranchTestStatus => !SemanticPreview ? ""
        : branchTimeline == null ? "Unavailable for this animation."
        : branchTimeline.State switch
        {
            PlaybackState.Playing => $"Playing with branching · frame {branchTimeline.FrameIndex + 1}{(branchTimeline.IsExiting ? " · following exit routes" : "")}",
            PlaybackState.Paused => $"Paused at frame {branchTimeline.FrameIndex + 1}",
            PlaybackState.Ended => $"Finished at frame {branchTimeline.FrameIndex + 1}{(branchTimeline.IsExiting ? " (via exit routes)" : "")}",
            _ => "Ready — press Play below the preview to play with branching."
        };

    static readonly string[] FrameTextNames=[nameof(SelectedFrameBehaviorText),nameof(SelectedFrameExitText),nameof(SelectedFrameBranchText),nameof(AnimationReturnText),nameof(SelectedFrameLabel),nameof(SelectedFrameSoundText),nameof(BranchSummaryText)];
    static readonly string[] DocumentModeNames=[nameof(LoadedCharacter),nameof(FrameModeHint),nameof(FrameModeChip),nameof(HasDocument)];
    static readonly string[] PreviewModeNames=[nameof(ActivePreviewMode),nameof(PreviewModeLabel),nameof(PreviewModeHint),nameof(DisplayedAnimationName),
        nameof(PreviewSubjectText),nameof(IsShowingOtherAnimation),nameof(SelectionMismatchText)];
    void RefreshWorkspacePresentation(string? property)
    {
        if(property is nameof(SelectedFrameRow) or nameof(FrameRows) or nameof(SelectedAnimationIndex) or nameof(LoadedCharacter))
            foreach(string name in FrameTextNames)
                Notify(name);
        if(property is nameof(Position) or nameof(SemanticPreview))Notify(nameof(BranchTestStatus));
        if(property is nameof(IsProject) or nameof(Details))
            foreach(string name in DocumentModeNames)
                Notify(name);
        if(property == nameof(Position))
        {
            Notify(nameof(IsPreviewPlaying));
            Notify(nameof(IsPreviewPaused));
        }
        if(property is nameof(Position) or nameof(SemanticPreview) or nameof(SelectedAnimationIndex) or nameof(AnimationNames))
            foreach(string name in PreviewModeNames)
                Notify(name);
    }
}

/// <summary>The engine that currently renders the center preview.</summary>
public enum PreviewMode { None, SourceOrder, FollowBranches, AgentPlayback
}
