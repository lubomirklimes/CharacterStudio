using CharacterRuntime.Script.Syntax;

namespace CharacterStudio.App;

/// <summary>What a presentation entry of <see cref="ScriptLanguage"/> is.</summary>
public enum ScriptMemberKind { Function, Sub, Constant, Method, Property, Event }

/// <summary>A parameter of a built-in function or member as the editor presents it.</summary>
public sealed record ScriptParameterInfo(string Name, string Type, bool IsOptional = false, string? Default = null)
{
    public override string ToString() => (IsOptional ? "[" : "") + Name + " As " + Type + (Default is null ? "" : " = " + Default) + (IsOptional ? "]" : "");
}

/// <summary>
/// One built-in function, constant, or member of <c>Character</c>, <c>Resource</c> or <c>Err</c>, as the editor presents it (completion
/// and parameter info). <see cref="Section"/> names the CharacterScript.md section the entry is transcribed from. These are presentation
/// data only: the SDK validates every call.
/// </summary>
public sealed record ScriptMemberInfo(string Name, ScriptMemberKind Kind, IReadOnlyList<ScriptParameterInfo> Parameters, string? Type, string Summary, string Section)
{
    /// <summary>A property that a script can assign.</summary>
    public bool IsWritable { get; init; }
    /// <summary>Alternative parameter lists (<c>InStr</c> with and without <c>start</c>).</summary>
    public IReadOnlyList<IReadOnlyList<ScriptParameterInfo>> Overloads { get; init; } = [];

    public IEnumerable<IReadOnlyList<ScriptParameterInfo>> ParameterLists => Overloads.Count > 0 ? Overloads : [Parameters];

    /// <summary>The signature text, e.g. <c>Mid$(s As String, start As Long[, length As Long]) As String</c>.</summary>
    public string Signature(IReadOnlyList<ScriptParameterInfo>? parameters = null)
    {
        parameters ??= Parameters;
        string list = Kind is ScriptMemberKind.Constant or ScriptMemberKind.Property ? "" : "(" + string.Join(", ", parameters) + ")";
        return Name + list + (Type is null ? "" : " As " + Type);
    }
}

/// <summary>
/// Static presentation tables of CharacterScript 1.0 transcribed from the specification (CharacterScript.md); the SDK does not publish its
/// built-in and member tables. Keywords come from the SDK (<see cref="ScriptTokenKind"/>, <see cref="Keywords"/>).
/// </summary>
public static class ScriptLanguage
{
    static ScriptParameterInfo P(string name, string type) => new(name, type);
    static ScriptParameterInfo Opt(string name, string type, string? value = null) => new(name, type, true, value);
    static ScriptMemberInfo F(string name, string? type, string summary, string section, params ScriptParameterInfo[] parameters) =>
        new(name, ScriptMemberKind.Function, parameters, type, summary, section);

    /// <summary>Every reserved word (§4.3) in canonical spelling, from the SDK token kinds.</summary>
    public static IReadOnlyList<string> AllKeywords { get; } =
        [.. Enum.GetValues<ScriptTokenKind>().Where(k => k >= ScriptTokenKind.And).Select(Keywords.Spelling)];

    // §4.3: reserved words without a meaning in version 1 (not offered by completion).
    static readonly HashSet<string> unsupported = new(StringComparer.OrdinalIgnoreCase)
    { "Declare", "Each", "GoSub", "Like", "Local", "Me", "New", "Object", "ParamArray", "Property", "Shared", "Stop", "Variant", "Global", "In" };

    /// <summary>The reserved words that have a meaning in version 1 (§4.3) — the ones completion offers.</summary>
    public static IReadOnlyList<string> CompletionKeywords { get; } = [.. AllKeywords.Where(k => !unsupported.Contains(k))];

    /// <summary>The built-in scalar and object type names (§6.1): the scalar types are keywords, <c>Character</c> and <c>Resource</c> are
    /// predeclared names.</summary>
    public static IReadOnlyList<string> TypeNames { get; } = ["Boolean", "Byte", "Integer", "Long", "Single", "Double", "String", "Character", "Resource"];

    /// <summary>Built-in functions, subs and constants (§11; object functions §8.1, §10.2, §10.3; <c>Err</c> §12.2).</summary>
    public static IReadOnlyList<ScriptMemberInfo> Builtins { get; } =
    [
        // §11.1 Strings
        F("Len", "Long", "Number of Unicode scalar values of s.", "§11.1", P("s", "String")),
        F("Left$", "String", "The first n scalar values of s.", "§11.1", P("s", "String"), P("n", "Long")),
        F("Right$", "String", "The last n scalar values of s.", "§11.1", P("s", "String"), P("n", "Long")),
        F("Mid$", "String", "The part of s from start (1-based), length values or the rest.", "§11.1", P("s", "String"), P("start", "Long"), Opt("length", "Long")),
        F("InStr", "Long", "The first position ≥ start where find occurs in s, or 0 (binary comparison).", "§11.1", Opt("start", "Long", "1"), P("s", "String"), P("find", "String"))
            with { Overloads = [[P("s", "String"), P("find", "String")], [P("start", "Long"), P("s", "String"), P("find", "String")]] },
        F("InStrRev", "Long", "The last position where find occurs in s at or before start, or 0.", "§11.1", P("s", "String"), P("find", "String"), Opt("start", "Long", "-1")),
        F("UCase$", "String", "Unicode simple uppercase mapping.", "§11.1", P("s", "String")),
        F("LCase$", "String", "Unicode simple lowercase mapping.", "§11.1", P("s", "String")),
        F("Trim$", "String", "Removes leading and trailing U+0020 spaces.", "§11.1", P("s", "String")),
        F("LTrim$", "String", "Removes leading U+0020 spaces.", "§11.1", P("s", "String")),
        F("RTrim$", "String", "Removes trailing U+0020 spaces.", "§11.1", P("s", "String")),
        F("Space$", "String", "n spaces.", "§11.1", P("n", "Long")),
        F("String$", "String", "n copies of c (a String's first scalar, or a code point).", "§11.1", P("n", "Long"), P("c", "String")),
        F("Replace", "String", "Mid$(s, start) with the first count occurrences of find replaced by repl.", "§11.1",
            P("s", "String"), P("find", "String"), P("repl", "String"), Opt("start", "Long", "1"), Opt("count", "Long", "-1")),
        F("Asc", "Long", "The code point of the first scalar value of s.", "§11.1", P("s", "String")),
        F("Chr$", "String", "The scalar value with code point n.", "§11.1", P("n", "Long")),
        // §11.2 Conversion and parsing
        F("CByte", "Byte", "Converts to Byte (banker's rounding; error 6 out of range).", "§11.2", P("x", "Any")),
        F("CInt", "Integer", "Converts to Integer (banker's rounding; error 6 out of range).", "§11.2", P("x", "Any")),
        F("CLng", "Long", "Converts to Long (banker's rounding; error 6 out of range).", "§11.2", P("x", "Any")),
        F("CSng", "Single", "Converts to Single.", "§11.2", P("x", "Any")),
        F("CDbl", "Double", "Converts to Double.", "§11.2", P("x", "Any")),
        F("CBool", "Boolean", "Converts to Boolean.", "§11.2", P("x", "Any")),
        F("CStr", "String", "Converts to String (locale-independent, §11.3).", "§11.2", P("x", "Any")),
        F("Str$", "String", "CStr(x) with a leading space for x ≥ 0.", "§11.2", P("x", "Numeric")),
        F("Val", "Double", "The number at the start of s (spaces removed); 0 when there is none.", "§11.2", P("s", "String")),
        F("Hex$", "String", "Uppercase hexadecimal of CLng(n) (32-bit two's complement).", "§11.2", P("n", "Long")),
        F("Oct$", "String", "Octal of CLng(n) (32-bit two's complement).", "§11.2", P("n", "Long")),
        // §11.4 Mathematics
        F("Abs", "Numeric", "Absolute value (same type).", "§11.4", P("x", "Numeric")),
        F("Sgn", "Integer", "−1, 0 or 1.", "§11.4", P("x", "Numeric")),
        F("Int", "Numeric", "Rounds toward −∞.", "§11.4", P("x", "Numeric")),
        F("Fix", "Numeric", "Rounds toward 0.", "§11.4", P("x", "Numeric")),
        F("Round", "Numeric", "Rounds half to even to digits (0 … 15) decimal places.", "§11.4", P("x", "Numeric"), Opt("digits", "Long", "0")),
        F("Sqr", "Double", "Square root; x < 0 is error 5.", "§11.4", P("x", "Double")),
        F("Sin", "Double", "Sine (radians, |x| ≤ 500,000).", "§11.4", P("x", "Double")),
        F("Cos", "Double", "Cosine (radians, |x| ≤ 500,000).", "§11.4", P("x", "Double")),
        F("Tan", "Double", "Tangent (radians, |x| ≤ 500,000).", "§11.4", P("x", "Double")),
        F("Atn", "Double", "Arctangent in (−π/2, π/2).", "§11.4", P("x", "Double")),
        F("Log", "Double", "Natural logarithm; x ≤ 0 is error 5.", "§11.4", P("x", "Double")),
        F("Exp", "Double", "e to the power x.", "§11.4", P("x", "Double")),
        // §11.5 Random numbers
        F("Rnd", "Single", "The next random Single in [0, 1) of the instance generator.", "§11.5"),
        new("Randomize", ScriptMemberKind.Sub, [Opt("seed", "Long")], null, "Reseeds the generator with seed, or with the instance seed.", "§11.5"),
        // §11.6 Arrays, objects and constants
        F("LBound", "Long", "The lower bound of dimension d (default 1).", "§11.6, §5.2", P("a", "Array"), Opt("d", "Long", "1")),
        F("UBound", "Long", "The upper bound of dimension d (default 1).", "§11.6, §5.2", P("a", "Array"), Opt("d", "Long", "1")),
        F("LoadCharacter", "Character", "Loads the character id through the host's resolver (script-owned). The id must be a constant.", "§8.1", P("id", "String")),
        F("HostCharacter", "Character", "The agent the host bound under name (host-bound). The name must be a constant.", "§8.1", P("name", "String")),
        F("HostObject", "Object", "The host object bound under name; declare the variable with its interface type.", "§10.2", P("name", "String")),
        F("LoadResource", "Resource", "The resource id of the pack or the host's resource provider.", "§10.3", P("id", "String")),
        F("LoadResString", "String", "The text of a text/plain or text/markdown resource.", "§10.3", P("id", "String")),
        new("Pi", ScriptMemberKind.Constant, [], "Double", "3.141592653589793 (read-only).", "§11.4"),
        new("vbCrLf", ScriptMemberKind.Constant, [], "String", "CR LF.", "§11.6"),
        new("vbLf", ScriptMemberKind.Constant, [], "String", "LF.", "§11.6"),
        new("vbTab", ScriptMemberKind.Constant, [], "String", "TAB.", "§11.6"),
        new("Err", ScriptMemberKind.Constant, [], "Err", "The error object: Number, Description, Source, Raise, Clear.", "§12.2"),
    ];

    /// <summary>The <c>$</c>-form names that may also be written without <c>$</c> (§4.2); <c>String$</c> only with <c>$</c>.</summary>
    public static ScriptMemberInfo? Builtin(string name)
    {
        string bare = name.EndsWith('$') ? name[..^1] : name;
        foreach (var b in Builtins)
        {
            string candidate = b.Name.EndsWith('$') ? b.Name[..^1] : b.Name;
            if (!candidate.Equals(bare, StringComparison.OrdinalIgnoreCase)) continue;
            if (b.Name == "String$" && !name.EndsWith('$')) continue;
            if (!b.Name.EndsWith('$') && name.EndsWith('$')) continue;
            return b;
        }
        return null;
    }

    /// <summary>The members of <c>Character</c> (§8.3) in table order: request methods, control methods, properties, events.</summary>
    public static IReadOnlyList<ScriptMemberInfo> CharacterMembers { get; } =
    [
        // §8.3 Request methods
        M("Show", "Shows the character (request; completes when terminal).", Opt("Fast", "Boolean", "False")),
        M("Hide", "Hides the character.", Opt("Fast", "Boolean", "False")),
        M("Play", "Plays an animation; a looping animation never ends by itself.", P("Animation", "String"), Opt("Interrupt", "Boolean", "False")),
        M("PlayState", "Plays a state; completes when the request starts.", P("State", "String"), Opt("Interrupt", "Boolean", "False")),
        M("Speak", "Speaks text (optional recorded audio resource).", P("Text", "String"), Opt("Audio", "Resource"), Opt("Balloon", "Boolean"), Opt("Interrupt", "Boolean", "False")),
        M("Think", "Shows a thought balloon.", P("Text", "String"), Opt("Interrupt", "Boolean", "False")),
        M("MoveTo", "Moves the character (Speed omitted: the agent option).", P("X", "Double"), P("Y", "Double"), Opt("Speed", "Double")),
        M("GestureAt", "Gestures at a point.", P("X", "Double"), P("Y", "Double")),
        M("Wait", "Occupies the character's queue for 0 … 600,000 ms (timed wait R1).", P("Milliseconds", "Long")),
        // §8.3 Control methods
        M("Stop", "StopAll with the default mask (all kinds except Show and Hide); does not block."),
        M("StopAll", "StopAll(All); does not block."),
        M("DismissBalloon", "Dismisses the balloon; does not block."),
        // §8.3 Properties
        Prop("Name", "String", false, "The LoadCharacter id or the host binding name."),
        Prop("Left", "Double", true, "Left position (top-left)."),
        Prop("Top", "Double", true, "Top position (top-left)."),
        Prop("Width", "Double", false, "Frame width × Scale."),
        Prop("Height", "Double", false, "Frame height × Scale."),
        Prop("Scale", "Double", true, "Scale (> 0)."),
        Prop("Visible", "Boolean", false, "The visibility is Showing or Visible."),
        Prop("IdleEnabled", "Boolean", true, "Idle animations enabled."),
        Prop("SoundEffectsEnabled", "Boolean", true, "Sound effects enabled."),
        Prop("SpeechEnabled", "Boolean", true, "Speech enabled (effective value)."),
        Prop("BalloonEnabled", "Boolean", true, "Balloon enabled for the session."),
        // §8.3 Events (Dim WithEvents x As Character)
        new("Click", ScriptMemberKind.Event, [], null, "The host reports a click or tap on the character.", "§8.3"),
        new("DoubleClick", ScriptMemberKind.Event, [], null, "The host reports a double click or double tap.", "§8.3"),
    ];

    /// <summary>The read-only properties of <c>Resource</c> (§10.3).</summary>
    public static IReadOnlyList<ScriptMemberInfo> ResourceMembers { get; } =
    [
        new("Name", ScriptMemberKind.Property, [], "String", "The resource id.", "§10.3"),
        new("MediaType", ScriptMemberKind.Property, [], "String", "The media type of the resource.", "§10.3"),
    ];

    /// <summary>The members of the error object <c>Err</c> (§12.2).</summary>
    public static IReadOnlyList<ScriptMemberInfo> ErrMembers { get; } =
    [
        new("Number", ScriptMemberKind.Property, [], "Long", "The number of the last error; 0 when none.", "§12.2"),
        new("Description", ScriptMemberKind.Property, [], "String", "A description of the last error.", "§12.2"),
        new("Source", ScriptMemberKind.Property, [], "String", "The object the last error concerns.", "§12.2"),
        new("Raise", ScriptMemberKind.Method, [P("number", "Long"), Opt("source", "String", "\"\""), Opt("description", "String", "\"\"")], null,
            "Raises an error (number 1 … 65,535); positional arguments only.", "§12.2"),
        new("Clear", ScriptMemberKind.Method, [], null, "Resets Err.", "§12.2"),
    ];

    /// <summary>Character members whose first String argument is an animation name (§8.3 <c>Play</c>).</summary>
    public static bool TakesAnimationName(string member) => member.Equals("Play", StringComparison.OrdinalIgnoreCase);
    /// <summary>Character members whose first String argument is a state name (§8.3 <c>PlayState</c>).</summary>
    public static bool TakesStateName(string member) => member.Equals("PlayState", StringComparison.OrdinalIgnoreCase);

    public static ScriptMemberInfo? CharacterMember(string name) => CharacterMembers.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    static ScriptMemberInfo M(string name, string summary, params ScriptParameterInfo[] parameters) =>
        new(name, ScriptMemberKind.Method, parameters, null, summary, "§8.3");
    static ScriptMemberInfo Prop(string name, string type, bool writable, string summary) =>
        new(name, ScriptMemberKind.Property, [], type, (writable ? "Read/write. " : "Read-only. ") + summary, "§8.3") { IsWritable = writable };
}
