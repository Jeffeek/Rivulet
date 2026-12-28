using System.Diagnostics.CodeAnalysis;
using Rivulet.Diagnostics.Internal;

namespace Rivulet.Diagnostics;

/// <summary>
///     Fluent builder for configuring Rivulet diagnostics.
///     If adding a listener fails, the builder disposes the listeners added so far and rethrows.
///     Adding to a disposed builder throws <see cref="ObjectDisposedException" />.
/// </summary>
/// <example>
///     <code>
/// using var diagnostics = new DiagnosticsBuilder()
///     .AddConsoleListener()
///     .AddFileListener("metrics.log")
///     .AddStructuredLogListener("metrics.json")
///     .AddMetricsAggregator(TimeSpan.FromSeconds(10), metrics =>
///     {
///         foreach (var metric in metrics)
///         {
///             Console.WriteLine($"{metric.DisplayName}: Avg={metric.Average:F2}");
///         }
///     })
///     .Build();
///
/// await Enumerable.Range(1, 100)
///     .SelectParallelAsync(async (x, ct) => await ProcessAsync(x, ct), new ParallelOptionsRivulet
///     {
///         MaxDegreeOfParallelism = 10
///     });
/// </code>
/// </example>
[SuppressMessage("ReSharper", "MemberCanBeInternal")]
public sealed class DiagnosticsBuilder : IDisposable, IAsyncDisposable
{
    private readonly List<IAsyncDisposable> _asyncListeners = [];
    private readonly Lock _disposeLock = new();

    private readonly List<IDisposable> _listeners = [];
    private bool _disposed;

    /// <summary>
    ///     Disposes all registered listeners asynchronously.
    ///     This is the preferred disposal method for proper async cleanup.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        lock (_disposeLock)
        {
            if (_disposed) return;

            _disposed = true;
        }

        // Dispose async listeners first (preferred)
        await ListenerCollectionDisposalHelper.DisposeAllAsync(_asyncListeners).ConfigureAwait(false);
        _asyncListeners.Clear();

        // Then dispose synchronous listeners
        ListenerCollectionDisposalHelper.DisposeAll(_listeners);
        _listeners.Clear();
    }

    /// <summary>
    ///     Disposes all registered listeners synchronously.
    ///     Only disposes synchronous listeners. Use DisposeAsync for proper async disposal.
    /// </summary>
    public void Dispose()
    {
        // Dispose outside the lock: an aggregator waits for its callback, which may itself call Dispose
        lock (_disposeLock)
        {
            if (_disposed) return;

            _disposed = true;
        }

        // Dispose synchronous listeners
        ListenerCollectionDisposalHelper.DisposeAll(_listeners);
        _listeners.Clear();

        // For async listeners, we can only dispose them synchronously (not ideal but necessary for IDisposable)
        // Users should prefer DisposeAsync for proper async disposal
        ListenerCollectionDisposalHelper.DisposeAllAsyncBlocking(_asyncListeners);
        _asyncListeners.Clear();
    }

    /// <summary>
    ///     Adds a console listener to the diagnostics pipeline.
    /// </summary>
    /// <param name="useColors">Whether to use console colors. Default is true.</param>
    /// <returns>The builder for chaining.</returns>
    public DiagnosticsBuilder AddConsoleListener(bool useColors = true) =>
        Add(_listeners, () => new RivuletConsoleListener(useColors));

    /// <summary>
    ///     Adds a file listener to the diagnostics pipeline.
    /// </summary>
    /// <param name="filePath">The path to the log file.</param>
    /// <param name="maxFileSizeBytes">Maximum file size before rotation. Default is 10MB.</param>
    /// <returns>The builder for chaining.</returns>
    public DiagnosticsBuilder AddFileListener(string filePath, long maxFileSizeBytes = 10 * 1024 * 1024) =>
        Add(_asyncListeners, () => new RivuletFileListener(filePath, maxFileSizeBytes));

    /// <summary>
    ///     Adds a structured log listener to the diagnostics pipeline.
    /// </summary>
    /// <param name="filePath">The path to the JSON lines log file.</param>
    /// <returns>The builder for chaining.</returns>
    public DiagnosticsBuilder AddStructuredLogListener(string filePath) =>
        Add(_asyncListeners, () => new RivuletStructuredLogListener(filePath));

    /// <summary>
    ///     Adds a structured log listener with a custom log action.
    /// </summary>
    /// <param name="logAction">Action to invoke with each JSON log line.</param>
    /// <returns>The builder for chaining.</returns>
    public DiagnosticsBuilder AddStructuredLogListener(Action<string> logAction) =>
        Add(_asyncListeners, () => new RivuletStructuredLogListener(logAction));

    /// <summary>
    ///     Adds a metrics aggregator to the diagnostics pipeline.
    /// </summary>
    /// <param name="aggregationWindow">The time window for aggregation.</param>
    /// <param name="onAggregation">Action to invoke when metrics are aggregated.</param>
    /// <returns>The builder for chaining.</returns>
    public DiagnosticsBuilder AddMetricsAggregator(
        TimeSpan aggregationWindow,
        Action<IReadOnlyList<AggregatedMetrics>> onAggregation
    ) => Add(
        _asyncListeners,
        () =>
        {
            var aggregator = new MetricsAggregator(aggregationWindow);
            aggregator.OnAggregation += onAggregation;
            return aggregator;
        });

    /// <summary>
    ///     Adds a Prometheus exporter to the diagnostics pipeline.
    /// </summary>
    /// <param name="exporter">Output parameter that receives the exporter instance.</param>
    /// <returns>The builder for chaining.</returns>
    public DiagnosticsBuilder AddPrometheusExporter(out PrometheusExporter exporter)
    {
        PrometheusExporter? created = null;
        Add(_listeners, () => created = new PrometheusExporter());
        exporter = created!;
        return this;
    }

    /// <summary>
    ///     Adds a Rivulet health check to the diagnostics pipeline.
    /// </summary>
    /// <param name="exporter">The PrometheusExporter instance to use for retrieving metrics.</param>
    /// <param name="options">Optional health check options.</param>
    /// <returns>The builder for chaining.</returns>
    public DiagnosticsBuilder AddHealthCheck(PrometheusExporter exporter, RivuletHealthCheckOptions? options = null) =>
        Add(_listeners, () => new RivuletHealthCheck(exporter, options));

    /// <summary>
    ///     Builds and returns the diagnostics configuration.
    /// </summary>
    /// <returns>The builder instance for disposal.</returns>
    public DiagnosticsBuilder Build() => this;

    private DiagnosticsBuilder Add<T>(ICollection<T> listeners, Func<T> create)
    {
        try
        {
            // Creating under the lock keeps a listener from being added while DisposeAsync enumerates
            lock (_disposeLock)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                listeners.Add(create());
            }
        }
        catch
        {
            // In a "using var d = new DiagnosticsBuilder().AddX().AddY()" chain nobody else can dispose these
            Dispose();
            throw;
        }

        return this;
    }
}
