using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
    private int _tick;
    private TimeSpan _clock;
    private int _lastFaults;
    private int _lastWritten;
    private int _lastPeak;
    private bool _halfLogged;
    private bool _startLogged;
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
    private string _scenario = "Retry with virtual time";
    [ObservableProperty]
    private int _items = 100;
    [ObservableProperty]
    private int _maxConcurrency = 5;
    [ObservableProperty]
    private int _virtualDelaySeconds = 10;
    [ObservableProperty]
    private int _artificialDelayMs = 50;
    [ObservableProperty]
    private bool _chaosEnabled = true;
    [ObservableProperty]
    private double _failureRatePercent = 30;
    [ObservableProperty]
    private int _fakeChannelCapacity = 10;
    [ObservableProperty]
    private int _asserterLimit = 5;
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

    public IReadOnlyList<string> Scenarios { get; } = ["Retry with virtual time", "Chaos failure storm", "Bounded channel backpressure"];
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
        $"var chaos = new ChaosInjector(failureRate: {Math.Clamp(ChaosEnabled ? FailureRatePercent / 100.0 : 0, 0, 1):0.##}, artificialDelay: TimeSpan.FromMilliseconds({ArtificialDelayMs}));",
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
        UpdateAssertions();
    }

    partial void OnChannelWrittenChanged(int value)
    {
        OnPropertyChanged(nameof(ChannelText));
        OnPropertyChanged(nameof(ChannelBuffered));
        UpdateAssertions();
    }

    partial void OnChannelReadChanged(int value)
    {
        OnPropertyChanged(nameof(ChannelText));
        OnPropertyChanged(nameof(ChannelBuffered));
        UpdateAssertions();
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

        Items = 100;
        switch (value)
        {
            case "Chaos failure storm":
                MaxConcurrency = 8;
                VirtualDelaySeconds = 10;
                ArtificialDelayMs = 100;
                ChaosEnabled = true;
                FailureRatePercent = 70;
                FakeChannelCapacity = 10;
                AsserterLimit = 8;
            break;
            case "Bounded channel backpressure":
                MaxConcurrency = 8;
                VirtualDelaySeconds = 10;
                ArtificialDelayMs = 10;
                ChaosEnabled = true;
                FailureRatePercent = 10;
                FakeChannelCapacity = 3;
                AsserterLimit = 8;
            break;
            default:
                MaxConcurrency = 5;
                VirtualDelaySeconds = 10;
                ArtificialDelayMs = 50;
                ChaosEnabled = true;
                FailureRatePercent = 30;
                FakeChannelCapacity = 10;
                AsserterLimit = 5;
            break;
        }

        OnReset();
    }

    // ReSharper restore UnusedParameterInPartialMethod

    [RelayCommand]
    private void AdvanceClock(string amount)
    {
        var seconds = amount switch { "+1" => 1, "+10" => 10, "+60" => 60, _ => Math.Max(1, VirtualDelaySeconds) };
        _clock += TimeSpan.FromSeconds(seconds);
        ApplyVirtualTime();
        AddEvent(
            "VirtualTimeProvider",
            "#" + Math.Min(Items, ItemsProcessed + 1),
            amount == "next"
                ? $"Advanced to next scheduled event (+{seconds} s)"
                : $"Advanced +{seconds} s · scheduled timers fired deterministically");
    }

    private void ApplyVirtualTime()
    {
        UpdateClock();
        var virtualDelay = Math.Max(1, VirtualDelaySeconds);
        var processed = (int)Math.Floor(_clock.TotalSeconds / virtualDelay * Math.Max(1, MaxConcurrency));
        ItemsProcessed = Math.Min(Items, Math.Max(processed, ItemsProcessed));
        var rate = ChaosEnabled ? FailureRatePercent / 100.0 : 0;
        InjectedFaults = Math.Min(ItemsProcessed, (int)Math.Round(ItemsProcessed * rate));
        Recovered = InjectedFaults;

        var active = ItemsProcessed >= Items ? 0 : Math.Min(MaxConcurrency, Math.Max(1, Items - ItemsProcessed));
        CurrentConcurrency = ItemsProcessed > 0 || IsRunning ? Math.Min(MaxConcurrency, Math.Max(1, active)) : 0;
        if (ItemsProcessed >= Items) CurrentConcurrency = 0;
        MaxObservedConcurrency = Math.Max(MaxObservedConcurrency, Math.Min(MaxConcurrency, Math.Max(0, ItemsProcessed)));
        if (MaxObservedConcurrency == 0 && IsRunning) MaxObservedConcurrency = Math.Min(MaxConcurrency, Math.Max(1, Items));
        Violations = MaxObservedConcurrency > AsserterLimit ? 1 : 0;

        var capacity = Math.Max(1, FakeChannelCapacity);
        ChannelWritten = Math.Min(ItemsProcessed, 30 + capacity);
        var buffered = Math.Min(capacity, ChannelWritten / Math.Max(1, MaxConcurrency));
        ChannelRead = Math.Max(0, ChannelWritten - buffered);

        UpdateTimeline();
        UpdateAssertions();
        OnPropertyChanged(nameof(ChannelBuffered));
        OnPropertyChanged(nameof(ChannelText));
        OnPropertyChanged(nameof(PeakText));
        OnPropertyChanged(nameof(ViolationsText));
        OnPropertyChanged(nameof(ConcurrencyText));
        OnPropertyChanged(nameof(AssertionHeld));
        OnPropertyChanged(nameof(AssertionStateText));
        OnPropertyChanged(nameof(ConcurrencyInvariantText));
    }

    private void UpdateAssertions()
    {
        Assertions.Clear();
        Add($"{ConcurrencyInvariantText}", AssertionHeld);
        Add(ItemsProcessed >= Items ? $"{Items} items completed at virtual time {ShortClock}" : $"{ItemsProcessed}/{Items} items processed at virtual time {ShortClock}", ItemsProcessed >= Items);
        Add($"FakeChannel capacity {FakeChannelCapacity} respected (buffered {ChannelBuffered})", ChannelBuffered <= FakeChannelCapacity);
        Add($"ChaosInjector rate {(ChaosEnabled ? FailureRatePercent : 0):0}% · {InjectedFaults} faults injected · {Recovered} recovered", true);
        Add($"Scenario: {Scenario}", true);
        return;

        void Add(string text, bool passed) => Assertions.Add(new TestAssertionRow($"{(passed ? "✓" : "✗")} {text}", passed));
    }

    private void UpdateTimeline()
    {
        TimelineRows.Clear();
        if (!_startLogged) return;

        TimelineRows.Add(new TestTimelineRow { Time = "00:00", Label = $"Start ({Items})", Kind = "neutral" });
        if (InjectedFaults > 0)
        {
            var t = TimeSpan.FromSeconds(Math.Max(1, VirtualDelaySeconds));
            TimelineRows.Add(new TestTimelineRow { Time = t.ToString(@"mm\:ss", CultureInfo.InvariantCulture), Label = $"Chaos fault #{InjectedFaults}", Kind = "warn" });
        }

        if (Recovered > 0)
        {
            var t = TimeSpan.FromSeconds(Math.Max(1, VirtualDelaySeconds * 2));
            TimelineRows.Add(new TestTimelineRow { Time = t.ToString(@"mm\:ss", CultureInfo.InvariantCulture), Label = $"Retry +{VirtualDelaySeconds} s", Kind = "cyan" });
        }

        if (ItemsProcessed > 0)
        {
            TimelineRows.Add(new TestTimelineRow
            {
                Time = TimeSpan.FromSeconds(VirtualDelaySeconds * Math.Min(10, Math.Max(1, ItemsProcessed / Math.Max(1, MaxConcurrency)))).ToString(@"mm\:ss", CultureInfo.InvariantCulture),
                Label = $"{ItemsProcessed}/{Items} verified",
                Kind = ItemsProcessed >= Items ? "success" : "neutral"
            });
        }
    }

    private void AddEvent(string component, string item, string detail)
    {
        EventRows.Insert(0, new TestEventRow(ClockText, component, item, detail));
        while (EventRows.Count > 30) EventRows.RemoveAt(EventRows.Count - 1);
        OnPropertyChanged(nameof(HasNoEvents));
        OnPropertyChanged(nameof(HasEvents));
    }

    private void UpdateClock()
    {
        ClockText = _clock.ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture);
        ShortClock = _clock.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
    }

    protected override void OnReset()
    {
        _clock = TimeSpan.Zero;
        _tick = 0;
        _lastFaults = 0;
        _lastWritten = 0;
        _lastPeak = 0;
        _halfLogged = false;
        _startLogged = false;
        ItemsProcessed = 0;
        InjectedFaults = 0;
        Recovered = 0;
        CurrentConcurrency = 0;
        MaxObservedConcurrency = 0;
        Violations = 0;
        ChannelWritten = 0;
        ChannelRead = 0;
        EventRows.Clear();
        TimelineRows.Clear();
        SelectedTab = 0;
        UpdateClock();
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
        _startLogged = true;
        AddEvent("VirtualTimeProvider", "#1", $"Bench started · scenario \"{Scenario}\" · {Items} items · virtual delay {VirtualDelaySeconds} s · max concurrency {MaxConcurrency}");
        UpdateTimeline();
        UpdateAssertions();
    }

    protected override void OnTick()
    {
        _tick++;
        if (_tick % 2 != 0) return;

        _clock += TimeSpan.FromSeconds(Math.Max(1, VirtualDelaySeconds));
        ApplyVirtualTime();

        if (InjectedFaults > _lastFaults)
        {
            _lastFaults = InjectedFaults;
            AddEvent("ChaosInjector", "#" + Math.Min(Items, ItemsProcessed), $"Injected ChaosException ({FailureRatePercent:0}% rate, {ArtificialDelayMs} ms delay) · {InjectedFaults} total");
        }

        if (ChannelWritten > _lastWritten + 0)
        {
            var previous = _lastWritten;
            _lastWritten = ChannelWritten;
            if (previous == 0 || ChannelWritten - previous >= Math.Max(1, MaxConcurrency))
                AddEvent("FakeChannel<int>", "#" + Math.Min(Items, ItemsProcessed), $"Written {ChannelWritten} · Read {ChannelRead} · Buffered {ChannelBuffered} / {FakeChannelCapacity}");
        }

        if (!_halfLogged && ItemsProcessed >= Items / 2)
        {
            _halfLogged = true;
            AddEvent("ConcurrencyAsserter", "#" + ItemsProcessed, $"Peak observed concurrency {MaxObservedConcurrency} (limit {AsserterLimit})");
        }

        if (MaxObservedConcurrency > _lastPeak)
        {
            _lastPeak = MaxObservedConcurrency;
            if (_halfLogged) AddEvent("ConcurrencyAsserter", "#" + Math.Min(Items, ItemsProcessed), $"Peak observed concurrency {MaxObservedConcurrency}");
        }

        UpdateAssertions();
        if (ItemsProcessed < Items)
            return;

        AddEvent("VirtualTimeProvider", $"#{Items}", $"All {Items} items completed at virtual time {ShortClock} · all scheduled timers fired");
        FinishRun();
    }

    protected override Task RunLibraryDemoAsync(CancellationToken cancellationToken) =>
        DemoExecutor.RunTestingAsync(
            cancellationToken,
            new TestingRunOptions(
                Scenario,
                Items,
                MaxConcurrency,
                ChaosEnabled ? FailureRatePercent / 100.0 : 0,
                ArtificialDelayMs,
                VirtualDelaySeconds,
                FakeChannelCapacity,
                AsserterLimit
            )
        );
}
