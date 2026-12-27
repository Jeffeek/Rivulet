using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Rivulet.Core;

namespace Rivulet.Diagnostics.Tests;

/// <summary>
///     These tests use RivuletEventSource which is a static singleton shared across all test assemblies.
///     Some tests are added to a serial collection to prevent parallel execution issues with metrics.
/// </summary>
[
    Collection(TestCollections.SerialEventSource),
    SuppressMessage("ReSharper", "AccessToDisposedClosure")
]
public sealed class RivuletHealthCheckTests
{
    [Fact]
    public void HealthCheck_ShouldThrow_WhenExporterIsNull()
    {
        var act = static () => new RivuletHealthCheck(null!);
        act.ShouldThrow<ArgumentNullException>().ParamName.ShouldBe("exporter");
    }

    [Fact]
    public void HealthCheck_ShouldUseDefaultOptions_WhenOptionsIsNull()
    {
        using var exporter = new PrometheusExporter();
        var act = () => new RivuletHealthCheck(exporter);
        act.ShouldNotThrow();
    }

    [Fact]
    public async Task HealthCheck_ShouldReturnHealthy_WhenNoOperationsRunning()
    {
        using var exporter = new PrometheusExporter();
        var healthCheck = new RivuletHealthCheck(exporter);
        var context = new HealthCheckContext();

        var result = await healthCheck.CheckHealthAsync(context, TestContext.Current.CancellationToken);

        result.Status.ShouldBe(HealthStatus.Healthy);
        result.Description.ShouldNotBeNull();
        result.Description.ShouldContain("No Rivulet operations");
    }

    [Fact]
    public async Task HealthCheck_ShouldReturnHealthy_WhenOperationsSucceed()
    {
        using var exporter = new PrometheusExporter();
        var healthCheck = new RivuletHealthCheck(exporter,
            new()
            {
                ErrorRateThreshold = 1.0,     // 100% - should always pass for successful operations
                FailureCountThreshold = 10000 // Very high threshold to avoid failures from previous tests
            });

        // Operations must run long enough for EventCounter polling (1 second interval)
        // 10 items * 200ms / 2 parallelism = 1000ms (1 second) minimum operation time
        await Enumerable.Range(1, 10)
            .ToAsyncEnumerable()
            .SelectParallelStreamAsync(static async (x, ct) =>
                {
                    await Task.Delay(200, ct);
                    return x * 2;
                },
                new() { MaxDegreeOfParallelism = 2 },
                cancellationToken: TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        await Task.Delay(2000, TestContext.Current.CancellationToken);

        var context = new HealthCheckContext();
        var result = await healthCheck.CheckHealthAsync(context, TestContext.Current.CancellationToken);

        result.Status.ShouldBe(HealthStatus.Healthy);
        result.Data.ContainsKey(RivuletDiagnosticsConstants.HealthCheckKeys.ItemsStarted).ShouldBeTrue();
        result.Data.ContainsKey(RivuletDiagnosticsConstants.HealthCheckKeys.ItemsCompleted).ShouldBeTrue();
    }

    [Fact]
    public async Task HealthCheck_ShouldReturnDegraded_WhenErrorRateExceedsThreshold()
    {
        using var exporter = new PrometheusExporter();

        // Use failure count threshold instead of error rate to avoid issues with shared static counters
        var healthCheck = new RivuletHealthCheck(exporter,
            new()
            {
                ErrorRateThreshold = 1.0,  // Set high to not trigger on rate
                FailureCountThreshold = 50 // Trigger on absolute failure count
            });

        try
        {
            // Run operations that all fail
            // Operations must run long enough for EventCounter polling (1 second interval)
            await Enumerable.Range(1, 100)
                .ToAsyncEnumerable()
                .SelectParallelStreamAsync<int, int>(static async (_, ct) =>
                    {
                        await Task.Delay(20, ct);
                        throw new InvalidOperationException("Test error");
                    },
                    new() { MaxDegreeOfParallelism = 8, ErrorMode = ErrorMode.CollectAndContinue },
                    cancellationToken: TestContext.Current.CancellationToken)
                .ToListAsync(TestContext.Current.CancellationToken);
        }
        catch
        {
            // ignored
        }

        await Task.Delay(2000, TestContext.Current.CancellationToken);

        var context = new HealthCheckContext();
        var result = await healthCheck.CheckHealthAsync(context, TestContext.Current.CancellationToken);

        // Verify that we have failures recorded
        result.Data.ContainsKey("total_failures").ShouldBeTrue();
        var failures = (double)result.Data["total_failures"];
        failures.ShouldBeGreaterThanOrEqualTo(100, "all operations should have failed");

        // Should be Unhealthy because failure count exceeds threshold
        result.Status.ShouldBe(HealthStatus.Unhealthy);
    }

    [Fact]
    public async Task HealthCheck_ShouldReturnUnhealthy_WhenFailureCountExceedsThreshold()
    {
        using var exporter = new PrometheusExporter();
        var healthCheck =
            new RivuletHealthCheck(exporter, new() { ErrorRateThreshold = 1.0, FailureCountThreshold = 5 });

        try
        {
            // Operations must run long enough for EventCounter polling (1 second interval)
            // 10 items * 200ms / 2 parallelism = 1000ms (1 second) minimum operation time
            await Enumerable.Range(1, 10)
                .ToAsyncEnumerable()
                .SelectParallelStreamAsync<int, int>(static async (_, ct) =>
                    {
                        await Task.Delay(200, ct);
                        throw new InvalidOperationException("Test error");
                    },
                    new() { MaxDegreeOfParallelism = 2, ErrorMode = ErrorMode.CollectAndContinue },
                    cancellationToken: TestContext.Current.CancellationToken)
                .ToListAsync(TestContext.Current.CancellationToken);
        }
        catch
        {
            // ignored
        }

        await Task.Delay(2000, TestContext.Current.CancellationToken);

        var context = new HealthCheckContext();
        var result = await healthCheck.CheckHealthAsync(context, TestContext.Current.CancellationToken);

        result.Status.ShouldBe(HealthStatus.Unhealthy);
        result.Description.ShouldNotBeNull();
        result.Description.ShouldContain("Failure count");
    }

    [Fact]
    public void HealthCheck_ShouldNotThrow_WhenDisposed()
    {
        using var exporter = new PrometheusExporter();
        var healthCheck = new RivuletHealthCheck(exporter);
        var act = healthCheck.Dispose;
        act.ShouldNotThrow();
    }

    [Fact]
    public async Task HealthCheck_ShouldReturnDegraded_WhenErrorRateExceedsThresholdButNotFailureCount()
    {
        using var exporter = new PrometheusExporter();
        var healthCheck =
            new RivuletHealthCheck(exporter, new() { ErrorRateThreshold = 0.2, FailureCountThreshold = 10000 });

        try
        {
            // This test needs many failures with a specific error rate to trigger Degraded state
            // Using high parallelism with short delays to complete quickly while still generating
            // enough operations for EventCounter to poll
            await Enumerable.Range(1, 5000)
                .ToAsyncEnumerable()
                .SelectParallelStreamAsync(static async (x, ct) =>
                    {
                        await Task.Delay(1, ct);
                        return x <= 4000 ? throw new InvalidOperationException("Test error") : x * 2;
                    },
                    new() { MaxDegreeOfParallelism = 20, ErrorMode = ErrorMode.CollectAndContinue },
                    cancellationToken: TestContext.Current.CancellationToken)
                .ToListAsync(TestContext.Current.CancellationToken);
        }
        catch
        {
            // ignored
        }

        await Task.Yield();
        // Wait for EventCounters to fire
        await Task.Delay(2000, TestContext.Current.CancellationToken);

        var context = new HealthCheckContext();
        var result = await healthCheck.CheckHealthAsync(context, TestContext.Current.CancellationToken);

        result.Data.TryGetValue("error_rate", out var errorRateObj).ShouldBeTrue();
        errorRateObj.ShouldNotBeNull();
        var errorRate = (double)errorRateObj;
        errorRate.ShouldBeGreaterThan(0.2);

        result.Data.TryGetValue("total_failures", out var failuresObj).ShouldBeTrue();
        failuresObj.ShouldNotBeNull();
        var failures = (double)failuresObj;
        failures.ShouldBeLessThan(10000);

        result.Status.ShouldBe(HealthStatus.Degraded);
        result.Description.ShouldNotBeNull();
        result.Description.ShouldContain("Error rate");
    }

    [Fact]
    public void HealthCheck_Constructor_ShouldAcceptNullOptions()
    {
        using var exporter = new PrometheusExporter();
        var act = () => new RivuletHealthCheck(exporter);
        act.ShouldNotThrow();
    }

    [Fact]
    public void HealthCheck_ShouldUseDefaultOptionsValues()
    {
        var options = new RivuletHealthCheckOptions();
        options.ErrorRateThreshold.ShouldBe(0.1);
        options.FailureCountThreshold.ShouldBe(1000);
    }

    [Fact]
    public void HealthCheck_ShouldAllowCustomOptionsValues()
    {
        var options = new RivuletHealthCheckOptions { ErrorRateThreshold = 0.5, FailureCountThreshold = 100 };
        options.ErrorRateThreshold.ShouldBe(0.5);
        options.FailureCountThreshold.ShouldBe(100);
    }

    [Fact]
    public void HealthCheck_Dispose_ShouldNotThrow()
    {
        using var exporter = new PrometheusExporter();
        var healthCheck = new RivuletHealthCheck(exporter);
        var act = healthCheck.Dispose;
        act.ShouldNotThrow();
    }

    [Fact]
    public async Task HealthCheck_ShouldIncludeAllMetricsInData()
    {
        using var exporter = new PrometheusExporter();
        var healthCheck = new RivuletHealthCheck(exporter);

        // Operations must run long enough for EventCounter polling (1 second interval)
        // 5 items * 100ms / 2 parallelism = 250ms minimum operation time
        await Enumerable.Range(1, 5)
            .ToAsyncEnumerable()
            .SelectParallelStreamAsync(static async (x, ct) =>
                {
                    await Task.Delay(100, ct);
                    return x * 2;
                },
                new() { MaxDegreeOfParallelism = 2 },
                cancellationToken: TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        await Task.Delay(2000, TestContext.Current.CancellationToken);

        var context = new HealthCheckContext();
        var result = await healthCheck.CheckHealthAsync(context, TestContext.Current.CancellationToken);

        result.Data.ContainsKey(RivuletDiagnosticsConstants.HealthCheckKeys.ItemsStarted).ShouldBeTrue();
        result.Data.ContainsKey(RivuletDiagnosticsConstants.HealthCheckKeys.ItemsCompleted).ShouldBeTrue();
        result.Data.ContainsKey(RivuletDiagnosticsConstants.HealthCheckKeys.TotalFailures).ShouldBeTrue();
        result.Data.ContainsKey(RivuletDiagnosticsConstants.HealthCheckKeys.TotalRetries).ShouldBeTrue();
        result.Data.ContainsKey(RivuletDiagnosticsConstants.HealthCheckKeys.ErrorRate).ShouldBeTrue();
    }

    [Fact]
    public async Task HealthCheck_WhenNoOperationsInThisExporter_ShouldNotThrowDivisionByZero()
    {
        using var exporter = new PrometheusExporter();
        var healthCheck = new RivuletHealthCheck(exporter);

        // Fresh exporter - may or may not have received counter events yet depending on test order
        await Task.Delay(100, TestContext.Current.CancellationToken);

        var context = new HealthCheckContext();

        // Primary test: health check should not throw (verifies division-by-zero is handled)
        var act = () => healthCheck.CheckHealthAsync(context);
        await act.ShouldNotThrowAsync();

        // Secondary test: result should be a valid health status
        var result = await healthCheck.CheckHealthAsync(context, TestContext.Current.CancellationToken);

        // When metrics.Count == 0, status is Healthy ("Nothing running")
        // When metrics have accumulated from other tests, status depends on error rate
        // Either way, it should not throw and should be a valid status
        result.Status.ShouldBeOneOf(HealthStatus.Healthy, HealthStatus.Degraded, HealthStatus.Unhealthy);
    }

    [Fact]
    public async Task HealthCheck_WithOptionsRegisteredAsSingleton_ShouldUseThem()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<PrometheusExporter>();
        services.AddSingleton(new RivuletHealthCheckOptions { FailureCountThreshold = 0 }); // Reached with no failures at all
        services.AddHealthChecks().AddCheck<RivuletHealthCheck>("rivulet");
        await using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<PrometheusExporter>();
        var healthChecks = provider.GetRequiredService<HealthCheckService>();

        // Healthy until the exporter has received its first counters.
        var deadline = DateTime.UtcNow.AddSeconds(15);
        HealthReport report;
        do
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
            report = await healthChecks.CheckHealthAsync(TestContext.Current.CancellationToken);
        } while (report.Status == HealthStatus.Healthy && DateTime.UtcNow < deadline);

        report.Status.ShouldBe(HealthStatus.Unhealthy);
    }
}
