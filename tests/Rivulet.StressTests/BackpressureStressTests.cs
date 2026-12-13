using Rivulet.Base.Tests;
using Rivulet.Core;
using static Rivulet.StressTests.StressTestSupport;

namespace Rivulet.StressTests;

[Collection(TestCollections.StressSequential)]
public sealed class BackpressureStressTests
{
    [Fact(Explicit = true, Timeout = 60_000)]
    public async Task SlowConsumer_InFlightWorkStaysBounded()
    {
        using var deadline = DeadlineExtensions.Deadline(TimeSpan.FromSeconds(50), TestContext.Current.CancellationToken);
        const int count = 300;
        const int dop = 8;
        const int capacity = 16;
        // Started-but-not-consumed items can sit in: workers (dop), output channel (capacity),
        // the consumer's hand (1). Slack of `capacity` covers any extra internal hand-off buffer.
        const int bound = dop + (capacity * 2) + 1;

        var started = 0;
        var consumed = 0;
        var maxGap = 0;
        var gate = new Lock();

        var stream = TestDataGenerators.GenerateItemsAsync(count)
            .SelectParallelStreamAsync(
                (i, _) =>
                {
                    // ReSharper disable once AccessToModifiedClosure
                    var gap = Interlocked.Increment(ref started) - Volatile.Read(ref consumed);
                    lock (gate) maxGap = Math.Max(maxGap, gap);
                    return ValueTask.FromResult(i);
                },
                new() { MaxDegreeOfParallelism = dop, ChannelCapacity = capacity },
                deadline.Token);

        await foreach (var _ in stream)
        {
            await Task.Delay(1, deadline.Token);
            Interlocked.Increment(ref consumed);
        }

        Log($"Slow consumer: max started-minus-consumed gap {maxGap} (bound {bound})");
        consumed.ShouldBe(count);
        maxGap.ShouldBeLessThanOrEqualTo(bound);
    }

    [Fact(Explicit = true, Timeout = 60_000)]
    public Task SelectStream_EarlyBreak_CompletesPromptly() =>
        AssertEarlyBreakCompletes(TestContext.Current.CancellationToken,
            static ct => TestDataGenerators.GenerateItemsAsync(10_000)
                .SelectParallelStreamAsync(
                    static async (i, _) =>
                    {
                        await Task.Yield();
                        return i;
                    },
                    new() { MaxDegreeOfParallelism = 4, ChannelCapacity = 2 },
                    ct));

    [Fact(Explicit = true, Timeout = 60_000)]
    public Task BatchStream_EarlyBreak_CompletesPromptly() =>
        AssertEarlyBreakCompletes(TestContext.Current.CancellationToken,
            static ct => TestDataGenerators.GenerateItemsAsync(10_000)
                .BatchParallelStreamAsync(
                    10,
                    static async (batch, _) =>
                    {
                        await Task.Yield();
                        return batch.Sum();
                    },
                    new() { MaxDegreeOfParallelism = 4, ChannelCapacity = 2 },
                    cancellationToken: ct));

    private static async Task AssertEarlyBreakCompletes<T>(CancellationToken testToken, Func<CancellationToken, IAsyncEnumerable<T>> createStream)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(testToken);

        var consume = Task.Run(async () =>
            {
                // ReSharper disable once AccessToDisposedClosure
                await foreach (var _ in createStream(cts.Token)) break;
            },
            testToken);

        var finished = await Task.WhenAny(consume, Task.Delay(TimeSpan.FromSeconds(5), testToken));
        var hung = finished != consume;

        // Always cancel so leaked workers/producers can unblock even when disposal hung.
        await cts.CancelAsync();

        hung.ShouldBeFalse("breaking out of the stream after the first item did not complete within 5s");
        await consume;
    }
}
