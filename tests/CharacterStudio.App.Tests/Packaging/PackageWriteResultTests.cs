using System.IO;
using CharacterRuntime.Pack;
using CharacterStudio.Core.Packaging;
using Xunit;
using static CharacterStudio.App.Tests.PackageFixtures;

namespace CharacterStudio.App.Tests;

/// <summary>C-6 / App.C §4 items 5 and 6: the Diagnostics summary after Save and Build names the write and matches the shown rows, later
/// edits mark that result outdated (not an older validation), and a successful build into the document's own file saves the document.</summary>
public sealed class PackageWriteResultTests
{
    const string Good = "Version 1.0\r\n\r\nDim O As Character\r\n\r\nPublic Sub Main()\r\n    Set O = LoadCharacter(\"owl\")\r\n    O.Show\r\nEnd Sub\r\n";
    const string Semantic = "Version 1.0\r\n\r\nPublic Sub Main()\r\n    Dim n As Long\r\n    n = undefinedName + 1\r\nEnd Sub\r\n";

    static async Task<PackageScript> Valid(Harness h, Temp temp)
    {
        await h.NewAsync();
        h.Packages.AddCharacter(temp.Write("owl.acs", Acs(OwlGuid)));
        return h.Packages.AddScriptBytes(Utf8(Good), "intro", PackageItemOrigin.Editor, null)!;
    }

    [UiFact]
    public async Task SaveAndBuildSummariesMatchTheirDiagnosticsAndBecomeTheOutdatedResult()
    {
        using var temp = new Temp();
        using var h = new Harness();
        var script = await Valid(h, temp);
        await h.Packages.ValidateAsync(PackValidationLevel.Deep);
        Assert.StartsWith("Deep: valid", h.Packages.ValidationSummary);

        h.SavePath = temp.Path("doc.charpack");
        Assert.True(await h.Packages.SaveAsync(false));
        Assert.StartsWith("Saved (structure check of the written file): valid · 0 errors, 0 warnings", h.Packages.ValidationSummary);
        Assert.DoesNotContain("Deep", h.Packages.ValidationSummary);
        await Task.Delay(600);                                                             // a pending automatic check does not replace it
        Assert.StartsWith("Saved", h.Packages.ValidationSummary);

        // a failed build: the summary names the refused build and counts exactly the rows shown
        h.Packages.Edit(c => c.With(script with { Bytes = Utf8(Semantic) }), "break it");
        var failed = await h.Packages.BuildAsync(temp.Path("out", "release.charpack"));
        Assert.False(failed!.Succeeded);
        int errors = h.Packages.Diagnostics.Count(d => d.IsError), warnings = h.Packages.Diagnostics.Count(d => !d.IsError);
        Assert.True(errors > 0);
        Assert.Equal($"Not built (structure, content and deep checks; nothing was written): not valid · {PackageWorkspaceViewModel.Count(errors, "error")}, {PackageWorkspaceViewModel.Count(warnings, "warning")}",
            h.Packages.ValidationSummary);
        Assert.All(h.Packages.Diagnostics, d => Assert.False(d.IsStale));

        // the next edit marks the build's diagnostics outdated (not the older Save or Deep result)
        h.Packages.Edit(c => c.With((PackageScript)c.Find(script.Key)! with { Bytes = Utf8(Good) }), "fix it");
        Assert.StartsWith("Outdated: the package changed since it was checked by Build", h.Packages.ValidationSummary);
        Assert.Equal(errors + warnings, h.Packages.Diagnostics.Count);
        Assert.All(h.Packages.Diagnostics, d => Assert.True(d.IsStale));

        var built = await h.Packages.BuildAsync(temp.Path("out", "release.charpack"));
        Assert.True(built!.Succeeded, built.Failure);
        Assert.StartsWith("Built (structure, content and deep checks): valid · 0 errors, 0 warnings", h.Packages.ValidationSummary);
        h.Packages.Edit(c => c with { Metadata = c.Metadata with { Version = "1.0.1" } }, "version");
        Assert.StartsWith("Outdated: the package changed since it was built", h.Packages.ValidationSummary);
    }

    [UiFact]
    public async Task BuildingIntoTheDocumentsOwnFileSavesTheDocumentAndAFailureKeepsTheFile()
    {
        using var temp = new Temp();
        using var h = new Harness();
        var script = await Valid(h, temp);
        h.SavePath = temp.Path("doc.charpack");
        Assert.True(await h.Packages.SaveAsync(false));
        string own = h.Packages.Document!.FilePath!;

        h.Packages.Edit(c => c with { Metadata = c.Metadata with { Version = "1.1.0" } }, "version");
        Assert.True(h.Packages.Document.IsModified);
        var built = await h.Packages.BuildAsync(own);
        Assert.True(built!.Succeeded, built.Failure);
        Assert.Single(h.Confirms);                                                         // "the output is the package file itself"
        Assert.False(h.Packages.Document.IsModified);                                     // the document is now that file
        Assert.Contains("the package document is saved", h.Packages.Status);
        Assert.DoesNotContain("*", h.Packages.Title);
        Assert.Equal("1.1.0", PackageFiles.Open(own).Content!.Metadata.Version);

        // a refused build into the own file leaves it byte-identical and the document modified
        byte[] before = File.ReadAllBytes(own);
        h.Packages.Edit(c => c.With(script with { Bytes = Utf8(Semantic) }), "break it");
        var failed = await h.Packages.BuildAsync(own);
        Assert.False(failed!.Succeeded);
        Assert.Equal(before, File.ReadAllBytes(own));
        Assert.True(h.Packages.Document.IsModified);
        Assert.Empty(TempFiles(temp.Root));
    }
}
