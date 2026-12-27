using Rivulet.Core;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;
using Rivulet.Lab.Tests.Infrastructure;

namespace Rivulet.Lab.Tests.Services;

public sealed class DemoExecutorCoreTests
{
    // The workload is fixed: 120 items, every 6th fails transiently once, items 41 and 82 always fail.
    private static readonly CoreRunOptions Fast = CoreRunOptions.Default with
    {
        MaxDegreeOfParallelism = 16,
        BaseDelayMs = 1,
        ErrorMode = ErrorMode.BestEffort,
        RateLimitEnabled = false,
        CircuitBreakerEnabled = false,
        IsFallbackEnabled = false
    };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<DemoRunMonitor> Run(CoreRunOptions options)
    {
        var monitor = new DemoRunMonitor();
        await DemoExecutor.RunCoreAsync(Token, options, monitor);
        return monitor;
    }

    // Monitor counters are also merged from library snapshots, so exact counts are read from the recorded completions.
    private static int Succeeded(DemoRunMonitor monitor) => monitor.Completions.Count(static c => !c.Failed);

    [
        Theory,
        InlineData("SelectParallelAsync", false),
        InlineData("SelectParallelAsync", true),
        InlineData("SelectParallelStreamAsync", false),
        InlineData("SelectParallelStreamAsync", true),
        InlineData("ForEachParallelAsync", false)
    ]
    public async Task RunCore_ItemOperator_RetriesTransientAndReportsPermanentFailures(string op, bool ordered)
    {
        var monitor = await Run(Fast with { Operator = op, OrderedOutput = ordered });

        Succeeded(monitor).ShouldBe(118);
        monitor.Completions.Count(static c => c.Attempts == 2).ShouldBe(20);
        monitor.Errors.Select(static e => e.ItemIndex).Order().ShouldBe([40, 81]);
        monitor.Errors.ShouldAllBe(static e => e.ExceptionType == nameof(InvalidOperationException) && !e.IsTransient);
        monitor.ActiveItems.ShouldBeEmpty();
        monitor.MaxActive.ShouldBeInRange(1, 16);
        monitor.TokenBucketTokens.ShouldBeNull();
    }

    [
        Theory,
        InlineData("BatchParallelAsync"),
        InlineData("BatchParallelStreamAsync")
    ]
    public async Task RunCore_BatchOperator_FailsOnlyBatchesWithPermanentItems(string op)
    {
        // Workers also set the batch size, capped at 10: 12 batches.
        var monitor = await Run(Fast with { Operator = op });

        Succeeded(monitor).ShouldBe(10);
        monitor.Errors.Select(static e => e.ItemIndex).Order().ShouldBe([4, 8]);
    }

    [
        Theory,
        InlineData("SelectParallelAsync"),
        InlineData("ForEachParallelAsync"),
        InlineData("BatchParallelAsync")
    ]
    public async Task RunCore_FallbackEnabled_ReplacesPermanentFailures(string op)
    {
        var monitor = await Run(Fast with { Operator = op, IsFallbackEnabled = true, ErrorMode = ErrorMode.CollectAndContinue });

        monitor.Fallbacks.ShouldBe(2);
        monitor.Errors.Count.ShouldBe(2);
        monitor.Errors.ShouldAllBe(static e => e.IsFallback);
    }

    [Fact]
    public async Task RunCore_CollectAndContinue_ThrowsAggregateOfPermanentFailures()
    {
        var error = await Should.ThrowAsync<AggregateException>(static () => Run(Fast with { ErrorMode = ErrorMode.CollectAndContinue }));

        error.InnerExceptions.Count.ShouldBe(2);
        error.InnerExceptions.ShouldAllBe(static e => e is InvalidOperationException);
    }

    [Fact]
    public async Task RunCore_FailFast_StopsAtFirstPermanentFailure()
    {
        var monitor = new DemoRunMonitor();

        await Should.ThrowAsync<InvalidOperationException>(() =>
            DemoExecutor.RunCoreAsync(Token, Fast with { ErrorMode = ErrorMode.FailFast, MaxDegreeOfParallelism = 2 }, monitor));

        Succeeded(monitor).ShouldBeLessThan(118);
    }

    [Fact]
    public async Task RunCore_ValuesBelowLimits_AreClamped()
    {
        var monitor = await Run(Fast with
        {
            MaxDegreeOfParallelism = 0,
            MaxRetries = -1,
            BaseDelayMs = 0,
            ChannelCapacity = 0
        });

        monitor.MaxActive.ShouldBe(1);
        monitor.Retries.ShouldBe(0);
        monitor.Errors.Count.ShouldBe(22);
        Succeeded(monitor).ShouldBe(98);
    }

    [Fact]
    public async Task RunCore_CircuitBreaker_OpensAndRejectsItems()
    {
        var monitor = await Run(Fast with
        {
            CircuitBreakerEnabled = true,
            FailureThreshold = 1,
            OpenTimeoutSeconds = 3600
        });

        await Ui.WaitUntil(() => monitor.CircuitState == "Open");
        monitor.Errors.ShouldContain(static e => e.ExceptionType == "CircuitBreakerOpenException");
        Succeeded(monitor).ShouldBeLessThan(118);
    }

    [Fact]
    public async Task RunCore_RateLimitAndAdaptive_ExposeLiveBucketAndConcurrency()
    {
        // The rate limit keeps the run alive past the one-second adaptive sampling interval.
        var monitor = await Run(Fast with
        {
            MaxDegreeOfParallelism = 8,
            RateLimitEnabled = true,
            TokensPerSecond = 90,
            BurstCapacity = 1,
            AdaptiveEnabled = true
        });

        Succeeded(monitor).ShouldBe(118);
        monitor.TokenBucketTokens.ShouldNotBeNull().ShouldBeInRange(0, 1);
        monitor.AdaptiveConcurrency.ShouldNotBeNull().ShouldBeInRange(1, 8);
    }

    [Fact]
    public async Task RunCore_CanceledMidRun_Throws()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var monitor = new DemoRunMonitor();
        var run = DemoExecutor.RunCoreAsync(cts.Token,
            Fast with { MaxDegreeOfParallelism = 1, ErrorMode = ErrorMode.FailFast, IsFallbackEnabled = true },
            monitor);

        await Ui.WaitUntil(() => monitor.Started > 0);
        await cts.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => run);
        Succeeded(monitor).ShouldBeLessThan(118);
    }

    [Fact]
    public async Task RunAsync_CanceledPipeline_CompletesNoItems()
    {
        var monitor = new DemoRunMonitor();

        await DemoExecutor.RunAsync("Pipeline", new CancellationToken(true), monitor: monitor);

        monitor.Stages.Sum(static s => s.Completed).ShouldBe(0);
    }

    [Fact]
    public async Task RunAsync_WorkloadThrows_MarksMonitorFailed()
    {
        var monitor = new DemoRunMonitor();

        await DemoExecutor.RunAsync("Core", Token, Fast with { ErrorMode = ErrorMode.CollectAndContinue }, monitor);

        monitor.IsFailed.ShouldBeTrue();
        monitor.Failure.ShouldBeOfType<AggregateException>();
    }
}
