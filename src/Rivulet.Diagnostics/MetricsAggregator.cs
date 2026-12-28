using System.Collections.Concurrent;
using Rivulet.Core.Observability;

namespace Rivulet.Diagnostics;

/// <summary>
///     Represents a snapshot of aggregated metrics over a specific time window.
/// </summary>
public sealed class AggregatedMetrics
{
    /// <summary>
    ///     Gets the programmatic name of the metric.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    ///     Gets the human-readable display name of the metric.
    /// </summary>
    public required string DisplayName { get; init; }

    /// <summary>
    ///     Gets the display units for the metric (e.g., "items", "ms").
    /// </summary>
    public required string DisplayUnits { get; init; }

    /// <summary>
    ///     Gets the minimum value observed for the metric during the aggregation window.
    /// </summary>
    public double Min { get; init; }

    /// <summary>
    ///     Gets the maximum value observed for the metric during the aggregation window.
    /// </summary>
    public double Max { get; init; }

    /// <summary>
    ///     Gets the average value of the metric during the aggregation window.
    /// </summary>
    public double Average { get; init; }

    /// <summary>
    ///     Gets the most recent value of the metric.
    /// </summary>
    public double Current { get; init; }

    /// <summary>
    ///     Gets the number of samples collected for the metric during the aggregation window.
    /// </summary>
    public int SampleCount { get; init; }

    /// <summary>
    ///     Gets the timestamp when the metrics were aggregated.
    /// </summary>
    // ReSharper disable once MemberCanBeInternal
    public DateTime Timestamp { get; init; }
}

/// <summary>
///     Aggregates Rivulet metrics over a specified time window and provides aggregated statistics.
/// </summary>
public sealed class MetricsAggregator : RivuletEventListenerBase, IAsyncDisposable
{
    private readonly Timer _aggregationTimer;
    private readonly TimeSpan _aggregationWindow;
    private readonly ConcurrentDictionary<string, (string DisplayName, string DisplayUnits)> _metricMetadata = new();
    private readonly ConcurrentDictionary<string, List<(double Value, DateTime Timestamp)>> _samples = new();
    private readonly AsyncLocal<bool> _inCallback = new();
    private int _disposed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="MetricsAggregator" /> class.
    /// </summary>
    /// <param name="aggregationWindow">The time window for aggregation. Defaults to 10 seconds if not specified.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     <paramref name="aggregationWindow" /> is shorter than one millisecond (including zero and
    ///     <see cref="Timeout.InfiniteTimeSpan" />) or longer than a <see cref="Timer" /> supports.
    /// </exception>
    public MetricsAggregator(TimeSpan? aggregationWindow = null)
    {
        try
        {
            _aggregationWindow = aggregationWindow ?? TimeSpan.FromSeconds(10);

            // A timer period below 1 ms never repeats, so samples would never be trimmed
            ArgumentOutOfRangeException.ThrowIfLessThan(_aggregationWindow,
                TimeSpan.FromMilliseconds(1),
                nameof(aggregationWindow));

            _aggregationTimer = new(AggregateMetrics, null, _aggregationWindow, _aggregationWindow);
        }
        catch
        {
            // Unregister, otherwise the half-built listener lives as long as the process
            base.Dispose();
            throw;
        }
    }

    /// <summary>
    ///     Disposes the metrics aggregator and its internal timer asynchronously.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        // Waiting for timer callbacks from inside one would deadlock
        if (_inCallback.Value)
            // ReSharper disable once MethodHasAsyncOverload
            _aggregationTimer.Dispose();
        else
            await _aggregationTimer.DisposeAsync().ConfigureAwait(false);

        base.Dispose();
    }

    /// <summary>
    ///     Occurs when metrics are aggregated after each aggregation window.
    ///     An exception thrown by a handler is caught and reported through the Rivulet.Core event source.
    ///     Disposing the aggregator from a handler does not wait for running callbacks.
    /// </summary>
    public event Action<IReadOnlyList<AggregatedMetrics>>? OnAggregation;

    /// <summary>
    ///     Called when a counter value is received from Rivulet.Core.
    /// </summary>
    /// <param name="name">The programmatic name of the counter.</param>
    /// <param name="displayName">The human-readable display name of the counter.</param>
    /// <param name="value">The current value of the counter.</param>
    /// <param name="displayUnits">The display units of the counter.</param>
    protected override void OnCounterReceived(
        string name,
        string displayName,
        double value,
        string displayUnits
    )
    {
        var samples = _samples.GetOrAdd(name, static _ => []);

        lock (samples)
        {
            _metricMetadata.TryAdd(name, (displayName, displayUnits));
            samples.Add((value, DateTime.UtcNow));
        }
    }

    private void AggregateMetrics(object? state)
    {
        if (Volatile.Read(ref _disposed) != 0) return;

        var cutoffTime = DateTime.UtcNow - _aggregationWindow;
        var aggregatedMetrics = new List<AggregatedMetrics>();

        foreach (var (name, samples) in _samples)
        {
            lock (samples)
            {
                samples.RemoveAll(s => s.Timestamp < cutoffTime);
                if (samples.Count == 0) continue;

                // Compute all stats in a single pass to avoid multiple LINQ iterations
                var min = double.MaxValue;
                var max = double.MinValue;
                var sum = 0.0;
                var count = samples.Count;
                var last = samples[count - 1].Value;

                foreach (var (value, _) in samples)
                {
                    if (value < min) min = value;

                    if (value > max) max = value;

                    sum += value;
                }

                var metadata = _metricMetadata.GetValueOrDefault(name, (name, string.Empty));

                aggregatedMetrics.Add(new()
                {
                    Name = name,
                    DisplayName = metadata.Item1,
                    DisplayUnits = metadata.Item2,
                    Min = min,
                    Max = max,
                    Average = sum / count,
                    Current = last,
                    SampleCount = count,
                    Timestamp = DateTime.UtcNow
                });
            }
        }

        if (aggregatedMetrics.Count > 0) Publish(aggregatedMetrics);
    }

    // Runs on a timer thread, where an unhandled exception would terminate the process
    private void Publish(IReadOnlyList<AggregatedMetrics> metrics)
    {
        var handlers = OnAggregation;
        if (handlers is null) return;

        _inCallback.Value = true;

        foreach (var handler in handlers.GetInvocationList())
        {
            try
            {
                ((Action<IReadOnlyList<AggregatedMetrics>>)handler)(metrics);
            }
#pragma warning disable CA1031 // Do not catch general exception types - a failing handler must not stop the others
            catch (Exception ex)
#pragma warning restore CA1031
            {
                RivuletEventSource.Log.CallbackFailed(nameof(OnAggregation), ex.GetType().Name, ex.Message);
            }
        }
    }

    /// <summary>
    ///     Disposes the metrics aggregator and its internal timer.
    /// </summary>
    public override void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        // Waiting for timer callbacks from inside one would deadlock
        if (_inCallback.Value)
            _aggregationTimer.Dispose();
        else
        {
            // Wait for any pending timer callbacks to complete
            using var waitHandle = new ManualResetEvent(false);
            _aggregationTimer.Dispose(waitHandle);
            waitHandle.WaitOne();
        }

        base.Dispose();
    }
}
