using System.Diagnostics;
using Rivulet.Base.Tests;
using Rivulet.Core;
using Rivulet.Core.Resilience;
using static Rivulet.StressTests.StressTestSupport;

namespace Rivulet.StressTests;

[Collection(TestCollections.StressSequential)]
public sealed class RetryStressTests
{
    private const int Count = 2_000;
    private const int MaxRetries = 3;
    private static readonly TimeSpan BaseDelay = TimeSpan.FromMilliseconds(5);

    public static TheoryData<BackoffStrategy> Strategies => [.. Enum.GetValues<BackoffStrategy>()];

    // 0..4 failures per item; 4 exhausts MaxRetries=3 (4 attempts total).
    private static int FailuresFor(int i) => i % 5;

    [
        Theory(Explicit = true, Timeout = 60_000),
        MemberData(nameof(Strategies))
    ]
    public async Task Retries_AreExactPerItem_AndDelaysStayBounded(BackoffStrategy strategy)
    {
        using var deadline = DeadlineExtensions.Deadline(TimeSpan.FromSeconds(50), TestContext.Current.CancellationToken);
        var attempts = new int[Count];
        var firstAttempt = new long[Count];
        var lastAttempt = new long[Count];
        var retryCallbacks = 0;

        var options = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = 64,
            MaxRetries = MaxRetries,
            BaseDelay = BaseDelay,
            BackoffStrategy = strategy,
            ErrorMode = ErrorMode.BestEffort,
            IsTransient = static ex => ex is InvalidOperationException,
            OnRetryAsync = (_, _, _) =>
            {
                Interlocked.Increment(ref retryCallbacks);
                return ValueTask.CompletedTask;
            }
        };

        var results = await Enumerable.Range(0, Count)
            .SelectParallelAsync(
                (i, _) =>
                {
                    var now = Stopwatch.GetTimestamp();
                    Interlocked.CompareExchange(ref firstAttempt[i], now, 0);
                    lastAttempt[i] = now;
                    var attempt = Interlocked.Increment(ref attempts[i]);
                    return attempt <= FailuresFor(i)
                        ? throw new InvalidOperationException($"item {i} attempt {attempt}")
                        : ValueTask.FromResult(i);
                },
                options,
                deadline.Token);

        var expectedSuccesses = Enumerable.Range(0, Count).Where(static i => FailuresFor(i) <= MaxRetries).ToHashSet();
        var expectedRetries = Enumerable.Range(0, Count).Sum(static i => Math.Min(FailuresFor(i), MaxRetries));
        var maxSpan = Enumerable.Range(0, Count).Max(i => Stopwatch.GetElapsedTime(firstAttempt[i], lastAttempt[i]));

        // Worst case across strategies is DecorrelatedJitter: B + 3B + 9B = 13B. Add ~20ms timer slop per
        // delay and generous scheduling slack.
        var bound = (BaseDelay * 13) + TimeSpan.FromMilliseconds((20 * MaxRetries) + 250);
        Log($"{strategy}: {retryCallbacks} retries, slowest first-to-last attempt span {maxSpan.TotalMilliseconds:F0} ms (bound {bound.TotalMilliseconds:F0} ms)");

        results.ToHashSet().SetEquals(expectedSuccesses).ShouldBeTrue();
        for (var i = 0; i < Count; i++)
            attempts[i].ShouldBe(Math.Min(FailuresFor(i), MaxRetries) + 1, $"item {i}");
        retryCallbacks.ShouldBe(expectedRetries);
        maxSpan.ShouldBeLessThan(bound);
    }
}
