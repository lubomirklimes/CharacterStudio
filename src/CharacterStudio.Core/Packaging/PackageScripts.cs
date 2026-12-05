using System.Text;
using CharacterRuntime.Script;
using CharacterRuntime.ScriptPack;

namespace CharacterStudio.Core.Packaging;

/// <summary>What the CharacterScript SDK reports about a script text for the manifest (CP §5.4): its <c>Public Sub</c> entries and host
/// requirements, or null when the text does not parse.</summary>
public sealed record PackageScriptDeclarations(IReadOnlyList<string> Entries, IReadOnlyList<string> HostCharacters, IReadOnlyList<PackageHostObject> HostObjects,
    IReadOnlyList<string> CharacterIds, IReadOnlyList<string> ResourceIds, string? Version);

/// <summary>Script helpers of the package authoring model: text encoding and the SDK's script facts (CharacterScript.md §10.1
/// <c>parse</c> and <c>inspect</c>). No parsing of its own.</summary>
public static class PackageScripts
{
    static readonly UTF8Encoding Utf8 = new(false), Utf8Bom = new(true);

    /// <summary>The CharacterScript level the SDK runs, as written to <c>requires.characterScript</c> (CP §5.2).</summary>
    public static string SupportedVersionText => PackScripts.SupportedVersion.ToString();

    /// <summary>A minimal new script with a <c>Main</c> entry.</summary>
    public const string Template = "Version 1.0\r\n\r\nPublic Sub Main()\r\nEnd Sub\r\n";

    /// <summary>UTF-8 text without a byte-order mark (invalid UTF-8 decodes with replacement characters; the SDK parse reports it).</summary>
    public static string DecodeText(ReadOnlySpan<byte> bytes) => Utf8.GetString(HasBom(bytes) ? bytes[3..] : bytes);

    public static bool HasBom(ReadOnlySpan<byte> bytes) => bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]);

    /// <summary>The bytes for edited text; a byte-order mark is kept when the previous bytes had one.</summary>
    public static byte[] EncodeText(string text, bool byteOrderMark = false)
    {
        if (text.Length > 0 && text[0] == '﻿') text = text[1..];
        return byteOrderMark ? [.. Utf8Bom.GetPreamble(), .. Utf8.GetBytes(text)] : Utf8.GetBytes(text);
    }

    /// <summary>The script's declarations according to the SDK (<c>CharacterScript.Parse</c> + <c>Inspect</c>), or null when it has syntax
    /// errors.</summary>
    public static PackageScriptDeclarations? Declarations(ReadOnlySpan<byte> bytes)
    {
        var parsed = CharacterScript.Parse(bytes);
        if (parsed.Tree is not { } tree || tree.HasErrors) return null;
        var facts = CharacterScript.Inspect(tree);
        return new PackageScriptDeclarations(
            [.. facts.Entries.Select(e => e.Name)],
            [.. facts.HostCharacters],
            [.. facts.HostObjects.Select(h => new PackageHostObject(h.Name, h.Interface))],
            [.. facts.CharacterIds],
            [.. facts.ResourceIds.Concat(facts.ResStringIds).Distinct(StringComparer.Ordinal)],
            facts.VersionMajor is int major && facts.VersionMinor is int minor ? $"{major}.{minor}" : null);
    }

    /// <summary>The script as the builder writes it: with <see cref="PackageScript.DeriveDeclarations"/> the entries and host requirements
    /// come from the SDK facts of its text (unchanged when the text does not parse, so validation reports the syntax errors).</summary>
    public static PackageScript Resolve(PackageScript script)
    {
        if (!script.DeriveDeclarations || Declarations(script.Bytes.Span) is not { } d) return script;
        return script with { Entries = d.Entries, HostCharacters = d.HostCharacters, HostObjects = d.HostObjects };
    }

    /// <summary>True when the stored declarations are exactly what deriving them from the text writes (same spelling and order), so
    /// keeping them derived never rewrites an opened manifest.</summary>
    public static bool DeclarationsMatch(PackageScript script, PackageScriptDeclarations d)
        => script.Entries.SequenceEqual(d.Entries, StringComparer.Ordinal)
        && script.HostCharacters.SequenceEqual(d.HostCharacters, StringComparer.Ordinal)
        && script.HostObjects.SequenceEqual(d.HostObjects);

    /// <summary>Scripts that reference a package character id with <c>LoadCharacter</c> (before removing or renaming a character).</summary>
    public static IReadOnlyList<PackageScript> ReferencingCharacter(PackageContent content, string characterId)
        => [.. content.Scripts.Where(s => Declarations(s.Bytes.Span) is { } d && d.CharacterIds.Contains(characterId, StringComparer.Ordinal))];

    /// <summary>Scripts that reference a resource id with <c>LoadResource</c> or <c>LoadResString</c>.</summary>
    public static IReadOnlyList<PackageScript> ReferencingResource(PackageContent content, string resourceId)
        => [.. content.Scripts.Where(s => Declarations(s.Bytes.Span) is { } d && d.ResourceIds.Contains(resourceId, StringComparer.Ordinal))];
}
