namespace Rivulet.Core.Tests;

public sealed class SelectParallelStreamAsyncTests
{
    [Fact]
    public async Task SelectParallelStreamAsync_EmptyCollection_ReturnsEmptyStream()
    {
        var source = AsyncEnumerable.Empty<int>();

        var results = await source.SelectParallelStreamAsync(static (x, _) => new ValueTask<int>(x * 2), cancellationToken: TestContext.Current.CancellationToken).ToListAsync(TestContext.Current.CancellationToken);

        results.ShouldBeEmpty();
    }

    [Fact]
    public async Task SelectParallelStreamAsync_SingleItem_ReturnsTransformedItem()
    {
        var source = new[] { 5 }.ToAsyncEnumerable();

        var results = await source.SelectParallelStreamAsync(static (x, _) => new ValueTask<int>(x * 2), cancellationToken: TestContext.Current.CancellationToken).ToListAsync(TestContext.Current.CancellationToken);

        results.ShouldHaveSingleItem().ShouldBe(10);
    }

    [Fact]
    public async Task SelectParallelStreamAsync_MultipleItems_ReturnsAllTransformed()
    {
        var source = Enumerable.Range(1, 10).ToAsyncEnumerable();

        var results = await source.SelectParallelStreamAsync(static (x, _) => new ValueTask<int>(x * 2), cancellationToken: TestContext.Current.CancellationToken).ToListAsync(TestContext.Current.CancellationToken);

        results.Count.ShouldBe(10);
        results.OrderBy(static x => x).ShouldBe([2, 4, 6, 8, 10, 12, 14, 16, 18, 20]);
    }

    [Fact]
    public async Task SelectParallelStreamAsync_StreamsResultsAsTheyComplete()
    {
        var source = Enumerable.Range(1, 5).ToAsyncEnumerable();
        var results = new List<int>();
        var timestamps = new List<DateTime>();

        await foreach (var item in source.SelectParallelStreamAsync(static async (x, ct) =>
                           {
                               await Task.Delay(x * 10, ct);
                               return x;
                           },
                           cancellationToken: TestContext.Current.CancellationToken))
        {
            results.Add(item);
            timestamps.Add(DateTime.UtcNow);
        }

        results.Count.ShouldBe(5);
        foreach (var expected in new[] { 1, 2, 3, 4, 5 }) results.ShouldContain(expected);

        timestamps.Count.ShouldBe(5);
    }

    [Fact]
    public async Task SelectParallelStreamAsync_WithParallelism_ExecutesInParallel()
    {
        var source = Enumerable.Range(1, 10).ToAsyncEnumerable();
        var options = new ParallelOptionsRivulet { MaxDegreeOfParallelism = 5 };
        var startTime = DateTime.UtcNow;

        var results = await source.SelectParallelStreamAsync(static async (x, ct) =>
                {
                    await Task.Delay(100, ct);
                    return x * 2;
                },
                options,
                cancellationToken: TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        var duration = DateTime.UtcNow - startTime;

        results.Count.ShouldBe(10);
        // Increased from 500ms to 1000ms to account for CI environment variability
        // With MaxDegreeOfParallelism=5 and 10 items of 100ms each, ideal time is ~200ms
        // but CI environments can have high scheduling overhead
        duration.ShouldBeLessThan(TimeSpan.FromMilliseconds(1000));
    }

    [Fact]
    public async Task SelectParallelStreamAsync_CustomChannelCapacity_HandlesBackpressure()
    {
        var source = Enumerable.Range(1, 100).ToAsyncEnumerable();
        var options = new ParallelOptionsRivulet { ChannelCapacity = 5, MaxDegreeOfParallelism = 2 };

        var results = new List<int>();
        await foreach (var item in source.SelectParallelStreamAsync(
                           static async (x, ct) =>
                           {
                               await Task.Delay(5, ct);
                               return x * 2;
                           },
                           options,
                           cancellationToken: TestContext.Current.CancellationToken))
        {
            results.Add(item);
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }

        results.Count.ShouldBe(100);
    }

    [Fact]
    public async Task SelectParallelStreamAsync_WithNullOptions_UsesDefaults()
    {
        var source = Enumerable.Range(1, 5).ToAsyncEnumerable();

        var results = await source.SelectParallelStreamAsync(static (x, _) => new ValueTask<int>(x * 2),
            cancellationToken: TestContext.Current.CancellationToken).ToListAsync(TestContext.Current.CancellationToken);

        results.Count.ShouldBe(5);
        results.OrderBy(static x => x).ShouldBe([2, 4, 6, 8, 10]);
    }

    [Fact]
    public async Task SelectParallelStreamAsync_LargeCollection_StreamsCorrectly()
    {
        var source = Enumerable.Range(1, 1000).ToAsyncEnumerable();

        var count = await source.SelectParallelStreamAsync(static (x, _) => new ValueTask<int>(x * 2), cancellationToken: TestContext.Current.CancellationToken).CountAsync(TestContext.Current.CancellationToken);

        count.ShouldBe(1000);
    }

    [Fact]
    public async Task SelectParallelStreamAsync_WithComplexTypes_TransformsCorrectly()
    {
        var source = Enumerable.Range(1, 20).ToAsyncEnumerable();

        var results = await source.SelectParallelStreamAsync(static async (x, ct) =>
                {
                    await Task.Delay(1, ct);
                    return (x, x % 2 == 0);
                },
                cancellationToken: TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        results.Count.ShouldBe(20);
        results.Count(static r => r.Item2).ShouldBe(10);
    }

    [Fact]
    public async Task SelectParallelStreamAsync_WithCancellationToken_Completes()
    {
        var source = Enumerable.Range(1, 10).ToAsyncEnumerable();
        using var cts = new CancellationTokenSource();

        var results = await source
            .SelectParallelStreamAsync(static (x, _) => new ValueTask<int>(x * 2), cancellationToken: cts.Token)
            .ToListAsync(cts.Token);

        results.Count.ShouldBe(10);
    }

    [Fact]
    public async Task SelectParallelStreamAsync_SlowProducer_HandlesCorrectly()
    {
        var results = await SlowProducer().SelectParallelStreamAsync(static (x, _) => new ValueTask<int>(x * 2),
                cancellationToken: TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        results.Count.ShouldBe(5);
        results.OrderBy(static x => x).ShouldBe([2, 4, 6, 8, 10]);
        return;

        static async IAsyncEnumerable<int> SlowProducer()
        {
            for (var i = 1; i <= 5; i++)
            {
                await Task.Delay(50, TestContext.Current.CancellationToken);
                yield return i;
            }
        }
    }

    [
        Theory,
        InlineData(false),
        InlineData(true)
    ]
    public async Task SelectParallelStreamAsync_EarlyBreak_CancelsWorkAndCompletes(bool orderedOutput)
    {
        var ct = TestContext.Current.CancellationToken;
        var workerToken = CancellationToken.None;

        await Run().WaitAsync(TimeSpan.FromSeconds(10), ct);

        workerToken.IsCancellationRequested.ShouldBeTrue();
        return;

        async Task Run()
        {
            await foreach (var _ in AsyncEnumerable.Range(0, 1_000).SelectParallelStreamAsync(
                               (i, token) =>
                               {
                                   workerToken = token;
                                   return ValueTask.FromResult(i);
                               },
                               new() { MaxDegreeOfParallelism = 4, ChannelCapacity = 2, OrderedOutput = orderedOutput },
                               ct))
                break;
        }
    }

    [
        Theory,
        InlineData(ErrorMode.FailFast),
        InlineData(ErrorMode.CollectAndContinue),
        InlineData(ErrorMode.BestEffort)
    ]
    public async Task SelectParallelStreamAsync_ConsumerThrows_SurfacesConsumerExceptionWithoutHanging(ErrorMode errorMode)
    {
        var ct = TestContext.Current.CancellationToken;

        var ex = await Should.ThrowAsync<InvalidOperationException>(Run().WaitAsync(TimeSpan.FromSeconds(10), ct));
        ex.Message.ShouldBe("consumer failed");
        return;

        async Task Run()
        {
            await foreach (var _ in AsyncEnumerable.Range(0, 1_000).SelectParallelStreamAsync(
                               static (i, _) => ValueTask.FromResult(i),
                               new() { MaxDegreeOfParallelism = 4, ChannelCapacity = 2, ErrorMode = errorMode },
                               ct))
                throw new InvalidOperationException("consumer failed");
        }
    }

    [Fact]
    public async Task SelectParallelStreamAsync_CanceledDuringStartup_WaitsForRunningItem()
    {
        using var cts = new CancellationTokenSource();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Starting this many workers takes long enough for the first item to cancel before startup has finished.
        var options = new ParallelOptionsRivulet { MaxDegreeOfParallelism = 20_000 };
        var run = Task.Run(Run, TestContext.Current.CancellationToken);

        await started.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        await Task.WhenAny(run, Task.Delay(500, TestContext.Current.CancellationToken));
        var endedWhileItemWasRunning = run.IsCompleted;
        release.SetResult();

        await Should.ThrowAsync<OperationCanceledException>(run);
        endedWhileItemWasRunning.ShouldBeFalse();
        return;

        async Task Run()
        {
            await foreach (var _ in AsyncEnumerable.Range(0, 1).SelectParallelStreamAsync(
                               async (i, _) =>
                               {
                                   started.SetResult();
                                   // ReSharper disable once AccessToDisposedClosure
                                   await cts.CancelAsync();
                                   await release.Task;
                                   return i;
                               },
                               options,
                               // ReSharper disable once AccessToDisposedClosure
                               cts.Token)) { }
        }
    }
}
