using System.Text;
using CharacterRuntime.Pack;
using CharacterStudio.Core.Packaging;
using Xunit;
using static CharacterStudio.Tests.PackageTestKit;

namespace CharacterStudio.Tests;

/// <summary>Opening, saving and building <c>.charpack</c> files (<see cref="PackageFiles"/>): SDK validation of the written file, atomic
/// replacement, protected directories, round trips and opening packages this version does not write.</summary>
public sealed class PackageFilesTests : PackageTempFolder
{
    [Fact]
    public void RichPackageIsValidAtAllThreeLevels()
    {
        var content = Rich();
        foreach (var level in new[] { PackValidationLevel.Structure, PackValidationLevel.Content, PackValidationLevel.Deep })
        {
            var v = AssertValid(content, level);
            Assert.Empty(v.Diagnostics);
            Assert.Equal(0, v.TotalDiagnostics);
        }
        string path = Output();
        var built = PackageFiles.Build(content, path);
        Assert.True(built.Succeeded, built.Failure + Describe(built.Diagnostics));
        Assert.Equal(PackValidationResult.Valid, built.Report!.Result);
        Assert.Equal((2, 3, 9), (built.Characters, built.Scripts, built.Resources));
        Assert.Equal(new FileInfo(path).Length, built.Size);

        // the SDK itself, on the file on disk, at all three levels with the script checker
        var opened = CharacterPack.Open(path);
        Assert.True(opened.Succeeded, opened.Error?.ToString());
        using var pack = opened.Pack!;
        Assert.Equal(pack.Digest, built.Digest);
        foreach (var level in new[] { PackValidationLevel.Structure, PackValidationLevel.Content, PackValidationLevel.Deep })
        {
            var report = pack.Validate(level, new CharacterRuntime.ScriptPack.ScriptPackChecker());
            Assert.Equal(PackValidationResult.Valid, report.Result);
            Assert.Empty(report.Diagnostics);
        }
        // without a script checker the scripts are unchecked
        Assert.Equal(PackValidationResult.ValidUnchecked, pack.Validate(PackValidationLevel.Content).Result);
    }

    [Fact]
    public void OpenThenRebuildPreservesEverything()
    {
        var original = Rich();
        string first = Output("first.charpack");
        var built = PackageFiles.Build(original, first);
        Assert.True(built.Succeeded, built.Failure);

        var opened = PackageFiles.Open(first);
        Assert.True(opened.Succeeded, opened.Error?.ToString());
        Assert.Empty(opened.Notes);
        Assert.Empty(opened.Warnings);
        Assert.Null(opened.ReadOnlyReason);
        var c = opened.Content!;

        var m = c.Metadata; var o = original.Metadata;
        Assert.Equal(o.FormatVersion, m.FormatVersion);
        Assert.Equal(o.Id, m.Id);
        Assert.Equal(o.Version, m.Version);
        Assert.True(o.Name.ContentEquals(m.Name));
        Assert.True(o.Description!.ContentEquals(m.Description));
        Assert.Equal(o.Authors, m.Authors!);
        Assert.Equal(o.Copyright, m.Copyright);
        Assert.Equal(o.License, m.License);
        Assert.Equal(o.LicenseText, m.LicenseText);
        Assert.Equal(o.Languages, m.Languages!);
        Assert.Equal((o.Preview, o.Icon, o.DefaultCharacter, o.DefaultScript), (m.Preview, m.Icon, m.DefaultCharacter, m.DefaultScript));
        Assert.Equal(o.RequiredScriptVersion, m.RequiredScriptVersion);

        var written = CharacterPackBuilder.Prepare(original);
        Assert.Equal(original.Characters.Count, c.Characters.Count);
        for (int i = 0; i < c.Characters.Count; i++)
        {
            var (a, b) = (written.Characters[i], c.Characters[i]);
            Assert.Equal((a.Id, a.Path, a.Guid, a.Preview, a.Icon), (b.Id, b.Path, b.Guid, b.Preview, b.Icon));
            Assert.Equal(a.Bytes.ToArray(), b.Bytes.ToArray());
            Assert.Equal(a.Name is null, b.Name is null);
            if (a.Name is not null) Assert.True(a.Name.ContentEquals(b.Name));
            if (a.Description is not null) Assert.True(a.Description.ContentEquals(b.Description));
            Assert.Equal(a.Languages ?? [], b.Languages ?? []);
            Assert.Equal(PackageItemOrigin.Package, b.Origin);
            Assert.NotEqual(a.Key, b.Key);
        }
        Assert.Equal(original.Scripts.Count, c.Scripts.Count);
        for (int i = 0; i < c.Scripts.Count; i++)
        {
            var (a, b) = (written.Scripts[i], c.Scripts[i]);
            Assert.Equal((a.Id, a.Language, a.Path), (b.Id, b.Language, b.Path));
            Assert.Equal(a.Bytes.ToArray(), b.Bytes.ToArray());
            Assert.Equal(a.Entries, b.Entries);
            Assert.Equal(a.HostCharacters, b.HostCharacters);
            Assert.Equal(a.HostObjects, b.HostObjects);
            Assert.True(b.DeriveDeclarations);
            Assert.True(a.Title is null ? b.Title is null : a.Title.ContentEquals(b.Title));
        }
        Assert.Equal(original.Resources.Count, c.Resources.Count);
        for (int i = 0; i < c.Resources.Count; i++)
        {
            var (a, b) = (written.Resources[i], c.Resources[i]);
            Assert.Equal((a.Id, a.Language, a.Path, a.Type, a.DurationMs), (b.Id, b.Language, b.Path, b.Type, b.DurationMs));
            Assert.Equal(a.Bytes.ToArray(), b.Bytes.ToArray());
            Assert.True(a.Description is null ? b.Description is null : a.Description.ContentEquals(b.Description));
        }
        Assert.Equal(original.WriteEmptyScripts, c.WriteEmptyScripts);
        Assert.Equal(original.WriteEmptyResources, c.WriteEmptyResources);

        string second = Output("second.charpack");
        var rebuilt = PackageFiles.Build(c, second);
        Assert.True(rebuilt.Succeeded, rebuilt.Failure);
        Assert.Equal(built.Digest, rebuilt.Digest);
        Assert.Equal(File.ReadAllBytes(first), File.ReadAllBytes(second));
    }

    /// <summary>
    /// A character's <c>languages</c> may be an empty list (CP §5.3: "at most 64"). PackageFiles.Open maps an empty list to null
    /// (<c>c.Languages.Count == 0 ? null : ...</c>) without checking whether the member was declared, so the member is dropped on a
    /// rebuild and the package digest changes (the top-level members use <c>Declares</c> for exactly this).
    /// </summary>
    [Fact]
    public void DeclaredEmptyCharacterLanguagesSurviveARoundTrip()
    {
        var content = Simple() with { Characters = [Panda() with { Languages = [] }] };
        string first = Output("first.charpack");
        var built = PackageFiles.Build(content, first);
        Assert.True(built.Succeeded, built.Failure);
        var opened = PackageFiles.Open(first).Content!;
        Assert.NotNull(opened.Characters[0].Languages);
        Assert.Empty(opened.Characters[0].Languages!);
        Assert.Equal(built.Digest, PackageFiles.Build(opened, Output("second.charpack")).Digest);
    }

    [Fact]
    public void SaveAcceptsContentProblemsButBuildDoesNot()
    {
        var res = Resource("logo", "image/png", Utf8("not a png"));
        var content = Simple().With(res);
        string doc = Output("doc.charpack");
        var saved = PackageFiles.Save(content, doc);
        Assert.True(saved.Succeeded, saved.Failure);
        Assert.True(File.Exists(doc));
        Assert.NotNull(saved.Digest);

        var built = PackageFiles.Build(content, Output("release.charpack"));
        Assert.False(built.Succeeded);
        Assert.Contains(built.Diagnostics, d => d.Code == PackCodes.ContentTypeMismatch && d.Item == res.Key);
        Assert.Equal(PackValidationResult.Invalid, built.Report!.Result);
        Assert.False(File.Exists(Output("release.charpack")));
    }

    [Fact]
    public void FailedBuildLeavesTheExistingOutputAndNoTemporaryFile()
    {
        string path = Output();
        byte[] previous = Encoding.ASCII.GetBytes("previous release, not a zip");
        File.WriteAllBytes(path, previous);
        var broken = Simple().With(Script("broken", MissingCharacterScript));
        var result = PackageFiles.Build(broken, path);
        Assert.False(result.Succeeded);
        Assert.NotNull(result.Failure);
        Assert.Contains(result.Diagnostics, d => d.Code == PackCodes.ScriptReference);
        Assert.Equal(previous, File.ReadAllBytes(path));
        Assert.Equal(["out.charpack"], FilesInTemp());

        // an authoring error also leaves it
        var invalid = Simple().With(Resource("Bad", "text/plain", Utf8("x")));
        Assert.False(PackageFiles.Build(invalid, path).Succeeded);
        Assert.False(PackageFiles.Save(invalid, path).Succeeded);
        Assert.Equal(previous, File.ReadAllBytes(path));
        Assert.Equal(["out.charpack"], FilesInTemp());
    }

    [Fact]
    public void SuccessfulBuildReplacesTheExistingOutput()
    {
        string path = Output();
        File.WriteAllBytes(path, [1, 2, 3]);
        var result = PackageFiles.Build(Simple(), path);
        Assert.True(result.Succeeded, result.Failure);
        Assert.Equal(CharacterPackBuilder.Build(Simple()).Bytes, File.ReadAllBytes(path));
        Assert.Equal(["out.charpack"], FilesInTemp());
    }

    [Fact]
    public void SaveAndBuildIntoAProtectedDirectoryAreRefused()
    {
        string protectedOutput = ProtectedTestRoot.Inside("sub", "pack.charpack");
        string direct = ProtectedTestRoot.Inside("direct.charpack");
        foreach (string target in new[] { protectedOutput, direct })
        {
            var saved = PackageFiles.Save(Simple(), target);
            Assert.False(saved.Succeeded);
            Assert.Contains("protected", saved.Failure, StringComparison.OrdinalIgnoreCase);
            var built = PackageFiles.Build(Simple(), target);
            Assert.False(built.Succeeded);
            Assert.False(File.Exists(target));
        }
        Assert.False(Directory.Exists(ProtectedTestRoot.Inside("sub")));
        Assert.Empty(Directory.GetFiles(ProtectedTestRoot.Root, "*.charpack", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(ProtectedTestRoot.Root, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public void OutputEqualToASourceFileIsRefused()
    {
        string path = Output("source.charpack");
        File.WriteAllBytes(path, [9, 9, 9]);
        foreach (string source in new[] { path, path.ToUpperInvariant(), Path.Combine(Temp, ".", "source.charpack") })
        {
            var result = PackageFiles.Build(Simple(), path, sourceFiles: [Output("other.acs"), source]);
            if (!OperatingSystem.IsWindows() && source == path.ToUpperInvariant()) continue;
            Assert.False(result.Succeeded, source);
            Assert.Contains("source file", result.Failure, StringComparison.Ordinal);
            Assert.False(PackageFiles.Save(Simple(), path, sourceFiles: [source]).Succeeded);
        }
        Assert.Equal([9, 9, 9], File.ReadAllBytes(path));
        // an unrelated source does not block
        Assert.True(PackageFiles.Build(Simple(), path, sourceFiles: [Output("other.charpack")]).Succeeded);
    }

    [Theory]
    [InlineData("out.zip")]
    [InlineData("out")]
    public void OutputMustHaveThePackageExtension(string name)
    {
        var result = PackageFiles.Save(Simple(), Output(name));
        Assert.False(result.Succeeded);
        Assert.Empty(FilesInTemp());
    }

    [Fact]
    public void OutputThatIsAFolderIsRefused()
    {
        Directory.CreateDirectory(Output("folder.charpack"));
        Assert.False(PackageFiles.Build(Simple(), Output("folder.charpack")).Succeeded);
        Assert.Empty(FilesInTemp());
    }

    [Fact]
    public void BuildCreatesTheOutputFolder()
    {
        string path = Path.Combine(Temp, "a", "b", "pack.charpack");
        Assert.True(PackageFiles.Build(Simple(), path).Succeeded);
        Assert.True(File.Exists(path));
        Assert.Single(Directory.GetFiles(Path.Combine(Temp, "a", "b")));
    }

    [Fact]
    public void RepeatedBuildsAreIdenticalAndLeaveNoTemporaryFiles()
    {
        var content = Rich();
        string path = Output();
        byte[]? first = null;
        string? digest = null;
        for (int i = 0; i < 20; i++)
        {
            var result = PackageFiles.Build(content, path);
            Assert.True(result.Succeeded, result.Failure);
            byte[] bytes = File.ReadAllBytes(path);
            first ??= bytes;
            digest ??= result.Digest;
            Assert.Equal(first, bytes);
            Assert.Equal(digest, result.Digest);
            Assert.Equal(["out.charpack"], FilesInTemp());
        }
        Assert.Empty(Directory.GetFiles(Temp, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public void CancelledBuildWritesNothing()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => PackageFiles.Build(Simple(), Output(), cancellation: cts.Token));
        Assert.Empty(FilesInTemp());
    }

    // ───────────────────────── opening packages CharacterStudio did not write ─────────────────────────

    [Fact]
    public void EntryBytesThatDoNotMatchTheManifestAreNotes()
    {
        var built = CharacterPackBuilder.Build(Rich());
        var entries = Entries(built.Bytes);
        // same size, other bytes: the archive passes open (§10.1, §10.3), the SHA-256 differs
        byte[] quiz = entries["data/quiz.json"];
        byte[] tampered = (byte[])quiz.Clone();
        tampered[^2] ^= 0x01;
        entries["data/quiz.json"] = tampered;
        string path = Output("tampered.charpack");
        File.WriteAllBytes(path, Zip(CentralDirectory(built.Bytes).Select(r => (r.Name, entries[r.Name]))));

        var sdk = CharacterPack.Open(path);
        Assert.True(sdk.Succeeded, sdk.Error?.ToString());
        Assert.Contains(sdk.Pack!.Validate(PackValidationLevel.Content).Diagnostics, d => d.Code == PackCodes.Integrity && d.Path == "data/quiz.json");
        sdk.Pack.Dispose();

        var opened = PackageFiles.Open(path);
        Assert.True(opened.Succeeded, opened.Error?.ToString());
        var note = Assert.Single(opened.Notes);
        Assert.StartsWith("data/quiz.json:", note);
        // the bytes are kept as they are
        Assert.Equal(tampered, opened.Content!.Resources.Single(r => r.Id == "quiz").Bytes.ToArray());
        // rebuilding declares the actual hash
        var rebuilt = CharacterPackBuilder.Build(opened.Content);
        Assert.Contains(rebuilt.Entries, e => e.Path == "data/quiz.json" && e.Sha256 == CharacterPackBuilder.Sha256(tampered));
    }

    [Fact]
    public void ArchiveTheSdkRefusesDoesNotOpen()
    {
        string path = Output("broken.charpack");
        File.WriteAllBytes(path, Zip([("readme.txt", Utf8("no manifest"))]));
        var opened = PackageFiles.Open(path);
        Assert.False(opened.Succeeded);
        Assert.Null(opened.Content);
        Assert.Equal(PackCodes.MissingManifest, opened.Error!.Code);

        File.WriteAllBytes(path, Utf8("not a zip"));
        Assert.False(PackageFiles.Open(path).Succeeded);
    }

    [Fact]
    public void NewerMinorFormatOpensReadOnlyWithWarnings()
    {
        var built = CharacterPackBuilder.Build(Simple());
        string manifest = built.ManifestJson
            .Replace("\"characterpack\": \"1.0\"", "\"characterpack\": \"1.1\"", StringComparison.Ordinal)
            .Replace("\"characters\": [", "\"futureMember\": { \"x\": 1 },\n  \"characters\": [", StringComparison.Ordinal);
        Assert.Contains("1.1", manifest);
        var entries = Entries(built.Bytes);
        entries["characterpack.json"] = Utf8(manifest);
        string path = Output("newer.charpack");
        File.WriteAllBytes(path, Zip(CentralDirectory(built.Bytes).Select(r => (r.Name, entries[r.Name]))));

        var sdk = CharacterPack.Open(path);
        Assert.True(sdk.Succeeded, sdk.Error?.ToString());
        Assert.Contains(sdk.Warnings, w => w.Code == PackCodes.UnknownMember);
        Assert.True(sdk.Pack!.Manifest.IsNewerMinorVersion);
        sdk.Pack.Dispose();

        var opened = PackageFiles.Open(path);
        Assert.True(opened.Succeeded, opened.Error?.ToString());
        Assert.NotNull(opened.ReadOnlyReason);
        Assert.Contains("1.1", opened.ReadOnlyReason);
        Assert.Contains(opened.Warnings, w => w.Code == PackCodes.UnknownMember);
        Assert.Equal("1.1", opened.Content!.Metadata.FormatVersion);
        Assert.Empty(opened.Notes);
        // still inspectable and validatable
        Assert.Equal(["panda"], opened.Content.Characters.Select(c => c.Id));
    }

    [Fact]
    public void UnsupportedMajorVersionDoesNotOpen()
    {
        var built = CharacterPackBuilder.Build(Simple());
        var entries = Entries(built.Bytes);
        entries["characterpack.json"] = Utf8(built.ManifestJson.Replace("\"characterpack\": \"1.0\"", "\"characterpack\": \"2.0\"", StringComparison.Ordinal));
        string path = Output("v2.charpack");
        File.WriteAllBytes(path, Zip(CentralDirectory(built.Bytes).Select(r => (r.Name, entries[r.Name]))));
        var opened = PackageFiles.Open(path);
        Assert.False(opened.Succeeded);
        Assert.Equal(PackCodes.UnsupportedVersion, opened.Error!.Code);
    }

    [Fact]
    public void ArchiveWithDirectoryEntriesOpensAndRebuildsWithoutThem()
    {
        var built = CharacterPackBuilder.Build(Simple());
        var entries = Entries(built.Bytes);
        var list = new List<(string, byte[])> { ("characterpack.json", entries["characterpack.json"]), ("characters/", []), ("scripts/", []) };
        list.AddRange(entries.Where(e => e.Key != "characterpack.json").Select(e => (e.Key, e.Value)));
        string path = Output("dirs.charpack");
        File.WriteAllBytes(path, Zip(list));
        var opened = PackageFiles.Open(path);
        Assert.True(opened.Succeeded, opened.Error?.ToString());
        Assert.Empty(opened.Notes);
        var rebuilt = CharacterPackBuilder.Build(opened.Content!);
        Assert.DoesNotContain(CentralDirectory(rebuilt.Bytes), r => r.Name.EndsWith('/'));
        Assert.Equal(built.Bytes, rebuilt.Bytes);
    }
}
