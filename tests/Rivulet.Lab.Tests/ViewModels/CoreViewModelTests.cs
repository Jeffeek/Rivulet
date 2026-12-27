using Rivulet.Core;
using Rivulet.Core.Resilience;
using Rivulet.Lab.Models;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Tests.ViewModels;

public sealed class CoreViewModelTests
{
    private const int PermanentFailures = DemoSpec.CoreItems / DemoSpec.CoreFailEveryPermanent;

    [Fact]
    public Task NewScreen_ShowsEmptyRunState() => Ui.Run(static () =>
    {
        var vm = new CoreViewModel();

        vm.ProgressText.ShouldBe("0 / 120 · 0.0%");
        vm.EtaElapsedText.ShouldBe("ETA --:-- · 00:00.0");
        vm.ActiveText.ShouldBe("0 / 8");
        vm.ActiveDetail.ShouldBe("0 active · 0 backoff");
        vm.ThroughputText.ShouldBe("0.0 items/s");
        vm.P95Text.ShouldBe("p95 0 ms");
        vm.ErrorPercentText.ShouldBe("0.0% fail");
        vm.ErrorRateMetricText.ShouldBe("0.0%");
        vm.RetriesText.ShouldBe("0 retries");
        vm.QueueText.ShouldBe("0 / 1024");
        vm.QueueMoreText.ShouldBe("+0 queued");
        vm.ProducerRemaining.ShouldBe("120 remaining");
        vm.ErrorTabHeader.ShouldBe("Errors 0");
        vm.CircuitText.ShouldBe("Closed");
        vm.IsCircuitClosed.ShouldBeTrue();
        vm.IsCircuitOpen.ShouldBeFalse();
        vm.IsCircuitHalfOpen.ShouldBeFalse();
        vm.WorkersList.Count.ShouldBe(8);
        vm.WorkersList.ShouldAllBe(static w => w.IsIdle && !w.HasItem && !w.IsRunning && !w.IsWarn);
        vm.Operators.Count.ShouldBe(5);
        vm.Scenarios.ShouldContain(vm.SelectedScenario);
        vm.BackoffStrategies.ShouldBe(Enum.GetValues<BackoffStrategy>());
        vm.ErrorModeOptions.ShouldBe(Enum.GetValues<ErrorMode>());
        vm.FaultDescription.ShouldBe("Injects transient 503s on every 6th item (16.7%) and non-transient faults on every 41st item (2.4%).");
    });

    [Theory, InlineData("run", true, false, false, false), InlineData("warn", false, true, false, false),
     InlineData("fail", false, true, false, true), InlineData("idle", false, false, true, false)]
    public void Worker_KindDrivesFlags(
        string kind,
        bool running,
        bool warn,
        bool idle,
        bool fail
    )
    {
        var worker = new CoreWorker("W1", "#1", "x", kind);

        worker.IsRunning.ShouldBe(running);
        worker.IsWarn.ShouldBe(warn);
        worker.IsWarnState.ShouldBe(kind == "warn");
        worker.IsIdle.ShouldBe(idle);
        worker.IsFail.ShouldBe(fail);
        worker.HasItem.ShouldBeTrue();
    }

    [Theory, InlineData(1, 1, 1), InlineData(12, 12, 12), InlineData(20, 13, 12)]
    public Task Workers_WhenStopped_RebuildsLanes(int workers, int lanes, int numbered) => Ui.Run(() =>
    {
        var vm = new CoreViewModel { Workers = workers };

        vm.WorkersList.Count.ShouldBe(lanes);
        vm.WorkersList[numbered - 1].Name.ShouldBe($"W{numbered}");
        if (lanes > numbered) vm.WorkersList[^1].Name.ShouldBe($"+{workers - numbered}");
        vm.WorkersLabel.ShouldBe($"MaxDegreeOfParallelism = {workers}");
    });

    [Fact]
    public Task Summaries_FollowToggles() => Ui.Run(static () =>
    {
        var vm = new CoreViewModel();
        vm.RateLimitSummary.ShouldBe("100/s · 200");
        vm.TokenBucketText.ShouldBe("0 / 200");
        vm.TokenBucketMax.ShouldBe(200);
        vm.CircuitSummary.ShouldBe("5 err · 30 s");
        vm.AdvancedSummary.ShouldBe("Cap 1024");
        vm.OrderedText.ShouldBe("false");
        vm.BaseDelayText.ShouldBe("200 ms");
        vm.AdaptiveHint.ShouldBe("1–8 · 100 ms · ≥ 95%");

        vm.IsRateLimitOn = false;
        vm.IsCircuitOn = false;
        vm.IsOrderedOutput = true;
        vm.RateBurst = 0;

        vm.RateLimitSummary.ShouldBe("Off");
        vm.TokenBucketText.ShouldBe("Off");
        vm.TokenBucketMax.ShouldBe(1);
        vm.CircuitSummary.ShouldBe("Off");
        vm.CircuitText.ShouldBe("Off");
        vm.IsCircuitClosed.ShouldBeFalse();
        vm.OrderedText.ShouldBe("true");
    });

    [Fact]
    public Task CodeSnippet_ReflectsOptions() => Ui.Run(static () =>
    {
        var vm = new CoreViewModel();
        var snippet = vm.CodeSnippet;
        snippet.ShouldContain("MaxDegreeOfParallelism = 8,");
        snippet.ShouldContain("ErrorMode = ErrorMode.CollectAndContinue,");
        snippet.ShouldContain("MaxRetries = 3, BaseDelay = TimeSpan.FromMilliseconds(200),");
        snippet.ShouldContain("RateLimit = new RateLimitOptions { TokensPerSecond = 100, BurstCapacity = 200 },");
        snippet.ShouldContain("FailureThreshold = 5, OpenTimeout = TimeSpan.FromSeconds(30)");
        snippet.ShouldContain("AdaptiveConcurrency = null,");
        snippet.ShouldContain("OnFallback = static (index, ex) => 0,");
        snippet.ShouldContain("OnRetryAsync = OnRetry");

        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        vm.IsRateLimitOn = false;
        vm.IsCircuitOn = false;
        vm.IsAdaptiveOn = true;
        vm.IsFallbackEnabled = false;
        vm.IsHooksEnabled = false;
        vm.Workers = 1;
        vm.SelectedBackoff = BackoffStrategy.Linear;
        vm.PerItemTimeoutMs = 250;
        vm.ChannelCapacity = 16;
        vm.MaxRetries = 1;
        vm.BaseDelayMs = 5;

        raised.ShouldContain(nameof(CoreViewModel.CodeSnippet));
        snippet = vm.CodeSnippet;
        snippet.ShouldContain("RateLimit = null,");
        snippet.ShouldContain("CircuitBreaker = null,");
        snippet.ShouldContain("MinConcurrency = 1, MaxConcurrency = 2 }");
        snippet.ShouldContain("OnFallback = null,");
        snippet.ShouldContain("// lifecycle hooks disabled");
        snippet.ShouldContain("BackoffStrategy = BackoffStrategy.Linear,");
        snippet.ShouldContain("PerItemTimeout = TimeSpan.FromMilliseconds(250),");
        snippet.ShouldContain("ChannelCapacity = 16, OrderedOutput = false,");
        snippet.ShouldContain("MaxRetries = 1, BaseDelay = TimeSpan.FromMilliseconds(5),");
    });

    [Theory, InlineData("SelectParallelAsync", 8, "await items.SelectParallelAsync(ProcessAsync"),
     InlineData("ForEachParallelAsync", 8, "await items.ForEachParallelAsync(ProcessAsync"),
     InlineData("SelectParallelStreamAsync", 8, "await foreach (var r in items.SelectParallelStreamAsync("),
     InlineData("BatchParallelAsync", 1, "await items.BatchParallelAsync(batchSize: 2,"),
     InlineData("BatchParallelStreamAsync", 64, "await foreach (var r in items.BatchParallelStreamAsync(10,")]
    public Task CodeSnippet_UsesSelectedOperator(string op, int workers, string call) => Ui.Run(() =>
    {
        var vm = new CoreViewModel { Workers = workers, SelectedOperator = op };

        vm.CodeSnippet.ShouldContain(call);
    });

    [Theory, InlineData(ErrorMode.FailFast), InlineData(ErrorMode.CollectAndContinue), InlineData(ErrorMode.BestEffort)]
    public Task SetErrorMode_SelectsExactlyOneFlag(ErrorMode mode) => Ui.Run(() =>
    {
        var vm = new CoreViewModel();

        vm.SetErrorModeCommand.Execute(mode);

        vm.SelectedErrorMode.ShouldBe(mode);
        vm.IsFailFast.ShouldBe(mode == ErrorMode.FailFast);
        vm.IsCollect.ShouldBe(mode == ErrorMode.CollectAndContinue);
        vm.IsBestEffort.ShouldBe(mode == ErrorMode.BestEffort);
    });

    [Theory, InlineData("rate", true, false, false), InlineData("circuit", false, true, false), InlineData("advanced", false, false, true),
     InlineData("unknown", false, false, false)]
    public Task ToggleSection_FlipsOnlyThatSection(
        string section,
        bool rate,
        bool circuit,
        bool advanced
    ) => Ui.Run(() =>
    {
        var vm = new CoreViewModel();

        vm.ToggleSectionCommand.Execute(section);

        (vm.RateLimitExpanded, vm.CircuitExpanded, vm.AdvancedExpanded).ShouldBe((rate, circuit, advanced));
        vm.ToggleSectionCommand.Execute(section);
        (vm.RateLimitExpanded, vm.CircuitExpanded, vm.AdvancedExpanded).ShouldBe((false, false, false));
    });

    [Theory, InlineData("Basic parallel map",
         0,
         ErrorMode.FailFast,
         false,
         false,
         false,
         false,
         1024), InlineData("Rate limit (token bucket)",
         3,
         ErrorMode.CollectAndContinue,
         true,
         true,
         false,
         false,
         1024), InlineData("Circuit breaker",
         3,
         ErrorMode.CollectAndContinue,
         true,
         true,
         false,
         false,
         1024), InlineData("Adaptive concurrency (AIMD)",
         3,
         ErrorMode.CollectAndContinue,
         true,
         true,
         true,
         false,
         1024), InlineData("Streaming backpressure",
         3,
         ErrorMode.CollectAndContinue,
         true,
         true,
         false,
         false,
         16), InlineData("Ordered output",
         3,
         ErrorMode.CollectAndContinue,
         true,
         true,
         false,
         true,
         1024), InlineData("Error modes & fallback",
         3,
         ErrorMode.BestEffort,
         true,
         true,
         false,
         false,
         1024)]
    public Task Scenario_AppliesPreset(
        string scenario,
        int retries,
        ErrorMode mode,
        bool rateLimit,
        bool circuit,
        bool adaptive,
        bool ordered,
        int capacity
    ) => Ui.Run(() =>
    {
        var vm = new CoreViewModel
        {
            Workers = 3,
            SelectedScenario = scenario
        };

        vm.Workers.ShouldBe(8);
        vm.MaxRetries.ShouldBe(retries);
        vm.SelectedErrorMode.ShouldBe(mode);
        vm.IsRateLimitOn.ShouldBe(rateLimit);
        vm.IsCircuitOn.ShouldBe(circuit);
        vm.IsAdaptiveOn.ShouldBe(adaptive);
        vm.IsOrderedOutput.ShouldBe(ordered);
        vm.ChannelCapacity.ShouldBe(capacity);
    });

    [Fact]
    public Task Scenario_RetryStorm_RestoresDefaults() => Ui.Run(static () =>
    {
        var vm = new CoreViewModel { SelectedScenario = "Basic parallel map", BaseDelayMs = 5, ChannelCapacity = 2 };

        vm.SelectedScenario = "Retry storm";

        vm.MaxRetries.ShouldBe(3);
        vm.BaseDelayMs.ShouldBe(200);
        vm.ChannelCapacity.ShouldBe(1024);
        vm.SelectedBackoff.ShouldBe(BackoffStrategy.ExponentialJitter);
        vm.SelectedErrorMode.ShouldBe(ErrorMode.CollectAndContinue);
        vm.IsRateLimitOn.ShouldBeTrue();
        vm.IsCircuitOn.ShouldBeTrue();
    });

    [Fact]
    public Task Scenario_WhileRunning_LeavesOptionsAlone() => Ui.Run(static () =>
    {
        var vm = FastViewModel();
        vm.PrimaryActionCommand.Execute(null);

        vm.SelectedScenario = "Basic parallel map";

        vm.MaxRetries.ShouldBe(1);
        vm.Workers.ShouldBe(32);
        vm.ResetCommand.Execute(null);
    });

    [Theory, InlineData("SelectParallelAsync", false), InlineData("SelectParallelStreamAsync", false), InlineData("ForEachParallelAsync", false),
     InlineData("SelectParallelAsync", true)]
    public Task Run_ProcessesAllItemsAndReportsPermanentFailures(string op, bool fallback) => Ui.Run(async () =>
    {
        var vm = FastViewModel();
        vm.SelectedOperator = op;
        vm.IsFallbackEnabled = fallback;

        await RunToEnd(vm);

        vm.Completed.ShouldBe(DemoSpec.CoreItems);
        vm.ProgressText.ShouldBe("120 / 120 · 100.0%");
        vm.Errors.ShouldBe(PermanentFailures);
        vm.ErrorTabHeader.ShouldBe($"Errors {PermanentFailures}");
        vm.ErrorPercentText.ShouldBe("1.7% fail");
        vm.Retries.ShouldBeGreaterThan(0);
        vm.ActiveWorkers.ShouldBe(0);
        vm.QueueDepth.ShouldBe(0);
        vm.QueuedTokens.ShouldBeEmpty();
        vm.ResultTokens.Count.ShouldBe(3);
        vm.ProducerRemaining.ShouldBe("0 remaining");
        vm.ClockText.ShouldNotBe("—");
        vm.ElapsedText.ShouldNotBeNullOrWhiteSpace();
        vm.ErrorRows.Select(static r => r.Item).Distinct().ShouldBe(["#41", "#82"], true);
        var row = vm.ErrorRows[0];
        row.Exception.ShouldContain("permanent schema mismatch");
        row.Target.ShouldBe($"{op} · {row.Item}");
        row.Outcome.ShouldBe(fallback ? "OnFallback returned" : "Terminal failure");
        row.OutcomeCyan.ShouldBe(fallback);
        row.OutcomeWarn.ShouldBe(!fallback);
        row.OutcomeNeutral.ShouldBeFalse();
        row.Attempt.ShouldEndWith("/ 2");
        vm.EventRows.Count.ShouldBeInRange(1, 50);
        vm.WorkersList.ShouldAllBe(static w => !w.IsRunning);
    });

    [Theory, InlineData("BatchParallelAsync"), InlineData("BatchParallelStreamAsync")]
    public Task Run_BatchOperator_FinishesAndGoesIdle(string op) => Ui.Run(async () =>
    {
        var vm = FastViewModel();
        vm.SelectedOperator = op;
        vm.IsHooksEnabled = false;

        await RunToEnd(vm);

        vm.StateText.ShouldBe("Idle");
        vm.EventRows.ShouldBeEmpty();
        vm.ActiveWorkers.ShouldBe(0);
    });

    [Fact]
    public Task Run_WithSlowRetries_ShowsBackoffLanesAndLiveTokens() => Ui.Run(static async () =>
    {
        var vm = FastViewModel();
        vm.Workers = 14;
        vm.BaseDelayMs = 400;
        vm.SelectedBackoff = BackoffStrategy.Exponential;
        vm.IsRateLimitOn = true;
        vm.RateTokensPerSecond = 10_000;
        vm.RateBurst = 500;

        vm.PrimaryActionCommand.Execute(null);
        vm.TokenBucket.ShouldBe(500);
        await Ui.WaitUntil(() => vm.WorkersList.Any(static w => w.IsWarnState));

        var lane = vm.WorkersList.First(static w => w.IsWarnState);
        lane.State.ShouldBe("Retry 2/2 · 400 ms");
        lane.Item.ShouldStartWith("#");
        vm.WorkersList.Count.ShouldBe(13);
        vm.WorkersList[^1].Name.ShouldBe("+2 more");
        vm.ActiveDetail.ShouldNotEndWith("· 0 backoff");

        await Ui.WaitUntil(() => !vm.IsRunning);
        vm.TokenBucket.ShouldBeInRange(0, 500);
    });

    [Fact]
    public Task Reset_AfterRun_ClearsResults() => Ui.Run(static async () =>
    {
        var vm = FastViewModel();
        await RunToEnd(vm);
        vm.SelectedTab = 2;

        vm.ResetCommand.Execute(null);

        vm.Completed.ShouldBe(0);
        vm.Errors.ShouldBe(0);
        vm.Retries.ShouldBe(0);
        vm.SelectedTab.ShouldBe(0);
        vm.ErrorRows.ShouldBeEmpty();
        vm.EventRows.ShouldBeEmpty();
        vm.ResultTokens.ShouldBeEmpty();
        vm.ThroughputHistory.ShouldBeEmpty();
        vm.ProducerRemaining.ShouldBe("120 remaining");
        vm.ElapsedText.ShouldBe("00:00.0");
    });

    private static CoreViewModel FastViewModel() => new()
    {
        Workers = 32,
        MaxRetries = 1,
        BaseDelayMs = 1,
        IsRateLimitOn = false,
        IsCircuitOn = false,
        IsFallbackEnabled = false
    };

    private static Task RunToEnd(DemoViewModelBase vm) => DemoViewModelBaseTests.RunToCompletion(vm);

    [Fact]
    public Task LeaveAndReturn_MidRun_RestartsCleanly() => Ui.Run(static async () =>
    {
        var vm = FastViewModel();
        vm.Workers = 4;
        vm.PrimaryActionCommand.Execute(null);
        await Ui.WaitUntil(() => vm.Completed > 0);
        vm.IsRunning.ShouldBeTrue();

        vm.Deactivate();
        vm.Activate();
        await Ui.WaitUntil(() => !vm.IsRunning);

        vm.Completed.ShouldBe(DemoSpec.CoreItems);
        vm.Errors.ShouldBe(PermanentFailures);
        vm.ErrorRows.Count.ShouldBe(PermanentFailures);
    });
}
