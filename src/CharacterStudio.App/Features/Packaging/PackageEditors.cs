using System.Collections.ObjectModel;
using CharacterStudio.Core.Packaging;

namespace CharacterStudio.App;

/// <summary>One translation of localized text.</summary>
public sealed class LocalizedTextEntry(string language, string text, string label = "Text") : ScriptObservable
{
    string text = text;
    public string Language { get; } = language;
    /// <summary>The name a screen reader announces for the field ("Package name (cs)").</summary>
    public string AutomationName { get; } = $"{label} ({language})";
    public override string ToString() => AutomationName;
    public string Text { get => text; set => Set(ref text, value ?? ""); }
}

/// <summary>
/// Editor of a localized-text member (CharacterPack.md §5.1): one string, or one string per package language (the object form, which
/// must contain the package's first language). The form a package used is kept until the author switches it.
/// </summary>
public sealed class LocalizedTextEditor : ScriptObservable
{
    readonly bool optional;
    readonly Action changed;
    bool localized;
    string plain;

    public LocalizedTextEditor(PackageText? value, IReadOnlyList<string> languages, bool optional, Action changed, string label = "Text")
    {
        this.optional = optional; this.changed = changed; Label = label;
        localized = value is { IsLocalized: true };
        plain = value?.Text ?? value?.Display ?? "";
        foreach (string language in languages.Where(l => !string.Equals(l, "und", StringComparison.OrdinalIgnoreCase)))
            Entries.Add(new(language, value?.For(language) ?? "", label));
        // translations of languages the package does not list are kept (validation reports them)
        foreach (var (language, text) in value?.Translations ?? [])
            if (!Entries.Any(e => string.Equals(e.Language, language, StringComparison.OrdinalIgnoreCase))) Entries.Add(new(language, text, label));
    }

    /// <summary>What the text is ("Package name"): the accessible name of its fields.</summary>
    public string Label { get; }
    public override string ToString() => Label;

    /// <summary>The object form (one text per language) instead of one string.</summary>
    public bool IsLocalized
    {
        get => localized;
        set
        {
            if (!Set(ref localized, value)) return;
            if (value && Entries.Count > 0 && Entries[0].Text.Length == 0) Entries[0].Text = plain;
            if (!value && Entries.Count > 0 && plain.Length == 0) Plain = Entries[0].Text;
            changed();
        }
    }
    public bool CanLocalize => Entries.Count > 0;
    public string Plain { get => plain; set => Set(ref plain, value ?? ""); }
    public ObservableCollection<LocalizedTextEntry> Entries { get; } = [];

    /// <summary>The member value: null when optional and empty.</summary>
    public PackageText? Result()
    {
        if (!localized) return optional && plain.Length == 0 ? null : PackageText.Plain(plain);
        var filled = Entries.Where(e => e.Text.Length > 0).Select(e => new KeyValuePair<string, string>(e.Language, e.Text)).ToArray();
        return filled.Length == 0 ? (optional ? null : PackageText.Plain("")) : PackageText.Localized(filled);
    }
}

/// <summary>An author row of the package metadata.</summary>
public sealed class PackageAuthorRow : ScriptObservable
{
    string name, url, email;
    public PackageAuthorRow(PackageAuthor? author = null) { name = author?.Name ?? ""; url = author?.Url ?? ""; email = author?.Email ?? ""; }
    public string Name { get => name; set => Set(ref name, value ?? ""); }
    public string Url { get => url; set => Set(ref url, value ?? ""); }
    public string Email { get => email; set => Set(ref email, value ?? ""); }
    public PackageAuthor ToAuthor() => new(name, url.Length == 0 ? null : url, email.Length == 0 ? null : email);
}

/// <summary>Base of the property editors: drafts typed by the author are committed (one edit) when the field loses focus, Enter is
/// pressed or a choice is made; hints say at once what is wrong with a field. The SDK validation remains the authority.</summary>
public abstract class PackageEditorBase(PackageWorkspaceViewModel workspace) : ScriptObservable
{
    protected PackageWorkspaceViewModel Workspace { get; } = workspace;
    public bool IsReadOnly => Workspace.Document?.IsReadOnly ?? true;
    /// <summary>Writes the drafts into the package (no change: nothing happens).</summary>
    public abstract void Commit();
    bool committing;
    /// <summary>The view's commit (Enter, focus loss): a commit that asks a question (a rename with several variants) shows a message box,
    /// which takes the focus from the field; that focus loss must not commit the same draft again and ask twice.</summary>
    public void CommitOnce()
    {
        if (committing) return;
        committing = true;
        try { Commit(); }
        finally { committing = false; }
    }
    protected static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    protected static IReadOnlyList<string> List(string text) => [.. text.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
    /// <summary>Choices of an optional id reference: "" (none) and the ids.</summary>
    protected static IReadOnlyList<string> Choices(IEnumerable<string> ids) => ["", .. ids.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>
    /// A three-way merge of an edit: <paramref name="next"/> holds every draft of the editor applied to the current value. A member whose
    /// draft still equals the value the editor was opened with (<paramref name="baseline"/>) was not changed by the author, so the current
    /// value wins there (another edit of the same item or metadata — an add that set a default, a variant, a replace — is never reverted).
    /// </summary>
    protected static T Merge<T>(T next, T baseline, T current) where T : class
    {
        foreach (var property in typeof(T).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            if (property.SetMethod is null || property.GetIndexParameters().Length > 0) continue;
            object? drafted = property.GetValue(next), original = property.GetValue(baseline), now = property.GetValue(current);
            if (Same(drafted, original) && !Same(drafted, now)) property.SetValue(next, now);
        }
        return next;
    }

    static bool Same(object? a, object? b) => a is System.Collections.IEnumerable x && a is not string && b is System.Collections.IEnumerable y && b is not string
        ? x.Cast<object?>().SequenceEqual(y.Cast<object?>()) : Equals(a, b);
}

/// <summary>The package-level members (CP §5.2) shown when the package node is selected.</summary>
public sealed class PackageMetadataEditor : PackageEditorBase
{
    string id, version, copyright, license, required, licenseText, preview, icon, defaultCharacter, defaultScript;

    public PackageMetadataEditor(PackageWorkspaceViewModel workspace, PackageContent content) : base(workspace)
    {
        var m = content.Metadata;
        id = m.Id; version = m.Version; copyright = m.Copyright ?? ""; license = m.License ?? ""; required = m.RequiredScriptVersion ?? "";
        licenseText = m.LicenseText ?? ""; preview = m.Preview ?? ""; icon = m.Icon ?? ""; defaultCharacter = m.DefaultCharacter ?? ""; defaultScript = m.DefaultScript ?? "";
        FormatVersion = m.FormatVersion;
        Name = new LocalizedTextEditor(m.Name, m.EffectiveLanguages, optional: false, Commit, "Package name");
        Description = new LocalizedTextEditor(m.Description, m.EffectiveLanguages, optional: true, Commit, "Package description");
        foreach (var a in m.Authors ?? []) Authors.Add(new PackageAuthorRow(a));
        HadAuthors = m.Authors is not null;
        baseline = m;
        TextResources = Choices(content.Resources.Where(r => r.Type is "text/plain" or "text/markdown").Select(r => r.Id));
        ImageResources = Choices(content.Resources.Where(r => PackageAssets.IsImage(r.Type)).Select(r => r.Id));
        CharacterIds = Choices(content.Characters.Select(c => c.Id));
        ScriptIds = Choices(content.Scripts.Select(s => s.Id));
        AddAuthorCommand = new(() => { Authors.Add(new PackageAuthorRow(new PackageAuthor("Author"))); Commit(); }, () => !IsReadOnly);
        RemoveAuthorCommand = new(a => { if (a is not null) { Authors.Remove(a); Commit(); } }, a => a is not null && !IsReadOnly);
    }

    bool HadAuthors { get; }
    PackageMetadata baseline;
    public string FormatVersion { get; }
    public string Id { get => id; set { if (Set(ref id, value ?? "")) Changed(nameof(IdHint)); } }
    public string IdHint => PackageValidation.IsValidPackageId(id) ? "" : "Identifiers joined by dots, each starting with a lowercase letter (a–z, 0–9, -), at most 128 characters; for example org.example.robot-tutor.";
    public string Version { get => version; set { if (Set(ref version, value ?? "")) Changed(nameof(VersionHint)); } }
    public string VersionHint => PackageValidation.IsValidVersion(version) ? "" : "A SemVer 2.0.0 version such as 1.0.0 or 1.1.0-beta.1 (at most 64 characters).";
    public string RequiredScriptVersion { get => required; set { if (Set(ref required, value ?? "")) Changed(nameof(RequiredHint)); } }
    public string RequiredHint => required.Length == 0 || PackageValidation.IsValidMajorMinor(required) ? "" : "major.minor, for example 1.0.";
    public string Copyright { get => copyright; set => Set(ref copyright, value ?? ""); }
    public string License { get => license; set => Set(ref license, value ?? ""); }
    public LocalizedTextEditor Name { get; }
    public LocalizedTextEditor Description { get; }
    public ObservableCollection<PackageAuthorRow> Authors { get; } = [];
    public RelayCommand AddAuthorCommand { get; }
    public RelayCommand<PackageAuthorRow> RemoveAuthorCommand { get; }
    public IReadOnlyList<string> TextResources { get; }
    public IReadOnlyList<string> ImageResources { get; }
    public IReadOnlyList<string> CharacterIds { get; }
    public IReadOnlyList<string> ScriptIds { get; }
    public string LicenseText { get => licenseText; set { if (Set(ref licenseText, value ?? "")) Commit(); } }
    public string Preview { get => preview; set { if (Set(ref preview, value ?? "")) Commit(); } }
    public string Icon { get => icon; set { if (Set(ref icon, value ?? "")) Commit(); } }
    public string DefaultCharacter { get => defaultCharacter; set { if (Set(ref defaultCharacter, value ?? "")) Commit(); } }
    public string DefaultScript { get => defaultScript; set { if (Set(ref defaultScript, value ?? "")) Commit(); } }

    public override void Commit()
    {
        if (IsReadOnly || Workspace.Document is not { } document) return;
        var m = document.Content.Metadata;
        var next = m with
        {
            Id = id.Trim(), Version = version.Trim(), Name = Name.Result() ?? PackageText.Plain(""), Description = Description.Result(),
            Authors = Authors.Count == 0 && !HadAuthors ? null : [.. Authors.Select(a => a.ToAuthor())],
            Copyright = Trimmed(copyright), License = Trimmed(license), RequiredScriptVersion = Trimmed(required),
            LicenseText = Trimmed(licenseText), Preview = Trimmed(preview), Icon = Trimmed(icon),
            DefaultCharacter = Trimmed(defaultCharacter), DefaultScript = Trimmed(defaultScript),
        };
        next = Merge(next, baseline, m);
        baseline = next;
        if (next == m) return;
        Workspace.Edit(c => c with { Metadata = next }, "Package properties changed");
    }
}

/// <summary>Properties of one item (the right panel).</summary>
public abstract class PackageItemEditor : PackageEditorBase
{
    string idDraft;
    protected PackageItemEditor(PackageWorkspaceViewModel workspace, PackageItem item) : base(workspace) { Key = item.Key; idDraft = item.Id; Kind = item.Kind; Baseline = item; }
    /// <summary>The item as the editor was opened (or last committed): see <see cref="PackageEditorBase.Merge"/>.</summary>
    protected PackageItem Baseline { get; set; }
    public Guid Key { get; }
    public string Kind { get; }
    public string Id { get => idDraft; set { if (Set(ref idDraft, value ?? "")) Changed(nameof(IdHint)); } }
    public string IdHint => PackageValidation.IsValidId(idDraft) ? "" : "1–64 characters: lowercase letters, digits and hyphens, starting with a letter.";
    protected PackageItem? Current => Workspace.Document?.Content.Find(Key);
    protected string IdValue => idDraft.Trim();
    /// <summary>Restores the id draft (a rename the author cancelled).</summary>
    protected void RevertId(string id) { idDraft = id; Changed(nameof(Id)); Changed(nameof(IdHint)); ChangedAfterBinding(nameof(Id)); }
    /// <summary>
    /// A refused edit is reverted while WPF is still inside the control's own selection change. A notification raised now would move the
    /// combo box's SelectedItem back without re-selecting the item, and a later one would then find SelectedItem unchanged: the control
    /// would keep showing the refused value. So the notification is raised once, after the control has finished (immediately when no
    /// dispatcher runs, as in non-UI callers).
    /// </summary>
    protected void ChangedAfterBinding(string property)
    {
        if (System.Windows.Threading.Dispatcher.FromThread(Thread.CurrentThread) is { } dispatcher)
            dispatcher.BeginInvoke(() => Changed(property), System.Windows.Threading.DispatcherPriority.DataBind);
        else Changed(property);
    }
    public string Path => Current?.Path ?? "(derived when the package is built)";
    public string Origin => Current switch
    {
        { Origin: PackageItemOrigin.File, SourcePath: { } p } => "Added from " + p,
        { Origin: PackageItemOrigin.CharacterWorkspace } => "ACS snapshot of the Character editor",
        { Origin: PackageItemOrigin.Package } => "From the opened package",
        _ => "Created in CharacterStudio",
    };
    public string Size => Current is { } i ? PackageAssets.FormatSize(i.Bytes.Length) : "";

    /// <summary>Updates the read-only details derived from the package (declared entries, variants, users, path) after a change of the
    /// package from anywhere (the workspace calls it on every content change); the author's drafts are kept.</summary>
    internal virtual void RefreshDetails(PackageContent content) { Changed(nameof(Path)); Changed(nameof(Origin)); Changed(nameof(Size)); }
}

/// <summary>Properties of a character entry (CP §5.3).</summary>
public sealed class PackageCharacterEditor : PackageItemEditor
{
    string languages, preview, icon;
    bool declareGuid;

    public PackageCharacterEditor(PackageWorkspaceViewModel workspace, PackageCharacter item, PackageContent content, PackageCharacterInfo? info, string? problem) : base(workspace, item)
    {
        Info = info; Problem = problem;
        var langs = content.Metadata.EffectiveLanguages;
        Name = new LocalizedTextEditor(item.Name, langs, optional: true, Commit, "Character display name");
        Description = new LocalizedTextEditor(item.Description, langs, optional: true, Commit, "Character description");
        languages = string.Join(", ", item.Languages ?? []);
        preview = item.Preview ?? ""; icon = item.Icon ?? "";
        declareGuid = item.Guid is not null; ManifestGuid = item.Guid;
        ImageResources = Choices(content.Resources.Where(r => PackageAssets.IsImage(r.Type)).Select(r => r.Id));
        ReferencedBy = string.Join(", ", PackageScripts.ReferencingCharacter(content, item.Id).Select(s => s.Id).Distinct());
    }

    public PackageCharacterInfo? Info { get; }
    public string? Problem { get; }
    public LocalizedTextEditor Name { get; }
    public LocalizedTextEditor Description { get; }
    public string Languages { get => languages; set => Set(ref languages, value ?? ""); }
    public IReadOnlyList<string> ImageResources { get; }
    public string Preview { get => preview; set { if (Set(ref preview, value ?? "")) Commit(); } }
    public string Icon { get => icon; set { if (Set(ref icon, value ?? "")) Commit(); } }
    /// <summary>Declare the ACS GUID in the manifest (<c>guid</c>; a mismatch on load is <c>character-mismatch</c>).</summary>
    public bool DeclareGuid { get => declareGuid; set { if (Set(ref declareGuid, value)) Commit(); } }
    public string? ManifestGuid { get; private set; }
    public string AcsGuid => Info?.Guid ?? "";
    public bool GuidMismatch => ManifestGuid is { } g && Info is { } i && g != i.Guid;
    public string AcsName => Info?.Name ?? "";
    public string ReferencedBy { get; private set; }
    public string Summary => Info is { } i ? $"{i.Format}, {i.Width} × {i.Height}, {i.Animations.Count} animations, {i.States.Count} states" : Problem ?? "";

    internal override void RefreshDetails(PackageContent content)
    {
        base.RefreshDetails(content);
        if (Current is not PackageCharacter c) return;
        ReferencedBy = string.Join(", ", PackageScripts.ReferencingCharacter(content, c.Id).Select(s => s.Id).Distinct()); Changed(nameof(ReferencedBy));
    }

    public override void Commit()
    {
        if (IsReadOnly || Current is not PackageCharacter c) return;
        // a declared GUID is kept as written (a mismatching one too: validation reports it); "Use ACS GUID" replaces it
        string? guid = !declareGuid ? null : c.Guid ?? Info?.Guid;
        var next = c with
        {
            Id = IdValue, Name = Name.Result(), Description = Description.Result(),
            Languages = List(languages) is { Count: > 0 } l ? l : null, Preview = Trimmed(preview), Icon = Trimmed(icon), Guid = guid,
            Path = IdValue == c.Id ? c.Path : null,
        };
        next = Merge(next, (PackageCharacter)Baseline, c);
        if (next.Id == c.Id) next = next with { Path = c.Path };
        if (next == c) { Baseline = next; return; }
        // a rename keeps defaultCharacter naming the character; a refused or cancelled rename restores the id (the other drafts still apply)
        if (!Workspace.ApplyItemEdit(c, next, $"Character {next.Id} changed"))
        {
            if (next.Id != c.Id) { RevertId(c.Id); Commit(); }
            return;
        }
        Baseline = next;
        ManifestGuid = next.Guid; Changed(nameof(ManifestGuid)); Changed(nameof(GuidMismatch));
    }

    /// <summary>Declares the ACS GUID (replacing a different declared value).</summary>
    public void UseAcsGuid()
    {
        if (IsReadOnly || Current is not PackageCharacter c || Info is null) return;
        declareGuid = true; Changed(nameof(DeclareGuid));
        ManifestGuid = Info.Guid; Changed(nameof(ManifestGuid)); Changed(nameof(GuidMismatch));
        Workspace.Edit(content => content.With(c with { Guid = Info.Guid }), $"Character {c.Id}: GUID taken from the ACS file");
    }
}

/// <summary>Properties of a script entry (CP §5.4).</summary>
public sealed class PackageScriptEditor : PackageItemEditor
{
    string language, entries, hostCharacters, hostObjects;
    bool derive;

    public PackageScriptEditor(PackageWorkspaceViewModel workspace, PackageScript item, PackageContent content) : base(workspace, item)
    {
        language = item.Language ?? "";
        Languages = ["", .. content.Metadata.EffectiveLanguages.Where(l => !string.Equals(l, "und", StringComparison.OrdinalIgnoreCase))];
        if (item.Language is { } own && !Languages.Contains(own)) Languages = [.. Languages, own];
        Title = new LocalizedTextEditor(item.Title, content.Metadata.EffectiveLanguages, optional: true, Commit, "Script title");
        derive = item.DeriveDeclarations;
        entries = string.Join(", ", item.Entries);
        hostCharacters = string.Join(", ", item.HostCharacters);
        hostObjects = string.Join(", ", item.HostObjects.Select(h => h.Name + ":" + h.Interface));
        Declarations = PackageScripts.Declarations(item.Bytes.Span);
        declaredFrom = item.Bytes;
    }

    ReadOnlyMemory<byte> declaredFrom;
    /// <summary>What the SDK reads from the script text (null when it has syntax errors).</summary>
    public PackageScriptDeclarations? Declarations { get; private set; }

    /// <summary>The declarations follow the script text (applied from the Script editor, replaced, …).</summary>
    internal override void RefreshDetails(PackageContent content)
    {
        base.RefreshDetails(content);
        if (Current is not PackageScript s || s.Bytes.Equals(declaredFrom)) return;
        Declarations = PackageScripts.Declarations(s.Bytes.Span); declaredFrom = s.Bytes;
        Changed(nameof(Declarations)); Changed(nameof(DeclaredEntries)); Changed(nameof(DeclaredHostRequirements)); Changed(nameof(References));
    }
    public string DeclaredEntries => Declarations is { } d ? string.Join(", ", d.Entries) : "(the script has syntax errors)";
    public string DeclaredHostRequirements => Declarations is { } d
        ? string.Join(", ", d.HostCharacters.Select(h => "HostCharacter " + h).Concat(d.HostObjects.Select(h => $"HostObject {h.Name} ({h.Interface})"))) is { Length: > 0 } t ? t : "none"
        : "";
    public string References => Declarations is { } d
        ? string.Join(", ", d.CharacterIds.Select(c => "character " + c).Concat(d.ResourceIds.Select(r => "resource " + r))) is { Length: > 0 } t ? t : "none"
        : "";
    public IReadOnlyList<string> Languages { get; }
    public string Language { get => language; set { if (Set(ref language, value ?? "")) Commit(); } }
    public LocalizedTextEditor Title { get; }
    /// <summary>Entries and host requirements follow the script text (derived with the SDK when the package is built).</summary>
    public bool DeriveDeclarations { get => derive; set { if (Set(ref derive, value)) { Changed(nameof(IsManual)); Commit(); } } }
    public bool IsManual => !derive;
    public string Entries { get => entries; set => Set(ref entries, value ?? ""); }
    public string HostCharacters { get => hostCharacters; set => Set(ref hostCharacters, value ?? ""); }
    /// <summary>"name:Interface" pairs.</summary>
    public string HostObjects { get => hostObjects; set => Set(ref hostObjects, value ?? ""); }

    public override void Commit()
    {
        if (IsReadOnly || Current is not PackageScript s) return;
        var objects = List(hostObjects).Select(p => p.Split(':', 2, StringSplitOptions.TrimEntries)).Select(p => new PackageHostObject(p[0], p.Length > 1 ? p[1] : "")).ToArray();
        var next = s with
        {
            Id = IdValue, Language = Trimmed(language), Title = Title.Result(), DeriveDeclarations = derive,
            Entries = derive ? s.Entries : List(entries), HostCharacters = derive ? s.HostCharacters : List(hostCharacters), HostObjects = derive ? s.HostObjects : objects,
            Path = IdValue == s.Id && Trimmed(language) == s.Language ? s.Path : null,
        };
        next = Merge(next, (PackageScript)Baseline, s);
        if (next.Id == s.Id && next.Language == s.Language) next = next with { Path = s.Path };
        if (next == s) { Baseline = next; return; }
        // id and language are checked (one variant per language; a rename asks whether all variants follow, defaultScript follows the
        // logical id); a refused or cancelled change restores them and the other drafts still apply
        if (!Workspace.ApplyItemEdit(s, next, $"Script {next.Id} changed"))
        {
            if (next.Id != s.Id || next.Language != s.Language) { RevertIdentity(s.Id, s.Language); Commit(); }
            return;
        }
        Baseline = next;
    }

    void RevertIdentity(string id, string? lang)
    {
        RevertId(id);
        language = lang ?? ""; ChangedAfterBinding(nameof(Language));
    }
}

/// <summary>Properties of a resource entry (CP §5.5, §8).</summary>
public sealed class PackageResourceEditor : PackageItemEditor
{
    string language, duration;
    string text;
    readonly bool textResource;

    public PackageResourceEditor(PackageWorkspaceViewModel workspace, PackageResource item, PackageContent content) : base(workspace, item)
    {
        Type = item.Type;
        language = item.Language ?? "";
        Languages = ["", .. content.Metadata.EffectiveLanguages.Where(l => !string.Equals(l, "und", StringComparison.OrdinalIgnoreCase))];
        if (item.Language is { } own && !Languages.Contains(own)) Languages = [.. Languages, own];
        duration = item.DurationMs?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        Description = new LocalizedTextEditor(item.Description, content.Metadata.EffectiveLanguages, optional: true, Commit, "Resource description");
        Info = PackageAssets.DescribeResource(item.Type, item.Bytes.Span);
        textResource = PackageAssets.IsText(item.Type);
        text = textResource ? PackageAssets.DecodeText(item.Bytes.Span) : "";
        ReferencedBy = string.Join(", ", PackageScripts.ReferencingResource(content, item.Id).Select(s => s.Id).Distinct());
        Variants = string.Join(", ", content.Resources.Where(r => r.Id == item.Id).Select(r => r.Language ?? "neutral"));
    }

    public string Type { get; }
    public PackageResourceInfo Info { get; }
    public IReadOnlyList<string> Languages { get; }
    public string Language { get => language; set { if (Set(ref language, value ?? "")) Commit(); } }
    public bool IsMpeg => Type == "audio/mpeg";
    public bool IsAudio => PackageAssets.IsAudio(Type);
    public bool IsImage => PackageAssets.IsImage(Type);
    public bool IsText => textResource;
    public string DurationMs { get => duration; set { if (Set(ref duration, value ?? "")) Changed(nameof(DurationHint)); } }
    public string DurationHint => !IsMpeg ? "" : int.TryParse(duration, out int d) && d is >= 1 and <= 600_000 ? "" : "Required for audio/mpeg: the logical duration in milliseconds, 1–600,000.";
    public LocalizedTextEditor Description { get; }
    public string ReferencedBy { get; private set; }
    public string Variants { get; private set; }

    /// <summary>The variants and users follow renames and language changes of this or another variant.</summary>
    internal override void RefreshDetails(PackageContent content)
    {
        base.RefreshDetails(content);
        if (Current is not PackageResource r) return;
        ReferencedBy = string.Join(", ", PackageScripts.ReferencingResource(content, r.Id).Select(s => s.Id).Distinct()); Changed(nameof(ReferencedBy));
        Variants = string.Join(", ", content.Resources.Where(v => v.Id == r.Id).Select(v => v.Language ?? "neutral")); Changed(nameof(Variants));
    }
    /// <summary>The text of a text resource (edited in the centre panel; committed when it loses focus).</summary>
    public string Text { get => text; set => Set(ref text, value ?? ""); }

    /// <summary>Sets <c>durationMs</c> to the frame-walk estimate of the MP3 data (CP §8.1).</summary>
    public void UseEstimatedDuration()
    {
        if (Current is not PackageResource r || PackageAssets.SuggestMp3Duration(r.Bytes.Span) is not int ms) return;
        DurationMs = ms.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Commit();
    }

    public override void Commit()
    {
        if (IsReadOnly || Current is not PackageResource r) return;
        int? durationMs = IsMpeg && int.TryParse(duration, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int d) ? d : IsMpeg ? r.DurationMs : null;
        var bytes = r.Bytes;
        if (textResource && text != PackageAssets.DecodeText(Baseline.Bytes.Span)) bytes = PackageScripts.EncodeText(text, PackageScripts.HasBom(r.Bytes.Span));
        var next = r with
        {
            Id = IdValue, Language = Trimmed(language), DurationMs = durationMs, Description = Description.Result(), Bytes = bytes,
            Origin = bytes.Equals(r.Bytes) ? r.Origin : PackageItemOrigin.Editor,
            Path = IdValue == r.Id && Trimmed(language) == r.Language ? r.Path : null,
        };
        next = Merge(next, (PackageResource)Baseline, r);
        if (next.Id == r.Id && next.Language == r.Language) next = next with { Path = r.Path };
        if (next == r) { Baseline = next; return; }
        // id and language are checked (one variant per language, one media type per id; a rename asks whether all variants follow and
        // preview, icon and licenseText follow the logical id); a refused or cancelled change restores them and the other drafts still apply
        if (!Workspace.ApplyItemEdit(r, next, $"Resource {next.Id} changed"))
        {
            if (next.Id != r.Id || next.Language != r.Language) { RevertIdentity(r.Id, r.Language); Commit(); }
            return;
        }
        Baseline = next;
    }

    void RevertIdentity(string id, string? lang)
    {
        RevertId(id);
        language = lang ?? ""; ChangedAfterBinding(nameof(Language));
    }
}
