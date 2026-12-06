namespace CharacterStudio.Core.Packaging;

/// <summary>The three kinds of package items (each has its own id space, CP §6.2).</summary>
public enum PackageKind { Character, Script, Resource }

/// <summary>
/// Identity of package items (CharacterPack.md §5.3–§5.5, §6.2): a character is identified by its id; a script or a resource by its
/// <em>logical</em> id, whose language variants are the items with that id and a distinct language (absent = language-neutral, at most one).
/// Ids are compared exactly (they are lowercase ASCII by §6.2), language tags ignoring ASCII case. All variants of one resource id have
/// one media type. These rules let the editor refuse an edit that would make the package structurally invalid before it is applied; the
/// SDK validation remains the authority.
/// </summary>
public static class PackageIdentity
{
    /// <summary>Two variant languages are the same: both language-neutral (null), or equal tags ignoring ASCII case (CP §6.2).</summary>
    public static bool SameLanguage(string? a, string? b) => a is null ? b is null : b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The variant language of a script or resource (null for language-neutral and for characters).</summary>
    public static string? LanguageOf(PackageItem item) => item switch { PackageScript s => s.Language, PackageResource r => r.Language, _ => null };

    /// <summary>"cs", or "language-neutral".</summary>
    public static string DescribeLanguage(string? language) => language ?? "language-neutral";

    /// <summary>The kind of an item.</summary>
    public static PackageKind KindOf(PackageItem item) => item switch
    {
        PackageCharacter => PackageKind.Character,
        PackageScript => PackageKind.Script,
        PackageResource => PackageKind.Resource,
        _ => throw new ArgumentException("Unknown item kind.", nameof(item)),
    };

    /// <summary>The items of a kind.</summary>
    public static IReadOnlyList<PackageItem> OfKind(PackageContent content, PackageKind kind) => kind switch
    {
        PackageKind.Character => content.Characters,
        PackageKind.Script => content.Scripts,
        _ => content.Resources,
    };

    /// <summary>The items of the same kind as <paramref name="item"/>.</summary>
    public static IReadOnlyList<PackageItem> SameKind(PackageContent content, PackageItem item) => OfKind(content, KindOf(item));

    /// <summary>Every id of the kind of <paramref name="item"/>, of every language variant (for generating a new, unused id).</summary>
    public static IEnumerable<string> IdsOfKind(PackageContent content, PackageItem item) => SameKind(content, item).Select(i => i.Id);

    /// <summary>The variants of the logical id of <paramref name="item"/> (the item itself included; a character has only itself).</summary>
    public static IReadOnlyList<PackageItem> Variants(PackageContent content, PackageItem item)
        => item is PackageCharacter ? [.. content.Characters.Where(c => c.Key == item.Key)] : [.. SameKind(content, item).Where(i => i.Id == item.Id)];

    /// <summary>"neutral, cs" — the languages of the variants.</summary>
    public static string DescribeVariants(IEnumerable<PackageItem> variants) => string.Join(", ", variants.Select(v => LanguageOf(v) ?? "neutral"));

    /// <summary>The item of the same kind, other than <paramref name="except"/>, that already has <paramref name="id"/> in
    /// <paramref name="language"/> (characters: the id alone), or null.</summary>
    public static PackageItem? Occupant(PackageContent content, PackageItem kind, string id, string? language, Guid except)
        => SameKind(content, kind).FirstOrDefault(i => i.Key != except && i.Id == id && (kind is PackageCharacter || SameLanguage(LanguageOf(i), language)));

    /// <summary>
    /// The identity problems of a content: duplicate character ids, duplicate (id, language) variants of scripts and resources, and
    /// resource ids whose variants have different media types (CP §5.5). Each problem is one sentence; the set is compared before and
    /// after an edit so that only problems an edit introduces refuse it.
    /// </summary>
    public static IReadOnlyList<string> Problems(PackageContent content)
    {
        var list = new List<string>();
        foreach (var g in content.Characters.GroupBy(c => c.Id, StringComparer.Ordinal).Where(g => g.Count() > 1))
            list.Add($"two characters have the id \"{g.Key}\"");
        void Variants<T>(IEnumerable<T> items, string kind) where T : PackageItem
        {
            foreach (var g in items.GroupBy(i => (i.Id, Language: LanguageOf(i)?.ToUpperInvariant())).Where(g => g.Count() > 1))
                list.Add($"{kind} \"{g.Key.Id}\" would have two {DescribeLanguage(LanguageOf(g.First()))} variants (an id has one variant per language)");
        }
        Variants(content.Scripts, "script");
        Variants(content.Resources, "resource");
        foreach (var g in content.Resources.GroupBy(r => r.Id, StringComparer.Ordinal))
        {
            var types = g.Select(r => r.Type).Distinct(StringComparer.Ordinal).ToArray();
            if (types.Length > 1) list.Add($"resource \"{g.Key}\" would mix the media types {string.Join(" and ", types)} (all language variants of a resource id have one type)");
        }
        return list;
    }

    /// <summary>The identity problems <paramref name="after"/> has that <paramref name="before"/> did not have.</summary>
    public static IReadOnlyList<string> IntroducedProblems(PackageContent before, PackageContent after)
    {
        var old = Problems(before).ToHashSet(StringComparer.Ordinal);
        return [.. Problems(after).Where(p => !old.Contains(p))];
    }

    // ───────────────────────── manifest references ─────────────────────────

    /// <summary>One manifest member that names an item by id (CP §6.3).</summary>
    public sealed record Reference(string Member, string Id);

    /// <summary>The manifest members that name the character, script or resource id (package <c>defaultCharacter</c>, <c>defaultScript</c>,
    /// <c>preview</c>, <c>icon</c>, <c>licenseText</c>; a character's <c>preview</c> and <c>icon</c>). Scripts are not included: their
    /// references are in their text, which is never rewritten.</summary>
    public static IReadOnlyList<Reference> ReferencesTo(PackageContent content, PackageKind kind, string id)
    {
        var m = content.Metadata;
        var list = new List<Reference>();
        switch (kind)
        {
            case PackageKind.Character:
                if (m.DefaultCharacter == id) list.Add(new("defaultCharacter", id));
                break;
            case PackageKind.Script:
                if (m.DefaultScript == id) list.Add(new("defaultScript", id));
                break;
            case PackageKind.Resource:
                if (m.Preview == id) list.Add(new("preview", id));
                if (m.Icon == id) list.Add(new("icon", id));
                if (m.LicenseText == id) list.Add(new("licenseText", id));
                foreach (var c in content.Characters)
                {
                    if (c.Preview == id) list.Add(new($"preview of character {c.Id}", id));
                    if (c.Icon == id) list.Add(new($"icon of character {c.Id}", id));
                }
                break;
        }
        return list;
    }

    /// <summary>The manifest members that name <paramref name="oldId"/> of the kind name <paramref name="newId"/> (null: they are cleared).</summary>
    public static PackageContent RetargetReferences(PackageContent content, PackageKind kind, string oldId, string? newId)
    {
        var m = content.Metadata;
        string? Follow(string? value) => value == oldId ? newId : value;
        switch (kind)
        {
            case PackageKind.Character:
                return content with { Metadata = m with { DefaultCharacter = Follow(m.DefaultCharacter) } };
            case PackageKind.Script:
                return content with { Metadata = m with { DefaultScript = Follow(m.DefaultScript) } };
            case PackageKind.Resource:
                return content with
                {
                    Metadata = m with { Preview = Follow(m.Preview), Icon = Follow(m.Icon), LicenseText = Follow(m.LicenseText) },
                    Characters = [.. content.Characters.Select(c => c.Preview == oldId || c.Icon == oldId ? c with { Preview = Follow(c.Preview), Icon = Follow(c.Icon) } : c)],
                };
            default:
                return content;
        }
    }

    /// <summary>
    /// Clears the manifest members that name ids of which <paramref name="after"/> has no item of the kind any more (the last variant was
    /// removed); <paramref name="cleared"/> lists them ("preview", "icon of character owl" …).
    /// </summary>
    public static PackageContent ClearDanglingReferences(PackageContent before, PackageContent after, out IReadOnlyList<string> cleared)
    {
        var list = new List<string>();
        foreach (var kind in new[] { PackageKind.Character, PackageKind.Script, PackageKind.Resource })
        {
            foreach (string id in OfKind(before, kind).Select(i => i.Id).Distinct(StringComparer.Ordinal).ToArray())
            {
                if (OfKind(after, kind).Any(i => i.Id == id)) continue;
                var refs = ReferencesTo(after, kind, id);
                if (refs.Count == 0) continue;
                list.AddRange(refs.Select(r => r.Member));
                after = RetargetReferences(after, kind, id, null);
            }
        }
        cleared = list;
        return after;
    }



    // ───────────────────────── localized text ─────────────────────────

    /// <summary>One localized-text member of the manifest (CP §5.1): where it is, its value, and how to replace it.</summary>
    public sealed record LocalizedMember(string Label, PackageText Value, Func<PackageContent, PackageText?, PackageContent> Replace);

    /// <summary>Every localized-text member that has a value: the package name and description, character names and descriptions,
    /// script titles and resource descriptions.</summary>
    public static IReadOnlyList<LocalizedMember> LocalizedMembers(PackageContent content)
    {
        var list = new List<LocalizedMember>();
        var m = content.Metadata;
        list.Add(new("package name", m.Name, (c, t) => c with { Metadata = c.Metadata with { Name = t ?? PackageText.Plain("") } }));
        if (m.Description is { } d) list.Add(new("package description", d, (c, t) => c with { Metadata = c.Metadata with { Description = t } }));
        foreach (var ch in content.Characters)
        {
            var key = ch.Key;
            PackageCharacter Of(PackageContent c) => (PackageCharacter)c.Find(key)!;
            if (ch.Name is { } n) list.Add(new($"name of character {ch.Id}", n, (c, t) => c.With(Of(c) with { Name = t })));
            if (ch.Description is { } cd) list.Add(new($"description of character {ch.Id}", cd, (c, t) => c.With(Of(c) with { Description = t })));
        }
        foreach (var s in content.Scripts)
        {
            var key = s.Key;
            if (s.Title is { } t0) list.Add(new($"title of script {s.Id}{(s.Language is { } l ? $" ({l})" : "")}", t0, (c, t) => c.With((PackageScript)c.Find(key)! with { Title = t })));
        }
        foreach (var r in content.Resources)
        {
            var key = r.Key;
            if (r.Description is { } rd) list.Add(new($"description of resource {r.Id}{(r.Language is { } l ? $" ({l})" : "")}", rd, (c, t) => c.With((PackageResource)c.Find(key)! with { Description = t })));
        }
        return list;
    }

    /// <summary>
    /// Removes the translations in <paramref name="language"/> from every localized text (CP §5.1). A text whose only translation is
    /// removed becomes one string for every language (its removed text), so nothing becomes an empty object. <paramref name="removed"/>
    /// names the texts that lost a translation, <paramref name="collapsed"/> those that became one string.
    /// </summary>
    public static PackageContent WithoutTranslations(PackageContent content, string language, out IReadOnlyList<string> removed, out IReadOnlyList<string> collapsed)
    {
        var r = new List<string>(); var c = new List<string>();
        foreach (var member in LocalizedMembers(content))
        {
            if (!member.Value.IsLocalized) continue;
            var rest = member.Value.Translations.Where(t => !string.Equals(t.Key, language, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (rest.Length == member.Value.Translations.Count) continue;
            r.Add(member.Label);
            PackageText next;
            if (rest.Length > 0) next = PackageText.Localized(rest);
            else { next = PackageText.Plain(member.Value.Translations[0].Value); c.Add(member.Label); }
            content = member.Replace(content, next);
        }
        removed = r; collapsed = c;
        return content;
    }

    /// <summary>The localized texts in the object form that have no translation in <paramref name="firstLanguage"/>: invalid when that is
    /// the package's first language (CP §5.1).</summary>
    public static IReadOnlyList<string> MissingTranslation(PackageContent content, string firstLanguage)
        => [.. LocalizedMembers(content).Where(m => m.Value.IsLocalized && !m.Value.Translations.Any(t => string.Equals(t.Key, firstLanguage, StringComparison.OrdinalIgnoreCase))).Select(m => m.Label)];
}
