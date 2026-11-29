using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.App;

/// <summary>A readable transition of the selected frame with a command that selects its target frame.</summary>
public sealed record FrameLink(string Text, string ToolTip, int Target, RelayCommand Go);

// Branch & Exit in Playback: what the selected frame does next in each kind of playback, and feedback from the
// existing branch/exit diagnostic (BranchTimeline, seed 0). Nothing here changes how frames are chosen.
public sealed partial class MainWindowViewModel
{
    string lastTransition = "";
    PlaybackState? lastBranchState;
    bool lastBranchExiting;

    /// <summary>Plays frames in source order (the default preview). Setting it turns off branching.</summary>
    public bool SequentialPreview { get => !SemanticPreview; set { if (value) SemanticPreview = false; } }

    /// <summary>Normal sequential continuation of the selected frame.</summary>
    public string SelectedFrameNextText => SelectedFrameControls() is { } p
        ? selectedFrame + 1 < p.Animation.Frames.Length ? $"Frame {selectedFrame + 2}" : "Last frame — the animation ends"
        : "—";
    /// <summary>The selected frame's weighted branches as links to their target frames.</summary>
    public FrameLink[] SelectedFrameBranchLinks => SelectedFrameControls() is { } p
        ? p.Frame.Branches.Where(b => b >> 16 > 0).Select(b => Link($"{b >> 16}% → Frame {(b & 0xFFFF) + 1}", (int)(b & 0xFFFF), p.Animation.Frames.Length,
            FirstBranchBlocks(p.Frame) ? NeverBranchesText
            : $"With branching, {b >> 16}% of the time playback jumps to frame {(b & 0xFFFF) + 1} after this frame.",
            $"Frame {(b & 0xFFFF) + 1} does not exist in this animation: this branch's probability interval continues in order (Microsoft Agent 6.1 and CharacterRuntime).")).ToArray()
        : [];
    public bool HasSelectedFrameBranches => SelectedFrameBranchLinks.Length > 0;
    /// <summary>The share of branching playback that continues in order, when the frame has branches; or why the frame never branches.</summary>
    public string SelectedFrameBranchRemainderText => SelectedFrameControls() is not { } p || !p.Frame.Branches.Any(b => b >> 16 > 0) ? ""
        : FirstBranchBlocks(p.Frame) ? "Never branches: the first branch is 0% (CharacterRuntime rule)"
        : p.Frame.Branches.Sum(b => (long)(b >> 16)) switch
        {
            > 100 and var total => $"Probabilities add up to {total}%: later branches get only what remains of 100%; nothing continues in order",
            var total => total < 100 ? $"{100 - total}% continues in order" : "",
        };
    /// <summary>CharacterRuntime's branch rule (<see cref="BranchSelection"/>, shared by request playback and the branching preview): a frame
    /// whose first branch is 0% never branches, whatever its later branches say (DI-BRANCH-FIRST-ZERO).</summary>
    static bool FirstBranchBlocks(CharacterRuntime.Acs.Frame frame) => frame.Branches.Length > 0 && frame.Branches[0] >> 16 == 0;
    const string NeverBranchesText = "This frame never branches: CharacterRuntime samples a frame's branches only when its first branch is above 0% "
        + "(current CharacterRuntime behavior, shared by request playback and the branching preview; not verified Microsoft Agent behavior). "
        + "Playback continues in order.";
    /// <summary>The selected frame's exit route as a link when it jumps to a frame.</summary>
    public FrameLink? SelectedFrameExitLink => SelectedFrameControls() is { } p && p.Frame.ExitFrame >= 0
        ? Link($"Frame {p.Frame.ExitFrame + 1}", p.Frame.ExitFrame, p.Animation.Frames.Length, $"When asked to exit, playback leaves this frame for frame {p.Frame.ExitFrame + 1}.",
            $"Frame {p.Frame.ExitFrame + 1} does not exist in this animation: the exit route ends here, like -1 (Microsoft Agent 6.1 and CharacterRuntime).")
        : null;
    public bool HasSelectedFrameExitLink => SelectedFrameExitLink != null;
    /// <summary>The exit route in words when it is not a jump (default continuation, end, or unsupported value).</summary>
    public string SelectedFrameExitNote => SelectedFrameControls() is { } p ? p.Frame.ExitFrame switch
    {
        >= 0 => p.Frame.ExitFrame == selectedFrame + 1 ? "(same as continuing in order)" : "",
        -2 => "Not set — continues in order",
        -1 => selectedFrame == p.Animation.Frames.Length - 1 ? "Ends the animation" : "Ends the animation here",
        _ => $"Value {p.Frame.ExitFrame}: ends the exit route here, like -1 (Microsoft Agent 6.1 and CharacterRuntime)"
    } : "—";

    FrameLink Link(string text, int target, int count, string tip, string missing)
    {
        bool valid = target >= 0 && target < count;
        return new(text, valid ? tip + " Click to select it." : missing, target,
            new(() => { if (target != selectedFrame) SelectedFrameIndex = target; }, () => valid && !disposed && FrameRows.Length > target));
    }

    /// <summary>Why Test exit route is unavailable, or what it will do.</summary>
    public string ExitTestHint
    {
        get
        {
            if (!SemanticPreview) return "Turn on Preview with branching and press Play first. Test exit route then makes the playing frame leave through its exit route.";
            if (requestPresentation) return "Agent playback is running. Stop it, then play with branching.";
            if (branchTimeline == null) return "Branching preview is unavailable for this animation.";
            if (branchTimeline.IsExiting) return "Exit already requested; playback is following the exit routes.";
            return branchTimeline.State is PlaybackState.Playing or PlaybackState.Paused
                ? "Leave through the exit routes from the frame now playing; the result appears below."
                : "Press Play below the preview first; the exit route is taken from the frame that is playing.";
        }
    }
    bool CanTestExit => CanPreview && SemanticPreview && !requestPresentation && branchTimeline is { IsExiting: false, State: PlaybackState.Playing or PlaybackState.Paused };

    /// <summary>The latest branch or exit transition that the branching preview actually took.</summary>
    public string LastTransitionText { get => lastTransition; private set { if (Set(ref lastTransition, value)) Changed(nameof(HasLastTransition)); } }
    public bool HasLastTransition => lastTransition.Length > 0;

    void RecordTransition(int from, FrameEntry entry)
    {
        string? what = entry.Cause switch
        {
            "branch" => "took a branch",
            "exit" => "followed the exit route",
            "exit-forward-branch" => "exit path took the 100% forward branch",
            _ => null
        };
        if (what != null) LastTransitionText = $"Frame {from + 1} → frame {entry.FrameIndex + 1}: {what}.";
    }

    /// <summary>Refreshes Test exit route and the final feedback when the branching preview changes state.</summary>
    void ObserveBranchState()
    {
        var state = branchTimeline?.State; bool exiting = branchTimeline?.IsExiting == true;
        if (state == lastBranchState && exiting == lastBranchExiting) return;
        if (state == PlaybackState.Ended && branchTimeline != null)
            LastTransitionText = branchTimeline.Termination switch
            {
                BranchTermination.Completed when exiting => $"Exit finished at frame {branchTimeline.FrameIndex + 1}; the animation ended.",
                BranchTermination.TransitionLimit or BranchTermination.TotalLimit => $"Stopped at frame {branchTimeline.FrameIndex + 1}: loop limit reached.",
                _ => lastTransition.Length > 0 ? lastTransition : ""
            };
        if (state is PlaybackState.Stopped or null) LastTransitionText = "";
        lastBranchState = state; lastBranchExiting = exiting;
        ExitCommand?.Refresh(); Changed(nameof(ExitTestHint));
    }

    static readonly string[] BranchLinkNames = [nameof(SelectedFrameNextText), nameof(SelectedFrameBranchLinks), nameof(HasSelectedFrameBranches), nameof(SelectedFrameBranchRemainderText),
        nameof(SelectedFrameExitLink), nameof(HasSelectedFrameExitLink), nameof(SelectedFrameExitNote)];
    void RefreshBranchDiagnostics(string? property)
    {
        if (property is nameof(SelectedFrameRow) or nameof(FrameRows) or nameof(SelectedAnimationIndex) or nameof(LoadedCharacter))
            foreach (string name in BranchLinkNames)
                Changed(name);
        if (property == nameof(SemanticPreview)) { Changed(nameof(SequentialPreview)); LastTransitionText = ""; ObserveBranchState(); Changed(nameof(ExitTestHint)); }
        if (property is nameof(CanPreview)) Changed(nameof(ExitTestHint));
    }
}
