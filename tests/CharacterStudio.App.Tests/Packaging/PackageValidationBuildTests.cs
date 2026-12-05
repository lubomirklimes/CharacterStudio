using System.IO;
using CharacterRuntime.Pack;
using CharacterStudio.Core.Packaging;
using Xunit;
using static CharacterStudio.App.Tests.PackageFixtures;

namespace CharacterStudio.App.Tests;

/// <summary>Validation in the Package workspace (automatic structure validation, outdated results, explicit content and deep levels,
/// navigation from diagnostics) and Build CharacterPack (output, counts, failures that leave the output untouched, protected folders).</summary>
public sealed class PackageValidationBuildTests
{
    const string Good = "Version 1.0\r\n\r\nDim O As Character\r\n\r\nPublic Sub Main()\r\n    Set O = LoadCharacter(\"owl\")\r\n    O.Show\r\n    O.Play \"Wave\"\r\nEnd Sub\r\n";
    const string MissingCharacter = "Version 1.0\r\n\r\nDim O As Character\r\n\r\nPublic Sub Main()\r\n    Set O = LoadCharacter(\"nobody\")\r\n    O.Show\r\nEnd Sub\r\n";
    const string Semantic = "Version 1.0\r\n\r\nPublic Sub Main()\r\n    Dim n As Long\r\n    n = undefinedName + 1\r\nEnd Sub\r\n";

    static async Task<PackageScript> Valid(Harness h, Temp temp)
    {
        await h.NewAsync();
        h.Packages.AddCharacter(temp.Write("owl.acs", Acs(OwlGuid)));
        h.Packages.AddResource(temp.Text("greeting.txt", "Hello"));
        h.Packages.AddResource(temp.Write("hello-audio.mp3", Mp3(20)));
        return h.Packages.AddScriptBytes(Utf8(Good), "intro", PackageItemOrigin.Editor, null)!;
    }

    [UiFact]
    public async Task StructureIsValidatedAutomaticallyAndOlderResultsAreMarkedOutdated()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await Valid(h, temp);
        await Until(() => h.Packages.ValidationSummary.StartsWith("Structure", StringComparison.Ordinal));   // automatic, after the edits settle
        Assert.Contains("valid", h.Packages.ValidationSummary);
        Assert.Empty(h.Packages.Diagnostics);

        // an invalid package id: structure errors appear automatically
        h.Packages.Edit(c => c with { Metadata = c.Metadata with { Id = "Bad Id" } }, "bad id");
        await Until(() => h.Packages.Diagnostics.Any(d => d.IsError && !d.IsStale));
        Assert.Contains("not valid", h.Packages.ValidationSummary);
        Assert.Equal(PackageSeverityOf(h), PackSeverity.Error);

        // the next edit marks them outdated at once; the automatic check replaces them
        h.Packages.Edit(c => c with { Metadata = c.Metadata with { Id = "org.example.fixed" } }, "fixed id");
        Assert.All(h.Packages.Diagnostics, d => Assert.True(d.IsStale));
        Assert.NotEmpty(h.Packages.Diagnostics);
        Assert.StartsWith("Outdated", h.Packages.ValidationSummary);
        Assert.Null(h.Packages.Tree[0].Badge);
        await Until(() => h.Packages.Diagnostics.Count == 0 && h.Packages.ValidationSummary.StartsWith("Structure", StringComparison.Ordinal));
    }

    static PackSeverity? PackageSeverityOf(Harness h) => h.Packages.Tree[0].Badge;

    [UiFact]
    public async Task ContentAndDeepLevelsAndNavigationToItemsAndScriptLines()
    {
        using var temp = new Temp();
        using var h = new Harness();
        var good = await Valid(h, temp);
        foreach (var level in new[] { PackValidationLevel.Structure, PackValidationLevel.Content, PackValidationLevel.Deep })
        {
            var v = await h.Packages.ValidateAsync(level);
            Assert.True(v!.Result == PackValidationResult.Valid, level + ": " + string.Join("; ", v.Diagnostics.Select(d => d.Code + " " + d.Message)));
            Assert.StartsWith(level.ToString(), h.Packages.ValidationSummary);
        }

        var bad = h.Packages.AddScriptBytes(Utf8(Semantic), "broken", PackageItemOrigin.Editor, null)!;
        var structure = await h.Packages.ValidateAsync(PackValidationLevel.Structure);
        Assert.False(structure!.HasErrors);                                            // a semantic script error is not a structure problem
        var deep = await h.Packages.ValidateAsync(PackValidationLevel.Deep);
        Assert.Equal(PackValidationResult.Invalid, deep!.Result);
        var row = h.Packages.Diagnostics.First(d => d.IsError && d.Diagnostic.Item == bad.Key);
        Assert.False(row.IsStale);
        Assert.Equal("script broken", row.Item);
        Assert.True(row.Diagnostic.HasSourcePosition, row.Code + " " + row.Message);
        Assert.Equal(5, row.Diagnostic.Line);
        var node = h.Packages.Tree[0].Children[1].Children.Single(n => n.Item == bad.Key);
        Assert.True(node.HasError);
        Assert.Null(h.Packages.Tree[0].Children[1].Children.Single(n => n.Item == good.Key).Badge);

        // navigating to a script diagnostic with a line selects the item and opens the script at that line
        h.Packages.Select(null);
        int shown = 0;
        h.Packages.ShowScriptWorkspace = () => shown++;
        h.Packages.Navigate(row);
        Assert.Equal(bad.Key, h.Packages.SelectedItem!.Key);
        Assert.Equal(1, shown);
        var document = h.Scripts.ActiveDocument!;
        Assert.True(document.IsEmbedded);
        Assert.Contains("broken", document.Title);
        Assert.Equal(5, h.Scripts.Editor.CaretLine);

        // a diagnostic of another item selects it without opening anything
        h.Packages.Edit(c => c.With(c.Characters[0] with { Guid = FoxGuid.ToString("D") }), "wrong guid");
        await h.Packages.ValidateAsync(PackValidationLevel.Content);
        var mismatch = h.Packages.Diagnostics.First(d => d.Diagnostic.Code == PackCodes.CharacterMismatch);
        int documents = h.Scripts.Documents.Count;
        h.Packages.Navigate(mismatch);
        Assert.IsType<PackageCharacter>(h.Packages.SelectedItem);
        Assert.Equal(PackageCentreKind.Character, h.Packages.Centre);
        Assert.Equal(documents, h.Scripts.Documents.Count);
    }

    [UiFact]
    public async Task BuildWritesAValidPackageAndReportsCountsAndSize()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await Valid(h, temp);
        string output = temp.Path("out", "release.charpack");
        var result = await h.Packages.BuildAsync(output);
        Assert.True(result!.Succeeded, result.Failure + string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        Assert.Equal(Path.GetFullPath(output), result.Path);
        Assert.Equal((1, 1, 2), (result.Characters, result.Scripts, result.Resources));
        Assert.Equal(new FileInfo(output).Length, result.Size);
        Assert.Equal(PackValidationResult.Valid, result.Report!.Result);
        Assert.Contains("1 character(s), 1 script(s), 2 resource(s)", h.Packages.BuildLog);
        Assert.Contains("Built", h.Packages.Status);
        Assert.Empty(TempFiles(temp.Root));
        Assert.True(h.Packages.Document!.IsModified);                                   // building does not save the document
        Assert.True(h.Packages.Document.IsUntitled);
        using var pack = CharacterPack.Open(output).Pack!;
        Assert.Equal(result.Digest, pack.Digest);
    }

    [UiTheory]
    [InlineData("semantic")]
    [InlineData("missing-character")]
    public async Task AFailedBuildLeavesTheExistingOutputByteIdentical(string problem)
    {
        using var temp = new Temp();
        using var h = new Harness();
        var script = await Valid(h, temp);
        string output = temp.Path("release.charpack");
        Assert.True((await h.Packages.BuildAsync(output))!.Succeeded);
        byte[] before = File.ReadAllBytes(output);
        var stamp = File.GetLastWriteTimeUtc(output);

        string text = problem == "semantic" ? Semantic : MissingCharacter;
        h.Packages.Edit(c => c.With(script with { Bytes = Utf8(text) }), "break it");
        var result = await h.Packages.BuildAsync(output);
        Assert.False(result!.Succeeded);
        Assert.Contains("nothing was written", result.Failure, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(result.Diagnostics, d => d.IsError && d.Item == script.Key);
        Assert.Equal(before, File.ReadAllBytes(output));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(output));
        Assert.Empty(TempFiles(temp.Root));
        Assert.Contains("The existing file was not changed", h.Packages.BuildLog);
        Assert.Contains(h.Packages.Diagnostics, d => d.IsError && d.Diagnostic.Item == script.Key);
    }

    [UiFact]
    public async Task BuildRefusesProtectedFoldersSourceFilesAndOtherExtensions()
    {
        using var temp = new Temp();
        using var h = new Harness();
        await Valid(h, temp);
        string protectedOutput = global::CharacterStudio.Tests.ProtectedTestRoot.Inside("package-tests", "x.charpack");
        var result = await h.Packages.BuildAsync(protectedOutput);
        Assert.False(result!.Succeeded);
        Assert.Contains("protected", result.Failure);
        Assert.False(File.Exists(protectedOutput));
        Assert.Empty(Directory.GetFiles(global::CharacterStudio.Tests.ProtectedTestRoot.Root, "*", SearchOption.AllDirectories));

        h.SavePath = protectedOutput;
        Assert.False(await h.Packages.SaveAsync(false));
        Assert.False(File.Exists(protectedOutput));

        Assert.False((await h.Packages.BuildAsync(temp.Path("release.zip")))!.Succeeded);
        Assert.False((await h.Packages.BuildAsync(temp.Path("owl.acs")))!.Succeeded);    // a source file of the package
        Assert.Equal(Acs(OwlGuid), File.ReadAllBytes(temp.Path("owl.acs")));
        Assert.Empty(TempFiles(temp.Root));
        // no output chosen: nothing happens
        h.SavePath = null;
        Assert.Null(await h.Packages.BuildAsync());
    }
}
