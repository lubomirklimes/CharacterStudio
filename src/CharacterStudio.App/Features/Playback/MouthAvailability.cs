using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App;

/// <summary>One lip-sync pose button: whether the previewed frame can show it, why not, and whether it is shown now.</summary>
public sealed record MouthPoseOption(MouthShape Shape, bool Available, string Reason, bool Active)
{
    public string ToolTip => Available ? $"Show the {Shape} mouth on the frame in the preview." : Reason;
}

/// <summary>Mirrors the bounded mouth-preview contract of AcsDocument/ProjectDocument.DecodeMouthFrame without throwing:
/// at least one image layer (drawn in native order), at most seven records, one record for the shape, and zero reserved flags.
/// Returns null for shapes that can be shown, otherwise a reason that tells the user what to change.</summary>
public static class MouthAvailability
{
    public static IReadOnlyDictionary<MouthShape, string?> Reasons(Character? character, int animation, int frame)
    {
        var shapes = Enum.GetValues<MouthShape>();
        Dictionary<MouthShape, string?> All(string reason) => shapes.ToDictionary(s => s, _ => (string?)reason);
        if (character == null) return All("Open a character to preview mouth shapes.");
        var anim = character.Animations.ElementAtOrDefault(animation);
        var f = anim?.Frames.ElementAtOrDefault(frame);
        if (anim == null || f == null) return All("Select an animation frame to preview mouth shapes.");
        string where = $"Frame {frame + 1} of {anim.Name}";
        if (f.Layers.Length == 0)
            return All($"{where} has no image layer. Mouth preview needs a frame with at least one layer: pick a frame such as RestPose in the timeline or Agent playback.");
        IReadOnlyList<MouthOverlayRecord> records;
        try { records = MouthOverlayRecords.Read(f.MouthOverlayBytes); }
        catch (AcsFormatException) { return All($"{where} has unreadable mouth data."); }
        if (records.Count == 0) return All($"{where} has no mouth records. Choose a speaking or rest frame, or add overlays in Frame Editor › Mouth overlays.");
        if (records.Count > MouthEligibility.MaxRecords) return All($"{where} has more than seven mouth records; remove extra records in Frame Editor › Mouth overlays.");
        // The one mouth rule (MouthEligibility.Check), explained per shape in user terms (DI-MOUTH-ERRORS).
        return shapes.ToDictionary(s => s, s =>
        {
            var check = MouthEligibility.Check(records, s, f.Layers.Length);
            if (check.Matches == 0) return $"{where} has no {s} mouth record. Add one in Frame Editor › Mouth overlays, or choose a frame that defines it.";
            if (check.Matches > 1) return $"{where} has {check.Matches} {s} records; keep exactly one in Frame Editor › Mouth overlays.";
            if (!check.CanDraw) return $"The {s} record sets reserved flags that no known character uses; it is preserved but cannot be shown.";
            return (string?)null;
        });
    }

    /// <summary>Whether any of the seven shapes can be shown on the frame.</summary>
    public static bool CanShowAny(Character? character, int animation, int frame) => Reasons(character, animation, frame).Values.Any(r => r == null);

    /// <summary>One concise line for the Lip-sync preview: why the frame cannot show mouth poses, or null when it can.</summary>
    public static string? FrameReason(Character? character, int animation, int frame)
    {
        if (character == null) return "Open a character to preview mouth poses.";
        var anim = character.Animations.ElementAtOrDefault(animation);
        var f = anim?.Frames.ElementAtOrDefault(frame);
        if (anim == null || f == null) return "Select an animation frame to preview mouth poses.";
        string where = $"Frame {frame + 1}";
        if (f.Layers.Length == 0) return $"{where} has no image layer; mouth poses need a frame with at least one.";
        IReadOnlyList<MouthOverlayRecord> records;
        try { records = MouthOverlayRecords.Read(f.MouthOverlayBytes); }
        catch (AcsFormatException) { return $"{where} has unreadable mouth data."; }
        if (records.Count == 0) return $"{where} has no mouth overlays.";
        if (records.Count > MouthEligibility.MaxRecords) return $"{where} has more than seven mouth overlays.";
        return Reasons(character, animation, frame).Values.Any(r => r == null) ? null : $"{where}'s mouth overlays use features the preview cannot show.";
    }

    /// <summary>The frame of the animation nearest to <paramref name="from"/> (ties go to the earlier frame) that can show a mouth pose, or -1.</summary>
    public static int NearestFrame(Character? character, int animation, int from)
    {
        var anim = character?.Animations.ElementAtOrDefault(animation);
        if (anim == null) return -1;
        from = Math.Clamp(from, 0, Math.Max(0, anim.Frames.Length - 1));
        for (int distance = 0; distance < anim.Frames.Length; distance++)
        {
            if (from - distance >= 0 && CanShowAny(character, animation, from - distance)) return from - distance;
            if (distance > 0 && from + distance < anim.Frames.Length && CanShowAny(character, animation, from + distance)) return from + distance;
        }
        return -1;
    }
}
