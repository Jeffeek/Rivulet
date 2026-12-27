using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public sealed record TestEventRow(
    string VirtualTime,
    string Component,
    string Item,
    string Event
);

public sealed record TestAssertionRow(string Text, bool Passed)
{
    public bool Failed => !Passed;
}

public sealed class TestTimelineRow
{
    internal string Time { get; init; } = string.Empty;
    internal string Label { get; init; } = string.Empty;
    internal string Kind { get; init; } = "neutral";
    public string Text => $"{Time} · {Label}";
    public bool IsNeutral => Kind == "neutral";
    public bool IsWarn => Kind == "warn";
    public bool IsCyan => Kind == "cyan";
    public bool IsSuccess => Kind == "success";
}

// ReSharper disable once MemberCanBeInternal
public sealed partial class TestingViewModel : DemoViewModelBase
{
    private int _lastFaults;
    private int _lastWritten;
    private int _lastPeak;
    private int _peakBuffered;
    private int _renderedTestingEvents;
    private bool _completionLogged;
    public override string PackageKey => "Testing";
    public override string PackageLabel => "Rivulet.Testing";
    public override string ScreenTitle => "Deterministic virtual-time test bench";
    public override string ScreenSubtitle => "Zero-flake test harness with VirtualTimeProvider, ChaosInjector, ConcurrencyAsserter, and FakeChannel.";

    [ObservableProperty]
    private string _clockText = "00:00:00.000";
    [ObservableProperty]
    private string _shortClock = "00:00:00";
    [ObservableProperty]
    private int _selectedTab;
    [ObservableProperty]
    private string _scenario = TestingScenarios.RetryWithVirtualTime.Scenario;
    [ObservableProperty]
    private int _items = TestingScenarios.RetryWithVirtualTime.Items;
    [ObservableProperty]
    private int _maxConcurrency = TestingScenarios.RetryWithVirtualTime.MaxConcurrency;
    [ObservableProperty]
    private int _virtualDelaySeconds = TestingScenarios.RetryWithVirtualTime.VirtualDelaySeconds;
    [ObservableProperty]
    private int _artificialDelayMs = TestingScenarios.RetryWithVirtualTime.ArtificialDelayMs;
    [ObservableProperty]
    private bool _chaosEnabled = true;
    [ObservableProperty]
    private double _failureRatePercent = TestingScenarios.RetryWithVirtualTime.FailureRate * 100;
    [ObservableProperty]
    private int _fakeChannelCapacity = TestingScenarios.RetryWithVirtualTime.FakeChannelCapacity;
    [ObservableProperty]
    private int _asserterLimit = TestingScenarios.RetryWithVirtualTime.AsserterLimit;
    [ObservableProperty]
    private int _itemsProcessed;
    [ObservableProperty]
    private int _injectedFaults;
    [ObservableProperty]
    private int _recovered;
    [ObservableProperty]
    private int _currentConcurrency;
    [ObservableProperty]
    private int _maxObservedConcurrency;
    [ObservableProperty]
    private int _violations;
    [ObservableProperty]
    private int _channelWritten;
    [ObservableProperty]
    private int _channelRead;

    public IReadOnlyList<string> Scenarios { get; } = [.. TestingScenarios.All.Select(static s => s.Scenario)];
    public string ItemsText => $"{ItemsProcessed} / {Items}";
    public string ChaosRateText => string.Format(CultureInfo.InvariantCulture, "{0:0}%", ChaosEnabled ? FailureRatePercent : 0);
    public string ChaosDetail => string.Format(CultureInfo.InvariantCulture, "{0} faults · {1} ms", InjectedFaults, ArtificialDelayMs);
    public string ConcurrencyText => $"{CurrentConcurrency} / {MaxObservedConcurrency} {(AssertionHeld ? "✓" : "✗")}";
    public string ViolationsText => $"{Violations} violations";
    public string PeakText => $"Peak observed: {MaxObservedConcurrency}";
    public string ChannelText => $"Written {ChannelWritten} · Read {ChannelRead} · Buffered {ChannelBuffered}";
    public int ChannelBuffered => Math.Max(0, ChannelWritten - ChannelRead);
    public string FailureRateBadge => string.Format(CultureInfo.InvariantCulture, "{0:0}% failure rate", ChaosEnabled ? FailureRatePercent : 0);
    public bool AssertionHeld => Violations == 0;
    public string AssertionStateText => AssertionHeld ? "Invariant held" : "Invariant violated";
    public string ConcurrencyInvariantText => AssertionHeld ? $"Max concurrency ≤ {AsserterLimit} ✓" : $"Max concurrency > {AsserterLimit} ✗";
    public string ChannelCapacityText => $"Capacity {FakeChannelCapacity}";
    public int ConcurrencyGaugeMax => Math.Max(1, Math.Max(AsserterLimit, Math.Max(MaxConcurrency, MaxObservedConcurrency)));
    public string VirtualClockPill => !IsRunning ? "Stopped" : IsPaused ? "Paused" : "Running";
    public string BenchCaption => $"{Scenario} · {Items} items · virtual clock";

    public string FaultTypeText => ChaosEnabled
        ? string.Format(CultureInfo.InvariantCulture, "ChaosException · {0:0}% · {1} ms", FailureRatePercent, ArtificialDelayMs)
        : "ChaosInjector disabled";

    public bool HasNoEvents => EventRows.Count == 0;
    public bool HasEvents => EventRows.Count > 0;

    public ObservableCollection<TestEventRow> EventRows { get; } = [];
    public ObservableCollection<TestAssertionRow> Assertions { get; } = [];
    public ObservableCollection<TestTimelineRow> TimelineRows { get; } = [];

    public string CodeSnippet => CodeText.Lines(
        "using var time = new VirtualTimeProvider();",
        $"var delay = time.CreateDelay(TimeSpan.FromSeconds({VirtualDelaySeconds}));",
        $"time.AdvanceTime(TimeSpan.FromSeconds({VirtualDelaySeconds}));",
        "await delay;",
        $"var chaos = new ChaosInjector(failureRate: {Math.Clamp(ChaosEnabled ? FailureRatePercent / 100.0 : 0, 0, 1).ToString("0.##", CultureInfo.InvariantCulture)}, artificialDelay: TimeSpan.FromMilliseconds({ArtificialDelayMs}));",
        "var asserter = new ConcurrencyAsserter();",
        "await items.SelectParallelAsync(async (i, ct) =>",
        "{",
        "    using (asserter.Enter())",
        "    {",
        "        try { await chaos.ExecuteAsync(() => Task.FromResult(i), ct); } catch (ChaosException) { }",
        "    }",
        "    return i;",
        $"}}, new ParallelOptionsRivulet {{ MaxDegreeOfParallelism = {MaxConcurrency} }}, ct);",
        $"Assert.True(asserter.MaxConcurrency <= {AsserterLimit});",
        $"using var channel = new FakeChannel<int>(boundedCapacity: {FakeChannelCapacity});",
        $"// scenario: {Scenario}");

    internal TestingViewModel() => OnReset();

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(IsRunning) or nameof(IsPaused))
            OnPropertyChanged(nameof(VirtualClockPill));
    }

    // ReSharper disable UnusedParameterInPartialMethod
    partial void OnItemsChanged(int value)
    {
        OnPropertyChanged(nameof(ItemsText));
        OnPropertyChanged(nameof(BenchCaption));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnItemsProcessedChanged(int value) => OnPropertyChanged(nameof(ItemsText));
    partial void OnInjectedFaultsChanged(int value) => OnPropertyChanged(nameof(ChaosDetail));

    partial void OnArtificialDelayMsChanged(int value)
    {
        OnPropertyChanged(nameof(ChaosDetail));
        OnPropertyChanged(nameof(FaultTypeText));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnFailureRatePercentChanged(double value)
    {
        OnPropertyChanged(nameof(ChaosRateText));
        OnPropertyChanged(nameof(FailureRateBadge));
        OnPropertyChanged(nameof(FaultTypeText));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnChaosEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(ChaosRateText));
        OnPropertyChanged(nameof(FailureRateBadge));
        OnPropertyChanged(nameof(FaultTypeText));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnCurrentConcurrencyChanged(int value) => OnPropertyChanged(nameof(ConcurrencyText));

    partial void OnMaxObservedConcurrencyChanged(int value)
    {
        OnPropertyChanged(nameof(ConcurrencyText));
        OnPropertyChanged(nameof(PeakText));
        OnPropertyChanged(nameof(ConcurrencyGaugeMax));
        OnPropertyChanged(nameof(ViolationsText));
        OnPropertyChanged(nameof(AssertionHeld));
        OnPropertyChanged(nameof(AssertionStateText));
        OnPropertyChanged(nameof(ConcurrencyInvariantText));
    }

    partial void OnViolationsChanged(int value)
    {
        OnPropertyChanged(nameof(ViolationsText));
        OnPropertyChanged(nameof(AssertionHeld));
        OnPropertyChanged(nameof(AssertionStateText));
        OnPropertyChanged(nameof(ConcurrencyInvariantText));
        OnPropertyChanged(nameof(ConcurrencyText));
    }

    partial void OnFakeChannelCapacityChanged(int value)
    {
        OnPropertyChanged(nameof(ChannelCapacityText));
        OnPropertyChanged(nameof(CodeSnippet));
        if (IsStopped) UpdateAssertions();
    }

    partial void OnChannelWrittenChanged(int value)
    {
        OnPropertyChanged(nameof(ChannelText));
        OnPropertyChanged(nameof(ChannelBuffered));
        if (IsStopped) UpdateAssertions();
    }

    partial void OnChannelReadChanged(int value)
    {
        OnPropertyChanged(nameof(ChannelText));
        OnPropertyChanged(nameof(ChannelBuffered));
        if (IsStopped) UpdateAssertions();
    }

    partial void OnAsserterLimitChanged(int value)
    {
        OnPropertyChanged(nameof(ConcurrencyInvariantText));
        OnPropertyChanged(nameof(CodeSnippet));
        OnPropertyChanged(nameof(ConcurrencyGaugeMax));
        if (MaxObservedConcurrency > 0)
            Violations = MaxObservedConcurrency > AsserterLimit ? 1 : 0;
        UpdateAssertions();
    }

    partial void OnMaxConcurrencyChanged(int value)
    {
        OnPropertyChanged(nameof(CodeSnippet));
        OnPropertyChanged(nameof(ConcurrencyGaugeMax));
    }

    partial void OnVirtualDelaySecondsChanged(int value) => OnPropertyChanged(nameof(CodeSnippet));

    partial void OnScenarioChanged(string value)
    {
        OnPropertyChanged(nameof(BenchCaption));
        OnPropertyChanged(nameof(CodeSnippet));
        if (!IsStopped) return;

        var preset = TestingScenarios.For(value);
        Items = preset.Items;
        MaxConcurrency = preset.MaxConcurrency;
        VirtualDelaySeconds = preset.VirtualDelaySeconds;
        ArtificialDelayMs = preset.ArtificialDelayMs;
        ChaosEnabled = true;
        FailureRatePercent = preset.FailureRate * 100;
        FakeChannelCapacity = preset.FakeChannelCapacity;
        AsserterLimit = preset.AsserterLimit;
        OnReset();
    }

    // ReSharper restore UnusedParameterInPartialMethod

    private void UpdateAssertions()
    {
        Assertions.Clear();
        Add($"{ConcurrencyInvariantText}", AssertionHeld);
        Add(ItemsProcessed >= Items
                ? $"{Items} items completed at virtual time {ShortClock}"
                : $"{ItemsProcessed}/{Items} items processed at virtual time {ShortClock}",
            ItemsProcessed >= Items);
        Add($"FakeChannel capacity {FakeChannelCapacity} respected (peak buffered {_peakBuffered})", _peakBuffered <= FakeChannelCapacity);
        Add($"ChaosInjector rate {(ChaosEnabled ? FailureRatePercent : 0):0}% · {InjectedFaults} faults injected · {Recovered} recovered", true);
        Add($"Scenario: {Scenario}", true);
        return;

        void Add(string text, bool passed) => Assertions.Add(new TestAssertionRow($"{(passed ? "✓" : "✗")} {text}", passed));
    }

    private void UpdateTimeline(DemoRunMonitor monitor)
    {
        TimelineRows.Clear();
        TimelineRows.Add(new TestTimelineRow { Time = "00:00", Label = $"Start ({Items})", Kind = "neutral" });

        foreach (var ev in monitor.TestingEvents)
        {
            TimelineRows.Add(new TestTimelineRow
            {
                Time = ev.VirtualTime.ToString(TimeFormats.MinutesSeconds, CultureInfo.InvariantCulture),
                Label = ev.Detail,
                Kind = "cyan"
            });
        }

        if (InjectedFaults > 0)
        {
            TimelineRows.Add(new TestTimelineRow
            {
                Time = ShortClock,
                Label = $"ChaosInjector faults ×{InjectedFaults} (recovered {Recovered})",
                Kind = "warn"
            });
        }

        if (ItemsProcessed > 0)
        {
            TimelineRows.Add(new TestTimelineRow
            {
                Time = ShortClock,
                Label = $"{ItemsProcessed}/{Items} verified",
                Kind = ItemsProcessed >= Items ? "success" : "neutral"
            });
        }
    }

    private void AddEvent(string virtualTime, string component, string item, string detail)
    {
        EventRows.Insert(0, new TestEventRow(virtualTime, component, item, detail));
        while (EventRows.Count > 30) EventRows.RemoveAt(EventRows.Count - 1);
        OnPropertyChanged(nameof(HasNoEvents));
        OnPropertyChanged(nameof(HasEvents));
    }

    protected override void OnReset()
    {
        _lastFaults = 0;
        _lastWritten = 0;
        _lastPeak = 0;
        _peakBuffered = 0;
        _renderedTestingEvents = 0;
        _completionLogged = false;
        ItemsProcessed = 0;
        InjectedFaults = 0;
        Recovered = 0;
        CurrentConcurrency = 0;
        MaxObservedConcurrency = 0;
        Violations = 0;
        ChannelWritten = 0;
        ChannelRead = 0;
        ClockText = "00:00:00.000";
        ShortClock = "00:00:00";
        EventRows.Clear();
        TimelineRows.Clear();
        SelectedTab = 0;
        UpdateAssertions();
        OnPropertyChanged(nameof(HasNoEvents));
        OnPropertyChanged(nameof(HasEvents));
        OnPropertyChanged(nameof(ChannelBuffered));
        OnPropertyChanged(nameof(ChannelText));
        OnPropertyChanged(nameof(PeakText));
        OnPropertyChanged(nameof(ViolationsText));
        OnPropertyChanged(nameof(ConcurrencyText));
        OnPropertyChanged(nameof(AssertionHeld));
        OnPropertyChanged(nameof(AssertionStateText));
        OnPropertyChanged(nameof(ConcurrencyInvariantText));
        OnPropertyChanged(nameof(VirtualClockPill));
    }

    protected override void OnStarted()
    {
        OnReset();
        BeginRun();
        AddEvent(ClockText, "VirtualTimeProvider", "#1",
            $"Bench started · scenario \"{Scenario}\" · {Items} items · virtual delay {VirtualDelaySeconds} s · max concurrency {MaxConcurrency}");
        UpdateAssertions();
    }

    protected override void OnTick()
    {
        var monitor = Monitor;
        if (monitor is null)
        {
            FinishRun();
            return;
        }

        var virtualTime = monitor.TestingVirtualTime;
        ClockText = virtualTime.ToString(TimeFormats.VirtualClock, CultureInfo.InvariantCulture);
        ShortClock = virtualTime.ToString(TimeFormats.DurationHms, CultureInfo.InvariantCulture);

        var testingEvents = monitor.TestingEvents;
        while (_renderedTestingEvents < testingEvents.Count)
        {
            var ev = testingEvents[_renderedTestingEvents++];
            AddEvent(ev.VirtualTime.ToString(TimeFormats.VirtualClock, CultureInfo.InvariantCulture), ev.Component, ev.Item, ev.Detail);
        }

        ItemsProcessed = monitor.TestingItems;
        InjectedFaults = monitor.TestingFaults;
        Recovered = monitor.TestingRecovered;
        CurrentConcurrency = monitor.TestingCurrentConcurrency;
        MaxObservedConcurrency = monitor.TestingMaxConcurrency;
        ChannelWritten = monitor.TestingChannelWritten;
        ChannelRead = monitor.TestingChannelRead;
        _peakBuffered = monitor.TestingMaxBuffered;
        Violations = MaxObservedConcurrency > AsserterLimit ? 1 : 0;

        if (InjectedFaults > _lastFaults)
        {
            _lastFaults = InjectedFaults;
            AddEvent(ClockText, "ChaosInjector", $"#{Math.Min(Items, ItemsProcessed)}",
                $"Injected ChaosException total {InjectedFaults} · recovered {Recovered} · {(ChaosEnabled ? FailureRatePercent : 0):0}% rate, {ArtificialDelayMs} ms delay");
        }

        if (ChannelWritten > _lastWritten)
        {
            _lastWritten = ChannelWritten;
            AddEvent(ClockText, "FakeChannel<int>", "—",
                $"Written {ChannelWritten} · Read {ChannelRead} · Buffered {ChannelBuffered} / {FakeChannelCapacity}");
        }

        if (MaxObservedConcurrency > _lastPeak)
        {
            _lastPeak = MaxObservedConcurrency;
            AddEvent(ClockText, "ConcurrencyAsserter", $"#{Math.Min(Items, ItemsProcessed)}",
                $"Peak observed concurrency {MaxObservedConcurrency} (limit {AsserterLimit})");
        }

        UpdateTimeline(monitor);
        UpdateAssertions();
        OnPropertyChanged(nameof(ChannelBuffered));
        OnPropertyChanged(nameof(ChannelText));
        OnPropertyChanged(nameof(PeakText));
        OnPropertyChanged(nameof(ViolationsText));
        OnPropertyChanged(nameof(ConcurrencyText));
        OnPropertyChanged(nameof(AssertionHeld));
        OnPropertyChanged(nameof(AssertionStateText));
        OnPropertyChanged(nameof(ConcurrencyInvariantText));

        if (!monitor.IsCompleted)
            return;

        if (!_completionLogged)
        {
            _completionLogged = true;
            AddEvent(ClockText, "VirtualTimeProvider", $"#{Items}",
                $"All {ItemsProcessed} items completed · virtual time {ShortClock} · {InjectedFaults} faults recovered {Recovered}");
            UpdateTimeline(monitor);
            UpdateAssertions();
        }

        FinishRun();
    }

    protected override Task RunLibraryDemoAsync(CancellationToken cancellationToken) =>
        RunMonitoredAsync((ct, monitor) => DemoExecutor.RunTestingAsync(
            ct,
            new TestingRunOptions(
                Scenario,
                Items,
                MaxConcurrency,
                ChaosEnabled ? FailureRatePercent / 100.0 : 0,
                ArtificialDelayMs,
                VirtualDelaySeconds,
                FakeChannelCapacity,
                AsserterLimit),
            monitor), cancellationToken);
}
