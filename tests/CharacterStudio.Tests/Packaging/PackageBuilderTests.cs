using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CharacterRuntime.Pack;
using CharacterStudio.Core.Packaging;
using Xunit;
using static CharacterStudio.Tests.PackageTestKit;

namespace CharacterStudio.Tests;

/// <summary>The archive writer: manifest generation (CP §5.1, §11.1), ZIP profile (CP §10.1), integrity and determinism (CP §11.2).</summary>
public sealed class PackageBuilderTests
{
    // ───────────────────────── manifest ─────────────────────────

    [Fact]
    public void ManifestMembersFollowTheSpecificationOrder()
    {
        var built = CharacterPackBuilder.Build(Rich());
        using var json = JsonDocument.Parse(built.ManifestJson);
        Assert.Equal(
            ["characterpack", "id", "version", "name", "description", "authors", "copyright", "license", "licenseText", "languages", "preview", "icon",
             "defaultCharacter", "defaultScript", "requires", "characters", "scripts", "resources"],
            json.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(["id", "path", "size", "sha256", "name", "description", "languages", "preview", "icon", "guid"],
            json.RootElement.GetProperty("characters")[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal(["id", "language", "path", "size", "sha256", "entries", "title"],
            json.RootElement.GetProperty("scripts")[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal(["id", "type", "path", "size", "sha256", "durationMs"],
            json.RootElement.GetProperty("resources").EnumerateArray().Single(r => r.GetProperty("id").GetString() == "hello-audio").EnumerateObject().Select(p => p.Name));
        Assert.Equal(["id", "language", "type", "path", "size", "sha256", "description"],
            json.RootElement.GetProperty("resources").EnumerateArray().Last().EnumerateObject().Select(p => p.Name));
        Assert.Equal("1.0", json.RootElement.GetProperty("characterpack").GetString());
    }

    [Fact]
    public void HostRequirementsAreWrittenInScriptEntries()
    {
        var content = Simple().With(Script("host", HostScript) with { DeriveDeclarations = false, Entries = ["Main"], HostCharacters = ["guide"], HostObjects = [new PackageHostObject("editor", "CodeEditor")] });
        using var json = JsonDocument.Parse(CharacterPackBuilder.Build(content).ManifestJson);
        var s = json.RootElement.GetProperty("scripts")[1];
        Assert.Equal(["id", "path", "size", "sha256", "entries", "hostCharacters", "hostObjects"], s.EnumerateObject().Select(p => p.Name));
        Assert.Equal("CodeEditor", s.GetProperty("hostObjects")[0].GetProperty("interface").GetString());
        // without requirements the members are absent (absent = none, CP §5.4)
        Assert.False(json.RootElement.GetProperty("scripts")[0].TryGetProperty("hostCharacters", out _));
        Assert.False(json.RootElement.GetProperty("scripts")[0].TryGetProperty("hostObjects", out _));
    }

    [Fact]
    public void ManifestEncodingIsUtf8WithoutBomWithTrailingNewlineAndIntegersOnly()
    {
        var built = CharacterPackBuilder.Build(Rich());
        byte[] manifest = Entries(built.Bytes)["characterpack.json"];
        Assert.Equal((byte)'{', manifest[0]);
        Assert.Equal((byte)'\n', manifest[^1]);
        Assert.NotEqual((byte)'\n', manifest[^2]);
        Assert.DoesNotContain((byte)'\r', manifest);
        Assert.True(System.Text.Unicode.Utf8.IsValid(manifest));
        Assert.Equal(built.ManifestJson, new UTF8Encoding(false, true).GetString(manifest));
        // non-ASCII text is written as UTF-8, not escaped
        Assert.Contains("Bohatý balíček", built.ManifestJson);
        Assert.Contains("\n  \"id\": ", built.ManifestJson);   // two-space indentation

        using var json = JsonDocument.Parse(manifest);
        void Walk(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Number: Assert.Matches("^(0|[1-9][0-9]*)$", e.GetRawText()); break;
                case JsonValueKind.Object: foreach (var p in e.EnumerateObject()) Walk(p.Value); break;
                case JsonValueKind.Array: foreach (var x in e.EnumerateArray()) Walk(x); break;
            }
        }
        Walk(json.RootElement);
    }

    [Fact]
    public void ManifestEscapesCharactersThatJsonRequires()
    {
        var content = Simple() with { Metadata = Simple().Metadata with { Name = PackageText.Plain("Quote \" backslash \\ tab \t <b>&") } };
        var built = CharacterPackBuilder.Build(content);
        using var json = JsonDocument.Parse(built.ManifestJson);
        Assert.Equal("Quote \" backslash \\ tab \t <b>&", json.RootElement.GetProperty("name").GetString());
        using var pack = CharacterPack.Open(built.Bytes).Pack!;
        Assert.Equal("Quote \" backslash \\ tab \t <b>&", pack.Manifest.Name.Text);
    }

    [Fact]
    public void SizesAndHashesMatchTheEntryBytes()
    {
        var content = Rich();
        var built = CharacterPackBuilder.Build(content);
        var entries = Entries(built.Bytes);
        using var json = JsonDocument.Parse(built.ManifestJson);
        int count = 0;
        foreach (string list in new[] { "characters", "scripts", "resources" })
            foreach (var e in json.RootElement.GetProperty(list).EnumerateArray())
            {
                string path = e.GetProperty("path").GetString()!;
                string sha = e.GetProperty("sha256").GetString()!;
                Assert.Matches("^[0-9a-f]{64}$", sha);
                Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(entries[path])), sha);
                Assert.Equal(entries[path].LongLength, e.GetProperty("size").GetInt64());
                count++;
            }
        Assert.Equal(content.Items.Count(), count);
        Assert.Equal(count + 1, entries.Count);
        // the item bytes are written unchanged
        foreach (var item in built.Written.Items) Assert.Equal(item.Bytes.ToArray(), entries[item.Path!]);
        // the reported entries agree
        foreach (var e in built.Entries)
        {
            Assert.Equal(entries[e.Path].LongLength, e.Size);
            Assert.Equal(CharacterPackBuilder.Sha256(entries[e.Path]), e.Sha256);
        }
        Assert.Null(built.Entries[0].Item);
    }

    // ───────────────────────── ZIP profile ─────────────────────────

    [Fact]
    public void EntriesAreManifestFirstThenOrdinalPathOrder()
    {
        var built = CharacterPackBuilder.Build(Rich());
        var records = CentralDirectory(built.Bytes);
        Assert.Equal("characterpack.json", records[0].Name);
        var rest = records.Skip(1).Select(r => r.Name).ToArray();
        Assert.Equal(rest.Order(StringComparer.Ordinal), rest);
        Assert.Equal(built.Entries.Select(e => e.Path), records.Select(r => r.Name));
        Assert.DoesNotContain(records, r => r.Name.EndsWith('/'));
    }

    [Fact]
    public void CompressionMethodsTimestampsAndAttributesAreFixed()
    {
        var built = CharacterPackBuilder.Build(Rich());
        var byPath = built.Written.Items.ToDictionary(i => i.Path!);
        foreach (var r in CentralDirectory(built.Bytes))
        {
            bool stored = byPath.TryGetValue(r.Name, out var item) && item is PackageResource { Type: "image/png" or "image/jpeg" or "audio/mpeg" };
            Assert.Equal(stored ? 0 : 8, r.Method);
            if (stored) Assert.Equal(r.Size, r.CompressedSize);
            Assert.Equal(0, r.Time);
            Assert.Equal((0 << 9) | (1 << 5) | 1, r.Date);   // 1980-01-01
            Assert.Equal(0u, r.ExternalAttributes);
            Assert.Equal(0, r.Flags & 0x0008);   // no data descriptor
            Assert.Equal(0, r.Flags & 0x0041);   // no encryption
            Assert.NotEqual(0xFFFFFFFFu, r.Size);   // no ZIP64
        }
        Assert.Contains(built.Entries, e => !e.Deflated);
        Assert.Contains(built.Entries, e => e.Deflated);
        Assert.True(built.Entries[0].Deflated);
    }

    [Fact]
    public void ArchiveOpensWithZipArchiveAndTheSdk()
    {
        var built = CharacterPackBuilder.Build(Rich());
        var entries = Entries(built.Bytes);
        Assert.Equal(built.Entries.Count, entries.Count);
        var opened = CharacterPack.Open(built.Bytes);
        Assert.True(opened.Succeeded, opened.Error?.ToString());
        Assert.Empty(opened.Warnings);
        using var pack = opened.Pack!;
        Assert.Equal(2, pack.Characters.Count);
        Assert.Equal(3, pack.Scripts.Count);
        Assert.Equal(9, pack.Resources.Count);
        Assert.True(pack.OpenCharacter("owl").Succeeded);
        var script = pack.ReadScript("dialogue", ["cs"]);
        Assert.True(script.Succeeded);
        Assert.Equal("cs", script.Language);
    }

    // ───────────────────────── determinism ─────────────────────────

    [Fact]
    public void EqualContentBuildsIdenticalBytes()
    {
        // two independently created contents (different item keys) with equal values
        var a = CharacterPackBuilder.Build(Rich());
        var b = CharacterPackBuilder.Build(Rich());
        Assert.Equal(a.Bytes, b.Bytes);
        Assert.Equal(a.ManifestJson, b.ManifestJson);
        // item order inside a list does not change the entry order, but does change the manifest
        var rich = Rich();
        var reordered = CharacterPackBuilder.Build(rich with { Resources = [.. rich.Resources.Reverse()] });
        Assert.Equal(CentralDirectory(a.Bytes).Select(r => r.Name), CentralDirectory(reordered.Bytes).Select(r => r.Name));
    }

    [Fact]
    public void ChangedContentChangesBytesAndDigest()
    {
        var content = Rich();
        var a = CharacterPackBuilder.Build(content);
        var quiz = content.Resources.Single(r => r.Id == "quiz");
        var changed = CharacterPackBuilder.Build(content.With(quiz with { Bytes = Utf8("{\"questions\":[]}") }));
        Assert.NotEqual(a.Bytes, changed.Bytes);
        var renamed = CharacterPackBuilder.Build(content with { Metadata = content.Metadata with { Version = "2.1.1" } });
        Assert.NotEqual(a.Bytes, renamed.Bytes);
        using var pa = CharacterPack.Open(a.Bytes).Pack!;
        using var pc = CharacterPack.Open(changed.Bytes).Pack!;
        using var pr = CharacterPack.Open(renamed.Bytes).Pack!;
        Assert.NotEqual(pa.Digest, pc.Digest);
        Assert.NotEqual(pa.Digest, pr.Digest);
    }

    [Fact]
    public void DigestEqualsTheSdkDigest()
    {
        var content = Rich();
        var built = CharacterPackBuilder.Build(content);
        using var pack = CharacterPack.Open(built.Bytes).Pack!;
        Assert.Matches("^[0-9a-f]{64}$", pack.Digest);
        Assert.Equal(pack.Digest, PackageFiles.Validate(content, PackValidationLevel.Structure).Digest);
        // the digest depends on the manifest only: the same manifest in a differently compressed archive has the same digest
        var rewritten = Zip(CentralDirectory(built.Bytes).Select(r => (r.Name, Entries(built.Bytes)[r.Name])));
        var reopened = CharacterPack.Open(rewritten);
        Assert.True(reopened.Succeeded, reopened.Error?.ToString());
        Assert.Equal(pack.Digest, reopened.Pack!.Digest);
        reopened.Pack.Dispose();
    }

    [Fact]
    public void PrepareIsIdempotent()
    {
        var once = CharacterPackBuilder.Prepare(Rich());
        var twice = CharacterPackBuilder.Prepare(once);
        Assert.Equal(once.Items.Select(i => i.Path), twice.Items.Select(i => i.Path));
        Assert.Equal(CharacterPackBuilder.WriteManifest(once), CharacterPackBuilder.WriteManifest(twice));
        Assert.Equal(CharacterPackBuilder.Build(Rich()).Bytes, CharacterPackBuilder.Build(once).Bytes);
    }
}
