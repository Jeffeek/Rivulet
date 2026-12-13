using Rivulet.Base.Tests;
using Rivulet.Core;
using static Rivulet.StressTests.StressTestSupport;

namespace Rivulet.StressTests;

[Collection(TestCollections.StressSequential)]
public sealed class OrderingStressTests
{
    private const int LargeCount = 1_000_000;

    // Occasional yields force completions out of source order.
    private static async ValueTask<int> Shuffled(int i, CancellationToken _)
    {
        if (i % 97 == 0)
            await Task.Yield();
        return i;
    }

    [Fact(Explicit = true, Timeout = 120_000)]
    public async Task OrderedOutput_List_PreservesSourceOrder_At1M()
    {
        using var deadline = DeadlineExtensions.Deadline(TimeSpan.FromSeconds(100), TestContext.Current.CancellationToken);

        var results = await Enumerable.Range(0, LargeCount)
            .SelectParallelAsync(Shuffled, new() { MaxDegreeOfParallelism = 32, OrderedOutput = true }, deadline.Token);

        results.Count.ShouldBe(LargeCount);
        for (var i = 0; i < LargeCount; i++)
        {
            if (results[i] != i)
                Assert.Fail($"results[{i}] = {results[i]}");
        }
    }

    [Fact(Explicit = true, Timeout = 120_000)]
    public async Task OrderedOutput_Stream_PreservesSourceOrder_At1M()
    {
        using var deadline = DeadlineExtensions.Deadline(TimeSpan.FromSeconds(100), TestContext.Current.CancellationToken);
        var expected = 0;

        await foreach (var x in Enumerable.Range(0, LargeCount).ToAsyncEnumerable()
                           .SelectParallelStreamAsync(Shuffled, new() { MaxDegreeOfParallelism = 32, OrderedOutput = true }, deadline.Token))
        {
            if (x != expected) Assert.Fail($"position {expected} yielded {x}");
            expected++;
        }

        expected.ShouldBe(LargeCount);
    }

    [Fact(Explicit = true, Timeout = 120_000)]
    public async Task UnorderedOutput_Stream_NoLossNoDuplicates_At1M()
    {
        using var deadline = DeadlineExtensions.Deadline(TimeSpan.FromSeconds(100), TestContext.Current.CancellationToken);
        var seen = new bool[LargeCount];
        var total = 0;

        await foreach (var x in Enumerable.Range(0, LargeCount).ToAsyncEnumerable()
                           .SelectParallelStreamAsync(Shuffled, new() { MaxDegreeOfParallelism = 32 }, deadline.Token))
        {
            if (seen[x]) Assert.Fail($"duplicate {x}");
            seen[x] = true;
            total++;
        }

        total.ShouldBe(LargeCount);
    }

    [Fact(Explicit = true, Timeout = 120_000)]
    public async Task OrderedOutput_Stream_SlowHead_ReorderBufferGrowthIsLogged()
    {
        using var deadline = DeadlineExtensions.Deadline(TimeSpan.FromSeconds(100), TestContext.Current.CancellationToken);
        const int count = 200_000;
        var completedOthers = 0;
        var baseline = GC.GetTotalMemory(forceFullCollection: true);
        long heldBytes = 0;

        var stream = Enumerable.Range(0, count).ToAsyncEnumerable()
            .SelectParallelStreamAsync(
                async (i, ct) =>
                {
                    if (i != 0)
                    {
                        Interlocked.Increment(ref completedOthers);
                        return i;
                    }

                    while (Volatile.Read(ref completedOthers) < count - 1)
                        await Task.Delay(10, ct);
                    await Task.Delay(200, ct); // let the last results land in the buffer
                    heldBytes = GC.GetTotalMemory(forceFullCollection: true) - baseline;
                    return i;
                },
                new() { MaxDegreeOfParallelism = 16, ChannelCapacity = 64, OrderedOutput = true },
                deadline.Token);

        var expected = 0;
        await foreach (var x in stream)
        {
            if (x != expected) Assert.Fail($"position {expected} yielded {x}");
            expected++;
        }

        expected.ShouldBe(count);
        Log($"Slow head: {count - 1} results buffered with ChannelCapacity=64; managed heap grew by {heldBytes / 1024.0 / 1024.0:F1} MB");
    }
}
