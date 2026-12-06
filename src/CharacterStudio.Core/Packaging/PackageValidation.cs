using System.Text.RegularExpressions;
using CharacterRuntime.Pack;
using CharacterRuntime.ScriptPack;

namespace CharacterStudio.Core.Packaging;

/// <summary>Which check reported a diagnostic: CharacterStudio's authoring checks (before anything is built) or a validation level of the
/// SDK (CP §12.1; script diagnostics come through the SDK's script checker and carry a source position).</summary>
public enum PackageDiagnosticSource { Authoring, Structure, Content, Deep }

/// <summary>One diagnostic of a package, mapped to the item it concerns where the SDK's path or JSON pointer names one.</summary>
public sealed record PackageDiagnostic(PackageDiagnosticSource Source, PackSeverity Severity, string Code, string Message, string Location,
    Guid? Item = null, string? ItemKind = null, string? ItemId = null, int Line = 0, int Column = 0, string? Detail = null)
{
    public bool IsError => Severity == PackSeverity.Error;
    /// <summary>A script diagnostic with a source position (CharacterScript code in <see cref="Detail"/>).</summary>
    public bool HasSourcePosition => Line > 0;
}

/// <summary>The result of one validation run: the SDK result (null when only the authoring checks ran) and every diagnostic.</summary>
public sealed record PackageValidation(PackValidationLevel Level, PackValidationResult? Result, IReadOnlyList<PackageDiagnostic> Diagnostics, int TotalDiagnostics,
    string? Digest, long Size)
{
    public bool HasErrors => Diagnostics.Any(d => d.IsError);
    public int Errors => Diagnostics.Count(d => d.IsError);
    public int Warnings => Diagnostics.Count(d => !d.IsError);

    /// <summary>
    /// Authoring checks, then a build into memory and the SDK's validation at <paramref name="level"/> (structure: the CharacterPack reader;
    /// content and deep: with <see cref="ScriptPackChecker"/>). The SDK is the only validator of the package rules; the authoring checks only
    /// refuse what cannot be written safely (ids and language tags that would not form valid archive paths, CP §6.1).
    /// </summary>
    public static PackageValidation Run(PackageContent content, PackValidationLevel level, IReadOnlyList<string>? interfaceDescriptions = null, CancellationToken cancellation = default)
    {
        var authoring = Authoring(content);
        if (authoring.Any(d => d.IsError)) return new(level, null, authoring, authoring.Count, null, 0);
        PackageBuildOutput built;
        try { built = CharacterPackBuilder.Build(content, storeOnly: true); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return new(level, null, [.. authoring, new(PackageDiagnosticSource.Authoring, PackSeverity.Error, "unwritable", "The manifest cannot be written: " + ex.Message, "")], authoring.Count + 1, null, 0);
        }
        cancellation.ThrowIfCancellationRequested();
        var opened = CharacterPack.Open(built.Bytes);
        try
        {
            var report = opened.Validate(level, level == PackValidationLevel.Structure ? null : new ScriptPackChecker(), interfaceDescriptions);
            var mapped = Map(built.Written, report.Diagnostics, level);
            return new(level, report.Result, [.. authoring, .. mapped], authoring.Count + report.TotalDiagnostics, opened.Pack?.Digest, built.Bytes.LongLength);
        }
        finally { opened.Pack?.Dispose(); }
    }

    // ───────────────────────── authoring checks ─────────────────────────

    static readonly Regex IdPattern = new("^[a-z][a-z0-9-]{0,63}$", RegexOptions.CultureInvariant);
    static readonly Regex PackageIdPattern = new(@"^[a-z][a-z0-9-]{0,63}(\.[a-z][a-z0-9-]{0,63})*$", RegexOptions.CultureInvariant);
    static readonly Regex VersionPattern = new(@"^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$", RegexOptions.CultureInvariant);
    static readonly Regex MajorMinorPattern = new(@"^(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,2})$", RegexOptions.CultureInvariant);
    static readonly Regex LanguageShape = new(@"^[A-Za-z]{2,8}(-[A-Za-z0-9]{1,8})*$", RegexOptions.CultureInvariant);

    /// <summary>Character, script and resource id form (CP §6.2), for immediate feedback while typing.</summary>
    public static bool IsValidId(string? id) => id is not null && IdPattern.IsMatch(id);
    /// <summary>Package id form (CP §6.2, at most 128 characters).</summary>
    public static bool IsValidPackageId(string? id) => id is { Length: <= 128 } && PackageIdPattern.IsMatch(id);
    /// <summary>SemVer 2.0.0 form of the content version (CP §5.2, at most 64 characters).</summary>
    public static bool IsValidVersion(string? version) => version is { Length: <= 64 } && VersionPattern.IsMatch(version);
    /// <summary><c>major.minor</c> form (CP §4).</summary>
    public static bool IsValidMajorMinor(string? version) => version is not null && MajorMinorPattern.IsMatch(version);
    /// <summary>The shape of a language tag (letters and digits in subtags, at most 35 characters). Only a quick hint while typing: the full
    /// RFC 5646 rules are checked by the SDK's structure validation.</summary>
    public static bool HasLanguageTagShape(string? tag) => tag is { Length: <= 35 } && LanguageShape.IsMatch(tag) && !tag.StartsWith("x-", StringComparison.OrdinalIgnoreCase);

    /// <summary>What must be right before an archive can be built at all: ids and variant language tags form archive paths (CP §6.1), and
    /// item bytes must exist. Everything else is the SDK's to report.</summary>
    public static IReadOnlyList<PackageDiagnostic> Authoring(PackageContent content)
    {
        var list = new List<PackageDiagnostic>();
        void Error(PackageItem? item, string code, string message) => list.Add(new(PackageDiagnosticSource.Authoring, PackSeverity.Error, code, message,
            item?.Path ?? "", item?.Key, item?.Kind, item?.Id));
        foreach (var item in content.Items)
        {
            if (!IsValidId(item.Id))
                Error(item, "invalid-id", $"The {item.Kind} id \"{item.Id}\" is not valid: use 1–64 lowercase letters, digits and hyphens, starting with a letter.");
            string? language = item switch { PackageScript s => s.Language, PackageResource r => r.Language, _ => null };
            if (language is not null && (!HasLanguageTagShape(language) || string.Equals(language, "und", StringComparison.OrdinalIgnoreCase)))
                Error(item, "invalid-language", $"The language \"{language}\" of {item.Kind} \"{item.Id}\" is not a language tag (a variant without a language is language-neutral).");
            if (item.Bytes.IsEmpty && item is PackageCharacter)
                Error(item, "empty-entry", $"Character \"{item.Id}\" has no ACS data.");
            if (item.Path is { } p && p.Length == 0) Error(item, "invalid-path", $"The {item.Kind} \"{item.Id}\" has an empty path.");
        }
        return list;
    }

    // ───────────────────────── SDK diagnostics → items ─────────────────────────

    static readonly Regex PointerPattern = new(@"^/(characters|scripts|resources)/(\d+)(/|$)", RegexOptions.CultureInvariant);

    /// <summary>Maps SDK diagnostics to the items of the written content (by JSON pointer index or entry path).</summary>
    public static IEnumerable<PackageDiagnostic> Map(PackageContent written, IEnumerable<PackDiagnostic> diagnostics, PackValidationLevel level)
    {
        var byPath = written.Items.Where(i => i.Path is not null).GroupBy(i => i.Path!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var d in diagnostics)
        {
            PackageItem? item = null;
            var m = PointerPattern.Match(d.Path);
            if (m.Success && int.TryParse(m.Groups[2].Value, out int index))
                item = m.Groups[1].Value switch
                {
                    "characters" => index < written.Characters.Count ? written.Characters[index] : null,
                    "scripts" => index < written.Scripts.Count ? written.Scripts[index] : null,
                    _ => index < written.Resources.Count ? written.Resources[index] : null,
                };
            else if (byPath.TryGetValue(d.Path, out var found)) item = found;
            var source = SourceOf(d, level);
            yield return new PackageDiagnostic(source, d.Severity, d.Code, d.Message, d.Path, item?.Key, item?.Kind, item?.Id, d.Line, d.Column, d.Detail);
        }
    }

    /// <summary>The level a diagnostic belongs to (CP §12.1): open checks are structure, entry reads and parsing content, the rest deep.
    /// A CharacterScript warning that validation passes through (its <see cref="PackDiagnostic.Code"/> is the CharacterScript code and
    /// <see cref="PackDiagnostic.Detail"/> repeats it) comes from the script check of the validated level: content, or deep with the
    /// package's characters, resources and interfaces.</summary>
    internal static PackageDiagnosticSource SourceOf(PackDiagnostic d, PackValidationLevel level) =>
        IsPassedThroughScriptWarning(d) ? (level == PackValidationLevel.Deep ? PackageDiagnosticSource.Deep : PackageDiagnosticSource.Content)
        : SourceOf(d.Code, level);

    static bool IsPassedThroughScriptWarning(PackDiagnostic d) =>
        d.Severity == PackSeverity.Warning && d.Detail is { Length: > 0 } detail && string.Equals(detail, d.Code, StringComparison.Ordinal);

    static PackageDiagnosticSource SourceOf(string code, PackValidationLevel level) => code switch
    {
        PackCodes.Decompression or PackCodes.Integrity or PackCodes.ContentTypeMismatch or PackCodes.CharacterInvalid or PackCodes.CharacterMismatch
            or PackCodes.ScriptVersion or PackCodes.ScriptEntries or PackCodes.ScriptUnchecked or PackCodes.ScriptUnsupported
            => level == PackValidationLevel.Structure ? PackageDiagnosticSource.Structure : PackageDiagnosticSource.Content,
        PackCodes.ScriptInvalid => level == PackValidationLevel.Deep ? PackageDiagnosticSource.Deep : PackageDiagnosticSource.Content,
        PackCodes.ScriptReference or PackCodes.ScriptRequirements or PackCodes.ScriptVariantMismatch or PackCodes.AudioDurationMismatch => PackageDiagnosticSource.Deep,
        _ => PackageDiagnosticSource.Structure,
    };

    /// <summary>
    /// Opens the content as the SDK sees it (built into memory): for language selection and fallback (CP §9 through
    /// <see cref="CharacterPack.SelectResource"/>), runs and previews. Null with the reason when it does not open. The caller disposes the pack.
    /// </summary>
    public static CharacterPack? OpenSnapshot(PackageContent content, out PackageContent? written, out string? problem)
    {
        written = null;
        if (Authoring(content).FirstOrDefault(d => d.IsError) is { } blocking) { problem = blocking.Message; return null; }
        PackageBuildOutput built;
        try { built = CharacterPackBuilder.Build(content, storeOnly: true); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { problem = ex.Message; return null; }
        var opened = CharacterPack.Open(built.Bytes);
        written = built.Written;
        problem = opened.Error?.ToString();
        return opened.Pack;
    }
}
