using CharacterRuntime.Acs;

namespace CharacterStudio.Core;

/// <summary>
/// The ACS 2.1 header conventions observed in every examined corpus file, and the defaults CharacterStudio writes for characters it
/// authors from scratch (research F-06, F-07, G-01, R1-2; docs/research/AcsUnknownFields.md U-01, U-02).
/// </summary>
/// <remarks>
/// Evidence: the header word after Style is 2 in 815/815 examined ACS 2.1 files, and every one of them sets exactly one bit of each Style
/// pair 0x10/0x20 (voice none/TTS) and 0x100/0x200 (balloon none/balloon). These are corpus-backed authoring defaults, not proof that
/// other values are rejected by Microsoft Agent: Double Agent ignores both fields, and the original runtime has not been executed.
/// Existing imported characters and existing editable projects keep their values; nothing is migrated.
/// </remarks>
public static class HeaderConventions
{
    /// <summary>Style bit meaning "no text-to-speech voice" (the other member of the voice pair is 0x20, TTS; names hypothesised).</summary>
    public const uint VoiceNone = CharacterStyle.VoiceNone;
    /// <summary>Style bit for a text-to-speech voice; requires the TTS block.</summary>
    public const uint VoiceTts = CharacterStyle.VoiceTts;
    /// <summary>Style bit meaning "no word balloon" (the other member of the balloon pair is 0x200; names hypothesised).</summary>
    public const uint BalloonNone = CharacterStyle.BalloonNone;
    /// <summary>Style bit for a word balloon; requires the balloon block.</summary>
    public const uint BalloonOn = CharacterStyle.BalloonOn;
    /// <summary>Style of a newly authored character without TTS and balloon configuration: voice none and balloon none.</summary>
    public const uint AuthoredStyle = VoiceNone | BalloonNone;
    /// <summary>The header word after Style written by every examined compiler, and by CharacterStudio for new characters.</summary>
    public const uint ObservedHeaderWord = 2;

    /// <summary>True when exactly one bit of the voice pair and exactly one bit of the balloon pair is set.</summary>
    public static bool HasOneBitOfEachStylePair(uint style) => OneOf(style, VoiceNone, VoiceTts) && OneOf(style, BalloonNone, BalloonOn);

    /// <summary>The ways <paramref name="style"/> and <paramref name="headerWord"/> differ from the observed conventions (empty when they match).</summary>
    public static IReadOnlyList<string> Deviations(uint style, uint headerWord)
    {
        var list = new List<string>();
        if (headerWord != ObservedHeaderWord) list.Add($"the header word after Style is {headerWord} (2 in every examined character)");
        if (!OneOf(style, VoiceNone, VoiceTts)) list.Add($"Style 0x{style:X8} sets {Count(style, VoiceNone, VoiceTts)} bits of the voice pair 0x10/0x20 (exactly one in every examined character)");
        if (!OneOf(style, BalloonNone, BalloonOn)) list.Add($"Style 0x{style:X8} sets {Count(style, BalloonNone, BalloonOn)} bits of the balloon pair 0x100/0x200 (exactly one in every examined character)");
        return list;
    }

    /// <summary>Why Microsoft Agent 6.1 refuses <paramref name="style"/> (Load fails with 0x80070570, phase 7C N10 / 7D N13, F5): no bit or
    /// both bits of the balloon pair 0x100/0x200, or both bits of the voice pair 0x10/0x20. Neither voice bit is accepted natively. Block
    /// agreement (TTS block iff 0x20, balloon block iff 0x200) is checked separately with the blocks. Empty when the bits are valid.</summary>
    public static IReadOnlyList<string> NativeStyleProblems(uint style)
    {
        var list = new List<string>();
        int balloon = Count(style, BalloonNone, BalloonOn);
        if (balloon == 0) list.Add($"Style 0x{style:X8} sets neither balloon bit (0x100 balloon off, 0x200 balloon on)");
        else if (balloon == 2) list.Add($"Style 0x{style:X8} sets both balloon bits 0x100 and 0x200");
        if (Count(style, VoiceNone, VoiceTts) == 2) list.Add($"Style 0x{style:X8} sets both voice bits 0x10 and 0x20");
        return list;
    }

    /// <summary>The documented Style repair (phase 7B §4, 7D F5: "balloon off + TTS off"): adds <see cref="BalloonNone"/> when no balloon
    /// bit is set and <see cref="VoiceNone"/> when no voice bit is set; every other bit is kept. Style 0 becomes 0x110. Returns
    /// <paramref name="style"/> unchanged when no balloon bit is missing (the repair only applies to a Style without a balloon bit).</summary>
    public static uint RepairStyle(uint style)
    {
        if (Count(style, BalloonNone, BalloonOn) != 0) return style;
        uint repaired = style | BalloonNone;
        if (Count(style, VoiceNone, VoiceTts) == 0) repaired |= VoiceNone;
        return repaired;
    }

    static bool OneOf(uint style, uint a, uint b) => Count(style, a, b) == 1;
    static int Count(uint style, uint a, uint b) => ((style & a) != 0 ? 1 : 0) + ((style & b) != 0 ? 1 : 0);
}
