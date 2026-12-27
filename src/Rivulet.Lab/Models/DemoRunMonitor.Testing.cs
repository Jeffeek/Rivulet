namespace Rivulet.Lab.Models;

public sealed partial class DemoRunMonitor
{
    internal void TestingItemsChanged(int processed)
    {
        lock (_gate) _testingItems = Math.Max(_testingItems, processed);
    }

    internal void TestingFaultInjected()
    {
        lock (_gate) _testingFaults++;
    }

    internal void TestingFaultRecovered()
    {
        lock (_gate) _testingRecovered++;
    }

    internal void TestingConcurrency(int current, int max)
    {
        lock (_gate)
        {
            _testingCurrentConcurrency = current;
            if (max > _testingMaxConcurrency) _testingMaxConcurrency = max;
        }
    }

    internal void TestingChannelCounts(int written, int read, int buffered)
    {
        lock (_gate)
        {
            _testingChannelWritten = Math.Max(_testingChannelWritten, written);
            _testingChannelRead = Math.Max(_testingChannelRead, read);
            if (buffered > _testingMaxBuffered) _testingMaxBuffered = buffered;
        }
    }

    internal void SetTestingPlannedWrites(int writes)
    {
        lock (_gate) _testingPlannedWrites = writes;
    }

    internal void SetTestingVirtualTime(TimeSpan time)
    {
        lock (_gate) _testingVirtualTime = time;
    }

    internal void TestingEvent(TimeSpan virtualTime, string component, string item, string detail)
    {
        lock (_gate) _testingEvents.Add(new DemoTestingEvent(virtualTime, component, item, detail));
    }

    internal void HostingSourceProduced(int total)
    {
        lock (_gate) _hostingProduced = total;
    }

    internal void HostingItemStarted()
    {
        lock (_gate) _hostingActive++;
    }

    internal void HostingItemCompleted()
    {
        lock (_gate)
        {
            _hostingActive = Math.Max(0, _hostingActive - 1);
            _hostingProcessed++;
        }
    }

    internal void HostingItemFailed(Exception exception)
    {
        lock (_gate)
        {
            _hostingErrors++;
            _errors.Add(new DemoErrorSnapshot(
                -1,
                1,
                exception.GetType().Name,
                exception.Message,
                false,
                false,
                DateTime.Now));
        }
    }

    internal void HostingHealth(string status, string description)
    {
        lock (_gate)
        {
            _hostingHealthStatus = status;
            _hostingHealthDescription = description;
            _hostingProbeElapsedSeconds = _clock.Elapsed.TotalSeconds;
        }
    }

    internal void AddCsvPreview(string orderId, string customer, string total, string segment)
    {
        lock (_gate)
        {
            if (_csvPreview.Count >= 3)
                return;

            _csvPreview.Add(new DemoCsvPreviewRecord(orderId, customer, total, segment));
        }
    }
}
