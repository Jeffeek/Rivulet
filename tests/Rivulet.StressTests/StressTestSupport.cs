namespace Rivulet.StressTests;

/// <summary>
///     Shared plumbing for explicit stress tests: diagnostics, deterministic failure injection.
/// </summary>
internal static class StressTestSupport
{
    public static void Log(string message) => TestContext.Current.TestOutputHelper?.WriteLine(message);

    /// <summary>
    ///     Deterministic per-item failure decision (Knuth multiplicative hash), independent of scheduling.
    /// </summary>
    public static bool ShouldFail(int item, double rate) =>
        unchecked((uint)item * 2654435761u) / (double)uint.MaxValue < rate;
}
