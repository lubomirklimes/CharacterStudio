using System.Text.Json;
using CharacterRuntime.Pack;
using CharacterStudio.Core.Packaging;
using Xunit;
using static CharacterStudio.Tests.PackageTestKit;

namespace CharacterStudio.Tests;

/// <summary>Resource items (CP §5.5, §8, §8.1) and language variants with selection (CP §6.2, §9).</summary>
public sealed class PackageResourceTests
{
    public static TheoryData<string, string, bool> MediaTypes => new()
    {
        { "image/png", "images/res.png", false },
        { "image/jpeg", "images/res.jpg", false },
        { "audio/wav", "audio/res.wav", true },
        { "audio/mpeg", "audio/res.mp3", false },
        { "text/plain", "docs/res.txt", true },
        { "text/markdown", "docs/res.md", true },
        { "application/json", "data/res.json", true },
    };

    [Theory]
    [MemberData(nameof(MediaTypes))]
    public void EveryMediaTypeIsWrittenAndAccepted(string type, string path, bool deflated)
    {
        Assert.Contains(type, PackageAssets.MediaTypes);
        var res = Resource("res", type, ValidBytes(type), durationMs: type == "audio/mpeg" ? Mp3EstimateMs(20) : null);
        var content = Simple().With(res);
        var built = CharacterPackBuilder.Build(content);
        var entry = built.Entries.Single(e => e.Item == res.Key);
        Assert.Equal(path, entry.Path);
        Assert.Equal(deflated, entry.Deflated);
        Assert.Equal(type, PackageAssets.MediaTypeFor(path));
        AssertValid(content, PackValidationLevel.Content);
        AssertValid(content, PackValidationLevel.Deep);
        Assert.Null(PackageAssets.DescribeResource(type, ValidBytes(type)).Problem);
    }

    public static TheoryData<string, byte[]> WrongBytes => new()
    {
        { "image/png", Utf8("not a png") },
        { "image/jpeg", Utf8("not a jpeg") },
        { "audio/wav", Utf8("RIFF but not really") },
        { "audio/mpeg", Utf8("not an mp3 at all") },
        { "text/plain", [0xC3, 0x28] },
        { "text/markdown", [0xFF, 0xFE, 0x41] },
        { "application/json", Utf8("{\"unterminated\": ") },
    };

    [Theory]
    [MemberData(nameof(WrongBytes))]
    public void WrongBytesAreContentTypeMismatchOnTheResource(string type, byte[] bytes)
    {
        var res = Resource("res", type, bytes, durationMs: type == "audio/mpeg" ? 1000 : null);
        var content = Simple().With(res);
        Assert.False(PackageFiles.Validate(content, PackValidationLevel.Structure).HasErrors);
        var v = PackageFiles.Validate(content, PackValidationLevel.Content);
        var d = AssertItemDiagnostic(v, PackCodes.ContentTypeMismatch, res);
        Assert.Equal(PackageDiagnosticSource.Content, d.Source);
        // the informational description flags obvious problems; it does not parse JSON (the SDK check is authoritative)
        if (type != "application/json") Assert.NotNull(PackageAssets.DescribeResource(type, bytes).Problem);
    }

    [Fact]
    public void JsonWithByteOrderMarkIsContentTypeMismatch()
    {
        var res = Resource("data", "application/json", [0xEF, 0xBB, 0xBF, .. Utf8("{}")]);
        AssertItemDiagnostic(PackageFiles.Validate(Simple().With(res), PackValidationLevel.Content), PackCodes.ContentTypeMismatch, res);
    }

    [Fact]
    public void Mp3WithoutDurationIsManifestInvalid()
    {
        var res = Resource("speech", "audio/mpeg", Mp3());
        var v = PackageFiles.Validate(Simple().With(res), PackValidationLevel.Structure);
        var d = AssertItemDiagnostic(v, PackCodes.ManifestInvalid, res);
        Assert.Equal(PackageDiagnosticSource.Structure, d.Source);
    }

    [Fact]
    public void DurationOnAnotherTypeIsManifestInvalid()
    {
        var res = Resource("speech", "audio/wav", Wav(), durationMs: 100);
        AssertItemDiagnostic(PackageFiles.Validate(Simple().With(res), PackValidationLevel.Structure), PackCodes.ManifestInvalid, res);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(600_001)]
    public void DurationOutOfRangeIsManifestInvalid(int ms)
    {
        var res = Resource("speech", "audio/mpeg", Mp3(), durationMs: ms);
        AssertItemDiagnostic(PackageFiles.Validate(Simple().With(res), PackValidationLevel.Structure), PackCodes.ManifestInvalid, res);
    }

    [Fact]
    public void DurationIsWrittenAsAnInteger()
    {
        var res = Resource("speech", "audio/mpeg", Mp3(), durationMs: 522);
        using var json = JsonDocument.Parse(CharacterPackBuilder.Build(Simple().With(res)).ManifestJson);
        var element = json.RootElement.GetProperty("resources")[0].GetProperty("durationMs");
        Assert.Equal(JsonValueKind.Number, element.ValueKind);
        Assert.Equal("522", element.GetRawText());
    }

    [Theory]
    [InlineData(1, 26)]
    [InlineData(20, 522)]
    [InlineData(100, 2612)]
    public void SuggestMp3DurationIsTheFrameWalkEstimate(int frames, int expected)
    {
        Assert.Equal(expected, Mp3EstimateMs(frames));
        Assert.Equal(expected, PackageAssets.SuggestMp3Duration(Mp3(frames)));
        var info = PackageAssets.DescribeResource("audio/mpeg", Mp3(frames));
        Assert.Equal(expected, info.DurationMs);
        Assert.Null(info.Problem);
    }

    [Fact]
    public void SuggestMp3DurationSkipsId3TagsAndRefusesBrokenFrames()
    {
        byte[] id3v2 = [(byte)'I', (byte)'D', (byte)'3', 3, 0, 0, 0, 0, 0, 5, 1, 2, 3, 4, 5];
        byte[] id3v1 = [(byte)'T', (byte)'A', (byte)'G', .. new byte[125]];
        Assert.Equal(522, PackageAssets.SuggestMp3Duration([.. id3v2, .. Mp3(20), .. id3v1]));
        Assert.Null(PackageAssets.SuggestMp3Duration(Mp3(20)[..^5]));      // the last frame is cut
        Assert.Null(PackageAssets.SuggestMp3Duration(Utf8("hello")));
        Assert.Null(PackageAssets.SuggestMp3Duration([]));

        // the SDK accepts the same bytes with the suggested duration
        var res = Resource("speech", "audio/mpeg", [.. id3v2, .. Mp3(20), .. id3v1], durationMs: 522);
        AssertValid(Simple().With(res), PackValidationLevel.Deep);
    }

    /// <summary>
    /// The suggestion must agree with the SDK's content check (CP §8): a frame header with the reserved emphasis value 2 is not valid, and
    /// an ID3v2 tag must be version 2–4. PackageAssets.EstimateMp3 uses MpegAudioFrames.TryHeader without the emphasis rule and accepts
    /// any ID3 version, so it suggests 522 ms (and DescribeResource reports no problem) for bytes the SDK refuses as content-type-mismatch.
    /// </summary>
    [Fact]
    public void SuggestMp3DurationRefusesWhatTheSdkRefuses()
    {
        byte[] emphasis = Mp3(20);
        for (int i = 0; i < 20; i++) emphasis[i * 417 + 3] = 0x02;
        byte[] id3v5 = [(byte)'I', (byte)'D', (byte)'3', 5, 0, 0, 0, 0, 0, 0, .. Mp3(20)];
        foreach (byte[] bytes in new[] { emphasis, id3v5 })
        {
            var res = Resource("speech", "audio/mpeg", bytes, durationMs: 522);
            AssertItemDiagnostic(PackageFiles.Validate(Simple().With(res), PackValidationLevel.Content), PackCodes.ContentTypeMismatch, res);
            Assert.Null(PackageAssets.SuggestMp3Duration(bytes));
            Assert.NotNull(PackageAssets.DescribeResource("audio/mpeg", bytes).Problem);
        }
    }

    [Fact]
    public void Mp3DurationFarFromEstimateIsAWarningAtDeep()
    {
        var res = Resource("speech", "audio/mpeg", Mp3(20), durationMs: 5000);
        var content = Simple().With(res);
        AssertValid(content, PackValidationLevel.Content);
        var v = PackageFiles.Validate(content, PackValidationLevel.Deep);
        Assert.False(v.HasErrors, Describe(v.Diagnostics));
        var d = AssertItemDiagnostic(v, PackCodes.AudioDurationMismatch, res);
        Assert.Equal(PackSeverity.Warning, d.Severity);
        Assert.Equal(PackageDiagnosticSource.Deep, d.Source);
    }

    [Fact]
    public void Mp3FramesThatDoNotTileAreContentTypeMismatchAtDeep()
    {
        // the content check of §8 (two headers) passes, the frame walk of §8.1 does not
        var res = Resource("speech", "audio/mpeg", [.. Mp3(3), 1, 2, 3], durationMs: 78);
        var content = Simple().With(res);
        Assert.Null(PackageAssets.SuggestMp3Duration(res.Bytes.Span));
        var v = PackageFiles.Validate(content, PackValidationLevel.Deep);
        AssertItemDiagnostic(v, PackCodes.ContentTypeMismatch, res);
    }

    [Theory]
    [InlineData(8, 800, 8000, 100)]
    [InlineData(16, 1600, 8000, 200)]
    [InlineData(16, 11025, 22050, 500)]
    public void WavDurationIsReported(int bits, int samples, int rate, int expectedMs)
    {
        byte[] wav = Wav(samples, rate, bits);
        var info = PackageAssets.DescribeResource("audio/wav", wav);
        Assert.Null(info.Problem);
        Assert.Equal(expectedMs, info.DurationMs);
        Assert.Contains($"{rate} Hz", info.Summary);
        AssertValid(Simple().With(Resource("clip", "audio/wav", wav)), PackValidationLevel.Content);
    }

    [Fact]
    public void ResourceDescriptionsSummarizeBytes()
    {
        Assert.StartsWith("PNG 1 × 1", PackageAssets.DescribeResource("image/png", Png()).Summary);
        Assert.Null(PackageAssets.DescribeResource("image/jpeg", Jpeg()).Problem);
        Assert.StartsWith("2 line(s)", PackageAssets.DescribeResource("text/plain", Utf8("a\nb")).Summary);
        Assert.Equal("image/jpeg", PackageAssets.MediaTypeFor("X.JPEG"));
        Assert.Equal("text/markdown", PackageAssets.MediaTypeFor("readme.markdown"));
        Assert.Null(PackageAssets.MediaTypeFor("page.html"));
    }

    [Fact]
    public void UnknownMediaTypeIsUnsupportedMediaType()
    {
        var res = Resource("page", "text/html", Utf8("<p>hi</p>"));
        Assert.Equal("data/page.json", CharacterPackBuilder.DerivePath(res));
        var v = PackageFiles.Validate(Simple().With(res), PackValidationLevel.Structure);
        AssertItemDiagnostic(v, PackCodes.UnsupportedMediaType, res);
    }

    // ───────────────────────── localization ─────────────────────────

    static PackageContent Localized(bool neutral)
    {
        var content = Simple() with { Metadata = Simple().Metadata with { Languages = ["en", "cs", "de-CH"] } };
        content = content.With(Resource("greeting", "text/plain", Utf8("Hello"), "en"))
            .With(Resource("greeting", "text/plain", Utf8("Ahoj"), "cs"))
            .With(Resource("greeting", "text/plain", Utf8("Grüezi"), "de-CH"));
        return neutral ? content.With(Resource("greeting", "text/plain", Utf8("Hi (neutral)"))) : content;
    }

    [Fact]
    public void LanguageVariantsAreWrittenWithLowercaseFolders()
    {
        var built = CharacterPackBuilder.Build(Localized(neutral: true));
        Assert.Equal(
            ["docs/cs/greeting.txt", "docs/de-ch/greeting.txt", "docs/en/greeting.txt", "docs/greeting.txt"],
            built.Written.Resources.Select(r => r.Path!).Order(StringComparer.Ordinal));
        using var json = JsonDocument.Parse(built.ManifestJson);
        Assert.Equal(["en", "cs", "de-CH"], json.RootElement.GetProperty("languages").EnumerateArray().Select(e => e.GetString()));
        // the tag is written as given; only the folder is lowercase
        Assert.Contains(json.RootElement.GetProperty("resources").EnumerateArray(), r => r.TryGetProperty("language", out var l) && l.GetString() == "de-CH");
        AssertValid(Localized(neutral: true), PackValidationLevel.Deep);
    }

    [Theory]
    [InlineData(new[] { "de-CH" }, "Grüezi")]
    [InlineData(new[] { "DE-ch" }, "Grüezi")]
    [InlineData(new[] { "de-CH-1996" }, "Grüezi")]
    [InlineData(new[] { "cs-CZ" }, "Ahoj")]
    [InlineData(new[] { "fr", "cs" }, "Ahoj")]
    [InlineData(new[] { "de" }, "Hi (neutral)")]
    [InlineData(new[] { "fr" }, "Hi (neutral)")]
    public void SelectionFallsBackToTheNeutralVariant(string[] preferred, string expected)
        => Assert.Equal(expected, Select(Localized(neutral: true), preferred));

    [Theory]
    [InlineData(new[] { "de" }, "Hello")]
    [InlineData(new[] { "fr" }, "Hello")]
    [InlineData(new[] { "de-CH" }, "Grüezi")]
    public void WithoutNeutralSelectionFallsBackToTheFirstPackageLanguage(string[] preferred, string expected)
        => Assert.Equal(expected, Select(Localized(neutral: false), preferred));

    [Fact]
    public void FirstPackageLanguageFallbackFollowsTheLanguagesOrder()
    {
        var content = Localized(neutral: false) with { Metadata = Localized(neutral: false).Metadata with { Languages = ["cs", "en", "de-CH"] } };
        Assert.Equal("Ahoj", Select(content, ["fr"]));
        Assert.Equal("Ahoj", Select(content, null));   // default preferences: the package languages
    }

    [Fact]
    public void MissingTranslationOfOneIdFallsBack()
    {
        // "farewell" exists only in cs and neutral; "only-cs" only in cs
        var content = Localized(neutral: false)
            .With(Resource("farewell", "text/plain", Utf8("Bye (neutral)")))
            .With(Resource("farewell", "text/plain", Utf8("Nashle"), "cs"))
            .With(Resource("only-cs", "text/plain", Utf8("Jen česky"), "cs"));
        Assert.Equal("Bye (neutral)", Select(content, ["en"], "farewell"));
        Assert.Equal("Nashle", Select(content, ["cs"], "farewell"));
        Assert.Equal("Jen česky", Select(content, ["en"], "only-cs"));
        AssertValid(content, PackValidationLevel.Deep);

        using var pack = PackageValidation.OpenSnapshot(content, out _, out _)!;
        Assert.Null(pack.SelectResource("missing", ["en"]));
    }

    static string Select(PackageContent content, string[]? preferred, string id = "greeting")
    {
        using var pack = PackageValidation.OpenSnapshot(content, out var written, out string? problem);
        Assert.True(pack is not null, problem);
        Assert.NotNull(written);
        var entry = pack.SelectResource(id, preferred);
        Assert.NotNull(entry);
        var read = pack.ReadResource(id, preferred);
        Assert.True(read.Succeeded, read.Error?.ToString());
        Assert.Equal(entry.Path, read.Entry!.Path);
        return PackageAssets.DecodeText(read.Bytes.Span);
    }

    [Theory]
    [InlineData("und")]
    [InlineData("UND")]
    [InlineData("x-private")]
    [InlineData("en_US")]
    [InlineData("e")]
    [InlineData("en--us")]
    [InlineData("")]
    public void InvalidVariantTagsAreRefusedByAuthoring(string tag)
    {
        var res = Resource("greeting", "text/plain", Utf8("x"), tag);
        var content = Localized(neutral: false).With(res);
        var d = Assert.Single(PackageValidation.Authoring(content));
        Assert.Equal("invalid-language", d.Code);
        Assert.Equal(res.Key, d.Item);
        Assert.True(PackageFiles.Validate(content, PackValidationLevel.Structure).HasErrors);
        Assert.Null(PackageValidation.OpenSnapshot(content, out _, out string? problem));
        Assert.NotNull(problem);
    }

    [Fact]
    public void WellShapedButMalformedTagIsRefusedByTheSdk()
    {
        // "en-a" passes the quick shape check but is not an RFC 5646 langtag (a singleton needs a subtag)
        Assert.True(PackageValidation.HasLanguageTagShape("en-a"));
        var res = Resource("greeting", "text/plain", Utf8("x"), "en-a");
        var content = Localized(neutral: false) with { Metadata = Localized(neutral: false).Metadata with { Languages = ["en", "cs", "de-CH", "en-a"] } };
        var v = PackageFiles.Validate(content.With(res), PackValidationLevel.Structure);
        Assert.True(v.HasErrors);
        Assert.Contains(v.Diagnostics, d => d.Code == PackCodes.ManifestInvalid);
    }

    [Fact]
    public void UndInPackageLanguagesIsRefusedByTheSdk()
    {
        // CharacterRuntime.Pack 1.0.0 refuses "und" in the package languages too (CP §5.2 names ["und"] only as the default)
        var content = Simple() with { Metadata = Simple().Metadata with { Languages = ["und"] } };
        var d = Assert.Single(PackageFiles.Validate(content, PackValidationLevel.Structure).Diagnostics, d => d.IsError);
        Assert.Equal(PackCodes.ManifestInvalid, d.Code);
        Assert.Equal("/languages/0", d.Location);
        Assert.Null(d.Item);
    }

    [Fact]
    public void DuplicateIdAndLanguageIsDuplicateId()
    {
        var first = Resource("greeting", "text/plain", Utf8("Ahoj"), "cs");
        var second = Resource("greeting", "text/plain", Utf8("Nazdar"), "CS");
        var content = Localized(neutral: false).Without(Localized(neutral: false).Resources[1].Key).With(first).With(second);
        var v = PackageFiles.Validate(content, PackValidationLevel.Structure);
        Assert.Contains(v.Diagnostics, d => d.Code == PackCodes.DuplicateId && d.Item == second.Key);
    }

    [Fact]
    public void DuplicateScriptIdIsDuplicateId()
    {
        var second = Script("intro", MainScript);
        var v = PackageFiles.Validate(Simple().With(second), PackValidationLevel.Structure);
        AssertItemDiagnostic(v, PackCodes.DuplicateId, second);
    }

    [Fact]
    public void VariantLanguageNotInLanguagesIsManifestInvalid()
    {
        var res = Resource("greeting", "text/plain", Utf8("Hallo"), "de");
        var v = PackageFiles.Validate(Localized(neutral: false).With(res), PackValidationLevel.Structure);
        var d = AssertItemDiagnostic(v, PackCodes.ManifestInvalid, res);
        Assert.Equal(PackageDiagnosticSource.Structure, d.Source);
    }

    [Fact]
    public void VariantsWithDifferentTypesAreManifestInvalid()
    {
        var res = Resource("greeting", "text/markdown", Utf8("# Ahoj"), "cs");
        var baseContent = Localized(neutral: false);
        var content = baseContent.Without(baseContent.Resources[1].Key).With(res);
        var v = PackageFiles.Validate(content, PackValidationLevel.Structure);
        Assert.Contains(v.Diagnostics, d => d.Code == PackCodes.ManifestInvalid && d.Item is not null);
    }

    [Fact]
    public void ScriptVariantsWithDifferentEntriesAreManifestInvalid()
    {
        var content = Simple() with { Metadata = Simple().Metadata with { Languages = ["en", "cs"] } };
        var en = Script("intro", MainScript, "en");
        var cs = Script("intro", MainScript.Replace("Main", "Hlavni", StringComparison.Ordinal), "cs");
        var v = PackageFiles.Validate(content with { Scripts = [en, cs] }, PackValidationLevel.Structure);
        Assert.Contains(v.Diagnostics, d => d.Code == PackCodes.ManifestInvalid && (d.Item == cs.Key || d.Item == en.Key));
    }
}
