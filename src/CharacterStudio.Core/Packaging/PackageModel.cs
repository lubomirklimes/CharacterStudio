using CharacterRuntime.Pack;

namespace CharacterStudio.Core.Packaging;

/// <summary>
/// Localized text of a CharacterPack manifest (CharacterPack.md §5.1): either one string (<see cref="Text"/>) or language tags mapped to
/// strings (<see cref="Translations"/>, in document order). The form a package used is kept on a round trip.
/// </summary>
public sealed record PackageText(string? Text, IReadOnlyList<KeyValuePair<string, string>> Translations)
{
    public static PackageText Plain(string text) => new(text, []);
    public static PackageText Localized(IEnumerable<KeyValuePair<string, string>> translations) => new(null, [.. translations]);
    public bool IsLocalized => Text is null;
    /// <summary>The string form, or the first translation (display only; hosts resolve with CP §9).</summary>
    public string Display => Text ?? (Translations.Count > 0 ? Translations[0].Value : "");
    /// <summary>The text for a language: the exact translation (ASCII case ignored), else null.</summary>
    public string? For(string language) => Text ?? Translations.FirstOrDefault(t => string.Equals(t.Key, language, StringComparison.OrdinalIgnoreCase)).Value;
    internal static PackageText? From(LocalizedText? text) => text is null ? null : new(text.Text, [.. text.Translations]);
    public bool ContentEquals(PackageText? other) => other is not null && Text == other.Text && Translations.SequenceEqual(other.Translations);
    // value semantics for the list (records compare list references): an unchanged text is equal, so a no-op edit is recognized
    public bool Equals(PackageText? other) => ContentEquals(other);
    public override int GetHashCode() => HashCode.Combine(Text, Translations.Count);
}

/// <summary>Value equality of the optional lists of the model (records compare list references).</summary>
static class Lists
{
    public static bool Same<T>(IReadOnlyList<T>? a, IReadOnlyList<T>? b) => a is null ? b is null : b is not null && a.SequenceEqual(b);
}

/// <summary>An author of the package (CP §5.2).</summary>
public sealed record PackageAuthor(string Name, string? Url = null, string? Email = null);

/// <summary>A host object a script binds (CP §5.4 <c>hostObjects</c>).</summary>
public sealed record PackageHostObject(string Name, string Interface);

/// <summary>Where an item's bytes came from in this editing session (never written into the package).</summary>
public enum PackageItemOrigin
{
    /// <summary>Read from the opened <c>.charpack</c>.</summary>
    Package,
    /// <summary>Added or replaced from a file on disk (<see cref="PackageItem.SourcePath"/>).</summary>
    File,
    /// <summary>Compiled from the character open in the Character workspace (an ACS snapshot).</summary>
    CharacterWorkspace,
    /// <summary>Created or edited in CharacterStudio (a new script, a text resource typed in the editor).</summary>
    Editor,
}

/// <summary>
/// One declared entry of the package authoring state. Items are immutable: an edit replaces the item (the <see cref="Key"/> stays, so
/// selections and open editors follow it). <see cref="Bytes"/> are the exact entry bytes the builder writes; size and SHA-256 are never
/// stored here, they are derived from the bytes when the package is built (CP §11.1).
/// </summary>
public abstract record PackageItem
{
    /// <summary>Stable identity of the item within this editing session (not part of the package).</summary>
    public Guid Key { get; init; } = Guid.NewGuid();
    public required string Id { get; init; }
    /// <summary>The archive path read from an opened package (kept on a round trip while the id and language are unchanged), or null
    /// for a new item, whose path the builder derives from its kind, id and language (CP §3).</summary>
    public string? Path { get; init; }
    public required ReadOnlyMemory<byte> Bytes { get; init; }
    public PackageItemOrigin Origin { get; init; } = PackageItemOrigin.Editor;
    /// <summary>The local file the bytes were read from (<see cref="PackageItemOrigin.File"/>), or null. Session information only.</summary>
    public string? SourcePath { get; init; }
    /// <summary>The kind word used in diagnostics and lists.</summary>
    public abstract string Kind { get; }
}

/// <summary>A character entry (CP §5.3): an unchanged ACS 2.x or ACS 1.5 file.</summary>
public sealed record PackageCharacter : PackageItem
{
    public override string Kind => "character";
    public PackageText? Name { get; init; }
    public PackageText? Description { get; init; }
    /// <summary>Informational languages; null when the member is absent.</summary>
    public IReadOnlyList<string>? Languages { get; init; }
    public string? Preview { get; init; }
    public string? Icon { get; init; }
    /// <summary>The manifest <c>guid</c> (lowercase text form) or null when absent. A new character gets its ACS GUID.</summary>
    public string? Guid { get; init; }

    public bool Equals(PackageCharacter? other) => other is not null && base.Equals(other) && Equals(Name, other.Name) && Equals(Description, other.Description)
        && Lists.Same(Languages, other.Languages) && Preview == other.Preview && Icon == other.Icon && Guid == other.Guid;
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Guid);
}

/// <summary>A script entry (CP §5.4): one language variant of a CharacterScript document.</summary>
public sealed record PackageScript : PackageItem
{
    public override string Kind => "script";
    /// <summary>BCP 47 tag, or null for the language-neutral variant.</summary>
    public string? Language { get; init; }
    public PackageText? Title { get; init; }
    /// <summary>
    /// When true (new scripts), <see cref="Entries"/>, <see cref="HostCharacters"/> and <see cref="HostObjects"/> are derived from the
    /// script text with the CharacterScript SDK when the package is built; when false (an opened package whose declarations differ from
    /// what the text declares) the stored declarations are written unchanged and validation reports any difference.
    /// </summary>
    public bool DeriveDeclarations { get; init; } = true;
    public IReadOnlyList<string> Entries { get; init; } = [];
    public IReadOnlyList<string> HostCharacters { get; init; } = [];
    public IReadOnlyList<PackageHostObject> HostObjects { get; init; } = [];
    /// <summary>The script text (UTF-8 decoded, without a byte-order mark).</summary>
    public string Text => PackageScripts.DecodeText(Bytes.Span);

    public bool Equals(PackageScript? other) => other is not null && base.Equals(other) && Language == other.Language && Equals(Title, other.Title)
        && DeriveDeclarations == other.DeriveDeclarations && Lists.Same(Entries, other.Entries) && Lists.Same(HostCharacters, other.HostCharacters) && Lists.Same(HostObjects, other.HostObjects);
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Language);
}

/// <summary>A resource entry (CP §5.5, §8).</summary>
public sealed record PackageResource : PackageItem
{
    public override string Kind => "resource";
    public string? Language { get; init; }
    /// <summary>The media type (CP §8).</summary>
    public required string Type { get; init; }
    /// <summary>The declared logical duration (<c>audio/mpeg</c> only, CP §8.1).</summary>
    public int? DurationMs { get; init; }
    public PackageText? Description { get; init; }

    public bool Equals(PackageResource? other) => other is not null && base.Equals(other) && Language == other.Language && Type == other.Type
        && DurationMs == other.DurationMs && Equals(Description, other.Description);
    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), Language, Type);
}

/// <summary>The package-level members of the manifest (CP §5.2). Absent optional members are null.</summary>
public sealed record PackageMetadata
{
    /// <summary>The CharacterPack format version (<c>characterpack</c>); CharacterStudio writes 1.0.</summary>
    public string FormatVersion { get; init; } = "1.0";
    public required string Id { get; init; }
    public required string Version { get; init; }
    public required PackageText Name { get; init; }
    public PackageText? Description { get; init; }
    public IReadOnlyList<PackageAuthor>? Authors { get; init; }
    public string? Copyright { get; init; }
    public string? License { get; init; }
    public string? LicenseText { get; init; }
    /// <summary>The package languages, preferred first; null when the member is absent (the default is <c>["und"]</c>).</summary>
    public IReadOnlyList<string>? Languages { get; init; }
    public string? Preview { get; init; }
    public string? Icon { get; init; }
    public string? DefaultCharacter { get; init; }
    public string? DefaultScript { get; init; }
    /// <summary><c>requires.characterScript</c> (<c>major.minor</c>); written whenever the package has scripts.</summary>
    public string? RequiredScriptVersion { get; init; }

    /// <summary>The languages hosts prefer by default (CP §9): the declared list or <c>["und"]</c>.</summary>
    public IReadOnlyList<string> EffectiveLanguages => Languages is { Count: > 0 } l ? l : ["und"];

    public bool Equals(PackageMetadata? other) => other is not null && FormatVersion == other.FormatVersion && Id == other.Id && Version == other.Version
        && Equals(Name, other.Name) && Equals(Description, other.Description) && Lists.Same(Authors, other.Authors) && Copyright == other.Copyright
        && License == other.License && LicenseText == other.LicenseText && Lists.Same(Languages, other.Languages) && Preview == other.Preview && Icon == other.Icon
        && DefaultCharacter == other.DefaultCharacter && DefaultScript == other.DefaultScript && RequiredScriptVersion == other.RequiredScriptVersion;
    public override int GetHashCode() => HashCode.Combine(Id, Version);
}

/// <summary>
/// The complete, immutable authoring state of a CharacterPack: metadata and every item with its bytes. This is what the builder writes
/// (<see cref="CharacterPackBuilder"/>), what validation checks and what a package run takes as its snapshot.
/// </summary>
public sealed record PackageContent
{
    public required PackageMetadata Metadata { get; init; }
    public IReadOnlyList<PackageCharacter> Characters { get; init; } = [];
    public IReadOnlyList<PackageScript> Scripts { get; init; } = [];
    public IReadOnlyList<PackageResource> Resources { get; init; } = [];
    /// <summary>The members <c>characters</c>, <c>scripts</c> and <c>resources</c> are written even when empty when this is set
    /// (<c>characters</c> is always written: it is required).</summary>
    public bool WriteEmptyScripts { get; init; }
    public bool WriteEmptyResources { get; init; }

    public IEnumerable<PackageItem> Items => Characters.Cast<PackageItem>().Concat(Scripts).Concat(Resources);
    public PackageItem? Find(Guid key) => Items.FirstOrDefault(i => i.Key == key);

    /// <summary>A new package with sensible defaults (CP §5.2): format 1.0, content version 1.0.0, one language.</summary>
    public static PackageContent New(string id = "org.example.new-package", string name = "New package", string language = "en") => new()
    {
        Metadata = new PackageMetadata
        {
            Id = id, Version = "1.0.0", Name = PackageText.Plain(name), Languages = [language],
            RequiredScriptVersion = PackageScripts.SupportedVersionText,
        },
    };

    /// <summary>Replaces the item with the same <see cref="PackageItem.Key"/> (or adds it).</summary>
    public PackageContent With(PackageItem item) => item switch
    {
        PackageCharacter c => this with { Characters = Replace(Characters, c) },
        PackageScript s => this with { Scripts = Replace(Scripts, s) },
        PackageResource r => this with { Resources = Replace(Resources, r) },
        _ => throw new ArgumentException("Unknown item kind.", nameof(item)),
    };

    /// <summary>Removes the item with the key.</summary>
    public PackageContent Without(Guid key) => this with
    {
        Characters = [.. Characters.Where(i => i.Key != key)],
        Scripts = [.. Scripts.Where(i => i.Key != key)],
        Resources = [.. Resources.Where(i => i.Key != key)],
    };

    static IReadOnlyList<T> Replace<T>(IReadOnlyList<T> list, T item) where T : PackageItem
    {
        int index = list.Select((x, i) => (x, i)).FirstOrDefault(p => p.x.Key == item.Key, (default!, -1)).Item2;
        if (index < 0) return [.. list, item];
        var copy = list.ToArray(); copy[index] = item; return copy;
    }
}
