using System.Collections.Concurrent;
using Rivulet.Base.Tests;
using Rivulet.Core;
using Rivulet.Testing;
using static Rivulet.StressTests.StressTestSupport;

namespace Rivulet.StressTests;

[Collection(TestCollections.StressSequential)]
public sealed class ConcurrencyStressTests
{
    private const int ItemCount = 20_000;

    // Mix of synchronous-ish yields and short timer delays to shake up scheduling.
    private static async ValueTask<int> JitteryWork(int i, ConcurrencyAsserter asserter, CancellationToken ct)
    {
        using (asserter.Enter())
        {
            if (i % 3 == 0) await Task.Delay(1, ct);
            else await Task.Yield();
        }

        return i;
    }

    [
        Theory(Explicit = true, Timeout = 60_000),
        InlineData(1),
        InlineData(8),
        InlineData(64)
    ]
    public async Task MaxDegreeOfParallelism_IsNeverExceeded(int dop)
    {
        using var deadline = DeadlineExtensions.Deadline(TimeSpan.FromSeconds(50), TestContext.Current.CancellationToken);
        var asserter = new ConcurrencyAsserter();
        // Every 3rd item hits a ~15ms timer tick: scale with DOP so DOP=1 stays around 5s.
        var count = Math.Min(ItemCount, Math.Max(1_000, dop * 300));

        var results = await Enumerable.Range(0, count)
            .SelectParallelAsync(
                (i, ct) => JitteryWork(i, asserter, ct),
                new() { MaxDegreeOfParallelism = dop },
                deadline.Token);

        Log($"DOP={dop}: {count} items, observed peak concurrency {asserter.MaxConcurrency}");
        results.Count.ShouldBe(count);
        asserter.MaxConcurrency.ShouldBeLessThanOrEqualTo(dop);
        asserter.CurrentConcurrency.ShouldBe(0);
    }

    [Fact(Explicit = true, Timeout = 60_000)]
    public async Task AdaptiveConcurrency_NeverExceedsMaxConcurrency()
    {
        using var deadline = DeadlineExtensions.Deadline(TimeSpan.FromSeconds(50), TestContext.Current.CancellationToken);
        var asserter = new ConcurrencyAsserter();
        var changes = new ConcurrentQueue<(int Old, int New)>();

        var options = new ParallelOptionsRivulet
        {
            AdaptiveConcurrency = new()
            {
                MinConcurrency = 2,
                MaxConcurrency = 32,
                SampleInterval = TimeSpan.FromMilliseconds(100),
                OnConcurrencyChange = (o, n) =>
                {
                    changes.Enqueue((o, n));
                    return ValueTask.CompletedTask;
                }
            }
        };

        var results = await Enumerable.Range(0, ItemCount)
            .SelectParallelAsync((i, ct) => JitteryWork(i, asserter, ct), options, deadline.Token);

        Log($"Adaptive: peak {asserter.MaxConcurrency}, {changes.Count} concurrency changes");
        results.Count.ShouldBe(ItemCount);
        asserter.MaxConcurrency.ShouldBeLessThanOrEqualTo(32);
        changes.ShouldAllBe(static c => c.New >= 2 && c.New <= 32);
    }
}
