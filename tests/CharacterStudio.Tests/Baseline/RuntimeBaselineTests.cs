using System.Runtime.CompilerServices;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests.Baseline;

/// <summary>
/// AR-F0 regression baseline. The committed report was captured before the architecture refactoring from the unmodified
/// implementation; it is regression evidence of CharacterStudio behavior (including the known divergences between preview modes),
/// not proof of Microsoft Agent compatibility. Never regenerate it to make a change pass: investigate every difference.
/// </summary>
public sealed class RuntimeBaselineTests
{
    static string Folder([CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    internal static string Generate(Func<int, IRandomSource>? random = null)
    {
        string work = Path.Combine(Path.GetTempPath(), "agentstudio-baseline-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string acs = Path.Combine(work, "Baseline.acs");
            File.WriteAllBytes(acs, SyntheticAcs.Character());
            var options = new BaselineReport.Options(Full: true) { Random = random ?? (seed => new AgentRandom(seed)) };
            return ("# Synthetic baseline character: compiled ACS path\n" + BaselineReport.Acs(acs, options)
                + "# Synthetic baseline character: editable project path\n" + BaselineReport.Project(acs, work, options)
                + "# Clean synthetic character: decompile and compile\n" + CompileClean(work)).ReplaceLineEndings("\n");
        }
        finally { try { Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    static string CompileClean(string work)
    {
        string acs = Path.Combine(work, "Clean.acs"), project = Path.Combine(work, "clean-project");
        File.WriteAllBytes(acs, SyntheticAcs.Character(clean: true));
        ProjectStore.Decompile(acs, project);
        return BaselineReport.Compile(ProjectDocument.Open(project), 4, Path.Combine(work, "clean-compiled.acs"));
    }

    /// <summary>The committed report since phase 6A: identical to the pre-refactoring report except for the seeded traces, which follow the
    /// specified generator (<see cref="AgentRandom"/>). Reviewed difference: docs/architecture/Phase6AVerification.md.</summary>
    [Fact]
    public void SyntheticCharacterMatchesCommittedBaseline() => Compare("synthetic-baseline.txt", Generate());

    /// <summary>The pre-refactoring report (captured before phase 1) with the pre-6A random source injected: the generator was the only
    /// cause of the phase-6A seeded-trace differences. Phase 8 regenerated both reports for the verified Microsoft Agent rules (no
    /// first-weight gate, sampled exit branches, ReturnType 1 without a return, resting presentation); the before/after diff is mapped to
    /// the findings in docs/architecture/Phase8Verification.md.</summary>
    [Fact]
    public void SyntheticCharacterMatchesPreRefactoringBaselineWithTheFormerRandomSource()
        => Compare("synthetic-baseline-system-random.txt", Generate(seed => new LegacySystemRandom(seed)));

    static void Compare(string file, string actual)
    {
        string expectedPath = Path.Combine(Folder(), file);
        string actualPath = Path.Combine(Path.GetTempPath(), Path.GetFileNameWithoutExtension(file) + ".actual.txt");
        if (!File.Exists(expectedPath)) { File.WriteAllText(actualPath, actual); Assert.Fail($"Missing committed baseline {expectedPath} (actual written to {actualPath})."); }
        string expected = File.ReadAllText(expectedPath).ReplaceLineEndings("\n");
        if (expected == actual) return;
        File.WriteAllText(actualPath, actual);
        var e = expected.Split('\n'); var a = actual.Split('\n');
        int line = Enumerable.Range(0, Math.Min(e.Length, a.Length)).FirstOrDefault(i => e[i] != a[i], Math.Min(e.Length, a.Length));
        Assert.Fail($"Baseline differs at line {line + 1} (actual written to {actualPath}).\nexpected: {e.ElementAtOrDefault(line)}\nactual:   {a.ElementAtOrDefault(line)}");
    }

    [Fact]
    public void BaselineGenerationIsDeterministic() => Assert.Equal(Generate(), Generate());
}
