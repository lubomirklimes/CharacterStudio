using System.Text.RegularExpressions;
using CharacterRuntime.Acs;

namespace CharacterStudio.Imaging;

/// <summary>A suggested state mapping with the rule that produced it.</summary>
public sealed record StateSuggestion(string State, string Animation, string Reason);

/// <summary>Suggests standard Microsoft Agent states from animation names. Only clear name matches are suggested;
/// SHOWING and HIDING are never suggested automatically, and unrelated animations are left unmapped.</summary>
public static class StateSuggestions
{
    static readonly (Regex Pattern, string State, string Reason)[] Rules =
    [
        (new(@"^(breathe|breathing)?idle|^idle|breathe", RegexOptions.IgnoreCase), "IDLINGLEVEL1", "idle/breathing animation"),
        (new(@"^walkright|^moveright|^runright", RegexOptions.IgnoreCase), "MOVINGRIGHT", "moves right"),
        (new(@"^walkleft|^moveleft|^runleft", RegexOptions.IgnoreCase), "MOVINGLEFT", "moves left"),
        (new(@"^(walk|move)up", RegexOptions.IgnoreCase), "MOVINGUP", "moves up"),
        (new(@"^(walk|move)down", RegexOptions.IgnoreCase), "MOVINGDOWN", "moves down"),
        (new(@"^(point|gesture)left", RegexOptions.IgnoreCase), "GESTURINGLEFT", "gestures left"),
        (new(@"^(point|gesture)right", RegexOptions.IgnoreCase), "GESTURINGRIGHT", "gestures right"),
        (new(@"^(point|gesture)up", RegexOptions.IgnoreCase), "GESTURINGUP", "gestures up"),
        (new(@"^(point|gesture)down", RegexOptions.IgnoreCase), "GESTURINGDOWN", "gestures down"),
        (new(@"^(attentive|listen)", RegexOptions.IgnoreCase), "LISTENING", "attentive/listening"),
        (new(@"^(speak|talk)", RegexOptions.IgnoreCase), "SPEAKING", "speaking"),
        (new(@"^(hear|hearing)", RegexOptions.IgnoreCase), "HEARING", "hearing"),
    ];

    /// <summary>Suggestions for <paramref name="animations"/>, in rule order then name order. Animations already mapped to the
    /// state in <paramref name="existing"/> are not suggested again.</summary>
    public static IReadOnlyList<StateSuggestion> Suggest(IEnumerable<string> animations, IReadOnlyDictionary<string, IReadOnlyList<string>>? existing = null)
    {
        var names = animations.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray(); var result = new List<StateSuggestion>();
        foreach (var (pattern, state, reason) in Rules)
            foreach (string name in names)
            {
                if (!pattern.IsMatch(name)) continue;
                if (existing != null && existing.TryGetValue(state, out var mapped) && mapped.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase))) continue;
                if (result.Any(s => s.Animation.Equals(name, StringComparison.OrdinalIgnoreCase))) continue;
                result.Add(new(state, name, $"Name suggests {reason}"));
            }
        return result;
    }
}
