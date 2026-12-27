namespace Rivulet.Lab.Models;

public sealed partial class DemoRunMonitor
{
    public void TestingItemsChanged(int processed)
    {
        lock (_gate) _testingItems = Math.Max(_testingItems, processed);
    }

    public void TestingFaultInjected()
    {
        lock (_gate) _testingFaults++;
    }

    public void TestingFaultRecovered()
    {
        lock (_gate) _testingRecovered++;
    }

    public void TestingConcurrency(int current, int max)
    {
        lock (_gate)
        {
            _testingCurrentConcurrency = current;
            if (max > _testingMaxConcurrency) _testingMaxConcurrency = max;
        }
    }

    public void TestingChannelCounts(int written, int read, int buffered)
    {
        lock (_gate)
        {
            _testingChannelWritten = Math.Max(_testingChannelWritten, written);
            _testingChannelRead = Math.Max(_testingChannelRead, read);
            if (buffered > _testingMaxBuffered) _testingMaxBuffered = buffered;
        }
    }

    public void SetTestingPlannedWrites(int writes)
    {
        lock (_gate) _testingPlannedWrites = writes;
    }

    public void SetTestingVirtualTime(TimeSpan time)
    {
        lock (_gate) _testingVirtualTime = time;
    }

    public void TestingEvent(TimeSpan virtualTime, string component, string item, string detail)
    {
        lock (_gate) _testingEvents.Add(new DemoTestingEvent(virtualTime, component, item, detail));
    }

    public void HostingSourceProduced(int total)
    {
        lock (_gate) _hostingProduced = total;
    }

    public void HostingItemStarted()
    {
        lock (_gate) _hostingActive++;
    }

    public void HostingItemCompleted()
    {
        lock (_gate)
        {
            _hostingActive = Math.Max(0, _hostingActive - 1);
            _hostingProcessed++;
        }
    }

    public void HostingItemFailed(Exception exception)
    {
        lock (_gate)
        {
            _hostingErrors++;
            _errors.Add(new DemoErrorSnapshot(-1, 1, exception.GetType().Name, exception.Message, false, false, DateTime.Now));
        }
    }

    public void HostingHealth(string status, string description)
    {
        lock (_gate)
        {
            _hostingHealthStatus = status;
            _hostingHealthDescription = description;
            _hostingProbeElapsedSeconds = _clock.Elapsed.TotalSeconds;
        }
    }

    public void AddCsvPreview(string orderId, string customer, string total, string segment)
    {
        lock (_gate)
        {
            if (_csvPreview.Count >= 3) return;
            _csvPreview.Add(new DemoCsvPreviewRecord(orderId, customer, total, segment));
        }
    }
}
