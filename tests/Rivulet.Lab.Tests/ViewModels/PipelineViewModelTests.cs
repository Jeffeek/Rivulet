using Rivulet.Lab.Models;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Tests.ViewModels;

public sealed class PipelineViewModelTests
{
    [Fact]
    public Task NewScreen_ShowsResilientPreset() => Ui.Run(static () =>
    {
        var vm = new PipelineViewModel();

        PipelineViewModel.Pipelines.ShouldBe(["ResilientPipeline", "StreamingPipeline", "BatchIngest"]);
        vm.Stages.Select(static s => s.Name).ShouldBe(["FetchUrls", "ParseContent", "Batch", "SaveBatch"]);
        vm.Stages.Single(static s => s.IsSelected).Name.ShouldBe("ParseContent");
        vm.Stages[^1].IsLast.ShouldBeTrue();
        vm.Stages.Count(static s => s.IsLast).ShouldBe(1);
        vm.StageMetrics.Count.ShouldBe(4);
        vm.BufferRows.Select(static b => b.Text).ShouldBe(["0 / 100", "0 / 100", "0 / 100"]);
        vm.BufferRows[0].Edge.ShouldBe("FetchUrls → ParseContent");
        vm.ProgressText.ShouldBe("0 / 240 · 0.0%");
        vm.StageCountText.ShouldBe("Stages (4)");
        vm.EtaLine.ShouldBe("ETA --:-- · 4 stages");
        vm.ThroughputText.ShouldBe("0 items/s");
        vm.BatchesText.ShouldBe("0");
        vm.BatchDetailText.ShouldBe("row batches · size 5");
        vm.BufferText.ShouldBe("Buffer 0 / 100");
        vm.BufferText.ShouldBe("Buffer 0 / 100");
        vm.ErrorPercentText.ShouldBe("0.0% fail");
        vm.Errors.ShouldBe(0);
        vm.ErrorStagesText.ShouldBe("No stage errors");
        vm.StageFlowCaption.ShouldBe("ResilientPipeline · 240 items");
        vm.ResilienceSummary.ShouldBe("2 retries · CB 5 · 100/s");
        vm.SelectedStageDetailConcurrency.ShouldBe("Concurrency: 1/4 active");
        vm.SelectedStageDetailUtil.ShouldBe("(0% util)");
        vm.SelectedStageLatency.ShouldBe("Avg latency: 0.0 ms ·");
        vm.SelectedStageP95.ShouldBe("p95: 0 ms");
        vm.SelectedStageBufferCapacityText.ShouldBe("ChannelBoundedCapacity: 100 ·");
        vm.SelectedStageBackpressureText.ShouldBe("Backpressure idle");
        vm.BottleneckCaption.ShouldBe("FetchUrls cap");
    });

    [Fact]
    public Task SelectStage_SelectsOnlyThatStage() => Ui.Run(static () =>
    {
        var vm = new PipelineViewModel();

        vm.Stages[2].SelectCommand.ShouldNotBeNull().Execute("Batch");

        vm.SelectedStageName.ShouldBe("Batch");
        vm.Stages.Single(static s => s.IsSelected).Name.ShouldBe("Batch");
        vm.SelectedStageDetailConcurrency.ShouldBe("Concurrency: 1 · size 5");

        vm.SelectStageCommand.Execute("");

        vm.SelectedStageName.ShouldBe("Batch");
    });

    [
        Theory,
        InlineData("SelectParallel", 4),
        InlineData("WhereParallel", 4),
        InlineData("SelectManyParallel", 4),
        InlineData("Batch", 5),
        InlineData("BatchSelectParallel", 5),
        InlineData("Tap", 1),
        InlineData("Buffer", 1),
        InlineData("Throttle", 1)
    ]
    public Task AddStage_AppendsSelectedStageAndUpdatesSnippet(string type, int concurrency) => Ui.Run(() =>
    {
        var vm = new PipelineViewModel();

        vm.AddStageCommand.Execute(type);

        var stage = vm.Stages[^1];
        stage.Name.ShouldStartWith($"{type}_");
        stage.StageType.ShouldBe(type);
        stage.Concurrency.ShouldBe(concurrency);
        stage.IsSelected.ShouldBeTrue();
        stage.IsLast.ShouldBeTrue();
        vm.Stages.Count(static s => s.IsLast).ShouldBe(1);
        vm.StageCountText.ShouldBe("Stages (5)");
        vm.StageMetrics.Count.ShouldBe(5);
        vm.BufferRows.Count.ShouldBe(4);
        vm.CodeSnippet.ShouldContain($"\"{stage.Name}\"");
    });

    [
        Theory,
        InlineData("WhereParallel", ".WhereParallel(static x => x >= 0, StageOptions(4)"),
        InlineData("BatchSelectParallel", ".BatchSelectParallel(5,"),
        InlineData("SelectManyParallel", ".SelectManyParallel("),
        InlineData("Tap", ".Tap("),
        InlineData("Buffer", ".Buffer(100,"),
        InlineData("Throttle", ".Throttle(100,"),
        InlineData("SelectParallel", ".SelectParallel(ProcessAsync, StageOptions(4)")
    ]
    public Task CodeSnippet_EmitsCallForStageType(string type, string call) => Ui.Run(() =>
    {
        var vm = new PipelineViewModel();

        vm.AddStageCommand.Execute(type);

        vm.CodeSnippet.Split('\n').Single(l => l.Contains($"\"{type}_", StringComparison.Ordinal)).ShouldContain(call);
    });

    [Fact]
    public Task CodeSnippet_ReflectsResilienceAndExecutionMode() => Ui.Run(static () =>
    {
        var vm = new PipelineViewModel();
        var snippet = vm.CodeSnippet;
        snippet.ShouldContain("Name = \"ResilientPipeline\"");
        snippet.ShouldContain("ChannelCapacity = 100");
        snippet.ShouldContain(".WithRetries(2,");
        snippet.ShouldContain(".WithCircuitBreaker(5,");
        snippet.ShouldContain(".WithRateLimit(100, 100)");
        snippet.ShouldContain("await pipeline.ExecuteAsync(items, ct);");

        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        vm.PipelineRetries = 0;
        vm.CircuitBreakerThreshold = 0;
        vm.RateLimitPerSecond = 0;
        vm.BufferCapacity = 7;
        vm.SetExecutionModeCommand.Execute("ExecuteStreamAsync");

        snippet = vm.CodeSnippet;
        snippet.ShouldNotContain(".WithRetries");
        snippet.ShouldNotContain(".WithCircuitBreaker");
        snippet.ShouldNotContain(".WithRateLimit");
        snippet.ShouldContain("ChannelCapacity = 7");
        snippet.ShouldContain("pipeline.ExecuteStreamAsync(");
        vm.IsExecuteStream.ShouldBeTrue();
        vm.IsExecuteAsync.ShouldBeFalse();
        vm.ResilienceSummary.ShouldBe("0 retries · CB 0 · 0/s");
        vm.BufferText.ShouldBe("Buffer 0 / 7");
        vm.Stages.ShouldAllBe(static s => s.BufferCapacityAfter == 7);
        raised.ShouldContain(nameof(PipelineViewModel.ResilienceSummary));
        raised.ShouldContain(nameof(PipelineViewModel.CodeSnippet));
    });

    [Fact]
    public Task ToggleResilience_FlipsExpansion() => Ui.Run(static () =>
    {
        var vm = new PipelineViewModel();

        vm.ToggleResilienceCommand.Execute(null);
        vm.IsResilienceExpanded.ShouldBeTrue();

        vm.ToggleResilienceCommand.Execute(null);
        vm.IsResilienceExpanded.ShouldBeFalse();
    });

    [
        Theory,
        InlineData("StreamingPipeline", "ExecuteStreamAsync", "1 retries · CB 5 · 50/s", 64, 4),
        InlineData("BatchIngest", "ExecuteAsync", "0 retries · CB 10 · 200/s", 256, 3)
    ]
    public Task SelectedPipeline_AppliesPresetAndResetRestoresDefault(
        string name,
        string mode,
        string resilience,
        int capacity,
        int stages
    ) => Ui.Run(() =>
    {
        var vm = new PipelineViewModel
        {
            SelectedPipeline = name
        };

        vm.ExecutionMode.ShouldBe(mode);
        vm.ResilienceSummary.ShouldBe(resilience);
        vm.BufferCapacity.ShouldBe(capacity);
        vm.Stages.Count.ShouldBe(stages);
        vm.StageFlowCaption.ShouldBe($"{name} · 240 items");

        vm.ResetCommand.Execute(null);

        vm.SelectedPipeline.ShouldBe("ResilientPipeline");
        vm.BufferCapacity.ShouldBe(100);
        vm.ResilienceSummary.ShouldBe("2 retries · CB 5 · 100/s");
        vm.Stages.Count.ShouldBe(4);
    });

    [Fact]
    public Task StageEdits_WhileRunning_AreIgnored() => Ui.Run(static () =>
    {
        var vm = new PipelineViewModel();
        vm.PrimaryActionCommand.Execute(null);

        vm.AddStageCommand.Execute("Tap");
        vm.SelectedPipeline = "BatchIngest";

        vm.Stages.Count.ShouldBe(4);
        vm.BufferCapacity.ShouldBe(100);
        vm.ResetCommand.Execute(null);
    });

    [Fact]
    public Task ErrorStagesText_NamesOneStageOrNumbersSeveral() => Ui.Run(static () =>
    {
        var vm = new PipelineViewModel();

        vm.ErrorRows.Add(new PipelineErrorRow("SaveBatch", "#1", "IOException", "x", "00:00:00.000"));
        vm.ErrorStagesText.ShouldBe("SaveBatch");

        vm.ErrorRows.Add(new PipelineErrorRow("FetchUrls", "#2", "IOException", "x", "00:00:00.000"));
        vm.ErrorStagesText.ShouldBe("Stage 1, 4");
    });

    [
        Theory,
        InlineData("ExecuteAsync"),
        InlineData("ExecuteStreamAsync")
    ]
    public Task Run_WithoutRetries_ListsStageErrorsAndDrains(string mode) => Ui.Run(async () =>
    {
        var vm = new PipelineViewModel
        {
            PipelineRetries = 0,
            CircuitBreakerThreshold = 0,
            RateLimitPerSecond = 0,
            ExecutionMode = mode
        };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.Errors.ShouldBeGreaterThan(0);
        vm.ErrorRows.Count.ShouldBe(vm.Errors);
        vm.ErrorRows.ShouldAllBe(static r => r.Exception == "IOException" && r.Detail == "transient feed error" && r.Item.StartsWith('#'));
        vm.ErrorRows.Count(static r => r.Stage == "FetchUrls").ShouldBe(DemoSpec.PipelineItems / DemoSpec.PipelineFailEvery);
        vm.Stages.ShouldAllBe(static s => s.IsDrained && !s.IsActive);
        vm.Stages[0].InCount.ShouldBe(DemoSpec.PipelineItems);
        vm.Stages[0].OutCount.ShouldBe(DemoSpec.PipelineItems - (DemoSpec.PipelineItems / DemoSpec.PipelineFailEvery));
        vm.StageMetrics[0].In.ShouldBe("240");
        vm.StageMetrics[2].Util.ShouldBe("size 5");
        vm.ElapsedText.ShouldNotBeNullOrWhiteSpace();
        vm.Completed.ShouldBeGreaterThan(0);

        vm.ResetCommand.Execute(null);

        vm.Errors.ShouldBe(0);
        vm.Completed.ShouldBe(0);
        vm.ErrorRows.ShouldBeEmpty();
        vm.Stages.ShouldAllBe(static s => s.InCount == 0 && !s.IsDrained);
    });

    [Fact]
    public Task Run_BatchedPipeline_CountsItemsNotBatches() => Ui.Run(static async () =>
    {
        var vm = new PipelineViewModel { RateLimitPerSecond = 0 };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.Errors.ShouldBe(0);
        vm.Completed.ShouldBe(DemoSpec.PipelineItems);
        vm.BatchesText.ShouldBe("48");
    });

    [
        Theory,
        InlineData("Batch"),
        InlineData("BatchSelectParallel")
    ]
    public Task AddStage_BatchTypes_ShowTheBatchSize(string type) => Ui.Run(() =>
    {
        var vm = new PipelineViewModel();

        vm.AddStageCommand.Execute(type);

        vm.Stages[^1].Extra.ShouldBe("size 5");
    });
}
