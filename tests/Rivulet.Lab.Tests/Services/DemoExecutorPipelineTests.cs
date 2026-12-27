using Rivulet.Lab.Models;
using Rivulet.Lab.Services;
using Rivulet.Lab.Tests.Infrastructure;

namespace Rivulet.Lab.Tests.Services;

public sealed class DemoExecutorPipelineTests
{
    private static readonly PipelineRunOptions Fast = PipelinePresets.Resilient with { CircuitBreakerThreshold = 0, RateLimitPerSecond = 0 };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<DemoRunMonitor> Run(PipelineRunOptions options)
    {
        var monitor = new DemoRunMonitor();
        await DemoExecutor.RunPipelineAsync(Token, options, monitor);
        return monitor;
    }

    [
        Theory,
        InlineData("ExecuteAsync"),
        InlineData("executestreamasync")
    ]
    public async Task RunPipeline_Preset_ProcessesAllItemsThroughEveryStage(string mode)
    {
        var monitor = await Run(Fast with { ExecutionMode = mode });

        var stages = monitor.Stages.ToDictionary(static s => s.Name);
        stages.Keys.ShouldBe(["FetchUrls", "ParseContent", "Batch", "SaveBatch"], true);
        stages["FetchUrls"].Completed.ShouldBe(240);
        stages["FetchUrls"].Concurrency.ShouldBe(8);
        stages["SaveBatch"].Completed.ShouldBe(48);
        stages["FetchUrls"].Retries.ShouldBe(5);
        monitor.StageErrors.ShouldBeEmpty();
    }

    [
        Theory,
        InlineData("SelectParallel", 240),
        InlineData("SelectManyParallel", 240),
        InlineData("Tap", 240),
        InlineData("Buffer", 240),
        InlineData("Throttle", 240),
        InlineData("Batch", 48),
        InlineData("BatchSelectParallel", 48)
    ]
    public async Task RunPipeline_SingleStage_ProducesExpectedItemCount(string stageType, int expected)
    {
        // The rate only matters to the Throttle stage; it is high enough not to slow the others.
        var monitor = await Run(Fast with { Stages = [new("Only", stageType, 5)], RateLimitPerSecond = 5000 });

        var result = monitor.PipelineResult.ShouldNotBeNull();
        result.StageResults.ShouldHaveSingleItem().StageName.ShouldBe("Only");
        result.ItemsCompleted.ShouldBe(expected);
    }

    [Fact]
    public async Task RunPipeline_WhereStage_PassesEveryItemDownstream()
    {
        var monitor = await Run(Fast with { Stages = [new("Filter", "WhereParallel", 4), new("Work", "SelectParallel", 4)] });

        monitor.Stages.Single(static s => s.Name == "Work").Completed.ShouldBe(240);
        monitor.Stages.ShouldAllBe(static s => s.ItemsIn == 240 && s.ItemsOut == 240);
    }

    [Fact]
    public async Task RunPipeline_EmptyStagesAndBlankName_FallBackToPreset()
    {
        var monitor = await Run(Fast with { Stages = [], Name = " " });

        monitor.Stages.Select(static s => s.Name).ShouldBe(["FetchUrls", "ParseContent", "Batch", "SaveBatch"], true);
    }

    [Fact]
    public async Task RunPipeline_NoRetries_ReportsStageErrors()
    {
        var monitor = new DemoRunMonitor();

        var error = await Record.ExceptionAsync(() => DemoExecutor.RunPipelineAsync(
            Token,
            Fast with { Retries = 0, Stages = [new("Fetch", "SelectParallel", 4)] },
            monitor));

        error.ShouldBeOfType<AggregateException>().InnerExceptions.Count.ShouldBe(5);
        monitor.StageErrors.Count.ShouldBe(5);
        monitor.StageErrors.ShouldAllBe(static e => e.Stage == "Fetch" && e.ExceptionType == nameof(IOException));
        monitor.Stages.ShouldHaveSingleItem().Retries.ShouldBe(0);
    }

    [Fact]
    public async Task RunPipeline_CircuitBreaker_OpensAfterThreshold()
    {
        var monitor = new DemoRunMonitor();

        var error = await Record.ExceptionAsync(() => DemoExecutor.RunPipelineAsync(
            Token,
            Fast with { Retries = 0, CircuitBreakerThreshold = 1, Stages = [new("Fetch", "SelectParallel", 1)] },
            monitor));

        error.ShouldNotBeNull();
        monitor.StageErrors.ShouldContain(static e => e.ExceptionType == "CircuitBreakerOpenException");
    }

    [Fact]
    public async Task RunPipeline_RateLimit_PacesTheStage()
    {
        // 240 items at 200/s with a burst of 200 cannot finish in less than 200 ms.
        var monitor = await Run(Fast with { RateLimitPerSecond = 200, Stages = [new("Only", "SelectParallel", 8)] });

        var result = monitor.PipelineResult.ShouldNotBeNull();
        result.ItemsCompleted.ShouldBe(240);
        result.Elapsed.ShouldBeGreaterThan(TimeSpan.FromMilliseconds(150));
    }

    [Fact]
    public async Task RunPipeline_ValuesBelowLimits_AreClamped()
    {
        var monitor = await Run(Fast with { BufferCapacity = 0, Stages = [new("Hold", "Buffer", 0), new("Work", "SelectManyParallel", 0)] });

        monitor.Stages.ShouldAllBe(static s => s.Concurrency == 1);
        monitor.PipelineResult.ShouldNotBeNull().ItemsCompleted.ShouldBe(240);
    }

    [Fact]
    public async Task RunPipeline_CanceledMidRun_StopsEarly()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var monitor = new DemoRunMonitor();
        var run = DemoExecutor.RunPipelineAsync(cts.Token, Fast with { Stages = [new("Slow", "SelectParallel", 1)] }, monitor);

        await Ui.WaitUntil(() => monitor.Stages.Any(static s => s.Started > 0));
        await cts.CancelAsync();

        (await Record.ExceptionAsync(() => run)).ShouldNotBeNull();
        monitor.Stages.Single().Completed.ShouldBeLessThan(240);
    }
}
