using Rivulet.Core;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;
using Rivulet.Lab.Tests.Infrastructure;

namespace Rivulet.Lab.Tests.Services;

public sealed class DemoExecutorHostingTests
{
    private const string BackgroundWorker = "ParallelBackgroundService<DataItem>";

    // The worker runs until stopped; waiting for a health status also waits for a periodic probe.
    private static async Task<DemoRunMonitor> RunUntilProbed(HostingRunOptions options)
    {
        var monitor = new DemoRunMonitor();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var run = DemoExecutor.RunHostingAsync(cts.Token, options, monitor);
        await Ui.WaitUntil(() => (monitor.HostingHealthStatus is not null && monitor.HostingProcessed > 0) || run.IsCompleted);
        run.IsCompleted.ShouldBeFalse();
        await cts.CancelAsync();
        await run;
        return monitor;
    }

    [
        Theory,
        InlineData(DemoSpec.DefaultHostingWorkerService, DemoSpec.DefaultHostingProfile, DemoSpec.DefaultHostingConfigurationSource, true),
        InlineData(BackgroundWorker, "unknown profile", "environment variables", false)
    ]
    public async Task Run_UntilCanceled_ProcessesReportsHealthAndDrains(
        string worker,
        string profile,
        string source,
        bool reload
    )
    {
        var monitor = await RunUntilProbed(new HostingRunOptions(profile, worker, source, reload));

        // The run only returns once the worker has drained.
        monitor.HostingActive.ShouldBe(0);
        monitor.HostingProduced.ShouldBeGreaterThanOrEqualTo(monitor.HostingProcessed);
        monitor.HostingErrors.ShouldBe(0);
        monitor.HostingHealthStatus.ShouldNotBeNull();
        monitor.HostingHealthDescription.ShouldNotBeNull().ShouldStartWith("rivulet: ");
    }

    [Fact]
    public async Task Run_AfterAnotherDemoFailed_ReportsHealthy()
    {
        await Enumerable.Range(0, DemoSpec.HostingUnhealthyFailureThreshold * 2).ForEachParallelAsync(
            static (_, _) => throw new InvalidOperationException("earlier demo"),
            new ParallelOptionsRivulet { ErrorMode = ErrorMode.BestEffort },
            TestContext.Current.CancellationToken);

        var monitor = new DemoRunMonitor();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var run = DemoExecutor.RunHostingAsync(cts.Token, HostingRunOptions.Default, monitor);

        // Item counts only show up in the description once the first counter values have arrived.
        await Ui.WaitUntil(() =>
            monitor.HostingHealthDescription?.Contains("failure", StringComparison.OrdinalIgnoreCase) == true || run.IsCompleted);
        var (status, description) = (monitor.HostingHealthStatus, monitor.HostingHealthDescription);
        await cts.CancelAsync();
        await run;

        status.ShouldBe("Healthy", description);
        description.ShouldNotBeNull().ShouldContain("0 failures");
    }

    [Fact]
    public async Task Run_LowLatencyProfile_AppliesItsRateLimit()
    {
        var limits = HostingProfiles.LowLatency;

        var monitor = await RunUntilProbed(HostingRunOptions.Default with { Profile = limits.Name });

        // A token bucket can never grant more than the burst plus the refill over the elapsed time.
        var ceiling = limits.BurstCapacity + (limits.TokensPerSecond * monitor.Elapsed.TotalSeconds) + limits.MaxDegreeOfParallelism;
        ((double)monitor.HostingProcessed).ShouldBeLessThanOrEqualTo(ceiling);
    }

    [
        Theory,
        InlineData(DemoSpec.DefaultHostingWorkerService),
        InlineData(BackgroundWorker)
    ]
    public async Task Run_CanceledToken_ReturnsWithoutProducingItems(string worker)
    {
        var monitor = new DemoRunMonitor();

        await DemoExecutor.RunHostingAsync(new CancellationToken(true), HostingRunOptions.Default with { WorkerService = worker }, monitor);

        monitor.HostingProduced.ShouldBe(0);
        monitor.HostingHealthStatus.ShouldNotBeNull();
    }
}
