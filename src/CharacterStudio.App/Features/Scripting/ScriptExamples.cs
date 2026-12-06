using System.IO;
using System.Reflection;

namespace CharacterStudio.App;

/// <summary>A script the Script editor offers under New ▾: the empty script or an embedded example.</summary>
public sealed record ScriptExample(string Title, string FileName, string Text)
{
    public override string ToString() => Title;
}

/// <summary>
/// The empty script of New Script and the bundled examples: unchanged copies of CharacterRuntime.Conformance <c>examples/script</c> (MIT;
/// the authoritative CharacterScript examples) that run with character bindings alone. Each example names the character ids it loads; bind
/// them in the Bindings panel.
/// </summary>
public static class ScriptExamples
{
    /// <summary>New ▾ › Empty script (Ctrl+N): only the required version declaration and an empty <c>Main</c> entry, so the script is
    /// valid and runnable at once; no character and no example code.</summary>
    public static ScriptExample Template { get; } = new("Empty script", "Untitled.charscript",
        "Version 1.0\r\n\r\nPublic Sub Main()\r\n\r\nEnd Sub\r\n");

    static IReadOnlyList<ScriptExample>? bundled;
    /// <summary>The embedded examples in file-name order.</summary>
    public static IReadOnlyList<ScriptExample> Bundled => bundled ??= Load();

    static List<ScriptExample> Load()
    {
        const string prefix = "CharacterStudio.App.Examples.";
        var assembly = typeof(ScriptExamples).Assembly;
        var list = new List<ScriptExample>();
        foreach (string name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            string file = name[prefix.Length..];
            list.Add(new(TitleOf(file), file, reader.ReadToEnd()));
        }
        return list;
    }

    /// <summary>"08-parallel.charscript" → "08 Parallel".</summary>
    static string TitleOf(string file)
    {
        string stem = Path.GetFileNameWithoutExtension(file);
        int dash = stem.IndexOf('-');
        string words = (dash > 0 ? stem[(dash + 1)..] : stem).Replace('-', ' ');
        return (dash > 0 ? stem[..dash] + " " : "") + char.ToUpperInvariant(words[0]) + words[1..];
    }
}
