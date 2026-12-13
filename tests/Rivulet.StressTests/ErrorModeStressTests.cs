using System.Collections.Concurrent;
using Rivulet.Base.Tests;
using Rivulet.Core;
using static Rivulet.StressTests.StressTestSupport;

namespace Rivulet.StressTests;

[Collection(TestCollections.StressSequential)]
public sealed class ErrorModeStressTests
{
    private const int Count = 100_000;
    private const string Prefix = "item ";

    private static ValueTask<int> MaybeFail(int i, double rate, ConcurrentBag<int>? succeeded = null)
    {
        if (ShouldFail(i, rate))
            throw new InvalidOperationException(Prefix + i);

        succeeded?.Add(i);
        return ValueTask.FromResult(i);
    }

    private static int ItemOf(Exception ex) => int.Parse(ex.Message.AsSpan(Prefix.Length));

    private static ParallelOptionsRivulet Options(ErrorMode mode) => new() { MaxDegreeOfParallelism = 32, ErrorMode = mode };

    [
        Theory(Explicit = true, Timeout = 60_000),
        InlineData(0.01),
        InlineData(0.05),
        InlineData(0.5)
    ]
    public async Task FailFast_ThrowsOneRealErrorFromTheFailingSet(double rate)
    {
        using var deadline = DeadlineExtensions.Deadline(TimeSpan.FromSeconds(50), TestContext.Current.CancellationToken);

        var ex = await Should.ThrowAsync<InvalidOperationException>(() => Enumerable.Range(0, Count)
            .SelectParallelAsync((i, _) => MaybeFail(i, rate), Options(ErrorMode.FailFast), deadline.Token));

        Log($"FailFast rate={rate}: {ex.Message}");
        ShouldFail(ItemOf(ex), rate).ShouldBeTrue();
    }

    [
        Theory(Explicit = true, Timeout = 60_000),
        InlineData(0.01),
        InlineData(0.05),
        InlineData(0.5)
    ]
    public async Task CollectAndContinue_ErrorsAndSuccessesPartitionTheInput(double rate)
    {
        using var deadline = DeadlineExtensions.Deadline(TimeSpan.FromSeconds(50), TestContext.Current.CancellationToken);
        var succeeded = new ConcurrentBag<int>();
        var expectedFailures = Enumerable.Range(0, Count).Count(i => ShouldFail(i, rate));

        var agg = await Should.ThrowAsync<AggregateException>(() => Enumerable.Range(0, Count)
            .SelectParallelAsync((i, _) => MaybeFail(i, rate, succeeded), Options(ErrorMode.CollectAndContinue), deadline.Token));

        var failed = agg.InnerExceptions.Select(ItemOf).ToHashSet();
        Log($"CollectAndContinue rate={rate}: {failed.Count} errors, {succeeded.Count} successes");

        agg.InnerExceptions.Count.ShouldBe(expectedFailures); // no duplicates
        agg.InnerExceptions.ShouldAllBe(static e => e is InvalidOperationException);
        failed.ShouldAllBe(i => ShouldFail(i, rate));
        succeeded.Count.ShouldBe(Count - expectedFailures);
        succeeded.ShouldAllBe(i => !failed.Contains(i));
    }

    [
        Theory(Explicit = true, Timeout = 60_000),
        InlineData(0.01),
        InlineData(0.5)
    ]
    public async Task BestEffort_ReturnsExactlyTheSuccesses(double rate)
    {
        using var deadline = DeadlineExtensions.Deadline(TimeSpan.FromSeconds(50), TestContext.Current.CancellationToken);

        var results = await Enumerable.Range(0, Count)
            .SelectParallelAsync((i, _) => MaybeFail(i, rate), Options(ErrorMode.BestEffort), deadline.Token);

        var expected = Enumerable.Range(0, Count).Where(i => !ShouldFail(i, rate)).ToHashSet();
        results.Count.ShouldBe(expected.Count);
        results.ToHashSet().SetEquals(expected).ShouldBeTrue();
    }
}
