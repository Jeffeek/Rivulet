using Rivulet.Core.Observability;
using Rivulet.Core.Resilience;

namespace Rivulet.Core.Tests;

/// <summary>
///     Tests for Options classes copy constructors to verify they properly copy all properties
///     and are part of the public API.
/// </summary>
public sealed class OptionsConstructorTests
{
    #region CircuitBreakerOptions Tests

    [Fact]
    public void CircuitBreakerOptions_CopyConstructor_WithNull_ShouldUseDefaults()
    {
        // Act
        var options = new CircuitBreakerOptions(null);

        // Assert
        options.FailureThreshold.ShouldBe(5);
        options.SuccessThreshold.ShouldBe(2);
        options.OpenTimeout.ShouldBe(TimeSpan.FromSeconds(30));
        options.SamplingDuration.ShouldBeNull();
        options.OnStateChange.ShouldBeNull();
    }

    [Fact]
    public void CircuitBreakerOptions_CopyConstructor_ShouldCopyAllProperties()
    {
        // Arrange
        var stateChangeCallback = static (CircuitBreakerState from, CircuitBreakerState to) => ValueTask.CompletedTask;
        var original = new CircuitBreakerOptions
        {
            FailureThreshold = 10,
            SuccessThreshold = 3,
            OpenTimeout = TimeSpan.FromMinutes(1),
            SamplingDuration = TimeSpan.FromMinutes(5),
            OnStateChange = stateChangeCallback
        };

        // Act
        var copy = new CircuitBreakerOptions(original);

        // Assert
        copy.FailureThreshold.ShouldBe(10);
        copy.SuccessThreshold.ShouldBe(3);
        copy.OpenTimeout.ShouldBe(TimeSpan.FromMinutes(1));
        copy.SamplingDuration.ShouldBe(TimeSpan.FromMinutes(5));
        copy.OnStateChange.ShouldBe(stateChangeCallback);
    }

    [Fact]
    public void CircuitBreakerOptions_CopyConstructor_WithInvalidOptions_ShouldThrow()
    {
        // Arrange
        var invalid = new CircuitBreakerOptions
        {
            FailureThreshold = -1
        };

        // Act & Assert
        Should.Throw<ArgumentException>(() => new CircuitBreakerOptions(invalid));
    }

    [Fact]
    public async Task CircuitBreakerOptions_CopyConstructor_PreservesCallback()
    {
        // Arrange
        var callbackInvoked = false;
        var original = new CircuitBreakerOptions
        {
            OnStateChange = (_, _) =>
            {
                callbackInvoked = true;
                return ValueTask.CompletedTask;
            }
        };

        // Act
        var copy = new CircuitBreakerOptions(original);

        // Assert - invoke callback to verify it was copied correctly
        copy.OnStateChange.ShouldNotBeNull();
        await copy.OnStateChange!.Invoke(CircuitBreakerState.Closed, CircuitBreakerState.Open);
        callbackInvoked.ShouldBeTrue();
    }

    #endregion

    #region MetricsOptions Tests

    [Fact]
    public void MetricsOptions_CopyConstructor_WithNull_ShouldUseDefaults()
    {
        // Act
        var options = new MetricsOptions(null);

        // Assert
        options.SampleInterval.ShouldBe(TimeSpan.FromSeconds(10));
        options.OnMetricsSample.ShouldBeNull();
    }

    [Fact]
    public void MetricsOptions_CopyConstructor_ShouldCopyAllProperties()
    {
        // Arrange
        var metricsCallback = static (MetricsSnapshot snapshot) => ValueTask.CompletedTask;
        var original = new MetricsOptions
        {
            SampleInterval = TimeSpan.FromSeconds(5),
            OnMetricsSample = metricsCallback
        };

        // Act
        var copy = new MetricsOptions(original);

        // Assert
        copy.SampleInterval.ShouldBe(TimeSpan.FromSeconds(5));
        copy.OnMetricsSample.ShouldBe(metricsCallback);
    }

    [Fact]
    public async Task MetricsOptions_CopyConstructor_PreservesCallback()
    {
        // Arrange
        MetricsSnapshot? capturedSnapshot = null;
        var original = new MetricsOptions
        {
            OnMetricsSample = snapshot =>
            {
                capturedSnapshot = snapshot;
                return ValueTask.CompletedTask;
            }
        };

        // Act
        var copy = new MetricsOptions(original);

        // Assert - invoke callback to verify it was copied correctly
        copy.OnMetricsSample.ShouldNotBeNull();
        var testSnapshot = new MetricsSnapshot
        {
            ActiveWorkers = 5,
            ItemsCompleted = 100
        };
        await copy.OnMetricsSample!.Invoke(testSnapshot);
        capturedSnapshot.ShouldNotBeNull();
        capturedSnapshot!.ActiveWorkers.ShouldBe(5);
        capturedSnapshot.ItemsCompleted.ShouldBe(100);
    }

    [Fact]
    public void MetricsOptions_CopyConstructor_WithCustomInterval_ShouldCopyCorrectly()
    {
        // Arrange
        var original = new MetricsOptions
        {
            SampleInterval = TimeSpan.FromMilliseconds(500)
        };

        // Act
        var copy = new MetricsOptions(original);

        // Assert
        copy.SampleInterval.ShouldBe(TimeSpan.FromMilliseconds(500));
    }

    #endregion

    #region ProgressOptions Tests

    [Fact]
    public void ProgressOptions_CopyConstructor_WithNull_ShouldUseDefaults()
    {
        // Act
        var options = new ProgressOptions(null);

        // Assert
        options.ReportInterval.ShouldBe(TimeSpan.FromSeconds(5));
        options.OnProgress.ShouldBeNull();
    }

    [Fact]
    public void ProgressOptions_CopyConstructor_ShouldCopyAllProperties()
    {
        // Arrange
        var progressCallback = static (ProgressSnapshot snapshot) => ValueTask.CompletedTask;
        var original = new ProgressOptions
        {
            ReportInterval = TimeSpan.FromSeconds(3),
            OnProgress = progressCallback
        };

        // Act
        var copy = new ProgressOptions(original);

        // Assert
        copy.ReportInterval.ShouldBe(TimeSpan.FromSeconds(3));
        copy.OnProgress.ShouldBe(progressCallback);
    }

    [Fact]
    public async Task ProgressOptions_CopyConstructor_PreservesCallback()
    {
        // Arrange
        ProgressSnapshot? capturedSnapshot = null;
        var original = new ProgressOptions
        {
            OnProgress = snapshot =>
            {
                capturedSnapshot = snapshot;
                return ValueTask.CompletedTask;
            }
        };

        // Act
        var copy = new ProgressOptions(original);

        // Assert - invoke callback to verify it was copied correctly
        copy.OnProgress.ShouldNotBeNull();
        var testSnapshot = new ProgressSnapshot
        {
            ItemsCompleted = 50,
            ItemsStarted = 75,
            TotalItems = 100
        };
        await copy.OnProgress!.Invoke(testSnapshot);
        capturedSnapshot.ShouldNotBeNull();
        capturedSnapshot!.ItemsCompleted.ShouldBe(50);
        capturedSnapshot.ItemsStarted.ShouldBe(75);
        capturedSnapshot.TotalItems.ShouldBe(100);
    }

    [Fact]
    public void ProgressOptions_CopyConstructor_WithCustomInterval_ShouldCopyCorrectly()
    {
        // Arrange
        var original = new ProgressOptions
        {
            ReportInterval = TimeSpan.FromMilliseconds(250)
        };

        // Act
        var copy = new ProgressOptions(original);

        // Assert
        copy.ReportInterval.ShouldBe(TimeSpan.FromMilliseconds(250));
    }

    #endregion

    #region RateLimitOptions Tests

    [Fact]
    public void RateLimitOptions_CopyConstructor_WithNull_ShouldUseDefaults()
    {
        // Act
        var options = new RateLimitOptions(null);

        // Assert
        options.TokensPerSecond.ShouldBe(100);
        options.BurstCapacity.ShouldBe(100);
        options.TokensPerOperation.ShouldBe(1.0);
    }

    [Fact]
    public void RateLimitOptions_CopyConstructor_ShouldCopyAllProperties()
    {
        // Arrange
        var original = new RateLimitOptions
        {
            TokensPerSecond = 50,
            BurstCapacity = 200,
            TokensPerOperation = 2.5
        };

        // Act
        var copy = new RateLimitOptions(original);

        // Assert
        copy.TokensPerSecond.ShouldBe(50);
        copy.BurstCapacity.ShouldBe(200);
        copy.TokensPerOperation.ShouldBe(2.5);
    }

    [Fact]
    public void RateLimitOptions_CopyConstructor_WithInvalidOptions_ShouldThrow()
    {
        // Arrange
        var invalid = new RateLimitOptions
        {
            TokensPerSecond = -10
        };

        // Act & Assert
        Should.Throw<ArgumentException>(() => new RateLimitOptions(invalid));
    }

    [Fact]
    public void RateLimitOptions_CopyConstructor_WithBurstLessThanTokensPerOperation_ShouldThrow()
    {
        // Arrange
        var invalid = new RateLimitOptions
        {
            TokensPerSecond = 100,
            BurstCapacity = 5,
            TokensPerOperation = 10 // Greater than BurstCapacity
        };

        // Act & Assert
        Should.Throw<ArgumentException>(() => new RateLimitOptions(invalid));
    }

    [Fact]
    public void RateLimitOptions_CopyConstructor_WithFractionalValues_ShouldCopyCorrectly()
    {
        // Arrange
        var original = new RateLimitOptions
        {
            TokensPerSecond = 33.33,
            BurstCapacity = 100.5,
            TokensPerOperation = 0.5
        };

        // Act
        var copy = new RateLimitOptions(original);

        // Assert
        copy.TokensPerSecond.ShouldBe(33.33);
        copy.BurstCapacity.ShouldBe(100.5);
        copy.TokensPerOperation.ShouldBe(0.5);
    }

    #endregion

    #region Integration Tests

    [Fact]
    public void OptionsConstructors_CanBeUsedToCreateModifiedCopies()
    {
        // This test demonstrates a common use case: creating a modified copy of options
        // This pattern is useful when you want to reuse most settings but change a few

        // Arrange - Start with some base options
        var baseCircuitBreaker = new CircuitBreakerOptions
        {
            FailureThreshold = 10,
            SuccessThreshold = 3,
            OpenTimeout = TimeSpan.FromMinutes(1)
        };

        // Act - Create a copy and modify one property using init syntax
        var copy = new CircuitBreakerOptions(baseCircuitBreaker)
        {
            FailureThreshold = 15 // Override just this property
        };

        // Assert - New value for modified property, original values for others
        copy.FailureThreshold.ShouldBe(15);
        copy.SuccessThreshold.ShouldBe(3);
        copy.OpenTimeout.ShouldBe(TimeSpan.FromMinutes(1));
    }

    #endregion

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
}
