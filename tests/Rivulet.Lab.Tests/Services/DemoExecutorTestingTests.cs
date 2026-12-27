using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.Tests.Services;

public sealed class DemoExecutorTestingTests
{
    private static readonly TestingRunOptions Options = new("Chaos failure storm",
        20,
        4,
        0,
        0,
        10,
        10,
        4);

    private static async Task<DemoRunMonitor> Run(TestingRunOptions options)
    {
        var monitor = new DemoRunMonitor();
        await DemoExecutor.RunTestingAsync(TestContext.Current.CancellationToken, options, monitor);
        return monitor;
    }

    [
        Theory,
        InlineData(DemoSpec.DefaultTestingScenario, 10, 2, 20),
        InlineData("Chaos failure storm", 10, 1, 10),
        InlineData("Chaos failure storm", 0, 1, 1),
        InlineData("Chaos failure storm", 999_999, 1, 3600)
    ]
    public async Task Run_Scenario_AdvancesVirtualTime(
        string scenario,
        int delaySeconds,
        int advances,
        int totalSeconds
    )
    {
        var monitor = await Run(Options with { Scenario = scenario, VirtualDelaySeconds = delaySeconds });

        monitor.TestingVirtualTime.ShouldBe(TimeSpan.FromSeconds(totalSeconds));
        monitor.TestingEvents.Count.ShouldBe(advances);
        monitor.TestingEvents[^1].VirtualTime.ShouldBe(TimeSpan.FromSeconds(totalSeconds));
        monitor.TestingEvents.ShouldAllBe(e => e.Component == "VirtualTimeProvider" && e.Detail == $"Advanced {totalSeconds / advances}s");
    }

    [
        Theory,
        InlineData(0, 0),
        InlineData(-1, 0),
        InlineData(1, 20),
        InlineData(5, 20)
    ]
    public async Task Run_FailureRate_InjectsAndRecoversFaults(double failureRate, int faults)
    {
        // Sequential: concurrent items publish TestingItems out of order.
        var monitor = await Run(Options with { FailureRate = failureRate, ArtificialDelayMs = -5, MaxConcurrency = 1 });

        monitor.TestingFaults.ShouldBe(faults);
        monitor.TestingRecovered.ShouldBe(faults);
        monitor.TestingItems.ShouldBe(20);
    }

    [
        Theory,
        InlineData(0, 0, 1, 1),
        InlineData(200, 1000, 200, 64)
    ]
    public async Task Run_ItemsAndConcurrency_AreClamped(
        int items,
        int concurrency,
        int processed,
        int ceiling
    )
    {
        // Every item faults, so the fault count is an exact item count.
        var monitor = await Run(Options with { Items = items, MaxConcurrency = concurrency, FailureRate = 1 });

        monitor.TestingFaults.ShouldBe(processed);
        monitor.TestingMaxConcurrency.ShouldBeInRange(1, ceiling);
    }

    [
        Theory,
        InlineData("Bounded channel backpressure", 5, 3, 9),
        InlineData("Chaos failure storm", 5, 10, 5),
        InlineData("Chaos failure storm", 100, 10, 20),
        InlineData("Chaos failure storm", 100, 0, 2),
        InlineData("Bounded channel backpressure", 5, 100_000, 3000)
    ]
    public async Task Run_Channel_WritesThePlannedItems(
        string scenario,
        int items,
        int capacity,
        int writes
    )
    {
        var monitor = await Run(Options with { Scenario = scenario, Items = items, FakeChannelCapacity = capacity });

        monitor.TestingPlannedWrites.ShouldBe(writes);
        monitor.TestingChannelWritten.ShouldBe(writes);
        monitor.TestingChannelRead.ShouldBe(writes);
        monitor.TestingMaxBuffered.ShouldBeInRange(0,
            DemoLimits.Clamp(capacity, DemoLimits.FakeChannelCapacityMin, DemoLimits.FakeChannelCapacityMax));
    }

    [Fact]
    public Task Run_CanceledToken_Throws() =>
        Should.ThrowAsync<OperationCanceledException>(static () => DemoExecutor.RunTestingAsync(new CancellationToken(true), Options));
}
