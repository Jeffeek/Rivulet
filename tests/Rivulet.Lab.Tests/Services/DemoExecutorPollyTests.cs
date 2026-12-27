using System.Globalization;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;
using Rivulet.Lab.Tests.Infrastructure;

namespace Rivulet.Lab.Tests.Services;

public sealed class DemoExecutorPollyTests
{
    // Concurrency 1 makes the injected fault pattern, and therefore every count, deterministic.
    private static readonly PollyRunOptions Sequential = PollyRunOptions.Default with { Concurrency = 1 };

    private static async Task<DemoRunMonitor> Run(PollyRunOptions options)
    {
        var monitor = new DemoRunMonitor();
        await DemoExecutor.RunPollyAsync(TestContext.Current.CancellationToken, options, monitor);
        return monitor;
    }

    private static string Tripled(int item) => (item * 3).ToString(CultureInfo.InvariantCulture);

    private static void ShouldHaveTripledResults(DemoRunMonitor monitor, IEnumerable<int> items)
    {
        var results = monitor.PollyAttempts.Where(static a => a.Outcome == "Result").ToList();
        foreach (var item in items)
            results.ShouldContain(a => a.Item == item && a.Detail == Tripled(item));
    }

    [Fact]
    public async Task Hedging_DelayLongerThanWork_MakesOneAttemptPerItem()
    {
        var monitor = await Run(PollyRunOptions.Default with { HedgingDelayMs = 100_000 });

        monitor.PollyAttempts.Count.ShouldBe(DemoSpec.PollyItems);
        monitor.PollyAttempts.ShouldAllBe(static a => a.Attempt == 1);
        monitor.Completed.ShouldBe(DemoSpec.PollyItems);
        ShouldHaveTripledResults(monitor, Enumerable.Range(1, DemoSpec.PollyItems));
    }

    [Fact]
    public async Task Hedging_ZeroDelay_RacesExtraAttemptsWithoutErrors()
    {
        var monitor = await Run(PollyRunOptions.Default with { HedgingDelayMs = -5 });
        await Ui.WaitUntil(() => monitor.PollyActiveAttempts == 0);

        monitor.PollyAttempts.Count.ShouldBeGreaterThan(DemoSpec.PollyItems);
        monitor.PollyAttempts.ShouldAllBe(static a => a.Outcome == "Result" || a.Outcome == "Canceled");
        monitor.ErrorCount.ShouldBe(0);
        ShouldHaveTripledResults(monitor, Enumerable.Range(1, DemoSpec.PollyItems));
    }

    [
        Theory,
        InlineData(0),
        InlineData(100)
    ]
    public async Task Hedging_MaxAttemptsOutOfRange_IsClampedInsteadOfRejected(int maxAttempts)
    {
        var monitor = await Run(PollyRunOptions.Default with { MaxAttempts = maxAttempts });

        monitor.Completed.ShouldBe(DemoSpec.PollyItems);
        monitor.ErrorCount.ShouldBe(0);
    }

    [
        Theory,
        InlineData("HTTP 429", "429"),
        InlineData("HTTP 503", "503"),
        InlineData("TimeoutException", "408"),
        InlineData("Any transient error", "429")
    ]
    public async Task ResultRetry_EveryFourthResponse_IsRetriedUntilSuccess(string resultRetry, string code)
    {
        var monitor = await Run(Sequential with { IntegrationMode = "Result retry", ResultRetry = resultRetry });

        monitor.PollyAttempts.Count.ShouldBe(21);
        monitor.PollyAttempts.Count(a => a.Detail == code).ShouldBe(5);
        monitor.PollyAttempts.Count(static a => a.Detail == "200").ShouldBe(DemoSpec.PollyItems);
        monitor.Completed.ShouldBe(DemoSpec.PollyItems);
        monitor.ErrorCount.ShouldBe(0);
    }

    [
        Theory,
        InlineData("HTTP 429", "HttpRequestException: transient HTTP 429"),
        InlineData("TimeoutException", "TimeoutException: policy timeout")
    ]
    public async Task ApplyPolicy_FaultingItems_AreRetriedByPolicy(string resultRetry, string detail)
    {
        var monitor = await Run(Sequential with { IntegrationMode = "Apply policy", ResultRetry = resultRetry });

        var failed = monitor.PollyAttempts.Where(static a => a.Outcome == "Exception").ToList();
        failed.Select(static a => a.Item).ShouldBe([5, 10, 15]);
        failed.ShouldAllBe(a => a.Detail == detail);
        monitor.PollyAttempts.Count.ShouldBe(DemoSpec.PollyItems + 3);
        monitor.ErrorCount.ShouldBe(0);
        ShouldHaveTripledResults(monitor, Enumerable.Range(1, DemoSpec.PollyItems));
    }

    [
        Theory,
        InlineData("ToPollyTimeoutPipeline"),
        InlineData("ToPollyCircuitBreakerPipeline")
    ]
    public async Task Convert_PipelineWithoutRetry_SurfacesTheFault(string method)
    {
        var monitor = new DemoRunMonitor();

        var exception = await Should.ThrowAsync<AggregateException>(() => DemoExecutor.RunPollyAsync(TestContext.Current.CancellationToken,
            Sequential with { IntegrationMode = "Convert to Polly", ConversionMethod = method },
            monitor));

        exception.InnerExceptions.ShouldHaveSingleItem().ShouldBeOfType<IOException>();
        monitor.Errors.ShouldHaveSingleItem().Message.ShouldBe("transient");
        monitor.Completed.ShouldBe(DemoSpec.PollyItems - 1);
        monitor.PollyAttempts.Count.ShouldBe(DemoSpec.PollyItems);
    }

    [
        Theory,
        InlineData("ToPollyRetryPipeline"),
        InlineData("ToPollyPipeline")
    ]
    public async Task Convert_RetryPipelines_RecoverTheInjectedFault(string method)
    {
        var monitor = await Run(Sequential with { IntegrationMode = "Convert to Polly", ConversionMethod = method });

        monitor.ErrorCount.ShouldBe(0);
        monitor.PollyAttempts.Where(static a => a.Outcome == "Exception").Select(static a => a.Item).ShouldBe([7, 14]);
        ShouldHaveTripledResults(monitor, Enumerable.Range(1, DemoSpec.PollyItems));
    }

    [Fact]
    public async Task Run_CanceledToken_ProcessesNothing()
    {
        var monitor = new DemoRunMonitor();

        var exception = await Record.ExceptionAsync(() => DemoExecutor.RunPollyAsync(new CancellationToken(true), PollyRunOptions.Default, monitor));

        exception?.ShouldBeAssignableTo<OperationCanceledException>();
        monitor.PollyAttempts.ShouldBeEmpty();
    }

    [
        Theory,
        InlineData(1),
        InlineData(3)
    ]
    public async Task Hedging_MaxAttempts_IncludesTheOriginalAttempt(int maxAttempts)
    {
        var monitor = await Run(PollyRunOptions.Default with { HedgingDelayMs = 0, MaxAttempts = maxAttempts });
        await Ui.WaitUntil(() => monitor.PollyActiveAttempts == 0);

        monitor.PollyAttempts.Max(static a => a.Attempt).ShouldBeInRange(Math.Min(2, maxAttempts), maxAttempts);
        monitor.Completed.ShouldBe(DemoSpec.PollyItems);
    }

    [
        Theory,
        InlineData("Result retry", 0),
        InlineData("Apply policy", 1)
    ]
    public async Task Run_ZeroRetries_MakesOneAttemptPerItem(string mode, int minimumErrors)
    {
        var monitor = new DemoRunMonitor();

        var error = await Record.ExceptionAsync(() => DemoExecutor.RunPollyAsync(TestContext.Current.CancellationToken,
            Sequential with { IntegrationMode = mode, RetryCount = 0 },
            monitor));

        monitor.PollyAttempts.Count.ShouldBe(DemoSpec.PollyItems);
        monitor.ErrorCount.ShouldBeGreaterThanOrEqualTo(minimumErrors);
        (error is AggregateException).ShouldBe(minimumErrors > 0);
    }
}
