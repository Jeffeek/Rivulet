using System.Diagnostics;
using Rivulet.Base.Tests;
using Rivulet.Core;
using static Rivulet.StressTests.StressTestSupport;

namespace Rivulet.StressTests;

[Collection(TestCollections.StressSequential)]
public sealed class ThroughputStressTests
{
    [Fact(Explicit = true, Timeout = 60_000)]
    public async Task IoBound_ThroughputScalesWithParallelism()
    {
        using var deadline = DeadlineExtensions.Deadline(TimeSpan.FromSeconds(50), TestContext.Current.CancellationToken);
        var rates = new Dictionary<int, double>();

        foreach (var dop in new[] { 1, 4, 16, 64 })
        {
            // ~50 sequential rounds of a 10ms delay per DOP: each run lasts roughly a second
            // regardless of DOP
            var count = dop * 50;
            var sw = Stopwatch.StartNew();

            var results = await Enumerable.Range(0, count)
                .SelectParallelAsync(
                    static async (i, ct) =>
                    {
                        await Task.Delay(10, ct);
                        return i;
                    },
                    new() { MaxDegreeOfParallelism = dop },
                    deadline.Token);

            sw.Stop();
            results.Count.ShouldBe(count);
            rates[dop] = count / sw.Elapsed.TotalSeconds;
            Log($"I/O-bound DOP={dop,3}: {count,5} items in {sw.ElapsedMilliseconds,5} ms = {rates[dop],8:F0} items/s");
        }

        rates[64].ShouldBeGreaterThan(rates[1] * 4);
    }

    [Fact(Explicit = true, Timeout = 60_000)]
    public async Task CpuBound_ThroughputIsLoggedOnly()
    {
        using var deadline = DeadlineExtensions.Deadline(TimeSpan.FromSeconds(50), TestContext.Current.CancellationToken);
        const int count = 2_000;

        foreach (var dop in new[] { 1, Environment.ProcessorCount, Environment.ProcessorCount * 4 })
        {
            var sw = Stopwatch.StartNew();

            var results = await Enumerable.Range(0, count)
                .SelectParallelAsync(
                    static (i, _) =>
                    {
                        var acc = (uint)i;
                        for (var k = 0; k < 200_000; k++)
                            acc = unchecked((acc * 1664525u) + 1013904223u);
                        return ValueTask.FromResult(acc);
                    },
                    new() { MaxDegreeOfParallelism = dop },
                    deadline.Token);

            sw.Stop();
            results.Count.ShouldBe(count);
            Log($"CPU-bound DOP={dop,3}: {count} items in {sw.ElapsedMilliseconds,5} ms = {count / sw.Elapsed.TotalSeconds,8:F0} items/s");
        }
    }
}
