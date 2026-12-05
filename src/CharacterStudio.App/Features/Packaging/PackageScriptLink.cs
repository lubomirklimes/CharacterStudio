using CharacterRuntime.Pack;
using CharacterRuntime.Script;
using CharacterRuntime.ScriptPack;
using CharacterStudio.Core.Packaging;

namespace CharacterStudio.App;

/// <summary>
/// The link of one script entry of the open package to its document in the Script editor (<see cref="IScriptPackageLink"/>). It
/// reads the package's current authoring state on every call, so renames and new characters or resources are seen at once; a run takes an
/// immutable snapshot (<see cref="CreateRun"/>).
/// </summary>
public sealed class PackageScriptLink(PackageWorkspaceViewModel workspace, Guid key) : IScriptPackageLink
{
    public Guid Key { get; } = key;
    PackageScript? Script => workspace.Document?.Content.Find(Key) as PackageScript;

    public bool IsAlive => Script is not null && !closed;
    bool closed;
    internal void Close() { closed = true; RaiseChanged(); }

    public string ItemTitle => Script is { } s ? s.Id + (s.Language is { } l ? $" ({l})" : "") : "(removed script)";
    public string PackageTitle => workspace.Document?.Title ?? "(closed package)";

    public ScriptPackageContext Context()
    {
        var content = workspace.Document?.Content;
        if (content is null || Script is not { } script) return new ScriptPackageContext(PackageTitle, [], [], []);
        return new ScriptPackageContext(PackageTitle, workspace.DescribeCharacters(content), VisibleResources(content, script.Language), content.Metadata.EffectiveLanguages);
    }

    /// <summary>The resources a variant sees (CP §12.1): every variant for a language-neutral script; for a variant in language L, for each
    /// resource id the variant the SDK selects for L (CP §9, <see cref="CharacterPack.SelectResource"/> on a snapshot of the package).</summary>
    IReadOnlyList<ScriptResourceDescription> VisibleResources(PackageContent content, string? language)
    {
        if (language is null) return [.. content.Resources.Select(r => new ScriptResourceDescription(r.Id, r.Type, r.Language, r.DurationMs))];
        using var pack = PackageValidation.OpenSnapshot(content, out _, out _);
        if (pack is null) return [.. content.Resources.Select(r => new ScriptResourceDescription(r.Id, r.Type, r.Language, r.DurationMs))];
        return [.. pack.Resources.Select(r => r.Id).Distinct(StringComparer.Ordinal).Select(id => pack.SelectResource(id, [language])).OfType<PackResourceEntry>()
            .Select(r => new ScriptResourceDescription(r.Id, r.Type, r.Language, r.DurationMs))];
    }

    public bool Apply(string text, out string? problem)
    {
        if (workspace.Document is not { } document || Script is not { } script) { problem = "The script is no longer part of the open package."; return false; }
        if (document.IsReadOnly) { problem = document.ReadOnlyReason; return false; }
        var bytes = PackageScripts.EncodeText(text, PackageScripts.HasBom(script.Bytes.Span));
        if (bytes.AsSpan().SequenceEqual(script.Bytes.Span)) { problem = null; return true; }
        workspace.Edit(c => c.With(script with { Bytes = bytes, Origin = PackageItemOrigin.Editor }), $"Script {script.Id} applied from the Script editor");
        problem = null;
        return true;
    }

    public ScriptPackageRun? CreateRun(string text, out string? problem)
    {
        if (workspace.Document is not { } document || Script is not { } script) { problem = "The script is no longer part of the open package."; return null; }
        // the snapshot: the package as it is now, with exactly the analyzed text as this script's text
        var content = document.Content.With(script with { Bytes = PackageScripts.EncodeText(text, PackageScripts.HasBom(script.Bytes.Span)) });
        var authoring = PackageValidation.Authoring(content).FirstOrDefault(d => d.IsError);
        if (authoring is not null) { problem = authoring.Message; return null; }
        byte[] bytes;
        try { bytes = CharacterPackBuilder.Build(content, storeOnly: true).Bytes; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { problem = "The package cannot be built: " + ex.Message; return null; }
        string id = script.Id; string? language = script.Language;
        IReadOnlyList<string> preferences = workspace.PreviewLanguages(content);
        string? openProblem = null;
        (CharacterPack, PackScriptLoadResult)? Open()
        {
            var opened = CharacterPack.Open(bytes);
            if (opened.Pack is not { } pack) { openProblem = "The package does not open: " + opened.Error; return null; }
            // this variant exactly: its language, or "und" (no variant has it) so CP §9 step 2 selects the language-neutral variant
            var loaded = PackScripts.LoadScript(pack, id, [language ?? "und"]);
            // a language-neutral script reads resources with the host's preference (the preview language, CP §9), as the Localization table shows
            if (language is null && loaded.Succeeded) loaded = loaded with { Resolver = PackScripts.CreateResolver(pack, preferences) };
            return (pack, loaded);
        }
        string description = $"{content.Metadata.Id} {content.Metadata.Version} · script {id}{(language is null ? "" : $" ({language})")} · languages {string.Join(", ", language is null ? preferences : [language])}";
        problem = null;
        return new ScriptPackageRun(text, description, Open, () => openProblem);
    }

    public event EventHandler? ContextChanged;
    internal void RaiseChanged() => ContextChanged?.Invoke(this, EventArgs.Empty);
}
