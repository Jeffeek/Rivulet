using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Rivulet.Base.Tests;
using Rivulet.Core;
using static Rivulet.StressTests.StressTestSupport;

namespace Rivulet.StressTests;

[Collection(TestCollections.StressSequential)]
public sealed class ResilienceStressTests
{
    [Fact(Explicit = true, Timeout = 60_000)]
    public async Task RateLimit_AchievedRateStaysWithin5PercentOfTarget()
    {
        using var deadline = DeadlineExtensions.Deadline(TimeSpan.FromSeconds(50), TestContext.Current.CancellationToken);
        const int count = 50_000;
        const double perSecond = 10_000;
        const double burst = 100;

        var sw = Stopwatch.StartNew();
        var results = await Enumerable.Range(0, count)
            .SelectParallelAsync(
                static (i, _) => ValueTask.FromResult(i),
                new()
                {
                    MaxDegreeOfParallelism = 64,
                    RateLimit = new() { TokensPerSecond = perSecond, BurstCapacity = burst }
                },
                deadline.Token);
        sw.Stop();

        // The initial burst is free; everything after it is paced.
        var achieved = (count - burst) / sw.Elapsed.TotalSeconds;
        Log($"RateLimit: {count} ops in {sw.ElapsedMilliseconds} ms, paced rate {achieved:F0}/s (target {perSecond})");
        results.Count.ShouldBe(count);
        achieved.ShouldBeInRange(perSecond * 0.95, perSecond * 1.05);
    }

    [Fact(Explicit = true, Timeout = 30_000)]
    public async Task BatchStream_TimeoutFlushesPartialBatch_WhenSourceStalls()
    {
        var testToken = TestContext.Current.CancellationToken;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(testToken);

        var enumerator = StallingSource(cts.Token)
            .BatchParallelStreamAsync(
                10,
                static (batch, _) => ValueTask.FromResult(batch.Count),
                new() { MaxDegreeOfParallelism = 2 },
                TimeSpan.FromMilliseconds(200),
                cts.Token)
            .GetAsyncEnumerator(cts.Token);

        var sw = Stopwatch.StartNew();
        var moveNext = enumerator.MoveNextAsync().AsTask();
        try
        {
            var flushed = await Task.WhenAny(moveNext, Task.Delay(TimeSpan.FromSeconds(2), testToken)) == moveNext;
            flushed.ShouldBeTrue("partial batch was not flushed within 2s of a 200ms batchTimeout while the source stalled");
            Log($"Partial batch of {enumerator.Current} flushed after {sw.ElapsedMilliseconds} ms (timeout 200 ms)");
            (await moveNext).ShouldBeTrue();
            enumerator.Current.ShouldBe(3);
        }
        finally
        {
            // Cancel and let the pending MoveNextAsync finish before disposing: async iterators throw
            // NotSupportedException when disposed mid-MoveNext, which would mask the real failure.
            await cts.CancelAsync();
            try { await moveNext; }
            catch (OperationCanceledException) { }

            try { await enumerator.DisposeAsync(); }
            catch (OperationCanceledException) { }
        }

        return;

        static async IAsyncEnumerable<int> StallingSource([EnumeratorCancellation] CancellationToken ct = default)
        {
            yield return 1;
            yield return 2;
            yield return 3;

            await Task.Delay(Timeout.Infinite, ct);
        }
    }

    [Fact(Explicit = true, Timeout = 60_000)]
    public async Task AdaptiveConcurrency_DropsUnderSlowLatency_AndRecoversWhenFast()
    {
        using var deadline = DeadlineExtensions.Deadline(TimeSpan.FromSeconds(50), TestContext.Current.CancellationToken);
        var clock = Stopwatch.StartNew();
        var timeline = new ConcurrentQueue<(long Ms, int Old, int New)>();

        var options = new ParallelOptionsRivulet
        {
            AdaptiveConcurrency = new()
            {
                MinConcurrency = 1,
                MaxConcurrency = 32,
                InitialConcurrency = 16,
                SampleInterval = TimeSpan.FromMilliseconds(100),
                TargetLatency = TimeSpan.FromMilliseconds(40),
                OnConcurrencyChange = (o, n) =>
                {
                    timeline.Enqueue((clock.ElapsedMilliseconds, o, n));
                    return ValueTask.CompletedTask;
                }
            }
        };

        await foreach (var _ in TimedSource(clock, TimeSpan.FromSeconds(6), deadline.Token)
                           .SelectParallelStreamAsync(
                               async (i, ct) =>
                               {
                                   await Task.Delay(clock.Elapsed < TimeSpan.FromSeconds(2) ? 50 : 5, ct);
                                   return i;
                               },
                               options,
                               deadline.Token)) { }

        var ordered = timeline.OrderBy(static t => t.Ms).ToList();
        Log("Adaptive timeline (ms: old->new): " + string.Join(", ", ordered.Select(static t => $"{t.Ms}:{t.Old}->{t.New}")));

        ordered.Where(static t => t.Ms < 2_000).ShouldContain(static t => t.New < 16, "concurrency never dropped during slow phase");
        ordered.Where(static t => t.Ms >= 4_000).ShouldContain(static t => t.New > 1, "concurrency never recovered above the minimum during fast phase");
        return;

        static async IAsyncEnumerable<int> TimedSource(Stopwatch clock, TimeSpan duration, [EnumeratorCancellation] CancellationToken ct = default)
        {
            for (var i = 0; clock.Elapsed < duration; i++)
            {
                ct.ThrowIfCancellationRequested();
                if (i % 64 == 0)
                    await Task.Yield();

                yield return i;
            }
        }
    }

    [Fact(Explicit = true, Timeout = 30_000)]
    public async Task AdaptiveConcurrency_IncreasesFromMinimum_WhenItemsAreFasterThanTarget()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = Stopwatch.StartNew();
        var peak = 1;
        var options = new ParallelOptionsRivulet
        {
            AdaptiveConcurrency = new()
            {
                MinConcurrency = 1,
                MaxConcurrency = 32,
                InitialConcurrency = 1,
                SampleInterval = TimeSpan.FromMilliseconds(100),
                TargetLatency = TimeSpan.FromMilliseconds(40),
                OnConcurrencyChange = (_, n) =>
                {
                    InterlockedMax(ref peak, n);
                    return ValueTask.CompletedTask;
                }
            }
        };

        // Each item takes ~5ms of work (~15ms on a 15.6ms timer): well under the 40ms target.
        var source = Enumerable.Range(0, int.MaxValue).ToAsyncEnumerable().TakeWhile(_ => clock.Elapsed < TimeSpan.FromSeconds(3));
        await foreach (var _ in source.SelectParallelStreamAsync(static async (i, c) =>
                           {
                               await Task.Delay(5, c);
                               return i;
                           },
                           options,
                           ct)) { }

        Log($"Adaptive from minimum: peak concurrency over 3s = {peak} (min 1, max 32)");
        peak.ShouldBeGreaterThan(1);
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while (value > (current = Volatile.Read(ref target)) && Interlocked.CompareExchange(ref target, value, current) != current) { }
    }
}
