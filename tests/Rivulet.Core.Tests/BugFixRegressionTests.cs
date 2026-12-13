using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Rivulet.Core.Observability;
using Rivulet.Core.Resilience;

namespace Rivulet.Core.Tests;

/// <summary>
///     Regression tests for high-severity bug fixes.
/// </summary>
[SuppressMessage("ReSharper", "AccessToDisposedClosure")]
public sealed class BugFixRegressionTests
{
    #region Fix #1: Copy constructor preserves null sub-options

    [Fact]
    public void ParallelOptionsRivulet_CopyConstructor_NullSubOptions_RemainNull()
    {
        var original = new ParallelOptionsRivulet();

        // All sub-options should be null by default
        original.Progress.ShouldBeNull();
        original.Metrics.ShouldBeNull();
        original.RateLimit.ShouldBeNull();
        original.CircuitBreaker.ShouldBeNull();
        original.AdaptiveConcurrency.ShouldBeNull();

        // Copy should preserve nulls
        var copy = new ParallelOptionsRivulet(original);

        copy.Progress.ShouldBeNull();
        copy.Metrics.ShouldBeNull();
        copy.RateLimit.ShouldBeNull();
        copy.CircuitBreaker.ShouldBeNull();
        copy.AdaptiveConcurrency.ShouldBeNull();
    }

    [Fact]
    public void ParallelOptionsRivulet_CopyConstructor_NonNullSubOptions_AreCopied()
    {
        var original = new ParallelOptionsRivulet
        {
            Progress = new ProgressOptions { ReportInterval = TimeSpan.FromSeconds(3) },
            Metrics = new MetricsOptions { SampleInterval = TimeSpan.FromSeconds(7) },
            RateLimit = new RateLimitOptions { TokensPerSecond = 50 },
            CircuitBreaker = new CircuitBreakerOptions { FailureThreshold = 10 },
            AdaptiveConcurrency = new AdaptiveConcurrencyOptions { MinConcurrency = 2 }
        };

        var copy = new ParallelOptionsRivulet(original);

        copy.Progress.ShouldNotBeNull();
        copy.Progress!.ReportInterval.ShouldBe(TimeSpan.FromSeconds(3));

        copy.Metrics.ShouldNotBeNull();
        copy.Metrics!.SampleInterval.ShouldBe(TimeSpan.FromSeconds(7));

        copy.RateLimit.ShouldNotBeNull();
        copy.RateLimit!.TokensPerSecond.ShouldBe(50);

        copy.CircuitBreaker.ShouldNotBeNull();
        copy.CircuitBreaker!.FailureThreshold.ShouldBe(10);

        copy.AdaptiveConcurrency.ShouldNotBeNull();
        copy.AdaptiveConcurrency!.MinConcurrency.ShouldBe(2);
    }

    [Fact]
    public async Task ParallelOptionsRivulet_CopyConstructor_NullRateLimit_DoesNotThrottle()
    {
        // If the copy constructor incorrectly creates a non-null RateLimitOptions from null,
        // a TokenBucket would be created and throttle operations.
        var original = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = 4,
            RateLimit = null // Explicitly null — no rate limiting
        };

        var copy = new ParallelOptionsRivulet(original);
        copy.RateLimit.ShouldBeNull();

        // Process many items quickly — should not be rate-limited
        var source = Enumerable.Range(1, 200);
        var results = await source.SelectParallelAsync(
            static (x, _) => new ValueTask<int>(x * 2),
            copy,
            cancellationToken: TestContext.Current.CancellationToken);

        results.Count.ShouldBe(200);
    }

    [Fact]
    public async Task ParallelOptionsRivulet_CopyConstructor_NullCircuitBreaker_DoesNotActivate()
    {
        var original = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = 1,
            ErrorMode = ErrorMode.BestEffort,
            CircuitBreaker = null
        };

        var copy = new ParallelOptionsRivulet(original);
        copy.CircuitBreaker.ShouldBeNull();

        // All items should fail without circuit breaker tripping
        var source = Enumerable.Range(1, 20);
        var results = await source.SelectParallelAsync(
            static (x, _) => x <= 10
                ? throw new InvalidOperationException("fail")
                : new ValueTask<int>(x * 2),
            copy,
            cancellationToken: TestContext.Current.CancellationToken);

        // Without a circuit breaker, all non-failing items should succeed
        results.Count.ShouldBe(10);
    }

    #endregion

    #region Fix #2: Fallback does not swallow OperationCanceledException

    [Fact]
    public async Task OnFallback_WithCancellation_PropagatesCancellation()
    {
        var source = new[] { 1, 2, 3 };
        using var cts = new CancellationTokenSource();
        var fallbackCalled = false;

        var options = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = 1,
            ErrorMode = ErrorMode.FailFast,
            OnFallback = (_, _) =>
            {
                fallbackCalled = true;
                return -1;
            }
        };

        // Cancel immediately
        await cts.CancelAsync();

        var act = () => source.SelectParallelAsync(
            static async (x, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(10, ct);
                return x * 2;
            },
            options,
            cts.Token);

        await act.ShouldThrowAsync<OperationCanceledException>();
        fallbackCalled.ShouldBeFalse();
    }

    [Fact]
    public async Task OnFallback_WithCancellationDuringProcessing_PropagatesCancellation()
    {
        var source = Enumerable.Range(1, 50);
        using var cts = new CancellationTokenSource();
        var fallbackCount = 0;

        var options = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = 1,
            ErrorMode = ErrorMode.FailFast,
            OnFallback = (_, _) =>
            {
                Interlocked.Increment(ref fallbackCount);
                return -1;
            }
        };

        var processedCount = 0;

        var task = source.SelectParallelAsync(
            async (x, ct) =>
            {
                var count = Interlocked.Increment(ref processedCount);
                if (count == 5) await cts.CancelAsync();

                ct.ThrowIfCancellationRequested();
                await Task.Delay(10, ct);
                return x * 2;
            },
            options,
            cts.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await task);

        // Fallback should NOT have been called for cancellation
        fallbackCount.ShouldBe(0);
    }

    [Fact]
    public async Task OnFallback_WithNonCancellationError_StillInvokesFallback()
    {
        var source = new[] { 1, 2, 3 };
        var fallbackCalled = false;

        var options = new ParallelOptionsRivulet
        {
            ErrorMode = ErrorMode.BestEffort,
            MaxRetries = 0,
            OnFallback = (_, _) =>
            {
                fallbackCalled = true;
                return -1;
            }
        };

        var results = await source.SelectParallelAsync(
            static (x, _) => x == 2
                ? throw new InvalidOperationException("real error")
                : new ValueTask<int>(x * 2),
            options,
            cancellationToken: TestContext.Current.CancellationToken);

        results.Count.ShouldBe(3);
        results.ShouldContain(-1);
        fallbackCalled.ShouldBeTrue();
    }

    #endregion

    #region Fix #3: AdaptiveConcurrencyController SemaphoreSlim overflow protection

    [Fact]
    public async Task AdaptiveConcurrencyController_ConcurrencyIncrease_WhenAllWorkersIdle_DoesNotThrow()
    {
        // Create controller with small initial concurrency
        await using var controller = new AdaptiveConcurrencyController(new AdaptiveConcurrencyOptions
        {
            MinConcurrency = 1,
            MaxConcurrency = 10,
            InitialConcurrency = 2,
            SampleInterval = TimeSpan.FromMilliseconds(50),
            MinSuccessRate = 0.5
        });

        // Acquire and immediately release to generate success samples
        // This ensures all semaphore slots are released (idle workers)
        for (var i = 0; i < 5; i++)
        {
            await controller.AcquireAsync(TestContext.Current.CancellationToken);
            controller.Release(TimeSpan.FromMilliseconds(1), true);
        }

        // Wait for sampling timer to fire and attempt to increase concurrency
        // The SemaphoreSlim.Release(delta) should not throw SemaphoreFullException
        await Task.Delay(200, TestContext.Current.CancellationToken);

        // Verify the controller is still functional
        var act = async () =>
        {
            await controller.AcquireAsync(TestContext.Current.CancellationToken);
            controller.Release(TimeSpan.FromMilliseconds(1), true);
        };

        await act.ShouldNotThrowAsync();
    }

    [Fact]
    public async Task AdaptiveConcurrency_RapidSuccesses_DoesNotCrashOnSemaphoreOverflow()
    {
        var source = Enumerable.Range(1, 100);
        var options = new ParallelOptionsRivulet
        {
            AdaptiveConcurrency = new AdaptiveConcurrencyOptions
            {
                MinConcurrency = 1,
                MaxConcurrency = 20,
                InitialConcurrency = 1,
                SampleInterval = TimeSpan.FromMilliseconds(30),
                MinSuccessRate = 0.1,
                IncreaseStrategy = AdaptiveConcurrencyStrategy.Aggressive
            }
        };

        // Should complete without SemaphoreFullException
        var results = await source.SelectParallelAsync(
            static (x, _) => new ValueTask<int>(x * 2),
            options,
            cancellationToken: TestContext.Current.CancellationToken);

        results.Count.ShouldBe(100);
    }

    #endregion

    #region Fix #4: CircuitBreaker HalfOpen limits concurrent probe requests

    [Fact]
    public async Task CircuitBreaker_HalfOpen_LimitsConcurrentProbeRequests()
    {
        const int successThreshold = 2;
        var cb = new CircuitBreaker(new CircuitBreakerOptions
        {
            FailureThreshold = 2,
            SuccessThreshold = successThreshold,
            OpenTimeout = TimeSpan.FromMilliseconds(100)
        });

        // Open the circuit
        for (var i = 0; i < 2; i++)
        {
            try
            {
                await cb.ExecuteAsync<int>(
                    static () => throw new InvalidOperationException("fail"),
                    TestContext.Current.CancellationToken);
            }
            catch (InvalidOperationException) { }
        }

        cb.State.ShouldBe(CircuitBreakerState.Open);

        // Wait for OpenTimeout to allow HalfOpen transition
        await Task.Delay(150, TestContext.Current.CancellationToken);

        // Now fire many concurrent requests — only SuccessThreshold should be allowed through
        var allowedCount = 0;
        var rejectedCount = 0;
        var tasks = Enumerable.Range(0, 20).Select(async _ =>
        {
            try
            {
                await cb.ExecuteAsync(static async () =>
                    {
                        await Task.Delay(50, TestContext.Current.CancellationToken); // Hold the slot
                        return 1;
                    },
                    TestContext.Current.CancellationToken);

                Interlocked.Increment(ref allowedCount);
            }
            catch (CircuitBreakerOpenException)
            {
                Interlocked.Increment(ref rejectedCount);
            }
        }).ToArray();

        await Task.WhenAll(tasks);

        // Only SuccessThreshold requests should have been allowed through
        allowedCount.ShouldBe(successThreshold);
        rejectedCount.ShouldBe(20 - successThreshold);
    }

    [Fact]
    public async Task CircuitBreaker_HalfOpen_PermitsRefreshedOnReopen()
    {
        var cb = new CircuitBreaker(new CircuitBreakerOptions
        {
            FailureThreshold = 1,
            SuccessThreshold = 2,
            OpenTimeout = TimeSpan.FromMilliseconds(50)
        });

        // Open the circuit
        try
        {
            await cb.ExecuteAsync<int>(
                static () => throw new InvalidOperationException("fail"),
                TestContext.Current.CancellationToken);
        }
        catch (InvalidOperationException) { }

        cb.State.ShouldBe(CircuitBreakerState.Open);

        // Wait for HalfOpen
        await Task.Delay(100, TestContext.Current.CancellationToken);

        // First probe — fail it to re-open
        try
        {
            await cb.ExecuteAsync<int>(
                static () => throw new InvalidOperationException("probe fail"),
                TestContext.Current.CancellationToken);
        }
        catch (InvalidOperationException) { }

        cb.State.ShouldBe(CircuitBreakerState.Open);

        // Wait for HalfOpen again
        await Task.Delay(100, TestContext.Current.CancellationToken);

        // Permits should be refreshed — should be able to probe again
        var result = await cb.ExecuteAsync(static () => ValueTask.FromResult(42), TestContext.Current.CancellationToken);
        result.ShouldBe(42);
    }

    [Fact]
    public async Task CircuitBreaker_HalfOpen_ExhaustedPermits_ThrowsWithHalfOpenState()
    {
        var cb = new CircuitBreaker(new CircuitBreakerOptions
        {
            FailureThreshold = 2,
            SuccessThreshold = 1,
            OpenTimeout = TimeSpan.FromMilliseconds(50)
        });

        // Open the circuit
        for (var i = 0; i < 2; i++)
        {
            try
            {
                await cb.ExecuteAsync<int>(
                    static () => throw new InvalidOperationException("fail"),
                    TestContext.Current.CancellationToken);
            }
            catch (InvalidOperationException) { }
        }

        // Wait for HalfOpen
        await Task.Delay(100, TestContext.Current.CancellationToken);

        // Use the one permit (SuccessThreshold = 1)
        // Hold it open with a long-running task so it doesn't close the circuit
        var holdPermit = cb.ExecuteAsync(static async () =>
            {
                await Task.Delay(500, TestContext.Current.CancellationToken);
                return 1;
            },
            TestContext.Current.CancellationToken);

        // Additional request while permit is held should be rejected with HalfOpen state
        var ex = await Should.ThrowAsync<CircuitBreakerOpenException>(async () =>
            await cb.ExecuteAsync(
                static () => ValueTask.FromResult(1),
                TestContext.Current.CancellationToken));

        ex.State.ShouldBe(CircuitBreakerState.HalfOpen);

        // Clean up the held task
        await holdPermit;
    }

    #endregion

    #region Fix #5: DecorrelatedJitter produces correct monotonically-increasing delays

    [Fact]
    public void BackoffCalculator_DecorrelatedJitter_DelayNeverBelowBaseDelay_AfterFirstAttempt()
    {
        var baseDelay = TimeSpan.FromMilliseconds(100);
        var previousDelay = TimeSpan.Zero;

        for (var attempt = 1; attempt <= 10; attempt++)
        {
            var delay = BackoffCalculator.CalculateDelay(BackoffStrategy.DecorrelatedJitter, baseDelay, attempt, ref previousDelay);

            if (attempt == 1)
            {
                // First attempt uses baseDelay directly
                delay.TotalMilliseconds.ShouldBe(100);
            }
            else
            {
                // Subsequent attempts: delay >= baseDelay (never decreasing below base)
                delay.TotalMilliseconds.ShouldBeGreaterThanOrEqualTo(baseDelay.TotalMilliseconds);
            }
        }
    }

    #endregion

    #region Fix #6: AdaptiveConcurrencyController volatile disposed + Release guard

    [Fact]
    public async Task AdaptiveConcurrencyController_ReleaseAfterDispose_DoesNotThrow()
    {
        var controller = new AdaptiveConcurrencyController(new AdaptiveConcurrencyOptions
        {
            MinConcurrency = 1,
            MaxConcurrency = 4,
            InitialConcurrency = 2,
            SampleInterval = TimeSpan.FromSeconds(10)
        });

        // Acquire a slot
        await controller.AcquireAsync(TestContext.Current.CancellationToken);

        // Dispose while slot is held
        await controller.DisposeAsync();

        // Release after dispose — should not throw ObjectDisposedException
        var act = () => controller.Release(TimeSpan.FromMilliseconds(10), true);
        act.ShouldNotThrow();
    }

    #endregion

    #region Fix #7: SelectParallelAsync FailFast throws original exception, not AggregateException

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

    #endregion

    #region Fix #8: Backoff delay capped at 5 minutes

    [Fact]
    public void BackoffCalculator_Exponential_CappedAt5Minutes()
    {
        var previousDelay = TimeSpan.Zero;
        var delay = BackoffCalculator.CalculateDelay(
            BackoffStrategy.Exponential,
            TimeSpan.FromSeconds(1),
            attempt: 20, // 1s * 2^19 = ~145 hours without cap
            ref previousDelay);

        delay.ShouldBeLessThanOrEqualTo(TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void BackoffCalculator_Linear_CappedAt5Minutes()
    {
        var previousDelay = TimeSpan.Zero;
        var delay = BackoffCalculator.CalculateDelay(
            BackoffStrategy.Linear,
            TimeSpan.FromSeconds(10),
            attempt: 1000,
            ref previousDelay);

        delay.ShouldBeLessThanOrEqualTo(TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void BackoffCalculator_AllStrategies_CappedAt5Minutes()
    {
        var strategies = new[]
        {
            BackoffStrategy.Exponential,
            BackoffStrategy.ExponentialJitter,
            BackoffStrategy.DecorrelatedJitter,
            BackoffStrategy.Linear,
            BackoffStrategy.LinearJitter
        };

        foreach (var strategy in strategies)
        {
            var previousDelay = TimeSpan.Zero;

            // Run 30 attempts to push past the cap
            for (var attempt = 1; attempt <= 30; attempt++)
            {
                var delay = BackoffCalculator.CalculateDelay(strategy, TimeSpan.FromSeconds(1), attempt, ref previousDelay);
                delay.ShouldBeLessThanOrEqualTo(TimeSpan.FromMinutes(5),
                    $"Strategy {strategy} attempt {attempt} exceeded 5-minute cap");
            }
        }
    }

    #endregion

    #region Fix #9: RateLimitOptions copy constructor no duplicate BurstCapacity assignment

    [Fact]
    public void RateLimitOptions_CopyConstructor_CopiesAllPropertiesExactlyOnce()
    {
        var original = new RateLimitOptions
        {
            TokensPerSecond = 42,
            BurstCapacity = 200,
            TokensPerOperation = 3.5
        };

        var copy = new RateLimitOptions(original);

        copy.TokensPerSecond.ShouldBe(42);
        copy.BurstCapacity.ShouldBe(200);
        copy.TokensPerOperation.ShouldBe(3.5);
    }

    #endregion

    #region Fix #10: Stream early exit cancels abandoned work instead of hanging

    [
        Theory,
        InlineData(false),
        InlineData(true)
    ]
    public async Task SelectParallelStreamAsync_EarlyBreak_CancelsWorkAndCompletes(bool orderedOutput)
    {
        var ct = TestContext.Current.CancellationToken;
        var workerToken = CancellationToken.None;

        // ReSharper disable once ConvertToLocalFunction
        var run = async () =>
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
        };

        await run().WaitAsync(TimeSpan.FromSeconds(10), ct);

        workerToken.IsCancellationRequested.ShouldBeTrue();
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

        // ReSharper disable once ConvertToLocalFunction
        var run = async () =>
        {
            await foreach (var _ in AsyncEnumerable.Range(0, 1_000).SelectParallelStreamAsync(
                               static (i, _) => ValueTask.FromResult(i),
                               new() { MaxDegreeOfParallelism = 4, ChannelCapacity = 2, ErrorMode = errorMode },
                               ct))
                throw new InvalidOperationException("consumer failed");
        };

        var ex = await Should.ThrowAsync<InvalidOperationException>(run().WaitAsync(TimeSpan.FromSeconds(10), ct));
        ex.Message.ShouldBe("consumer failed");
    }

    [
        Theory,
        InlineData(false),
        InlineData(true)
    ]
    public Task BatchParallelStreamAsync_EarlyBreak_Completes(bool withBatchTimeout)
    {
        var ct = TestContext.Current.CancellationToken;

        // ReSharper disable once ConvertToLocalFunction
        var run = async () =>
        {
            await foreach (var _ in AsyncEnumerable.Range(0, 1_000).BatchParallelStreamAsync(
                               10,
                               static (batch, _) => ValueTask.FromResult(batch.Count),
                               new() { MaxDegreeOfParallelism = 4, ChannelCapacity = 2 },
                               withBatchTimeout ? TimeSpan.FromSeconds(1) : null,
                               ct))
                break;
        };

        return run().WaitAsync(TimeSpan.FromSeconds(10), ct);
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

        // Item 0 fails and is skipped, so every later result waits in the reorder buffer and is only emitted by the final flush.
        // ReSharper disable once ConvertToLocalFunction
        var run = async () =>
        {
            await foreach (var result in AsyncEnumerable.Range(0, 20).SelectParallelStreamAsync(
                               static (i, _) => i == 0 ? throw new InvalidOperationException("item 0") : ValueTask.FromResult(i),
                               new() { MaxDegreeOfParallelism = 4, OrderedOutput = true, ErrorMode = ErrorMode.BestEffort },
                               ct))
            {
                results.Add(result);
                if (breakDuringFlush) break;
            }
        };

        await run().WaitAsync(TimeSpan.FromSeconds(10), ct);

        results.ShouldBe(breakDuringFlush ? new[] { 1 } : Enumerable.Range(1, 19).ToArray());
    }

    [Fact]
    public async Task BatchParallelStreamAsync_EarlyBreakWhileSourceStalls_CancelsPendingReadAndDisposesSource()
    {
        var ct = TestContext.Current.CancellationToken;
        var sourceDisposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int[]? first = null;

        // The timer flushes [1, 2, 3] while the next read is still pending; breaking then must cancel that read, not hang on it.
        // ReSharper disable once ConvertToLocalFunction
        var run = async () =>
        {
            await foreach (var batch in StallingSource(sourceDisposed, ct).BatchParallelStreamAsync(
                               10,
                               static (b, _) => ValueTask.FromResult(b.ToArray()),
                               new() { MaxDegreeOfParallelism = 1 },
                               TimeSpan.FromMilliseconds(50),
                               ct))
            {
                first = batch;
                break;
            }
        };

        await run().WaitAsync(TimeSpan.FromSeconds(10), ct);
        await sourceDisposed.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);

        first.ShouldBe([1, 2, 3]);
        return;

        static async IAsyncEnumerable<int> StallingSource(TaskCompletionSource disposed, [EnumeratorCancellation] CancellationToken token = default)
        {
            try
            {
                yield return 1;
                yield return 2;
                yield return 3;

                await Task.Delay(Timeout.Infinite, token);
            }
            finally
            {
                disposed.TrySetResult();
            }
        }
    }

    #endregion

    #region Fix #11: batchTimeout flushes a partial batch while the source stalls

    [Fact]
    public async Task BatchParallelStreamAsync_SourceStalls_TimeoutFlushesPartialBatchWithoutLosingItems()
    {
        var ct = TestContext.Current.CancellationToken;
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var batches = new List<int[]>();

        // The source only resumes after the consumer receives a batch, so without a timer-driven flush this never completes.
        // ReSharper disable once ConvertToLocalFunction
        var run = async () =>
        {
            await foreach (var batch in StallingSource(resume.Task, ct).BatchParallelStreamAsync(
                               10,
                               static (b, _) => ValueTask.FromResult(b.ToArray()),
                               new() { MaxDegreeOfParallelism = 1, OrderedOutput = true },
                               TimeSpan.FromMilliseconds(50),
                               ct))
            {
                batches.Add(batch);
                resume.TrySetResult();
            }
        };

        await run().WaitAsync(TimeSpan.FromSeconds(10), ct);

        batches[0].ShouldBe([1, 2, 3]);
        batches.SelectMany(static b => b).ShouldBe(Enumerable.Range(1, 5));
        return;

        static async IAsyncEnumerable<int> StallingSource(Task resume, [EnumeratorCancellation] CancellationToken token = default)
        {
            yield return 1;
            yield return 2;
            yield return 3;

            await resume.WaitAsync(token);
            yield return 4;
            yield return 5;
        }
    }

    #endregion

    #region Fix #12: TokenBucket reserves tokens instead of clipping accrued refill at BurstCapacity

    [Fact]
    public async Task TokenBucket_AcquireAsync_ReservesDebtAndRefundsOnCancel()
    {
        var bucket = new TokenBucket(new() { TokensPerSecond = 1, BurstCapacity = 1, TokensPerOperation = 1 });
        bucket.TryAcquire().ShouldBeTrue();

        using var cts = new CancellationTokenSource();
        var waiters = Enumerable.Range(0, 10).Select(_ => bucket.AcquireAsync(cts.Token).AsTask()).ToArray();

        // Each waiter holds a reservation (1 s apart at 1 token/s), so the queued debt shows as a negative balance.
        bucket.GetAvailableTokens().ShouldBeLessThan(-5);

        await cts.CancelAsync();
        foreach (var waiter in waiters) await Should.ThrowAsync<TaskCanceledException>(waiter);

        // Canceled waiters give their tokens back.
        bucket.GetAvailableTokens().ShouldBeGreaterThan(-0.5);
    }

    #endregion

    #region Fix #13: Adaptive latency excludes time spent waiting for a slot

    [Fact]
    public async Task AdaptiveConcurrency_QueueWaitNotCountedAsLatency_ConcurrencyIncreases()
    {
        var ct = TestContext.Current.CancellationToken;
        var peak = 1;

        // 16 workers queue behind 1 slot: over a 200 ms window the queue wait averages ~100 ms, far above the 50 ms target,
        // while each item (10 ms, ~16 ms with a coarse timer) is far below it, so concurrency must grow.
        var options = new ParallelOptionsRivulet
        {
            AdaptiveConcurrency = new()
            {
                MinConcurrency = 1,
                InitialConcurrency = 1,
                MaxConcurrency = 16,
                SampleInterval = TimeSpan.FromMilliseconds(200),
                TargetLatency = TimeSpan.FromMilliseconds(50),
                OnConcurrencyChange = (_, next) =>
                {
                    // ReSharper disable once AccessToModifiedClosure
                    if (next > Volatile.Read(ref peak)) Volatile.Write(ref peak, next);
                    return ValueTask.CompletedTask;
                }
            }
        };

        await Enumerable.Range(0, 100).SelectParallelAsync(
            static async (x, token) =>
            {
                await Task.Delay(10, token);
                return x;
            },
            options,
            ct);

        Volatile.Read(ref peak).ShouldBeGreaterThan(1);
    }

    #endregion
}
