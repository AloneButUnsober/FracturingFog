// #2125 — the speed trait: tests that take over TestSpeed.SlowSeconds when run alone carry
// [Trait(TestSpeed.Name, TestSpeed.Slow)], so a working session can run the fast set in minutes:
//
//   dotnet test Server.Tests -c Release --filter "Speed!=Slow"   (fast set)
//   dotnet test Server.Tests -c Release --filter "Speed=Slow"    (slow set)
//   dotnet test Server.Tests -c Release                          (full suite, mandatory before a PR)
//
// Which tests are slow is measured, not guessed: Tools/TestSpeed/slow_tests.py reads a trx of a
// one-test-at-a-time run and writes SlowTests.txt; S2125TestSpeedTagTests checks the tags against
// that list. The slow set holds most render-correctness checks (GPU vs CPU parity, deep-zoom
// exactness, 3D renders), so a green fast run is not a green suite.

namespace FracturingFog.Server.Tests;

public static class TestSpeed
{
    /// <summary>The trait name (the filter's left-hand side).</summary>
    public const string Name = "Speed";

    /// <summary>The trait value for a test that takes over <see cref="SlowSeconds"/> alone.</summary>
    public const string Slow = "Slow";

    /// <summary>The threshold, measured with one test running at a time (Release, the reference
    /// machine): in the full suite tests run 4-11x slower from contention, so suite times are not
    /// the measure.</summary>
    public const double SlowSeconds = 5.0;
}
