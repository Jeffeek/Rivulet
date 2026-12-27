using Rivulet.Lab.Models;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Pipeline.Results;

namespace Rivulet.Lab.Tests.Models;

public sealed class DemoRunMonitorStageTests
{
    private readonly DemoRunMonitor _monitor = new();

    [Fact]
    public void StageHooks_AggregatePerStageInRegistrationOrder()
    {
        _monitor.RegisterStage("Fetch", 4);
        _monitor.RegisterStage("Save", 0);
        _monitor.StageItemStarted("Fetch", 0);
        _monitor.StageItemStarted("Fetch", 1);
        _monitor.StageItemStarted("Fetch", 2);
        _monitor.StageItemCompleted("Fetch", 0);
        _monitor.StageItemRetried("Fetch", 1, 1, new IOException("again"));
        _monitor.StageItemFailed("Fetch", 1, new IOException("dead"));
        _monitor.StageQueueDepth("Save", 3);

        var stages = _monitor.Stages;
        stages.Select(static s => s.Name).ShouldBe(["Fetch", "Save"]);
        var fetch = stages[0];
        (fetch.Started, fetch.Completed, fetch.Failed, fetch.Retries, fetch.Active, fetch.Concurrency).ShouldBe((3, 1, 1, 1, 1, 4));
        (fetch.ItemsIn, fetch.ItemsOut).ShouldBe((3L, 1L));
        fetch.Utilization.ShouldBeInRange(0, 100);
        fetch.P95Ms.ShouldBeGreaterThanOrEqualTo(fetch.AvgLatencyMs);
        stages[1].Concurrency.ShouldBe(1);
        stages[1].QueueDepth.ShouldBe(3);
        stages[1].ElapsedMs.ShouldBe(0);
        stages[1].Throughput.ShouldBe(0);

        var error = _monitor.StageErrors.ShouldHaveSingleItem();
        (error.Stage, error.Index, error.Attempt, error.ExceptionType, error.Message).ShouldBe(("Fetch", 1, 2, "IOException", "dead"));
        _monitor.Retries.ShouldBe(1);
        _monitor.ErrorCount.ShouldBe(1);
    }

    [Fact]
    public void StageHooks_ForUnstartedItems_NeverGoNegative()
    {
        _monitor.StageItemCompleted("S", 9);
        _monitor.StageItemFailed("S", 8, new IOException("x"));
        _monitor.StageQueueDepth("S", -5);

        var stage = _monitor.Stages.ShouldHaveSingleItem();
        stage.Active.ShouldBe(0);
        stage.QueueDepth.ShouldBe(0);
        stage.AvgLatencyMs.ShouldBe(0);
        _monitor.StageErrors.ShouldHaveSingleItem().Attempt.ShouldBe(1);
    }

    [Fact]
    public void StageItemStarted_Again_ReusesTheItemSlot()
    {
        _monitor.StageItemStarted("S", 1);
        _monitor.StageItemCompleted("S", 1);
        _monitor.StageItemStarted("S", 1);
        _monitor.StageItemFailed("S", 1, new IOException("x"));

        var stage = _monitor.Stages.ShouldHaveSingleItem();
        (stage.Started, stage.Completed, stage.Failed, stage.Active).ShouldBe((2, 1, 1, 0));
    }

    [Fact]
    public void PipelineCompleted_FinalStageResultsOverrideLiveCounters()
    {
        _monitor.StageItemStarted("A", 0);
        _monitor.StageItemCompleted("A", 0);
        var result = new PipelineResult
        {
            StageResults =
            [
                new StageResult { StageName = "A", ItemsIn = 100, ItemsOut = 90, ItemsFailed = 5, TotalRetries = 7, Elapsed = TimeSpan.FromSeconds(2) },
                new StageResult { StageName = "B", ItemsIn = 90, ItemsOut = 90 }
            ]
        };

        _monitor.PipelineCompleted(result);

        _monitor.PipelineResult.ShouldBeSameAs(result);
        var stages = _monitor.Stages;
        var a = stages[0];
        (a.ItemsIn, a.ItemsOut, a.Failed, a.Retries, a.ElapsedMs, a.Throughput).ShouldBe((100L, 90L, 5, 7, 2000d, 45d));
        (stages[1].Name, stages[1].ItemsIn, stages[1].Throughput).ShouldBe(("B", 90L, 0d));
    }

    [Fact]
    public async Task Utilization_IsBusyTimeSharedAcrossStageConcurrency()
    {
        _monitor.RegisterStage("A", 4);
        _monitor.StageItemStarted("A", 0);
        var until = _monitor.Elapsed + TimeSpan.FromMilliseconds(5);
        await Ui.WaitUntil(() => _monitor.Elapsed > until);
        _monitor.StageItemCompleted("A", 0);

        // An hour of elapsed time keeps the value far below the 100% cap on a slow machine.
        _monitor.PipelineCompleted(new PipelineResult
        {
            StageResults = [new StageResult { StageName = "A", ItemsIn = 1, ItemsOut = 1, Elapsed = TimeSpan.FromHours(1) }]
        });

        var stage = _monitor.Stages.ShouldHaveSingleItem();
        stage.AvgLatencyMs.ShouldBeGreaterThan(0);
        stage.Utilization.ShouldBe(stage.AvgLatencyMs / (3_600_000d * 4) * 100, 1e-12);
    }

    [Fact]
    public async Task Utilization_IsCappedAt100Percent()
    {
        _monitor.StageItemStarted("A", 0);
        var until = _monitor.Elapsed + TimeSpan.FromMilliseconds(20);
        await Ui.WaitUntil(() => _monitor.Elapsed > until);
        _monitor.StageItemCompleted("A", 0);

        _monitor.PipelineCompleted(new PipelineResult
        {
            StageResults = [new StageResult { StageName = "A", ItemsIn = 1, ItemsOut = 1, Elapsed = TimeSpan.FromMilliseconds(1) }]
        });

        _monitor.Stages.ShouldHaveSingleItem().Utilization.ShouldBe(100);
    }
}
