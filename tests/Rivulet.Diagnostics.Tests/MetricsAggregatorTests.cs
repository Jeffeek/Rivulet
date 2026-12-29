using Rivulet.Base.Tests;
using Rivulet.Core;
using Rivulet.Core.Observability;

namespace Rivulet.Diagnostics.Tests;

[Collection(TestCollections.SerialEventSource)]
public sealed class MetricsAggregatorTests
{
    [Fact]
    public async Task MetricsAggregator_ShouldAggregateMetrics_OverTimeWindow()
    {
        var aggregatedMetrics = new List<IReadOnlyList<AggregatedMetrics>>();
        var lockObj = new object();

        // Use aggregation window >= EventCounter polling interval (1s) to avoid samples
        // expiring between polls. A 500ms window can miss counters when the aggregation
        // timer fires mid-delivery of EventCounter data (6 counters delivered as separate calls).
        await using var aggregator = new MetricsAggregator(TimeSpan.FromSeconds(2));
        aggregator.OnAggregation += metrics =>
        {
            lock (lockObj) aggregatedMetrics.Add(metrics);
        };

        // Use longer operation (200ms per item) to ensure EventCounters poll DURING execution
        // EventCounters have ~1 second polling interval, so operation needs to run for 1-2+ seconds
        // 5 items * 200ms / 2 parallelism = 500ms (0.5 second) of operation time
        await Enumerable.Range(1, 5)
            .ToAsyncEnumerable()
            .SelectParallelStreamAsync(static async (x, ct) =>
                {
                    await Task.Delay(200, ct);
                    return x * 2;
                },
                new() { MaxDegreeOfParallelism = 2 },
                cancellationToken: TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        // Poll until the specific "items-started" metric appears in an aggregation.
        // Don't exit on the first non-empty aggregation — the aggregation timer can fire
        // mid-delivery of EventCounter data, producing aggregations with only some counters.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        await DeadlineExtensions.ApplyDeadlineAsync(
            deadline,
            static () => Task.Delay(50, TestContext.Current.CancellationToken),
            () =>
            {
                lock (lockObj)
                {
                    return !aggregatedMetrics
                        .SelectMany(static a => a)
                        .Any(static m => m.Name == RivuletMetricsConstants.CounterNames.ItemsStarted);
                }
            });

        // Take a thread-safe snapshot to avoid race conditions
        List<IReadOnlyList<AggregatedMetrics>> snapshot;
        lock (lockObj)
        {
            aggregatedMetrics.ShouldNotBeEmpty();
            snapshot = [.. aggregatedMetrics];
        }

        // Search ALL aggregation windows for the metric
        var itemsStartedMetric = snapshot
            .SelectMany(static a => a)
            .FirstOrDefault(static m => m.Name == RivuletMetricsConstants.CounterNames.ItemsStarted);
        itemsStartedMetric.ShouldNotBeNull();
        itemsStartedMetric.Min.ShouldBeGreaterThanOrEqualTo(0);
        itemsStartedMetric.Max.ShouldBeGreaterThanOrEqualTo(itemsStartedMetric.Min);
        itemsStartedMetric.Average.ShouldBeGreaterThanOrEqualTo(0);
        itemsStartedMetric.SampleCount.ShouldBeGreaterThan(0);
        itemsStartedMetric.Timestamp.ShouldBe(DateTime.UtcNow, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task MetricsAggregator_ShouldCalculateCorrectStatistics()
    {
        var aggregatedMetrics = new List<IReadOnlyList<AggregatedMetrics>>();
        var lockObj = new object();

        await using var aggregator = new MetricsAggregator(TimeSpan.FromSeconds(2));
        aggregator.OnAggregation += metrics =>
        {
            if (metrics.Count <= 0) return;

            lock (lockObj) aggregatedMetrics.Add(metrics);
        };

        // Operations must run long enough for EventCounter polling (1 second interval)
        // 5 items * 200ms / 2 parallelism = 500ms minimum operation time
        await Enumerable.Range(1, 5)
            .ToAsyncEnumerable()
            .SelectParallelStreamAsync(static async (x, ct) =>
                {
                    await Task.Delay(200, ct);
                    return x;
                },
                new() { MaxDegreeOfParallelism = 2 },
                cancellationToken: TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        // Poll until the specific "items-started" metric appears, not just any aggregation.
        // The aggregation timer can fire mid-delivery of EventCounter data, producing
        // aggregations with only some counters.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        await DeadlineExtensions.ApplyDeadlineAsync(
            deadline,
            static () => Task.Delay(50, TestContext.Current.CancellationToken),
            () =>
            {
                lock (lockObj)
                {
                    return !aggregatedMetrics
                        .SelectMany(static a => a)
                        .Any(static m => m.Name == RivuletMetricsConstants.CounterNames.ItemsStarted);
                }
            });

        // Take a thread-safe snapshot of the list to avoid race conditions
        List<IReadOnlyList<AggregatedMetrics>> snapshot;
        lock (lockObj) snapshot = [.. aggregatedMetrics];

        snapshot.ShouldNotBeEmpty();

        // Check all aggregations, not just the last one, to avoid timing issues
        foreach (var aggregation in snapshot)
        {
            aggregation.ShouldNotBeEmpty();

            foreach (var metric in aggregation)
            {
                metric.Min.ShouldBeLessThanOrEqualTo(metric.Max);
                metric.Average.ShouldBeInRange(metric.Min, metric.Max);
                metric.Current.ShouldBeInRange(metric.Min, metric.Max);
                metric.SampleCount.ShouldBeGreaterThan(0);
            }
        }
    }

    [Fact]
    public async Task MetricsAggregator_ShouldHandleExpiredSamples()
    {
        var aggregatedMetrics = new List<IReadOnlyList<AggregatedMetrics>>();
        var lockObj = new object();

        await using var aggregator = new MetricsAggregator(TimeSpan.FromSeconds(1)); // 1s aggregation window
        aggregator.OnAggregation += metrics =>
        {
            if (metrics.Count <= 0) return;

            lock (lockObj) aggregatedMetrics.Add(metrics);
        };

        // Use longer operation to ensure EventCounters have time to poll and emit metrics
        await Enumerable.Range(1, 20)
            .ToAsyncEnumerable()
            .SelectParallelStreamAsync(static async (x, ct) =>
                {
                    await Task.Delay(50, ct);
                    return x;
                },
                new() { MaxDegreeOfParallelism = 2 },
                cancellationToken: TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        // Poll until EventCounters fire and aggregation timer produces results
        var deadline = DateTime.UtcNow.AddSeconds(10);
        await DeadlineExtensions.ApplyDeadlineAsync(
            deadline,
            static () => Task.Delay(50, TestContext.Current.CancellationToken),
            () =>
            {
                lock (lockObj)
                    return aggregatedMetrics.Count == 0;
            });

        // Take a thread-safe snapshot for initial checks
        IReadOnlyList<AggregatedMetrics> firstAggregation;
        lock (lockObj)
        {
            aggregatedMetrics.ShouldNotBeEmpty("aggregation should have captured metrics after sufficient wait time");
            firstAggregation = aggregatedMetrics.First();
        }

        firstAggregation.ShouldNotBeEmpty();

        // Wait for another aggregation window to potentially expire samples
        // This verifies that the aggregator handles sample expiration gracefully
        await Task.Delay(2000, TestContext.Current.CancellationToken);

        // Take a thread-safe snapshot for final checks
        List<IReadOnlyList<AggregatedMetrics>> snapshot;
        int totalAggregations;
        lock (lockObj)
        {
            totalAggregations = aggregatedMetrics.Count;
            snapshot = [.. aggregatedMetrics];
        }

        totalAggregations.ShouldBeGreaterThanOrEqualTo(1);

        // Verify all captured aggregations have valid data
        foreach (var aggregation in snapshot)
        {
            aggregation.ShouldNotBeEmpty();
            foreach (var metric in aggregation)
            {
                metric.SampleCount.ShouldBeGreaterThan(0);
                metric.Min.ShouldBeLessThanOrEqualTo(metric.Max);
            }
        }
    }

    [Fact]
    public void MetricsAggregator_ShouldNotThrow_WhenDisposed()
    {
        var aggregator = new MetricsAggregator();
        var act = aggregator.Dispose;
        act.ShouldNotThrow();
    }

    [Fact]
    public void MetricsAggregator_ShouldNotThrow_WhenDoubleDisposed()
    {
        var aggregator = new MetricsAggregator();
        aggregator.Dispose();

        // Second dispose should not throw (tests disposal guard at line 137)
        var act = aggregator.Dispose;
        act.ShouldNotThrow();
    }

    [Fact]
    public async Task MetricsAggregator_ShouldNotThrow_WhenDoubleAsyncDisposed()
    {
        var aggregator = new MetricsAggregator();
        await aggregator.DisposeAsync();

        // Second dispose should not throw (tests disposal guard at line 155)
        var act = async () => await aggregator.DisposeAsync();
        await act.ShouldNotThrowAsync();
    }

    [Fact]
    public async Task MetricsAggregator_DisposeAsync_ShouldPreventTimerCallbackFromFiring()
    {
        var callbackCount = 0;
        var aggregator = new MetricsAggregator(TimeSpan.FromMilliseconds(50));
        // ReSharper disable once AccessToModifiedClosure
        aggregator.OnAggregation += _ => Interlocked.Increment(ref callbackCount);

        // Let a few callbacks fire
        await Task.Delay(200, TestContext.Current.CancellationToken);

        await aggregator.DisposeAsync();
        var countAfterDispose = Volatile.Read(ref callbackCount);

        // Wait long enough for several more timer ticks — none should fire
        await Task.Delay(300, TestContext.Current.CancellationToken);

        Volatile.Read(ref callbackCount).ShouldBe(countAfterDispose);
    }

    [Fact]
    public void MetricsAggregator_SyncDispose_ShouldPreventTimerCallbackFromFiring()
    {
        var callbackCount = 0;
        using var aggregator = new MetricsAggregator(TimeSpan.FromMilliseconds(50));
        // ReSharper disable once AccessToModifiedClosure
        aggregator.OnAggregation += _ => Interlocked.Increment(ref callbackCount);

        Thread.Sleep(200);

        // ReSharper disable once DisposeOnUsingVariable
        aggregator.Dispose();
        var countAfterDispose = Volatile.Read(ref callbackCount);

        Thread.Sleep(300);

        Volatile.Read(ref callbackCount).ShouldBe(countAfterDispose);
    }
}
