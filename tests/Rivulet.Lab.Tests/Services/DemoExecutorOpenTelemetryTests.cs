using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.Tests.Services;

public sealed class DemoExecutorOpenTelemetryTests
{
    // Items 0, 10 and 20 fail once with a transient fault; item 0 then fails for good.
    private static readonly OpenTelemetryRunOptions Options =
        OpenTelemetryRunOptions.Default with { Items = 30, CircuitEvents = false, AdaptiveEvents = false };

    private static async Task<DemoRunMonitor> Run(OpenTelemetryRunOptions options)
    {
        var monitor = new DemoRunMonitor();
        await DemoExecutor.RunOpenTelemetryAsync(TestContext.Current.CancellationToken, options, monitor);
        return monitor;
    }

    [Fact]
    public async Task Run_Tracing_RecordsRootAndItemSpans()
    {
        var monitor = await Run(Options with { ExportTarget = "collector:4317" });

        monitor.Completed.ShouldBe(29);
        monitor.ErrorCount.ShouldBe(1);
        monitor.Retries.ShouldBe(3);
        var root = monitor.OtelSpans.Where(static s => s.IsRoot).ShouldHaveSingleItem();
        root.Name.ShouldBe("Rivulet.FetchUrls");
        root.Tags.ShouldContain(new KeyValuePair<string, string>("export.target", "collector:4317"));
        root.Tags.ShouldContain(new KeyValuePair<string, string>("rivulet.total_items", "30"));
        var items = monitor.OtelSpans.Where(static s => !s.IsRoot).ToList();
        items.Select(static s => s.ItemIndex!.Value).Order().ShouldBe(Enumerable.Range(0, 30));
        items.Where(static s => s.IsError).Select(static s => s.ItemIndex).ShouldBe([0]);
        items.Where(static s => s.IsWarn).Select(static s => s.ItemIndex!.Value).Order().ShouldBe([0, 10, 20]);
    }

    [Fact]
    public async Task Run_RetryEventsDisabled_FailsOnlyTheNonTransientItem()
    {
        var monitor = await Run(Options with { RetryEvents = false });

        monitor.Retries.ShouldBe(0);
        monitor.Completed.ShouldBe(29);
        monitor.Errors.ShouldHaveSingleItem().IsTransient.ShouldBeFalse();
        monitor.OtelSpans.SelectMany(static s => s.Events).ShouldNotContain(static e => e.Name == "retry");
    }

    [Fact]
    public async Task Run_TracingDisabled_RecordsNoSpans()
    {
        var monitor = await Run(Options with { Tracing = false });

        monitor.OtelSpans.ShouldBeEmpty();
        monitor.Completed.ShouldBe(29);
        monitor.ErrorCount.ShouldBe(1);
    }

    [
        Theory,
        InlineData("ImportOrders", "Rivulet.ImportOrders"),
        InlineData("  ", "Rivulet.FetchUrls")
    ]
    public async Task Run_Operation_NamesSpans(string operation, string expected)
    {
        var monitor = await Run(Options with { Operation = operation, Items = 3 });

        monitor.OtelSpans.Single(static s => s.IsRoot).Name.ShouldBe(expected);
        monitor.OtelSpans.Where(static s => !s.IsRoot).ShouldAllBe(s => s.Name == $"{expected}.Item");
    }

    [Fact]
    public async Task Run_ItemsAndConcurrencyBelowMinimum_AreClamped()
    {
        var monitor = await Run(Options with { Items = 0, Concurrency = 0 });

        monitor.Started.ShouldBeGreaterThan(0);
        monitor.MaxActive.ShouldBe(1);
        monitor.Errors.ShouldHaveSingleItem().ItemIndex.ShouldBe(0);
    }

    [Fact]
    public async Task Run_CircuitEvents_AddsStateChangeEventToSpan()
    {
        // The callback is fire-and-forget: the retry delay keeps the span open long enough to record its event.
        var monitor = await Run(Options with { Items = 1, RetryEvents = true, CircuitEvents = true });

        monitor.OtelSpans.SelectMany(static s => s.Events).ShouldContain(static e => e.Name == "circuit_breaker_state_change");
    }

    [Fact]
    public async Task Run_DefaultOptions_EveryItemEndsCompletedOrFailed()
    {
        var monitor = await Run(OpenTelemetryRunOptions.Default);

        (monitor.Completed + monitor.ErrorCount).ShouldBe(DemoSpec.OtelItems);
        monitor.OtelSpans.Count(static s => !s.IsRoot).ShouldBe(DemoSpec.OtelItems);
    }

    [Fact]
    public async Task Run_CanceledToken_ProcessesNothing()
    {
        var monitor = new DemoRunMonitor();

        var exception = await Record.ExceptionAsync(() => DemoExecutor.RunOpenTelemetryAsync(new CancellationToken(true), Options, monitor));

        exception?.ShouldBeAssignableTo<OperationCanceledException>();
        monitor.Started.ShouldBe(0);
    }
}
