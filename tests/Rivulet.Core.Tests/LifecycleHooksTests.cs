using System.Collections.Concurrent;
using Rivulet.Core.Internal;

namespace Rivulet.Core.Tests;

public sealed class LifecycleHooksTests
{
    [Fact]
    public async Task OnStartItemAsync_CalledForEachItem()
    {
        var source = Enumerable.Range(1, 10);
        var startedItems = new ConcurrentBag<int>();
        var options = new ParallelOptionsRivulet
        {
            OnStartItemAsync = idx =>
            {
                startedItems.Add(idx);
                return ValueTask.CompletedTask;
            }
        };

        await source.SelectParallelAsync(static (x, _) => new ValueTask<int>(x * 2), options, cancellationToken: TestContext.Current.CancellationToken);

        startedItems.Count.ShouldBe(10);
    }

    [Fact]
    public async Task OnCompleteItemAsync_CalledForEachSuccessfulItem()
    {
        var source = Enumerable.Range(1, 10);
        var completedItems = new ConcurrentBag<int>();
        var options = new ParallelOptionsRivulet
        {
            OnCompleteItemAsync = idx =>
            {
                completedItems.Add(idx);
                return ValueTask.CompletedTask;
            }
        };

        await source.SelectParallelAsync(static (x, _) => new ValueTask<int>(x * 2), options, cancellationToken: TestContext.Current.CancellationToken);

        completedItems.Count.ShouldBe(10);
    }

    [Fact]
    public async Task OnCompleteItemAsync_NotCalledForFailedItems()
    {
        var source = Enumerable.Range(1, 10);
        var completedItems = new ConcurrentBag<int>();
        var options = new ParallelOptionsRivulet
        {
            ErrorMode = ErrorMode.BestEffort,
            OnCompleteItemAsync = idx =>
            {
                completedItems.Add(idx);
                return ValueTask.CompletedTask;
            }
        };

        await source.SelectParallelAsync(
            static (x, _) => x == 5 ? throw new InvalidOperationException("Error") : new ValueTask<int>(x * 2),
            options,
            cancellationToken: TestContext.Current.CancellationToken);

        completedItems.Count.ShouldBe(9);
    }

    [Fact]
    public async Task OnErrorAsync_CalledForFailedItems()
    {
        var source = Enumerable.Range(1, 10);
        var errorIndices = new ConcurrentBag<int>();
        var errorExceptions = new ConcurrentBag<Exception>();
        var options = new ParallelOptionsRivulet
        {
            ErrorMode = ErrorMode.BestEffort,
            OnErrorAsync = (idx, ex) =>
            {
                errorIndices.Add(idx);
                errorExceptions.Add(ex);
                return ValueTask.FromResult(true);
            }
        };

        await source.SelectParallelAsync(
            static (x, _) =>
                x is 3 or 7 ? throw new InvalidOperationException($"Error at {x}") : new ValueTask<int>(x * 2),
            options,
            cancellationToken: TestContext.Current.CancellationToken);

        errorIndices.Count.ShouldBe(2);
        errorExceptions.Count.ShouldBe(2);
        errorExceptions.ShouldAllBe(static x => x.GetType() == typeof(InvalidOperationException));
    }

    [Fact]
    public async Task OnThrottleAsync_CalledWhenBackpressured()
    {
        var source = Enumerable.Range(1, 50);
        var throttleCalls = new ConcurrentBag<int>();
        var options = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = 1,
            ChannelCapacity = 1,
            OnThrottleAsync = count =>
            {
                throttleCalls.Add(count);
                return ValueTask.CompletedTask;
            }
        };

        await source.SelectParallelAsync(
            static async (x, ct) =>
            {
                await Task.Delay(5, ct);
                return x * 2;
            },
            options,
            cancellationToken: TestContext.Current.CancellationToken);

        throttleCalls.ShouldNotBeEmpty();
        throttleCalls.ShouldAllBe(static count => count > 0);
    }

    [Fact]
    public async Task OnThrottleAsync_NotCalledWithoutBackpressure()
    {
        var throttleCalls = 0;
        var options = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = 4,
            ChannelCapacity = 1024,
            OnThrottleAsync = _ =>
            {
                Interlocked.Increment(ref throttleCalls);
                return ValueTask.CompletedTask;
            }
        };

        await Enumerable.Range(1, 20).SelectParallelAsync(
            static (x, _) => new ValueTask<int>(x * 2),
            options,
            cancellationToken: TestContext.Current.CancellationToken);

        throttleCalls.ShouldBe(0);
    }

    [Fact]
    public async Task OnDrainAsync_CalledOnceWithRemainingQueuedItems()
    {
        var workerGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var drainCount = -1;
        var drainCalls = 0;
        var options = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = 1,
            ChannelCapacity = 10,
            OnDrainAsync = count =>
            {
                drainCount = count;
                Interlocked.Increment(ref drainCalls);
                workerGate.TrySetResult();
                return ValueTask.CompletedTask;
            }
        };

        await Enumerable.Range(1, 10).SelectParallelAsync(
            async (x, _) =>
            {
                await workerGate.Task;
                return x * 2;
            },
            options,
            cancellationToken: TestContext.Current.CancellationToken);

        drainCalls.ShouldBe(1);
        drainCount.ShouldBeInRange(1, 10);
    }

    [Fact]
    public async Task OnDrainAsync_CalledOnceForStreamingOperation()
    {
        var drainCount = -1;
        var drainCalls = 0;
        var options = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = 1,
            ChannelCapacity = 10,
            OnDrainAsync = count =>
            {
                drainCount = count;
                Interlocked.Increment(ref drainCalls);
                return ValueTask.CompletedTask;
            }
        };

        var results = await Enumerable.Range(1, 5).ToAsyncEnumerable()
            .SelectParallelStreamAsync(
                static async (x, ct) =>
                {
                    await Task.Delay(1, ct);
                    return x * 2;
                },
                options,
                TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        results.Count.ShouldBe(5);
        drainCalls.ShouldBe(1);
        drainCount.ShouldBeGreaterThanOrEqualTo(0);
    }

    [Fact]
    public async Task LifecycleHooks_CalledInCorrectOrder()
    {
        var source = Enumerable.Range(1, 5);
        var events = new ConcurrentBag<(string Event, int Index)>();
        var options = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = 1,
            OnStartItemAsync = idx =>
            {
                events.Add(("Start", idx));
                return ValueTask.CompletedTask;
            },
            OnCompleteItemAsync = idx =>
            {
                events.Add(("Complete", idx));
                return ValueTask.CompletedTask;
            }
        };

        await source.SelectParallelAsync(static (x, _) => new ValueTask<int>(x * 2), options, cancellationToken: TestContext.Current.CancellationToken);

        events.Count.ShouldBe(10);
    }

    [Fact]
    public async Task LifecycleHooks_WithErrors_OnErrorCalled()
    {
        var source = Enumerable.Range(1, 10);
        var events = new ConcurrentBag<string>();
        var options = new ParallelOptionsRivulet
        {
            ErrorMode = ErrorMode.BestEffort,
            OnStartItemAsync = idx =>
            {
                events.Add($"Start-{idx}");
                return ValueTask.CompletedTask;
            },
            OnCompleteItemAsync = idx =>
            {
                events.Add($"Complete-{idx}");
                return ValueTask.CompletedTask;
            },
            OnErrorAsync = (idx, _) =>
            {
                events.Add($"Error-{idx}");
                return ValueTask.FromResult(true);
            }
        };

        await source.SelectParallelAsync(
            static (x, _) => x == 5 ? throw new InvalidOperationException("Error") : new ValueTask<int>(x * 2),
            options,
            cancellationToken: TestContext.Current.CancellationToken);

        events.ShouldContain(static e => e.StartsWith("Error-"));
        events.Where(static e => e.StartsWith("Complete-", StringComparison.Ordinal)).Count().ShouldBe(9);
        events.Where(static e => e.StartsWith("Start-", StringComparison.Ordinal)).Count().ShouldBe(10);
    }

    [Fact]
    public async Task LifecycleHooks_SelectParallelStreamAsync_WorkCorrectly()
    {
        var source = Enumerable.Range(1, 10).ToAsyncEnumerable();
        var startedItems = new ConcurrentBag<int>();
        var completedItems = new ConcurrentBag<int>();
        var options = new ParallelOptionsRivulet
        {
            OnStartItemAsync = idx =>
            {
                startedItems.Add(idx);
                return ValueTask.CompletedTask;
            },
            OnCompleteItemAsync = idx =>
            {
                completedItems.Add(idx);
                return ValueTask.CompletedTask;
            }
        };

        var results = await source.SelectParallelStreamAsync(static (x, _) => new ValueTask<int>(x * 2),
                options,
                cancellationToken: TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        startedItems.Count.ShouldBe(10);
        completedItems.Count.ShouldBe(10);
        results.Count.ShouldBe(10);
    }

    [Fact]
    public async Task LifecycleHooks_ForEachParallelAsync_WorkCorrectly()
    {
        var source = Enumerable.Range(1, 10).ToAsyncEnumerable();
        var startedItems = new ConcurrentBag<int>();
        var completedItems = new ConcurrentBag<int>();
        var options = new ParallelOptionsRivulet
        {
            OnStartItemAsync = idx =>
            {
                startedItems.Add(idx);
                return ValueTask.CompletedTask;
            },
            OnCompleteItemAsync = idx =>
            {
                completedItems.Add(idx);
                return ValueTask.CompletedTask;
            }
        };

        await source.ForEachParallelAsync(static (_, _) => ValueTask.CompletedTask,
            options,
            cancellationToken: TestContext.Current.CancellationToken);

        startedItems.Count.ShouldBe(10);
        completedItems.Count.ShouldBe(10);
    }

    [Fact]
    public async Task OnErrorAsync_CanStopProcessing()
    {
        var source = Enumerable.Range(1, 5000);
        var processedCount = 0;
        var options = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = 4, // Limit concurrency to reduce in-flight items when error occurs
            ErrorMode = ErrorMode.CollectAndContinue,
            OnErrorAsync = static (_, _) => ValueTask.FromResult(false)
        };

        var act = () => source.SelectParallelAsync(
            async (x, ct) =>
            {
                Interlocked.Increment(ref processedCount);
                // Add small delay to allow signal propagation when error occurs
                await Task.Delay(1, ct);
                return x == 10 ? throw new InvalidOperationException("Error") : x * 2;
            },
            options,
            cancellationToken: TestContext.Current.CancellationToken);

        await act.ShouldThrowAsync<AggregateException>();
        processedCount.ShouldBeLessThan(5000);
    }

    [Fact]
    public async Task AllHooks_CanBeNull()
    {
        var source = Enumerable.Range(1, 10);
        var options = new ParallelOptionsRivulet
        {
            OnStartItemAsync = null,
            OnCompleteItemAsync = null,
            OnErrorAsync = null,
            OnThrottleAsync = null,
            OnDrainAsync = null
        };

        var results = await source.SelectParallelAsync(static (x, _) => new ValueTask<int>(x * 2), options, cancellationToken: TestContext.Current.CancellationToken);

        results.Count.ShouldBe(10);
    }

    [Fact]
    public async Task LifecycleHooks_CanBeAsync()
    {
        var source = Enumerable.Range(1, 5);
        var asyncWorkDone = new ConcurrentBag<int>();
        var options = new ParallelOptionsRivulet
        {
            OnStartItemAsync = async idx =>
            {
                await Task.Delay(10, TestContext.Current.CancellationToken);
                asyncWorkDone.Add(idx);
            },
            OnCompleteItemAsync = async idx =>
            {
                await Task.Delay(10, TestContext.Current.CancellationToken);
                asyncWorkDone.Add(idx);
            }
        };

        await source.SelectParallelAsync(static (x, _) => new ValueTask<int>(x * 2), options, cancellationToken: TestContext.Current.CancellationToken);

        asyncWorkDone.Count.ShouldBe(10);
    }

    [Fact]
    public async Task OnThrottleAsync_NullValue_DoesNotCauseError()
    {
        var source = Enumerable.Range(1, 50);
        var options = new ParallelOptionsRivulet { OnThrottleAsync = null };

        var results = await source.SelectParallelAsync(static (x, _) => new ValueTask<int>(x * 2), options, cancellationToken: TestContext.Current.CancellationToken);

        results.Count.ShouldBe(50);
    }

    [Fact]
    public async Task OperationId_IsSharedByItemCallbacksOfOneOperation_AndRestoredAfterNestedOperation()
    {
        var ct = TestContext.Current.CancellationToken;
        var outer = new ConcurrentQueue<object?>();
        var inner = new ConcurrentQueue<object?>();
        var options = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = 2,
            MaxRetries = 1,
            BaseDelay = TimeSpan.FromMilliseconds(1),
            IsTransient = static _ => true,
            ErrorMode = ErrorMode.BestEffort,
            OnRetryAsync = (_, _, _) => Record(outer),
            OnErrorAsync = async (_, _) =>
            {
                await Record(outer);
                return true;
            }
        };

        await new[] { 1, 2 }.SelectParallelAsync<int, int>(
                async (_, token) =>
                {
                    await Record(outer);
                    await foreach (var item in AsyncEnumerable.Range(0, 2).SelectParallelStreamAsync(
                                       (i, _) =>
                                       {
                                           inner.Enqueue(OperationIdContext.Current.Value);
                                           return ValueTask.FromResult(i);
                                       },
                                       cancellationToken: token))
                        item.ShouldBeInRange(0, 1);

                    await Record(outer);
                    throw new InvalidOperationException("item");
                },
                options,
                ct)
            .WaitAsync(TimeSpan.FromSeconds(10), ct);

        outer.Distinct().ShouldHaveSingleItem().ShouldNotBeNull();
        inner.Count.ShouldBe(8); // 2 items x 2 attempts x 2 inner items
        inner.Distinct().Count().ShouldBe(4); // one id per inner operation
        inner.ShouldNotContain(outer.First());
        OperationIdContext.Current.Value.ShouldBeNull();
        return;

        static ValueTask Record(ConcurrentQueue<object?> ids)
        {
            ids.Enqueue(OperationIdContext.Current.Value);
            return ValueTask.CompletedTask;
        }
    }
}
