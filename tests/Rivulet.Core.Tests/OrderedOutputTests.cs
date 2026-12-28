using System.Collections.Concurrent;

namespace Rivulet.Core.Tests;

public sealed class OrderedOutputTests
{
    [Fact]
    public async Task SelectParallelAsync_WithOrderedOutput_ReturnsResultsInOrder()
    {
        var source = Enumerable.Range(1, 100).ToArray();
        var options = new ParallelOptionsRivulet { MaxDegreeOfParallelism = 16, OrderedOutput = true };

        var results = await source.SelectParallelAsync(static async (x, ct) =>
            {
                await Task.Delay(Random.Shared.Next(1, 10), ct);
                return x * 2;
            },
            options,
            cancellationToken: TestContext.Current.CancellationToken);

        results.Count.ShouldBe(100);
        results.ShouldBe(Enumerable.Range(1, 100).Select(static x => x * 2));
    }

    [Fact]
    public async Task SelectParallelAsync_WithoutOrderedOutput_MayReturnOutOfOrder()
    {
        var source = Enumerable.Range(1, 50).ToArray();
        var options = new ParallelOptionsRivulet { MaxDegreeOfParallelism = 16, OrderedOutput = false };

        var orderedCount = 0;
        const int totalRuns = 10;
        List<int> results = null!;
        for (var run = 0; run < totalRuns; run++)
        {
            results = await source.SelectParallelAsync(
                static async (x, ct) =>
                {
                    await Task.Delay(Random.Shared.Next(1, 5), ct);
                    return x;
                },
                options,
                cancellationToken: TestContext.Current.CancellationToken);

            if (results.SequenceEqual(source)) orderedCount++;
        }

        results.Count.ShouldBe(50);
        orderedCount.ShouldBe(0);
        results.OrderBy(static x => x)
            .ShouldBe(source.OrderBy(static x => x), "all items should be present regardless of order");
    }

    [Fact]
    public async Task SelectParallelStreamAsync_WithOrderedOutput_StreamsResultsInOrder()
    {
        var source = Enumerable.Range(1, 100).ToAsyncEnumerable();
        var options = new ParallelOptionsRivulet { MaxDegreeOfParallelism = 16, OrderedOutput = true };

        var results = await source.SelectParallelStreamAsync(static async (x, ct) =>
                {
                    await Task.Delay(Random.Shared.Next(1, 10), ct);
                    return x * 2;
                },
                options,
                cancellationToken: TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);


        results.Count.ShouldBe(100);
        results.ShouldBe(Enumerable.Range(1, 100).Select(static x => x * 2));
    }

    [Fact]
    public async Task SelectParallelStreamAsync_WithOrderedOutput_BuffersAndYieldsInSequence()
    {
        var source = new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }.ToAsyncEnumerable();
        var options = new ParallelOptionsRivulet { MaxDegreeOfParallelism = 10, OrderedOutput = true };

        var completionOrder = new List<int>();

        var results = await source.SelectParallelStreamAsync(async (x, ct) =>
                {
                    await Task.Delay((11 - x) * 10, ct);
                    lock (completionOrder) completionOrder.Add(x);

                    return x;
                },
                options,
                cancellationToken: TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        ((IEnumerable<int>)results).ShouldBe([1, 2, 3, 4, 5, 6, 7, 8, 9, 10], "results should be in order");
        completionOrder.SequenceEqual([1, 2, 3, 4, 5, 6, 7, 8, 9, 10])
            .ShouldBeFalse("completion should be out of order");
    }

    [Fact]
    public async Task SelectParallelAsync_OrderedOutput_WithErrors_MaintainsOrderForSuccessful()
    {
        var source = Enumerable.Range(1, 20).ToArray();
        var options = new ParallelOptionsRivulet
            { MaxDegreeOfParallelism = 8, OrderedOutput = true, ErrorMode = ErrorMode.BestEffort };

        var results = await source.SelectParallelAsync(
            static async (x, ct) =>
            {
                await Task.Delay(Random.Shared.Next(1, 5), ct);
                return x % 5 == 0 ? throw new InvalidOperationException($"Error at {x}") : x * 2;
            },
            options,
            cancellationToken: TestContext.Current.CancellationToken);

        var expected = Enumerable.Range(1, 20)
            .Where(static x => x % 5 != 0)
            .Select(static x => x * 2)
            .ToList();

        results.ShouldBe(expected);
    }

    [Fact]
    public async Task SelectParallelStreamAsync_OrderedOutput_WithCancellation_YieldsInOrder()
    {
        var source = Enumerable.Range(1, 100).ToAsyncEnumerable();
        using var cts = new CancellationTokenSource();
        var options = new ParallelOptionsRivulet { MaxDegreeOfParallelism = 16, OrderedOutput = true };

        var results = new List<int>();

        try
        {
            await foreach (var result in source.SelectParallelStreamAsync(
                               static async (x, ct) =>
                               {
                                   await Task.Delay(Random.Shared.Next(1, 5), ct);
                                   return x * 2;
                               },
                               options,
                               cts.Token))
            {
                results.Add(result);
                if (results.Count >= 20) await cts.CancelAsync();
            }
        }
        catch (OperationCanceledException)
        {
            // Expected
        }

        results.Take(20).ShouldBe(Enumerable.Range(1, 20).Select(static x => x * 2));
    }

    [Fact]
    public async Task SelectParallelAsync_OrderedOutput_EmptySource_ReturnsEmpty()
    {
        var source = Enumerable.Empty<int>();
        var options = new ParallelOptionsRivulet { OrderedOutput = true };

        var results = await source.SelectParallelAsync(
            static async (x, ct) =>
            {
                await Task.Delay(10, ct);
                return x * 2;
            },
            options,
            cancellationToken: TestContext.Current.CancellationToken);

        results.ShouldBeEmpty();
    }

    [Fact]
    public async Task SelectParallelAsync_OrderedOutput_SingleItem_ReturnsSingleItem()
    {
        var source = new[] { 42 };
        var options = new ParallelOptionsRivulet { OrderedOutput = true };

        var results = await source.SelectParallelAsync(
            static async (x, ct) =>
            {
                await Task.Delay(10, ct);
                return x * 2;
            },
            options,
            cancellationToken: TestContext.Current.CancellationToken);

        results.ShouldBe(new[] { 84 });
    }

    [Fact]
    public async Task SelectParallelStreamAsync_OrderedOutput_WithRetries_MaintainsOrder()
    {
        var source = Enumerable.Range(1, 20).ToAsyncEnumerable();
        var attemptCounts = new ConcurrentDictionary<int, int>();
        var options = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = 8, OrderedOutput = true, MaxRetries = 2,
            IsTransient = static ex => ex is InvalidOperationException
        };

        var results = await source.SelectParallelStreamAsync(async (x, ct) =>
                {
                    await Task.Delay(Random.Shared.Next(1, 5), ct);
                    var attempts = attemptCounts.AddOrUpdate(x, 1, static (_, count) => count + 1);

                    return attempts == 1 && x % 3 == 0
                        ? throw new InvalidOperationException($"Transient error at {x}")
                        : x * 2;
                },
                options,
                cancellationToken: TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        results.ShouldBe(Enumerable.Range(1, 20).Select(static x => x * 2));
        attemptCounts.Values.ShouldContain(static v => v > 1, "some items should have retried");
    }

    [Fact]
    public async Task SelectParallelAsync_OrderedOutput_LargeDataset_MaintainsOrder()
    {
        var source = Enumerable.Range(1, 1000).ToArray();
        var options = new ParallelOptionsRivulet { MaxDegreeOfParallelism = 32, OrderedOutput = true };

        var results = await source.SelectParallelAsync(
            static async (x, ct) =>
            {
                await Task.Delay(Random.Shared.Next(1, 3), ct);
                return x;
            },
            options,
            cancellationToken: TestContext.Current.CancellationToken);

        results.Count.ShouldBe(1000);
        results.ShouldBe((IEnumerable<int>)source, "large dataset should maintain order");
    }

    [Fact]
    public async Task SelectParallelStreamAsync_OrderedOutput_WithLifecycleHooks_MaintainsOrder()
    {
        var source = Enumerable.Range(1, 50).ToAsyncEnumerable();
        var startedItems = new ConcurrentBag<int>();
        var completedItems = new ConcurrentBag<int>();

        var options = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = 16,
            OrderedOutput = true,
            OnStartItemAsync = async idx =>
            {
                startedItems.Add(idx);
                await Task.CompletedTask;
            },
            OnCompleteItemAsync = async idx =>
            {
                completedItems.Add(idx);
                await Task.CompletedTask;
            }
        };

        var results = await source.SelectParallelStreamAsync(static async (x, ct) =>
                {
                    await Task.Delay(Random.Shared.Next(1, 5), ct);
                    return x * 2;
                },
                options,
                cancellationToken: TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        results.ShouldBe(Enumerable.Range(1, 50).Select(static x => x * 2));
        startedItems.Count.ShouldBe(50);
        completedItems.Count.ShouldBe(50);
    }

    [
        Theory,
        InlineData(false),
        InlineData(true)
    ]
    public async Task SelectParallelStreamAsync_OrderedOutput_MissingIndex_FlushesBufferedResultsInOrder(bool breakDuringFlush)
    {
        var ct = TestContext.Current.CancellationToken;
        var results = new List<int>();

        // Item 0 fails and is skipped: every later result is still yielded, in order.
        await Run().WaitAsync(TimeSpan.FromSeconds(10), ct);

        results.ShouldBe(breakDuringFlush ? new[] { 1 } : Enumerable.Range(1, 19).ToArray());
        return;

        async Task Run()
        {
            await foreach (var result in AsyncEnumerable.Range(0, 20).SelectParallelStreamAsync(
                               static (i, _) => i == 0 ? throw new InvalidOperationException("item 0") : ValueTask.FromResult(i),
                               new() { MaxDegreeOfParallelism = 4, OrderedOutput = true, ErrorMode = ErrorMode.BestEffort },
                               ct))
            {
                results.Add(result);
                if (breakDuringFlush) break;
            }
        }
    }

    [Fact]
    public async Task SelectParallelStreamAsync_OrderedOutput_FailedItem_DoesNotStallLaterResults()
    {
        var ct = TestContext.Current.CancellationToken;
        var secondReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var results = new List<int>();

        await Run().WaitAsync(TimeSpan.FromSeconds(10), ct);

        results.ShouldBe([1, 2, 4]);
        return;

        async Task Run()
        {
            await foreach (var result in Source().SelectParallelStreamAsync(
                               static (i, _) => i is 0 or 3 ? throw new InvalidOperationException("item") : ValueTask.FromResult(i),
                               new() { MaxDegreeOfParallelism = 4, OrderedOutput = true, ErrorMode = ErrorMode.BestEffort },
                               ct))
            {
                results.Add(result);
                if (result == 2) secondReceived.TrySetResult();
            }
        }

        // The source only ends once a result behind the failed item 0 has reached the consumer.
        async IAsyncEnumerable<int> Source()
        {
            yield return 0;
            yield return 1;
            yield return 2;

            await secondReceived.Task;
            yield return 3;
            yield return 4;
        }
    }
}
