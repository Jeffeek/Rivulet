using Rivulet.Core;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;
using Rivulet.Lab.Tests.Infrastructure;

namespace Rivulet.Lab.Tests.Services;

public sealed class DemoExecutorRunAsyncTests
{
    // Evidence only the demo behind the key can leave on the monitor.
    private static bool HasRun(string key, DemoRunMonitor monitor) => key switch
    {
        "Core" => monitor.TokenBucketTokens is not null,
        "Pipeline" => monitor.Stages.Any(static s => s.Name == "FetchUrls"),
        "Csv" => monitor.CsvPreview.Count > 0,
        "Http" => monitor.HttpAttempts.Count > 0,
        "IO" => monitor.Files.Any(static f => f.Path.Contains("event-", StringComparison.Ordinal)),
        "Sql" => monitor.RowsMaterialized == 80,
        "Polly" => monitor.PollyAttempts.Count > 0,
        "Diagnostics" => monitor.Errors.Any(static e => e.Message == "injected fault"),
        "OpenTelemetry" => monitor.OtelSpans.Any(static s => s.Name == "Rivulet.FetchUrls.Item"),
        "Hosting" => monitor.HostingProcessed > 0,
        "Testing" => monitor.TestingPlannedWrites == 20,
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, null)
    };

    private static async Task<DemoRunMonitor> RunThenCancel(string key, Func<DemoRunMonitor, bool> ready, CoreRunOptions? coreOptions = null)
    {
        var monitor = new DemoRunMonitor();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var run = DemoExecutor.RunAsync(key, cts.Token, coreOptions, monitor);
        await Ui.WaitUntil(() => ready(monitor) || run.IsCompleted);
        await cts.CancelAsync();
        await run;
        return monitor;
    }

    [
        Theory,
        InlineData("Core"),
        InlineData("Pipeline"),
        InlineData("Csv"),
        InlineData("Http"),
        InlineData("IO"),
        InlineData("Sql"),
        InlineData("Polly"),
        InlineData("Diagnostics"),
        InlineData("OpenTelemetry"),
        InlineData("Hosting"),
        InlineData("Testing")
    ]
    public async Task RunAsync_KnownKey_RunsThatDemo(string key)
    {
        var monitor = await RunThenCancel(key, m => HasRun(key, m));

        HasRun(key, monitor).ShouldBeTrue();
    }

    [
        Theory,
        InlineData("Nope"),
        InlineData("sql"),
        InlineData("")
    ]
    public async Task RunAsync_UnknownKey_DoesNothing(string key)
    {
        var monitor = new DemoRunMonitor();

        await DemoExecutor.RunAsync(key, TestContext.Current.CancellationToken, monitor: monitor);

        monitor.Events.ShouldBeEmpty();
        monitor.RowsMaterialized.ShouldBe(0);
        monitor.IsFailed.ShouldBeFalse();
    }

    [Fact]
    public Task RunAsync_WithoutMonitor_Completes() =>
        Should.NotThrowAsync(static () => DemoExecutor.RunAsync("Sql", TestContext.Current.CancellationToken));

    [
        Theory,
        InlineData("Core"),
        InlineData("Csv"),
        InlineData("Http"),
        InlineData("IO"),
        InlineData("Sql"),
        InlineData("Polly"),
        InlineData("Diagnostics"),
        InlineData("OpenTelemetry"),
        InlineData("Hosting"),
        InlineData("Testing")
    ]
    public async Task RunAsync_AlreadyCanceled_IsNotReportedAsFailure(string key)
    {
        var monitor = new DemoRunMonitor();

        await DemoExecutor.RunAsync(key, new CancellationToken(true), monitor: monitor);

        monitor.IsFailed.ShouldBeFalse();
        monitor.Completed.ShouldBe(0);
    }

    // Csv is left out: its malformed sample row is a genuine failure that can win the race against the cancellation.
    [
        Theory,
        InlineData("Core"),
        InlineData("Pipeline"),
        InlineData("Http"),
        InlineData("IO"),
        InlineData("Sql"),
        InlineData("Polly"),
        InlineData("Diagnostics"),
        InlineData("OpenTelemetry"),
        InlineData("Hosting"),
        InlineData("Testing")
    ]
    public async Task RunAsync_CanceledMidRun_IsNotReportedAsFailure(string key)
    {
        var monitor = await RunThenCancel(key,
            static m => m.Started > 0 || m.Stages.Any(static s => s.Started > 0) || m.HostingProcessed > 0 || m.TestingItems > 0);

        monitor.IsFailed.ShouldBeFalse();
    }

    [Fact]
    public async Task RunAsync_CoreCanceledMidRun_StopsEarly()
    {
        var slow = CoreRunOptions.Default with { TokensPerSecond = 1, BurstCapacity = 1 };

        var monitor = await RunThenCancel("Core", static m => m.Started > 0, slow);

        monitor.Completed.ShouldBeLessThan(DemoSpec.CoreItems);
    }

    [Fact]
    public async Task RunAsync_DemoThrows_MarksMonitorFailed()
    {
        var monitor = new DemoRunMonitor();
        var failFast = CoreRunOptions.Default with
        {
            ErrorMode = ErrorMode.FailFast,
            IsFallbackEnabled = false,
            CircuitBreakerEnabled = false,
            RateLimitEnabled = false,
            BaseDelayMs = 1
        };

        await DemoExecutor.RunAsync("Core", TestContext.Current.CancellationToken, failFast, monitor);

        monitor.IsFailed.ShouldBeTrue();
        monitor.Failure.ShouldNotBeNull().Message.ShouldBe("permanent schema mismatch");
    }
}
