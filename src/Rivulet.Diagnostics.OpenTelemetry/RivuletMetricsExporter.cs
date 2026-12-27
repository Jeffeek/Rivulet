using System.Diagnostics.Metrics;
using Rivulet.Core;
using Rivulet.Core.Observability;

namespace Rivulet.Diagnostics.OpenTelemetry;

/// <summary>
///     Exports Rivulet metrics to OpenTelemetry Meters for monitoring and visualization.
/// </summary>
/// <remarks>
///     This class bridges Rivulet's EventSource-based metrics to OpenTelemetry's Meter API,
///     allowing integration with observability platforms like Prometheus, Azure Monitor, DataDog, etc.
/// </remarks>
/// <example>
///     <code>
/// // Configure OpenTelemetry at startup
/// using var meterProvider = Sdk.CreateMeterProviderBuilder()
///     .AddMeter(RivuletMetricsExporter.MeterName)
///     .AddPrometheusExporter()
///     .Build();
/// 
/// // Create the exporter once per process (automatically starts exporting)
/// using var metricsExporter = new RivuletMetricsExporter();
/// 
/// // Use Rivulet normally - metrics are automatically exported
/// var results = await urls.SelectParallelAsync(processAsync, options);
/// </code>
/// </example>
public sealed class RivuletMetricsExporter : IDisposable
{
    /// <summary>
    ///     The name of the meter, to pass to <c>MeterProviderBuilder.AddMeter</c>.
    /// </summary>
    // ReSharper disable once MemberCanBeInternal
    public const string MeterName = RivuletSharedConstants.RivuletCore;

    private static readonly Meter Meter = new(MeterName,
        RivuletOpenTelemetryConstants.InstrumentationVersion);

    /// <summary>
    ///     Initializes a new instance of the <see cref="RivuletMetricsExporter" /> class.
    /// </summary>
    public RivuletMetricsExporter()
    {
        var eventSource = RivuletEventSource.Log;

        _ = CreateMetricGauge(
            RivuletOpenTelemetryConstants.MetricNames.ItemsStarted,
            eventSource.GetItemsStarted,
            RivuletOpenTelemetryConstants.MetricUnits.Items,
            RivuletOpenTelemetryConstants.MetricDescriptions.ItemsStarted);

        _ = CreateMetricGauge(
            RivuletOpenTelemetryConstants.MetricNames.ItemsCompleted,
            eventSource.GetItemsCompleted,
            RivuletOpenTelemetryConstants.MetricUnits.Items,
            RivuletOpenTelemetryConstants.MetricDescriptions.ItemsCompleted);

        _ = CreateMetricGauge(
            RivuletOpenTelemetryConstants.MetricNames.RetriesTotal,
            eventSource.GetTotalRetries,
            RivuletOpenTelemetryConstants.MetricUnits.Retries,
            RivuletOpenTelemetryConstants.MetricDescriptions.RetriesTotal);

        _ = CreateMetricGauge(
            RivuletOpenTelemetryConstants.MetricNames.FailuresTotal,
            eventSource.GetTotalFailures,
            RivuletOpenTelemetryConstants.MetricUnits.Failures,
            RivuletOpenTelemetryConstants.MetricDescriptions.FailuresTotal);

        _ = CreateMetricGauge(
            RivuletOpenTelemetryConstants.MetricNames.ThrottleEvents,
            eventSource.GetThrottleEvents,
            RivuletOpenTelemetryConstants.MetricUnits.Events,
            RivuletOpenTelemetryConstants.MetricDescriptions.ThrottleEvents);

        _ = CreateMetricGauge(
            RivuletOpenTelemetryConstants.MetricNames.DrainEvents,
            eventSource.GetDrainEvents,
            RivuletOpenTelemetryConstants.MetricUnits.Events,
            RivuletOpenTelemetryConstants.MetricDescriptions.DrainEvents);

        _ = CreateMetricGauge(
            RivuletOpenTelemetryConstants.MetricNames.ErrorRate,
            () =>
            {
                var started = eventSource.GetItemsStarted();
                var failures = eventSource.GetTotalFailures();
                return started > 0 ? (double)failures / started : 0.0;
            },
            RivuletOpenTelemetryConstants.MetricUnits.Ratio,
            RivuletOpenTelemetryConstants.MetricDescriptions.ErrorRate);
    }

    /// <summary>
    ///     Does not stop the export: the gauges stay registered until the process exits.
    /// </summary>
    public void Dispose()
    {
        // ObservableGauges are automatically cleaned up when the meter is disposed
        // We keep the meter alive as a static singleton for the lifetime of the app
    }

    /// <summary>
    ///     Creates an observable gauge with the specified configuration.
    /// </summary>
    /// <typeparam name="T">The type of the measurement value.</typeparam>
    /// <param name="name">The metric name.</param>
    /// <param name="measurement">Function to retrieve the measurement value.</param>
    /// <param name="unit">The measurement unit.</param>
    /// <param name="description">The metric description.</param>
    /// <returns>An observable gauge configured with the specified parameters.</returns>
    private static ObservableGauge<T> CreateMetricGauge<T>(
        string name,
        Func<T> measurement,
        string unit,
        string description
    )
        where T : struct =>
        Meter.CreateObservableGauge(name, measurement, unit, description);
}
