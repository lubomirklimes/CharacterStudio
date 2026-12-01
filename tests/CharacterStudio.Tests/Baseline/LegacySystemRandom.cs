using CharacterRuntime.Core;

namespace CharacterStudio.Tests.Baseline;

/// <summary>
/// Test-only reproduction of the random source the runtime used before the seeded generator (<c>System.Random(seed)</c>: <c>Next(100)</c> for branch
/// samples, <c>Next(n)</c> for seeded state choices). It is not part of the runtime and never selectable there: the regression tests inject
/// it to show that the reports captured before that change are reproduced byte for byte when only the generator is swapped back.
/// </summary>
public sealed class LegacySystemRandom(int seed) : IRandomSource
{
    readonly Random random = new(seed);
    public int NextPercent() => random.Next(100);
    public int NextInt(int bound) => random.Next(bound);
}
