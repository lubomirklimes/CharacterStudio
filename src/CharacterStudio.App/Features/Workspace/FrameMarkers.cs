using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App;

/// <summary>Compact timeline indicators for one frame. Each value is the indicator's tooltip, or null when the frame
/// only carries the default (no mouth records, no sound, no weighted branch, an exit route that just continues to the next frame).</summary>
public sealed record FrameMarkers(string? Mouth, string? Sound, string? Branch, string? Exit, bool ExitUnsupported = false)
{
    public static readonly FrameMarkers None = new(null, null, null, null);
    public bool HasMouth => Mouth != null;
    public bool HasSound => Sound != null;
    public bool HasBranch => Branch != null;
    public bool HasExit => Exit != null;
    public bool Any => HasMouth || HasSound || HasBranch || HasExit;
    /// <summary>All indicators in one line, for automation and the frame tooltip.</summary>
    public string Summary => string.Join(" · ", new[] { Mouth, Sound, Branch, Exit }.Where(s => s != null));

    public static FrameMarkers From(Frame frame, int index, int frameCount)
    {
        string? mouth = null;
        if (frame.MouthOverlayBytes.Length > 0)
        {
            try
            {
                var records = MouthOverlayRecords.Read(frame.MouthOverlayBytes);
                if (records.Count > 0)
                {
                    var names = records.Select(r => Enum.IsDefined(typeof(MouthShape), (int)r.Type) ? ((MouthShape)r.Type).ToString() : $"type {r.Type}").Distinct();
                    mouth = $"Mouth overlays: {string.Join(", ", names)}"
                        + (frame.Layers.Length == 1 ? "" : $" (lip-sync preview needs one image layer; this frame has {frame.Layers.Length})");
                }
            }
            catch (AcsFormatException) { mouth = "Mouth overlays: unreadable data"; }
        }
        string? sound = frame.Sound >= 0 ? $"Sound {frame.Sound + 1} starts on this frame" : null;
        var branches = frame.Branches.Where(b => b >> 16 > 0).ToArray();
        string? branch = branches.Length == 0 ? null
            : "Branches: " + string.Join(", ", branches.Select(b => $"{b >> 16}% → frame {(b & 0xFFFF) + 1}"))
              + $"; {Math.Max(0, 100 - branches.Sum(b => (long)(b >> 16)))}% continues";
        bool last = index == frameCount - 1;
        bool unsupported = frame.ExitFrame < -2;
        string? exit = frame.ExitFrame switch
        {
            // An exit route to the next frame behaves like the default continuation, so it is not marked.
            >= 0 when frame.ExitFrame != index + 1 => $"Exit route → frame {frame.ExitFrame + 1} when the animation is interrupted or asked to exit",
            -1 when !last => "Exit route: the animation ends here when it is asked to exit",
            < -2 => $"Exit route: unsupported value {frame.ExitFrame}",
            _ => null,
        };
        return new(mouth, sound, branch, exit, unsupported);
    }
}

/// <summary>Editor sections that Playback links open directly.</summary>
public enum EditorSection { Transitions, Branches, MouthOverlays, AnimationReturn }
