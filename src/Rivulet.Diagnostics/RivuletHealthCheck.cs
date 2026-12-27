using Microsoft.Extensions.Diagnostics.HealthChecks;
using Rivulet.Core.Observability;

namespace Rivulet.Diagnostics;

/// <summary>
///     Health check for monitoring Rivulet.Core metrics.
///     Integrates with Microsoft.Extensions.Diagnostics.HealthChecks.
/// </summary>
/// <example>
///     <code>
/// // In Startup.cs or Program.cs
/// builder.Services.AddHealthChecks()
///     .AddCheck&lt;RivuletHealthCheck&gt;("rivulet", tags: new[] { "ready" });
/// builder.Services.AddSingleton&lt;PrometheusExporter&gt;();
/// 
/// // Configure thresholds (injected directly, not through IOptions)
/// builder.Services.AddSingleton(new RivuletHealthCheckOptions
/// {
///     ErrorRateThreshold = 0.1, // 10% error rate
///     FailureCountThreshold = 100
/// });
/// </code>
/// </example>
public sealed class RivuletHealthCheck : IHealthCheck, IDisposable
{
    private readonly PrometheusExporter _exporter;
    private readonly RivuletHealthCheckOptions _options;

    /// <summary>
    ///     Initializes a new instance of the <see cref="RivuletHealthCheck" /> class.
    /// </summary>
    /// <param name="exporter">The PrometheusExporter instance to use for retrieving metrics.</param>
    /// <param name="options">Health check options.</param>
    public RivuletHealthCheck(PrometheusExporter exporter, RivuletHealthCheckOptions? options = null)
    {
        _exporter = exporter ?? throw new ArgumentNullException(nameof(exporter));
        _options = options ?? new RivuletHealthCheckOptions();
    }

    /// <summary>
    ///     Disposes the health check.
    /// </summary>
    public void Dispose() { }

    /// <summary>
    ///     Checks the health of Rivulet operations.
    /// </summary>
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var metrics = _exporter.ExportDictionary();

            if (metrics.Count == 0)
                return Task.FromResult(HealthCheckResult.Healthy(RivuletDiagnosticsConstants.HealthCheckMessages.NothingRunning));

            var itemsStarted = metrics.GetValueOrDefault(RivuletMetricsConstants.CounterNames.ItemsStarted, 0);
            var itemsCompleted = metrics.GetValueOrDefault(RivuletMetricsConstants.CounterNames.ItemsCompleted, 0);
            var totalFailures = metrics.GetValueOrDefault(RivuletMetricsConstants.CounterNames.TotalFailures, 0);
            var totalRetries = metrics.GetValueOrDefault(RivuletMetricsConstants.CounterNames.TotalRetries, 0);

            var errorRate = itemsStarted > 0 ? totalFailures / itemsStarted : 0;

            var data = new Dictionary<string, object>
            {
                [RivuletDiagnosticsConstants.HealthCheckKeys.ItemsStarted] = itemsStarted,
                [RivuletDiagnosticsConstants.HealthCheckKeys.ItemsCompleted] = itemsCompleted,
                [RivuletDiagnosticsConstants.HealthCheckKeys.TotalFailures] = totalFailures,
                [RivuletDiagnosticsConstants.HealthCheckKeys.TotalRetries] = totalRetries,
                [RivuletDiagnosticsConstants.HealthCheckKeys.ErrorRate] = errorRate
            };

            return totalFailures >= _options.FailureCountThreshold
                ? Task.FromResult(HealthCheckResult.Unhealthy(
                    $"Failure count ({totalFailures}) exceeds threshold ({_options.FailureCountThreshold})",
                    data: data
                ))
                : errorRate >= _options.ErrorRateThreshold
                    ? Task.FromResult(HealthCheckResult.Degraded(
                        $"Error rate ({errorRate:P2}) exceeds threshold ({_options.ErrorRateThreshold:P2})",
                        data: data
                    ))
                    : Task.FromResult(HealthCheckResult.Healthy(
                        $"Rivulet operations healthy: {itemsCompleted}/{itemsStarted} completed, {totalFailures} failures",
                        data
                    ));
        }
        catch (Exception ex)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy(
                "Failed to collect Rivulet metrics",
                ex
            ));
        }
    }
}

/// <summary>
///     Options for configuring <see cref="RivuletHealthCheck" />.
/// </summary>
public sealed class RivuletHealthCheckOptions
{
    /// <summary>
    ///     Gets or sets the error rate threshold (0.0 to 1.0) at or above which the health check reports degraded status.
    ///     Default is 0.1 (10%).
    /// </summary>
    public double ErrorRateThreshold { get; init; } = 0.1;

    /// <summary>
    ///     Gets or sets the failure count threshold at or above which the health check reports unhealthy status.
    ///     Default is 1000.
    /// </summary>
    public long FailureCountThreshold { get; init; } = 1000;
}
