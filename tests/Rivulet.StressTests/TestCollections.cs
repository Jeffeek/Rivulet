namespace Rivulet.StressTests;

/// <summary>
///     Defines shared test collection names as constants to avoid string duplication.
/// </summary>
internal static class TestCollections
{
    /// <summary>
    ///     Collection for explicit, timing-sensitive stress tests that must not overlap with anything else.
    /// </summary>
    public const string StressSequential = "Stress Sequential Tests";
}

/// <summary>
///     Collection definition for stress tests; sequential so throughput and timing measurements are not skewed.
/// </summary>
[CollectionDefinition(TestCollections.StressSequential, DisableParallelization = true)]
public class StressSequentialTestCollection;
