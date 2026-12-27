using Rivulet.Lab.Models;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Tests.ViewModels;

public sealed class TestingViewModelTests
{
    [Fact]
    public Task Constructor_ShowsIdleBench() => Ui.Run(static () =>
    {
        var vm = new TestingViewModel();

        PackageCatalog.Find(vm.PackageKey).ShouldNotBeNull().PackageName.ShouldBe(vm.PackageLabel);
        vm.ItemsText.ShouldBe("0 / 100");
        vm.BenchCaption.ShouldBe("Retry with virtual time · 100 items · virtual clock");
        vm.VirtualClockPill.ShouldBe("Stopped");
        vm.ClockText.ShouldBe("00:00:00.000");
        vm.ChaosRateText.ShouldBe("30%");
        vm.FailureRateBadge.ShouldBe("30% failure rate");
        vm.FaultTypeText.ShouldBe("ChaosException · 30% · 50 ms");
        vm.ChaosDetail.ShouldBe("0 faults · 50 ms");
        vm.ConcurrencyText.ShouldBe("0 / 0 ✓");
        vm.AssertionStateText.ShouldBe("Invariant held");
        vm.ChannelCapacityText.ShouldBe("Capacity 10");
        vm.HasNoEvents.ShouldBeTrue();
        vm.HasNoEvents.ShouldBeTrue();
        vm.Assertions.Select(static a => a.Passed).ShouldBe([true, false, true, true, true]);
        vm.Assertions[1].Text.ShouldBe("✗ 0/100 items processed at virtual time 00:00:00");
        vm.Assertions[1].Failed.ShouldBeTrue();
    });

    [
        Theory,
        InlineData("Chaos failure storm",
            8,
            100,
            "70%",
            10,
            8),
        InlineData("Bounded channel backpressure",
            8,
            10,
            "10%",
            3,
            8),
        InlineData("Retry with virtual time",
            5,
            50,
            "30%",
            10,
            5)]
    public Task Scenario_WhileStopped_AppliesPreset(
        string scenario,
        int concurrency,
        int delayMs,
        string rate,
        int capacity,
        int limit
    ) => Ui.Run(() =>
    {
        var vm = new TestingViewModel
        {
            Items = 7, ChaosEnabled = false,
            Scenario = TestingViewModel.Scenarios.First(s => s != scenario)
        };

        vm.Scenario = scenario;

        vm.Items.ShouldBe(100);
        vm.MaxConcurrency.ShouldBe(concurrency);
        vm.ArtificialDelayMs.ShouldBe(delayMs);
        vm.ChaosEnabled.ShouldBeTrue();
        vm.ChaosRateText.ShouldBe(rate);
        vm.FakeChannelCapacity.ShouldBe(capacity);
        vm.AsserterLimit.ShouldBe(limit);
        vm.CodeSnippet.ShouldEndWith($"// scenario: {scenario}");
    });

    [Fact]
    public Task Options_AreReflectedInSnippetAndTexts() => Ui.Run(static () =>
    {
        var vm = new TestingViewModel
        {
            VirtualDelaySeconds = 42,
            MaxConcurrency = 12,
            AsserterLimit = 9,
            FakeChannelCapacity = 4,
            ArtificialDelayMs = 7,
            FailureRatePercent = 45
        };

        vm.CodeSnippet.ShouldContain("time.AdvanceTime(TimeSpan.FromSeconds(42));");
        vm.CodeSnippet.ShouldContain("failureRate: 0.45, artificialDelay: TimeSpan.FromMilliseconds(7)");
        vm.CodeSnippet.ShouldContain("MaxDegreeOfParallelism = 12 }");
        vm.CodeSnippet.ShouldContain("asserter.MaxConcurrency <= 9");
        vm.CodeSnippet.ShouldContain("boundedCapacity: 4)");
        vm.ConcurrencyGaugeMax.ShouldBe(12);
        vm.Assertions[2].Text.ShouldBe("✓ FakeChannel capacity 4 respected (peak buffered 0)");

        vm.ChaosEnabled = false;

        vm.FaultTypeText.ShouldBe("ChaosInjector disabled");
        vm.ChaosRateText.ShouldBe("0%");
        vm.FailureRateBadge.ShouldBe("0% failure rate");
        vm.CodeSnippet.ShouldContain("failureRate: 0,");
    });

    [Fact]
    public Task ChannelCounts_UpdateBufferedText() => Ui.Run(static () =>
    {
        var vm = new TestingViewModel { ChannelWritten = 5, ChannelRead = 2 };

        vm.ChannelBuffered.ShouldBe(3);
        vm.ChannelText.ShouldBe("Written 5 · Read 2 · Buffered 3");

        vm.ChannelRead = 9;

        vm.ChannelBuffered.ShouldBe(0);
    });

    [Fact]
    public Task AsserterLimit_BelowObservedPeak_ViolatesInvariant() => Ui.Run(static () =>
    {
        var vm = new TestingViewModel
        {
            MaxObservedConcurrency = 4, CurrentConcurrency = 2,
            AsserterLimit = 3
        };

        vm.Violations.ShouldBe(1);
        vm.ViolationsText.ShouldBe("1 violations");
        vm.AssertionHeld.ShouldBeFalse();
        vm.AssertionStateText.ShouldBe("Invariant violated");
        vm.ConcurrencyText.ShouldBe("2 / 4 ✗");
        vm.PeakText.ShouldBe("Peak observed: 4");
        vm.ConcurrencyInvariantText.ShouldBe("Max concurrency > 3 ✗");
        vm.Assertions[0].ShouldBe(new TestAssertionRow("✗ Max concurrency > 3 ✗", false));

        vm.AsserterLimit = 4;

        vm.Violations.ShouldBe(0);
        vm.ConcurrencyInvariantText.ShouldBe("Max concurrency ≤ 4 ✓");
    });

    [
        Theory,
        InlineData(true, 20),
        InlineData(false, 0)
    ]
    public Task Run_ProcessesAllItemsInVirtualTime(bool chaos, int faults) => Ui.Run(async () =>
    {
        // One worker: the executor can publish the item count out of order when several finish together.
        var vm = new TestingViewModel { Items = 20, MaxConcurrency = 1, ArtificialDelayMs = 0, FailureRatePercent = 100, ChaosEnabled = chaos };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.ItemsText.ShouldBe("20 / 20");
        vm.InjectedFaults.ShouldBe(faults);
        vm.Recovered.ShouldBe(faults);
        vm.ClockText.ShouldBe("00:00:20.000");
        vm.ShortClock.ShouldBe("00:00:20");
        vm.MaxObservedConcurrency.ShouldBe(1);
        vm.CurrentConcurrency.ShouldBe(0);
        vm.Violations.ShouldBe(0);
        vm.ChannelWritten.ShouldBe(20);
        vm.HasNoEvents.ShouldBeFalse();
        vm.EventRows[0].Event.ShouldStartWith("All 20 items completed · virtual time 00:00:20");
        vm.EventRows.Count(static e => e is { Component: "VirtualTimeProvider", Event: "Advanced 10s" }).ShouldBe(2);
        vm.EventRows.Count(static e => e.Component == "ChaosInjector").ShouldBe(faults > 0 ? 1 : 0);
        vm.EventRows[^1].Event.ShouldStartWith("Bench started");
        vm.Assertions[0].Passed.ShouldBeTrue();
        vm.Assertions[1].Text.ShouldBe("✓ 20 items completed at virtual time 00:00:20");
        vm.Assertions[3].Text.ShouldStartWith($"✓ ChaosInjector rate {(chaos ? 100 : 0)}% · {faults} faults injected");

        vm.TimelineRows[0].Text.ShouldBe("00:00 · Start (20)");
        vm.TimelineRows[0].IsNeutral.ShouldBeTrue();
        vm.TimelineRows.Where(static r => r.IsCyan).Select(static r => r.Text).ShouldBe(["00:10 · Advanced 10s", "00:20 · Advanced 10s"]);
        vm.TimelineRows.Count(static r => r.IsWarn).ShouldBe(faults > 0 ? 1 : 0);
        vm.TimelineRows[^1].IsSuccess.ShouldBeTrue();
        vm.TimelineRows[^1].Text.ShouldBe("00:00:20 · 20/20 verified");

        vm.ResetCommand.Execute(null);

        vm.ItemsText.ShouldBe("0 / 20");
        vm.EventRows.ShouldBeEmpty();
        vm.TimelineRows.ShouldBeEmpty();
        vm.HasNoEvents.ShouldBeTrue();
    });

    [Fact]
    public Task Run_BoundedChannel_WritesThreeTimesCapacity() => Ui.Run(static async () =>
    {
        var vm = new TestingViewModel
        {
            Scenario = "Bounded channel backpressure",
            Items = 10,
            ArtificialDelayMs = 0,
            MaxConcurrency = 1
        };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.ChannelWritten.ShouldBe(9);
        vm.ShortClock.ShouldBe("00:00:10");
        vm.EventRows.ShouldContain(static e => e.Component == "FakeChannel<int>" && e.Event.StartsWith("Written 9 · "));
    });

    [Fact]
    public Task RunningBench_ReflectsStateAndIgnoresScenarioPreset() => Ui.Run(static () =>
    {
        var vm = new TestingViewModel { Items = 3 };

        vm.PrimaryActionCommand.Execute(null);
        vm.VirtualClockPill.ShouldBe("Running");

        vm.Scenario = "Chaos failure storm";
        vm.Items.ShouldBe(3);
        vm.BenchCaption.ShouldStartWith("Chaos failure storm · 3 items");

        vm.PauseActionCommand.Execute(null);
        vm.VirtualClockPill.ShouldBe("Paused");

        vm.ResetCommand.Execute(null);
        vm.VirtualClockPill.ShouldBe("Stopped");
    });
}
