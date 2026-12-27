using Rivulet.Lab.Models;

namespace Rivulet.Lab.Tests.Models;

public sealed class DemoRunMonitorTestingTests
{
    private readonly DemoRunMonitor _monitor = new();

    [Fact]
    public void TestingCounters_ReflectHooks()
    {
        _monitor.TestingItemsChanged(12);
        _monitor.TestingFaultInjected();
        _monitor.TestingFaultInjected();
        _monitor.TestingFaultRecovered();
        _monitor.SetTestingPlannedWrites(20);
        _monitor.SetTestingVirtualTime(TimeSpan.FromSeconds(90));
        _monitor.TestingEvent(TimeSpan.FromSeconds(1), "Chaos", "#4", "fault");

        _monitor.TestingItems.ShouldBe(12);
        _monitor.TestingFaults.ShouldBe(2);
        _monitor.TestingRecovered.ShouldBe(1);
        _monitor.TestingPlannedWrites.ShouldBe(20);
        _monitor.TestingVirtualTime.ShouldBe(TimeSpan.FromSeconds(90));
        _monitor.TestingEvents.ShouldHaveSingleItem().ShouldBe(new DemoTestingEvent(TimeSpan.FromSeconds(1), "Chaos", "#4", "fault"));
    }

    [Fact]
    public void TestingPeaks_AreRetainedWhileCurrentValuesDrop()
    {
        _monitor.TestingConcurrency(5, 8);
        _monitor.TestingConcurrency(1, 2);
        _monitor.TestingChannelCounts(10, 3, 7);
        _monitor.TestingChannelCounts(9, 10, 0);
        _monitor.TestingChannelCounts(10, 12, 0);

        _monitor.TestingCurrentConcurrency.ShouldBe(1);
        _monitor.TestingMaxConcurrency.ShouldBe(8);
        _monitor.TestingChannelWritten.ShouldBe(10);
        _monitor.TestingChannelRead.ShouldBe(12);
        _monitor.TestingMaxBuffered.ShouldBe(7);
    }

    [Fact]
    public void HostingHooks_TrackWorkerCounters()
    {
        _monitor.HostingSourceProduced(50);
        _monitor.HostingItemStarted();
        _monitor.HostingItemStarted();
        _monitor.HostingItemCompleted();
        _monitor.HostingItemFailed(new TimeoutException("slow"));

        _monitor.HostingProduced.ShouldBe(50);
        _monitor.HostingActive.ShouldBe(1);
        _monitor.HostingProcessed.ShouldBe(1);
        _monitor.HostingErrors.ShouldBe(1);
        var error = _monitor.Errors.ShouldHaveSingleItem();
        (error.ItemIndex, error.ExceptionType, error.Message).ShouldBe((-1, "TimeoutException", "slow"));
    }

    [Fact]
    public void HostingItemCompleted_WithoutStart_KeepsActiveAtZero()
    {
        _monitor.HostingItemCompleted();

        _monitor.HostingActive.ShouldBe(0);
    }

    [Fact]
    public void HostingHealth_StoresLatestProbe()
    {
        _monitor.HostingHealthStatus.ShouldBeNull();
        _monitor.HostingProbeElapsedSeconds.ShouldBeNull();

        _monitor.HostingHealth("Healthy", "all good");
        _monitor.HostingHealth("Degraded", "errors rising");

        _monitor.HostingHealthStatus.ShouldBe("Degraded");
        _monitor.HostingHealthDescription.ShouldBe("errors rising");
        _monitor.HostingProbeElapsedSeconds.ShouldNotBeNull().ShouldBeInRange(0, _monitor.Elapsed.TotalSeconds);
    }

    [Fact]
    public void CsvPreview_KeepsOnlyTheFirstThreeRecords()
    {
        for (var i = 1; i <= 5; i++) _monitor.AddCsvPreview($"#{i}", "n", "1.0", "s");

        _monitor.CsvPreview.Select(static r => r.OrderId).ShouldBe(["#1", "#2", "#3"]);
    }
}
