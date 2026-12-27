using System.Globalization;
using Rivulet.Core.Observability;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;
using Rivulet.Lab.Tests.Infrastructure;

namespace Rivulet.Lab.Tests.Models;

public sealed class DemoRunMonitorTests
{
    private readonly DemoRunMonitor _monitor = new();

    [Fact]
    public void NewMonitor_IsEmpty()
    {
        _monitor.IsCompleted.ShouldBeFalse();
        _monitor.IsFailed.ShouldBeFalse();
        _monitor.Failure.ShouldBeNull();
        _monitor.Started.ShouldBe(0);
        _monitor.Throughput.ShouldBe(0);
        _monitor.AverageLatencyMs.ShouldBe(0);
        _monitor.P95LatencyMs.ShouldBe(0);
        _monitor.RowsMaterialized.ShouldBe(0);
        _monitor.CircuitState.ShouldBe("Closed");
        _monitor.AdaptiveConcurrency.ShouldBeNull();
        _monitor.TokenBucketTokens.ShouldBeNull();
        _monitor.PipelineResult.ShouldBeNull();
        _monitor.Events.ShouldBeEmpty();
        _monitor.Stages.ShouldBeEmpty();
        _monitor.Files.ShouldBeEmpty();
    }

    [Fact]
    public void ItemStarted_TracksActiveItemsAndPeak()
    {
        _monitor.ItemStarted(5);
        _monitor.ItemStarted(3);
        _monitor.ItemCompleted(5);
        _monitor.ItemStarted(1);

        _monitor.Started.ShouldBe(3);
        _monitor.Completed.ShouldBe(1);
        _monitor.Active.ShouldBe(2);
        _monitor.MaxActive.ShouldBe(2);
        _monitor.ActiveItems.Select(static i => i.Index).ShouldBe([3, 1]); // oldest first, not by index
        _monitor.ActiveItems.ShouldAllBe(static i => i.Attempts == 1 && !i.Retrying && i.ElapsedMs >= 0);
    }

    [Fact]
    public void ItemRetried_MarksItemRetryingWithNextAttempt()
    {
        _monitor.ItemStarted(1);
        _monitor.ItemRetried(1, 1, new IOException("boom"));

        var item = _monitor.ActiveItems.ShouldHaveSingleItem();
        item.Attempts.ShouldBe(2);
        item.Retrying.ShouldBeTrue();
        _monitor.Retries.ShouldBe(1);
        var retry = _monitor.Events[^1];
        retry.Hook.ShouldBe("OnRetryAsync");
        retry.Attempt.ShouldBe(2);
        retry.Detail.ShouldBe("IOException: boom");

        _monitor.ItemCompleted(1);

        _monitor.Completions.ShouldHaveSingleItem().Attempts.ShouldBe(2);
        _monitor.ActiveItems.ShouldBeEmpty();
    }

    [
        Theory,
        InlineData(true, "IOException: boom (transient=true)"),
        InlineData(false, "IOException: boom (transient=false)")
    ]
    public void ItemFailed_RecordsErrorAndFailedCompletion(bool transient, string detail)
    {
        _monitor.ItemStarted(4);
        _monitor.ItemFailed(4, new IOException("boom"), transient);

        _monitor.ErrorCount.ShouldBe(1);
        _monitor.Active.ShouldBe(0);
        _monitor.Completed.ShouldBe(0);
        _monitor.Completions.ShouldHaveSingleItem().Failed.ShouldBeTrue();
        var error = _monitor.Errors.ShouldHaveSingleItem();
        error.ItemIndex.ShouldBe(4);
        error.ExceptionType.ShouldBe("IOException");
        error.Message.ShouldBe("boom");
        error.IsTransient.ShouldBe(transient);
        error.IsFallback.ShouldBeFalse();
        _monitor.Events[^1].Detail.ShouldBe(detail);
    }

    [Fact]
    public void ItemFallback_IsListedAsErrorButNotCountedAsFailure()
    {
        _monitor.ItemStarted(2);
        _monitor.ItemRetried(2, 1, new IOException("first"));
        _monitor.ItemFallback(2, new InvalidOperationException("gave up"));
        _monitor.ItemCompleted(2);

        _monitor.Fallbacks.ShouldBe(1);
        _monitor.ErrorCount.ShouldBe(0);
        _monitor.Completed.ShouldBe(1);
        var error = _monitor.Errors.ShouldHaveSingleItem();
        error.IsFallback.ShouldBeTrue();
        error.Attempt.ShouldBe(2);
        error.ExceptionType.ShouldBe("InvalidOperationException");
    }

    [Fact]
    public void HooksForUnknownItems_DoNotCorruptActiveCount()
    {
        _monitor.ItemCompleted(1);
        _monitor.ItemFailed(2, new IOException("x"), true);
        _monitor.ItemRetried(3, 1, new IOException("y"));

        _monitor.Active.ShouldBe(0);
        _monitor.Completions.Select(static c => (c.Index, c.DurationMs, c.Attempts)).ShouldBe([(1, 0d, 1), (2, 0d, 1)]);
        _monitor.ActiveItems.ShouldBeEmpty();
    }

    [Fact]
    public void ItemStarted_AgainAfterFailure_ReactivatesItem()
    {
        _monitor.ItemStarted(1);
        _monitor.ItemFailed(1, new IOException("x"), true);
        _monitor.ItemStarted(1);

        _monitor.Active.ShouldBe(1);
        _monitor.ActiveItems.ShouldHaveSingleItem().Retrying.ShouldBeFalse();
    }

    [Fact]
    public void Latencies_AverageAndNearestRankP95_MatchCompletions()
    {
        for (var i = 0; i < 20; i++) _monitor.ItemStarted(i);
        for (var i = 19; i >= 0; i--) _monitor.ItemCompleted(i);

        var durations = _monitor.Completions.Select(static c => c.DurationMs).Order().ToArray();
        _monitor.AverageLatencyMs.ShouldBe(durations.Average(), 1e-9);
        _monitor.P95LatencyMs.ShouldBe(durations[18]);
    }

    [Fact]
    public async Task Throughput_IsCompletionsPerElapsedSecond()
    {
        _monitor.ItemStarted(0);
        _monitor.ItemCompleted(0);

        await Ui.WaitUntil(() => _monitor.Elapsed > TimeSpan.FromMilliseconds(20));

        var before = _monitor.Elapsed.TotalSeconds;
        var throughput = _monitor.Throughput;
        var after = _monitor.Elapsed.TotalSeconds;
        throughput.ShouldBeInRange(1 / after, 1 / before);
    }

    [Fact]
    public void CompletionDetail_IsCultureInvariant()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            _monitor.ItemStarted(1);
            _monitor.ItemCompleted(1);

            _monitor.Events[^1].Detail.ShouldMatch(@"^\d+\.\d ms$");
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Events_KeepOnlyTheLatest250()
    {
        for (var i = 1; i <= 300; i++) _monitor.ItemThrottled(i);

        _monitor.Throttles.ShouldBe(300);
        var events = _monitor.Events;
        events.Count.ShouldBe(250);
        events[0].Detail.ShouldBe("Backpressure after 51 queued items");
        events[^1].Detail.ShouldBe("Backpressure after 300 queued items");
    }

    [Fact]
    public void DrainCircuitAndConcurrencyNotes_UpdateStateAndLog()
    {
        _monitor.ItemDrained(9);
        _monitor.NoteCircuitState("Open");
        _monitor.NoteConcurrency(6);

        _monitor.DrainEvents.ShouldBe(1);
        _monitor.CircuitState.ShouldBe("Open");
        _monitor.AdaptiveConcurrency.ShouldBe(6);
        _monitor.Events.Select(static e => (e.Hook, e.Detail)).ShouldBe([
            ("OnDrainAsync", "Draining 9 items"),
            ("CircuitBreaker", "State → Open"),
            ("AdaptiveConcurrency", "Concurrency → 6")
        ]);
    }

    [Fact]
    public void NoteProgressAndMetrics_NeverMoveCountersBackwards()
    {
        _monitor.NoteProgress(new ProgressSnapshot { ItemsStarted = 10, ItemsCompleted = 8 });
        _monitor.NoteProgress(new ProgressSnapshot { ItemsStarted = 4, ItemsCompleted = 2 });
        _monitor.NoteMetrics(new MetricsSnapshot
            { TotalRetries = 5, TotalFailures = long.MaxValue, ThrottleEvents = 3, DrainEvents = 2, QueueDepth = 7 });
        _monitor.NoteMetrics(new MetricsSnapshot { TotalRetries = 1, QueueDepth = -1 });

        _monitor.Started.ShouldBe(10);
        _monitor.Completed.ShouldBe(8);
        _monitor.Retries.ShouldBe(5);
        _monitor.ErrorCount.ShouldBe(int.MaxValue);
        _monitor.Throttles.ShouldBe(3);
        _monitor.DrainEvents.ShouldBe(2);
        _monitor.InputQueueDepth.ShouldBe(0);
    }

    [Fact]
    public void MarkCompletedAndFailed_KeepTheFirstFailure()
    {
        var first = new IOException("first");

        _monitor.MarkFailed(first);
        _monitor.MarkFailed(new IOException("second"));
        _monitor.MarkCompleted();

        _monitor.IsFailed.ShouldBeTrue();
        _monitor.IsCompleted.ShouldBeTrue();
        _monitor.Failure.ShouldBeSameAs(first);
    }

    [Fact]
    public void RowsMaterialized_SetReplacesAndAddAccumulates()
    {
        _monitor.AddRowsMaterialized(5);
        _monitor.SetRowsMaterialized(100);
        _monitor.AddRowsMaterialized(25);

        _monitor.RowsMaterialized.ShouldBe(125);
    }

    [Fact]
    public void Collections_AreSnapshotsNotLiveViews()
    {
        var events = _monitor.Events;
        var errors = _monitor.Errors;

        _monitor.ItemStarted(1);
        _monitor.ItemFailed(1, new IOException("x"), true);

        events.ShouldBeEmpty();
        errors.ShouldBeEmpty();
    }

    [Fact]
    public async Task RealCoreRun_PopulatesTokenBucketAndCounters()
    {
        var options = CoreRunOptions.Default with
        {
            MaxDegreeOfParallelism = 32,
            BaseDelayMs = 1,
            CircuitBreakerEnabled = false,
            TokensPerSecond = 1,
            BurstCapacity = 10_000
        };

        await DemoExecutor.RunCoreAsync(TestContext.Current.CancellationToken, options, _monitor);

        _monitor.Completed.ShouldBe(DemoSpec.CoreItems);
        _monitor.Active.ShouldBe(0);
        _monitor.Retries.ShouldBe(DemoSpec.CoreItems / DemoSpec.CoreFailEveryTransient);
        _monitor.Fallbacks.ShouldBe(DemoSpec.CoreItems / DemoSpec.CoreFailEveryPermanent);
        // 10 000 burst minus one token per attempt (120 items + 20 retries), plus at most a few refilled.
        _monitor.TokenBucketTokens.ShouldNotBeNull().ShouldBeInRange(9860, 9900);
    }

    [Fact]
    public void Snapshots_AheadOfTheirHooks_AreNotCountedTwice()
    {
        _monitor.ItemStarted(0);
        _monitor.NoteProgress(new ProgressSnapshot { ItemsStarted = 1, ItemsCompleted = 1 });
        _monitor.NoteMetrics(new MetricsSnapshot { TotalFailures = 1 });
        _monitor.ItemCompleted(0);
        _monitor.ItemFailed(1, new IOException("x"), true);

        _monitor.Started.ShouldBe(1);
        _monitor.Completed.ShouldBe(1);
        _monitor.ErrorCount.ShouldBe(1);
    }

    [Fact]
    public void ItemStarted_IndexReused_StartsWithTheFirstAttempt()
    {
        _monitor.ItemStarted(0);
        _monitor.ItemRetried(0, 1, new IOException("x"));
        _monitor.ItemCompleted(0);

        _monitor.ItemStarted(0);

        _monitor.ActiveItems.ShouldHaveSingleItem().Attempts.ShouldBe(1);
    }
}
