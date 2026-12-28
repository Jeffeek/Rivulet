using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Rivulet.Core.Tests;

[SuppressMessage("ReSharper", "AccessToDisposedClosure")]
public sealed class ErrorHandlingTests
{
    [Fact]
    public async Task FailFast_SelectParallelAsync_ThrowsImmediatelyOnFirstError()
    {
        var source = Enumerable.Range(1, 100);
        var options = new ParallelOptionsRivulet { ErrorMode = ErrorMode.FailFast, MaxDegreeOfParallelism = 10 };
        var processedCount = 0;

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(((Func<Task<List<int>>>?)Act)!);
        exception.Message.ShouldBe("Error at 5");
        processedCount.ShouldBeLessThan(100);
        return;

        Task<List<int>> Act() =>
            source.SelectParallelAsync(async (x, ct) =>
                {
                    Interlocked.Increment(ref processedCount);
                    await Task.Delay(10, ct);
                    return x == 5 ? throw new InvalidOperationException("Error at 5") : x * 2;
                },
                options,
                cancellationToken: TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task FailFast_SelectParallelStreamAsync_ThrowsOnFirstError()
    {
        var options = new ParallelOptionsRivulet { ErrorMode = ErrorMode.FailFast, MaxDegreeOfParallelism = 10 };

        await Assert.ThrowsAnyAsync<Exception>(Act);
        return;

        async Task Act()
        {
            var source = Enumerable.Range(1, 100).ToAsyncEnumerable();
            await foreach (var _ in source.SelectParallelStreamAsync(static async (x, ct) =>
                               {
                                   await Task.Delay(10, ct);
                                   return x == 5 ? throw new InvalidOperationException("Error at 5") : x * 2;
                               },
                               options))
            {
                // Consuming items
            }
        }
    }

    [Fact]
    public async Task CollectAndContinue_SelectParallelAsync_CollectsAllErrorsAndThrowsAggregateException()
    {
        var source = Enumerable.Range(1, 20);
        var options = new ParallelOptionsRivulet
            { ErrorMode = ErrorMode.CollectAndContinue, MaxDegreeOfParallelism = 5 };

        var act = () => source.SelectParallelAsync(
            static async (x, ct) =>
            {
                await Task.Delay(10, ct);
                return x % 5 == 0 ? throw new InvalidOperationException($"Error at {x}") : x * 2;
            },
            options,
            cancellationToken: TestContext.Current.CancellationToken);

        var exception = await act.ShouldThrowAsync<AggregateException>();
        exception.InnerExceptions.Count.ShouldBe(4);
        exception.InnerExceptions.ShouldAllBe(static x => x.GetType() == typeof(InvalidOperationException));
    }

    [Fact]
    public async Task CollectAndContinue_ProcessesSuccessfulItemsDespiteErrors()
    {
        var source = Enumerable.Range(1, 10);
        var options = new ParallelOptionsRivulet
            { ErrorMode = ErrorMode.CollectAndContinue, MaxDegreeOfParallelism = 3 };

        try
        {
            _ = await source.SelectParallelAsync(
                static async (x, ct) =>
                {
                    await Task.Delay(10, ct);
                    return x == 5 ? throw new InvalidOperationException("Error at 5") : x * 2;
                },
                options,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.Fail("Expected AggregateException");
        }
        catch (AggregateException ex)
        {
            ex.InnerExceptions.ShouldHaveSingleItem();
        }
    }

    [Fact]
    public async Task BestEffort_SelectParallelAsync_SwallowsErrorsAndContinues()
    {
        var source = Enumerable.Range(1, 20);
        var options = new ParallelOptionsRivulet { ErrorMode = ErrorMode.BestEffort, MaxDegreeOfParallelism = 5 };
        var errorCount = 0;

        var results = await source.SelectParallelAsync(
            async (x, ct) =>
            {
                await Task.Delay(10, ct);
                if (x % 5 != 0) return x * 2;

                Interlocked.Increment(ref errorCount);
                throw new InvalidOperationException($"Error at {x}");
            },
            options,
            cancellationToken: TestContext.Current.CancellationToken);

        results.Count.ShouldBe(16);
        errorCount.ShouldBe(4);
    }

    [Fact]
    public async Task BestEffort_SelectParallelStreamAsync_SwallowsErrorsAndStreamsSuccessfulResults()
    {
        var source = Enumerable.Range(1, 20).ToAsyncEnumerable();
        var options = new ParallelOptionsRivulet { ErrorMode = ErrorMode.BestEffort, MaxDegreeOfParallelism = 5 };
        var results = await source.SelectParallelStreamAsync(static async (x, ct) =>
                {
                    await Task.Delay(10, ct);
                    return x % 5 == 0 ? throw new InvalidOperationException($"Error at {x}") : x * 2;
                },
                options,
                cancellationToken: TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        results.Count.ShouldBe(16);
        foreach (var value in new[] { 10, 20, 30, 40 }) results.ShouldNotContain(value);
    }

    [Fact]
    public async Task OnErrorAsync_FailFast_IsCalled()
    {
        var source = Enumerable.Range(1, 100);
        var errorHandled = false;
        var options = new ParallelOptionsRivulet
        {
            ErrorMode = ErrorMode.FailFast,
            OnErrorAsync = (_, _) =>
            {
                errorHandled = true;
                return ValueTask.FromResult(false);
            }
        };

        await Assert.ThrowsAnyAsync<Exception>(((Func<Task<List<int>>>?)Act)!);
        errorHandled.ShouldBeTrue();
        return;

        Task<List<int>> Act() =>
            source.SelectParallelAsync(static async (x, ct) =>
                {
                    await Task.Delay(10, ct);
                    return x == 10 ? throw new InvalidOperationException("Test error") : x;
                },
                options,
                cancellationToken: TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task OnErrorAsync_BestEffort_InvokedForEachError()
    {
        var source = Enumerable.Range(1, 20);
        var errorIndices = new ConcurrentBag<int>();
        var options = new ParallelOptionsRivulet
        {
            ErrorMode = ErrorMode.BestEffort,
            OnErrorAsync = (idx, _) =>
            {
                errorIndices.Add(idx);
                return ValueTask.FromResult(true);
            }
        };

        var results = await source.SelectParallelAsync(
            static async (x, ct) =>
            {
                await Task.Delay(10, ct);
                return x % 5 == 0 ? throw new InvalidOperationException($"Error at {x}") : x * 2;
            },
            options,
            cancellationToken: TestContext.Current.CancellationToken);

        results.Count.ShouldBe(16);
        errorIndices.Count.ShouldBe(4);
    }

    [Fact]
    public async Task OnErrorAsync_CollectAndContinue_InvokedForEachError()
    {
        var source = Enumerable.Range(1, 20);
        var errorMessages = new ConcurrentBag<string>();
        var options = new ParallelOptionsRivulet
        {
            ErrorMode = ErrorMode.CollectAndContinue,
            OnErrorAsync = (_, ex) =>
            {
                errorMessages.Add(ex.Message);
                return ValueTask.FromResult(true);
            }
        };

        await Assert.ThrowsAsync<AggregateException>(((Func<Task<List<int>>>?)Act)!);
        errorMessages.Count.ShouldBe(2);
        errorMessages.ShouldContain("Error at 5");
        errorMessages.ShouldContain("Error at 15");
        return;

        Task<List<int>> Act() =>
            source.SelectParallelAsync(static async (x, ct) =>
                {
                    await Task.Delay(10, ct);
                    return x is 5 or 15 ? throw new InvalidOperationException($"Error at {x}") : x * 2;
                },
                options,
                cancellationToken: TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task OnErrorAsync_ReturningFalse_InCollectAndContinue_CancelsWork()
    {
        var source = Enumerable.Range(1, 100);
        var firstError = true;
        var options = new ParallelOptionsRivulet
        {
            ErrorMode = ErrorMode.CollectAndContinue,
            OnErrorAsync = (_, _) =>
            {
                if (!firstError) return ValueTask.FromResult(true);

                firstError = false;
                return ValueTask.FromResult(false);
            }
        };

        await Assert.ThrowsAsync<AggregateException>(((Func<Task<List<int>>>?)Act)!);
        return;

        Task<List<int>> Act() =>
            source.SelectParallelAsync(static async (x, ct) =>
                {
                    await Task.Delay(10, ct);
                    return x % 10 == 0 ? throw new InvalidOperationException($"Error at {x}") : x * 2;
                },
                options,
                cancellationToken: TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task CollectAndContinue_SelectParallelStreamAsync_ThrowsAggregateException()
    {
        var source = Enumerable.Range(1, 10).ToAsyncEnumerable();
        var options = new ParallelOptionsRivulet { ErrorMode = ErrorMode.CollectAndContinue };

        var exception = await Assert.ThrowsAsync<AggregateException>(async () =>
        {
            await foreach (var _ in source.SelectParallelStreamAsync(static async (x, ct) =>
                               {
                                   await Task.Delay(10, ct);
                                   return x == 5 ? throw new InvalidOperationException("Error at 5") : x * 2;
                               },
                               options,
                               cancellationToken: TestContext.Current.CancellationToken))
            {
                // Consuming items - will process all but throw AggregateException at the end
            }
        });

        exception.InnerExceptions.ShouldHaveSingleItem();
        exception.InnerExceptions[0].ShouldBeOfType<InvalidOperationException>();
        exception.InnerExceptions[0].Message.ShouldBe("Error at 5");
    }

    [Fact]
    public async Task OnErrorAsync_SelectParallelStreamAsync_BestEffort_ReturnsFalse_CancelsWork()
    {
        var errorCaught = false;
        var processedCount = 0;
        var options = new ParallelOptionsRivulet
        {
            ErrorMode = ErrorMode.BestEffort,
            MaxDegreeOfParallelism = 4,
            OnErrorAsync = (_, _) =>
            {
                if (errorCaught) return ValueTask.FromResult(true);

                errorCaught = true;
                return ValueTask.FromResult(false);
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(Act);
        errorCaught.ShouldBeTrue();
        processedCount.ShouldBeLessThan(100);
        return;

        async Task Act()
        {
            var source = Enumerable.Range(1, 100).ToAsyncEnumerable();
            await foreach (var _ in source.SelectParallelStreamAsync(async (x, ct) =>
                               {
                                   Interlocked.Increment(ref processedCount);
                                   await Task.Delay(10, ct);
                                   return x == 10 ? throw new InvalidOperationException($"Error at {x}") : x * 2;
                               },
                               options))
            {
                // Consuming items
            }
        }
    }

    [Fact]
    public async Task OnErrorAsync_SelectParallelStreamAsync_CollectAndContinue_ReturnsFalse_CancelsWork()
    {
        var errorCaught = false;
        var processedCount = 0;
        var options = new ParallelOptionsRivulet
        {
            ErrorMode = ErrorMode.CollectAndContinue,
            MaxDegreeOfParallelism = 4,
            OnErrorAsync = (_, _) =>
            {
                if (errorCaught) return ValueTask.FromResult(true);

                errorCaught = true;
                return ValueTask.FromResult(false);
            }
        };

        // CollectAndContinue collects all errors (including cancellations) into AggregateException
        var exception = await Assert.ThrowsAsync<AggregateException>(Act);
        errorCaught.ShouldBeTrue();
        processedCount.ShouldBeLessThan(100);

        // Should contain the original InvalidOperationException and cancellation exceptions
        exception.InnerExceptions.ShouldContain(static e => e is InvalidOperationException);
        return;

        async Task Act()
        {
            var source = Enumerable.Range(1, 100).ToAsyncEnumerable();
            await foreach (var _ in source.SelectParallelStreamAsync(async (x, ct) =>
                               {
                                   Interlocked.Increment(ref processedCount);
                                   await Task.Delay(10, ct);
                                   return x == 10 ? throw new InvalidOperationException($"Error at {x}") : x * 2;
                               },
                               options))
            {
                // Consuming items
            }
        }
    }

    [Fact]
    public async Task SelectParallelAsync_FailFast_ThrowsOriginalException_NotAggregateException()
    {
        var source = Enumerable.Range(1, 100);
        var options = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = 4,
            ErrorMode = ErrorMode.FailFast
        };

        var ex = await Should.ThrowAsync<InvalidOperationException>(() =>
            source.SelectParallelAsync(
                static async (x, ct) =>
                {
                    await Task.Delay(10, ct);
                    return x == 5 ? throw new InvalidOperationException("Item 5 failed") : x * 2;
                },
                options,
                cancellationToken: TestContext.Current.CancellationToken));

        // Should be the original exception, not wrapped in AggregateException
        ex.Message.ShouldContain("Item 5 failed");
    }

    [Fact]
    public async Task SelectParallelAsync_FailFast_ConsistentWithStreaming()
    {
        // Both APIs should throw the same exception type for the same failure
        var source = Enumerable.Range(1, 20);
        var options = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = 1,
            ErrorMode = ErrorMode.FailFast
        };

        var materializedException = await Should.ThrowAsync<InvalidOperationException>(() =>
            source.SelectParallelAsync(
                static (x, _) => x == 3
                    ? throw new InvalidOperationException("fail")
                    : new ValueTask<int>(x * 2),
                options,
                cancellationToken: TestContext.Current.CancellationToken));

        var streamException = await Should.ThrowAsync<InvalidOperationException>(async () =>
            await source.ToAsyncEnumerable()
                .SelectParallelStreamAsync(
                    static (x, _) => x == 3
                        ? throw new InvalidOperationException("fail")
                        : new ValueTask<int>(x * 2),
                    options,
                    cancellationToken: TestContext.Current.CancellationToken)
                .ToListAsync(TestContext.Current.CancellationToken));

        materializedException.GetType().ShouldBe(streamException.GetType());
    }

    [
        Theory,
        InlineData(ErrorMode.CollectAndContinue),
        InlineData(ErrorMode.BestEffort),
        InlineData(ErrorMode.FailFast)
    ]
    public async Task SelectParallelAsync_ThrowingOnErrorAsync_DoesNotHangAndSurfacesItemErrors(ErrorMode errorMode)
    {
        var ct = TestContext.Current.CancellationToken;
        var operation = Enumerable.Range(0, 20).SelectParallelAsync(
                static (i, _) => i < 10 ? throw new InvalidOperationException("item") : ValueTask.FromResult(i),
                new()
                {
                    MaxDegreeOfParallelism = 2,
                    ChannelCapacity = 1,
                    ErrorMode = errorMode,
                    OnErrorAsync = static (_, _) => throw new NotSupportedException("callback")
                },
                ct)
            .WaitAsync(TimeSpan.FromSeconds(10), ct);

        switch (errorMode)
        {
            case ErrorMode.CollectAndContinue:
                var aggregate = await Should.ThrowAsync<AggregateException>(operation);
                aggregate.InnerExceptions.Count.ShouldBe(10);
                aggregate.InnerExceptions.ShouldAllBe(static e => e is InvalidOperationException);
            break;
            case ErrorMode.BestEffort:
                (await operation).Count.ShouldBe(10);
            break;
            case ErrorMode.FailFast:
            default:
                (await Should.ThrowAsync<InvalidOperationException>(operation)).Message.ShouldBe("item");
            break;
        }
    }

    [Fact]
    public async Task SelectParallelStreamAsync_BestEffort_DoesNotRetainItemExceptions()
    {
        var failures = new ConcurrentQueue<WeakReference>();
        var alive = -1;

        await foreach (var _ in AsyncEnumerable.Range(0, 51).SelectParallelStreamAsync(
                           (i, _) => i < 50 ? throw Track(failures) : ValueTask.FromResult(i),
                           new() { MaxDegreeOfParallelism = 1, ErrorMode = ErrorMode.BestEffort },
                           TestContext.Current.CancellationToken))
        {
            // The operation is still running here, so anything it retains is still reachable.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            alive = failures.Count(static w => w.IsAlive);
        }

        failures.Count.ShouldBe(50);
        alive.ShouldBeInRange(0, 5); // the first error stays referenced for FailFast selection
        return;

        static Exception Track(ConcurrentQueue<WeakReference> failures)
        {
            var exception = new InvalidOperationException("item");
            failures.Enqueue(new(exception));
            return exception;
        }
    }

    [
        Theory,
        InlineData(false),
        InlineData(true)
    ]
    public async Task SelectParallelStreamAsync_CollectAndContinue_Cancelled_AggregatesOnlyWithItemErrors(bool withItemError)
    {
        var ct = TestContext.Current.CancellationToken;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var idle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!withItemError) failed.SetResult();

        var operation = Run();
        await Task.WhenAll(idle.Task, failed.Task).WaitAsync(TimeSpan.FromSeconds(10), ct);
        await cts.CancelAsync();
        var exception = await Record.ExceptionAsync(() => operation.WaitAsync(TimeSpan.FromSeconds(10), ct));

        if (withItemError)
            exception.ShouldBeOfType<AggregateException>().InnerExceptions.ShouldContain(static e => e is InvalidOperationException);
        else
            exception.ShouldBeAssignableTo<OperationCanceledException>();

        return;

        async Task Run()
        {
            await foreach (var _ in Source().SelectParallelStreamAsync(
                               static (i, _) => ValueTask.FromResult(i),
                               new()
                               {
                                   ErrorMode = ErrorMode.CollectAndContinue,
                                   OnStartItemAsync = _ => withItemError ? throw new InvalidOperationException("item") : ValueTask.CompletedTask,
                                   OnErrorAsync = (_, _) =>
                                   {
                                       failed.TrySetResult();
                                       return ValueTask.FromResult(true);
                                   }
                               },
                               cts.Token)) { }
        }

        async IAsyncEnumerable<int> Source([EnumeratorCancellation] CancellationToken token = default)
        {
            if (withItemError) yield return 1;

            idle.SetResult();
            await Task.Delay(Timeout.Infinite, token);
        }
    }
}
