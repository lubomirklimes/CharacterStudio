using System.IO;
using CharacterRuntime.Pack;
using CharacterStudio.Core.Packaging;
using Xunit;

namespace CharacterStudio.App.Tests;

/// <summary>Optional: the Panda Demo assets (AGENTSTUDIO_PANDA_DEMO = the folder with PandaDemo.acs, .charscript and .charpack), read only.</summary>
[Xunit.Sdk.XunitTestCaseDiscoverer("CharacterStudio.App.Tests.UiFactDiscoverer", "CharacterStudio.App.Tests")]
[AttributeUsage(AttributeTargets.Method)]
public sealed class PandaDemoUiFactAttribute : FactAttribute
{
    public static string? Folder => Environment.GetEnvironmentVariable("AGENTSTUDIO_PANDA_DEMO") is { Length: > 0 } f && File.Exists(Path.Combine(f, "PandaDemo.charpack")) ? f : null;
    public PandaDemoUiFactAttribute() { if (Folder is null) Skip = "Set AGENTSTUDIO_PANDA_DEMO to the Panda Demo folder (PandaDemo.acs, PandaDemo.charscript, PandaDemo.charpack)."; }
}

/// <summary>The two Panda Demo workflows through the Package and Script workspaces: the original package opened, validated at every level
/// and its embedded script run and debugged; and a new package authored from the ACS and script, built, validated, moved, reopened and
/// run. The originals are only read; every written package is in a temporary folder that is removed.</summary>
public sealed class PandaDemoPackageWorkspaceTests : IDisposable
{
    readonly string temp = Path.Combine(Path.GetTempPath(), "cs-panda-app-" + Guid.NewGuid().ToString("N"));
    public PandaDemoPackageWorkspaceTests() => Directory.CreateDirectory(temp);
    public void Dispose() { try { Directory.Delete(temp, true); } catch (IOException) { } }

    static string Original(string name) => Path.Combine(PandaDemoUiFactAttribute.Folder!, name);

    /// <summary>The expected logical sequence (ms): Show 0, Wave 1460, Sleep from 4130, Happy 4430, Hide 7030, completion 10230.</summary>
    static void AssertPandaTimeline(ScriptDebugSession session)
    {
        var events = session.Events.All.ToArray();
        double Submitted(string what) => Assert.Single(events, e => e.Kind == "script-submitted" && e.Text.Contains(what)).TimeMs;
        Assert.Equal(0, Submitted("Show Show"));
        Assert.Equal(1460, Submitted("Play Wave"));
        Assert.Equal(4130, Assert.Single(events, e => e.Kind == "script-request-ended" && e.Text.Contains("Play Wave")).TimeMs);   // Sleep 300 begins
        Assert.Equal(4430, Submitted("Play Happy"));
        Assert.Equal(7030, Submitted("Hide Hide"));
        var ended = Assert.Single(events, e => e.Kind == "script-ended");
        Assert.Equal(10230, ended.TimeMs);
        Assert.Contains("completed", ended.Text);
    }

    static (ScriptWorkspaceViewModel Scripts, PackageWorkspaceViewModel Packages, ManualFrameSource Frames) Workspaces()
    {
        var frames = new ManualFrameSource();
        var scripts = new ScriptWorkspaceViewModel(new ScriptSettingsStore(null), frames, StageTestSupport.Options());
        var packages = new PackageWorkspaceViewModel(new ScriptSettingsStore(null), () => scripts) { Confirm = (_, _) => true, Ask = (_, _) => true };
        return (scripts, packages, frames);
    }

    static void RunToEnd(ScriptWorkspaceViewModel scripts, ManualFrameSource frames, bool debug)
    {
        (debug ? scripts.DebugCommand : scripts.RunCommand).Execute(null);
        Assert.True(scripts.Session.IsActive, scripts.Status);
        StageTestSupport.Pump(frames, () => !scripts.Session.IsActive || scripts.Session.IsSuspended, 16, 2000);
    }

    [PandaDemoUiFact]
    public async Task OriginalPackageOpensValidatesRunsAndDebugsItsMainProcedure()
    {
        string before = CharacterPackBuilder.Sha256(File.ReadAllBytes(Original("PandaDemo.charpack")));
        var (scripts, packages, frames) = Workspaces();
        using (scripts) using (packages)
        {
            Assert.True(await packages.OpenAsync(Original("PandaDemo.charpack")), packages.Status);
            Assert.False(scripts.Session.IsActive);                                        // opening never runs a script
            var content = packages.Document!.Content;
            Assert.Equal("panda", Assert.Single(content.Characters).Id);
            Assert.Equal("d79a38e9-3315-5430-9045-b32d92c2f81a", content.Characters[0].Guid);
            Assert.Equal(["Main"], Assert.Single(content.Scripts).Entries);
            foreach (var level in new[] { PackValidationLevel.Structure, PackValidationLevel.Content, PackValidationLevel.Deep })
                Assert.Equal(PackValidationResult.Valid, (await packages.ValidateAsync(level))!.Result);

            var document = packages.OpenScript(content.Scripts[0])!;
            Assert.True(document.IsEmbedded);
            Assert.True(scripts.Validate()!.IsValid);
            Assert.Equal("Main", scripts.SelectedEntry);
            Assert.All(scripts.Stage.Bindings.Rows, r => Assert.True(r.ProvidedByPackage));
            RunToEnd(scripts, frames, debug: false);
            AssertPandaTimeline(scripts.Session);

            // debug: a breakpoint on "Panda.Play \"Happy\"" suspends at 4430 ms; stepping over and continuing completes the same timeline
            scripts.Session.Events.ClearCommand.Execute(null);
            int happy = document.Text.Split('\n').ToList().FindIndex(l => l.Contains("\"Happy\"")) + 1;
            scripts.ToggleBreakpoint(happy);
            RunToEnd(scripts, frames, debug: true);
            Assert.True(scripts.Session.IsSuspended);
            double start = Assert.Single(scripts.Session.Events.All, e => e.Kind == "script-started").TimeMs;   // one logical clock across runs
            Assert.Equal(4430, scripts.Stage.LogicalTimeMs - start);
            Assert.Equal(happy, scripts.Session.CurrentLine);
            scripts.Session.StepOver();
            StageTestSupport.Pump(frames, () => scripts.Session.IsSuspended || !scripts.Session.IsActive, 16, 2000);
            Assert.True(scripts.Session.IsSuspended);
            Assert.Equal(happy + 1, scripts.Session.CurrentLine);
            scripts.Session.Continue();
            StageTestSupport.Pump(frames, () => !scripts.Session.IsActive, 16, 2000);
            Assert.Contains(scripts.Session.Events.All, e => e.Kind == "script-ended" && e.Text.Contains("completed"));
            Assert.Null(scripts.Session.PackageRun!.Pack);                                 // the snapshot pack is closed with the run
        }
        Assert.Equal(before, CharacterPackBuilder.Sha256(File.ReadAllBytes(Original("PandaDemo.charpack"))));
    }

    [PandaDemoUiFact]
    public async Task NewPackageFromTheAcsAndScriptBuildsValidatesMovesReopensAndRuns()
    {
        var (scripts, packages, frames) = Workspaces();
        string built = Path.Combine(temp, "build", "panda-demo.charpack");
        using (scripts) using (packages)
        {
            Assert.True(await packages.NewAsync());
            var character = packages.AddCharacter(Original("PandaDemo.acs"))!;
            packages.Edit(c => c.With(character with { Id = "panda" }) with { Metadata = c.Metadata with { DefaultCharacter = "panda", Id = "org.example.panda-test", Name = PackageText.Plain("Panda test") } }, "ids");
            var script = packages.AddScriptBytes(File.ReadAllBytes(Original("PandaDemo.charscript")), "PandaDemo", PackageItemOrigin.File, Original("PandaDemo.charscript"))!;
            Assert.Equal("pandademo", script.Id);
            Assert.Equal(["Main"], (await packages.ValidateAsync(PackValidationLevel.Deep)) is { Result: PackValidationResult.Valid } ? ["Main"] : new[] { string.Join("; ", packages.Diagnostics.Select(d => d.Code + " " + d.Message)) });
            var result = await packages.BuildAsync(built);
            Assert.True(result!.Succeeded, result.Failure + string.Join("; ", result.Diagnostics.Select(d => d.Message)));
            Assert.Equal(PackValidationResult.Valid, result.Report!.Result);
            Assert.True(await packages.CloseAsync());
        }
        // the built package is self-contained: it works after moving it
        string moved = Path.Combine(temp, "elsewhere", "moved.charpack");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        File.Move(built, moved);
        using (var pack = CharacterPack.Open(moved).Pack!)
            foreach (var level in new[] { PackValidationLevel.Structure, PackValidationLevel.Content, PackValidationLevel.Deep })
                Assert.Equal(PackValidationResult.Valid, pack.Validate(level, new CharacterRuntime.ScriptPack.ScriptPackChecker()).Result);
        var (scripts2, packages2, frames2) = Workspaces();
        using (scripts2) using (packages2)
        {
            Assert.True(await packages2.OpenAsync(moved), packages2.Status);
            packages2.OpenScript(packages2.Document!.Content.Scripts.Single());
            Assert.True(scripts2.Validate()!.IsValid);
            RunToEnd(scripts2, frames2, debug: false);
            AssertPandaTimeline(scripts2.Session);
        }
    }

    /// <summary>The CLI round trip (pack-extract, then pack-create from the extracted folder, with the real executable) gives a package that
    /// opens, validates and runs in CharacterStudio with the same timeline as the original.</summary>
    [PandaDemoUiFact]
    public async Task PackageRebuiltByTheCliRunsLikeTheOriginal()
    {
        string folder = Path.Combine(temp, "cli extract");
        string rebuilt = Path.Combine(temp, "cli rebuilt.charpack");
        foreach (var args in new[] { new[] { "pack-extract", Original("PandaDemo.charpack"), "--out", folder }, ["pack-create", folder, "--out", rebuilt] })
        {
            var r = CharacterStudio.Tests.CliProcess.Run(args);
            Assert.True(r.ExitCode == 0, r.ToString());
        }
        using (var a = CharacterPack.Open(Original("PandaDemo.charpack")).Pack!)
        using (var b = CharacterPack.Open(rebuilt).Pack!)
            Assert.Equal(a.Digest, b.Digest);
        var (scripts, packages, frames) = Workspaces();
        using (scripts) using (packages)
        {
            Assert.True(await packages.OpenAsync(rebuilt), packages.Status);
            foreach (var level in new[] { PackValidationLevel.Structure, PackValidationLevel.Content, PackValidationLevel.Deep })
                Assert.Equal(PackValidationResult.Valid, (await packages.ValidateAsync(level))!.Result);
            packages.OpenScript(packages.Document!.Content.Scripts.Single());
            Assert.True(scripts.Validate()!.IsValid);
            RunToEnd(scripts, frames, debug: false);
            AssertPandaTimeline(scripts.Session);
        }
    }
}
