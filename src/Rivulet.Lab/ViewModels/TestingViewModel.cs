using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public sealed record TestEventRow(string VirtualTime, string Component, string Item, string Event);

public partial class TestingViewModel : DemoViewModelBase
{
    private int _tick;
    private TimeSpan _clock;
    public override string PackageKey => "Testing";
    public override string PackageLabel => "Rivulet.Testing";
    public override string ScreenTitle => "Deterministic virtual-time test bench";
    public override string ScreenSubtitle => "Zero-flake test harness with VirtualTimeProvider, ChaosInjector, ConcurrencyAsserter, and FakeChannel.";
    public override string InfoText => "Rivulet.Testing provides deterministic building blocks: VirtualTimeProvider advances time instantly, ChaosInjector injects failures and delays, ConcurrencyAsserter verifies parallelism ceilings, and FakeChannel tracks bounded channel capacity.";

    [ObservableProperty] private string _clockText = "00:00:00.000";
    [ObservableProperty] private string _shortClock = "00:00:00";
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private string _scenario = "Retry with virtual time";
    [ObservableProperty] private int _items = 100;
    [ObservableProperty] private int _maxConcurrency = 5;
    [ObservableProperty] private int _virtualDelaySeconds = 10;
    [ObservableProperty] private int _artificialDelayMs = 50;
    [ObservableProperty] private bool _chaosEnabled = true;
    [ObservableProperty] private double _failureRatePercent = 30;
    [ObservableProperty] private int _fakeChannelCapacity = 10;
    [ObservableProperty] private int _asserterLimit = 5;
    [ObservableProperty] private int _itemsProcessed;
    [ObservableProperty] private int _injectedFaults;
    [ObservableProperty] private int _recovered;
    [ObservableProperty] private int _currentConcurrency;
    [ObservableProperty] private int _maxObservedConcurrency;
    [ObservableProperty] private int _violations;
    [ObservableProperty] private int _channelWritten;
    [ObservableProperty] private int _channelRead;

    public IReadOnlyList<string> Scenarios { get; } = ["Retry with virtual time", "Chaos failure storm", "Bounded channel backpressure"];
    public string ItemsText => $"{ItemsProcessed} / {Items}";
    public string ChaosRateText => string.Format(CultureInfo.InvariantCulture, "{0:0}%", ChaosEnabled ? FailureRatePercent : 0);
    public string ChaosDetail => string.Format(CultureInfo.InvariantCulture, "{0} faults · {1} ms", InjectedFaults, ArtificialDelayMs);
    public string ConcurrencyText => $"{CurrentConcurrency} / {MaxObservedConcurrency} ✓";
    public string ViolationsText => $"{Violations} violations";
    public string PeakText => $"Peak observed: {MaxObservedConcurrency}";
    public string ChannelText => $"Written {ChannelWritten} · Read {ChannelRead} · Buffered {ChannelBuffered}";
    public int ChannelBuffered => Math.Max(0, ChannelWritten - ChannelRead);
    public string FailureRateBadge => string.Format(CultureInfo.InvariantCulture, "{0:0}% failure rate", ChaosEnabled ? FailureRatePercent : 0);
    public bool AssertionHeld => Violations == 0;
    public string AssertionStateText => AssertionHeld ? "Invariant held" : "Invariant violated";
    public string ConcurrencyInvariantText => AssertionHeld ? $"Max concurrency ≤ {AsserterLimit} ✓" : $"Max concurrency > {AsserterLimit} ✗";
    public string ChannelCapacityText => $"Capacity {FakeChannelCapacity}";
    public ObservableCollection<TestEventRow> EventRows { get; } = [];

    public TestingViewModel() => OnReset();

    partial void OnClockTextChanged(string value) { }
    partial void OnItemsChanged(int value) { OnPropertyChanged(nameof(ItemsText)); }
    partial void OnItemsProcessedChanged(int value) => OnPropertyChanged(nameof(ItemsText));
    partial void OnInjectedFaultsChanged(int value) => OnPropertyChanged(nameof(ChaosDetail));
    partial void OnArtificialDelayMsChanged(int value) => OnPropertyChanged(nameof(ChaosDetail));
    partial void OnFailureRatePercentChanged(double value) { OnPropertyChanged(nameof(ChaosRateText)); OnPropertyChanged(nameof(FailureRateBadge)); }
    partial void OnChaosEnabledChanged(bool value) { OnPropertyChanged(nameof(ChaosRateText)); OnPropertyChanged(nameof(FailureRateBadge)); }
    partial void OnCurrentConcurrencyChanged(int value) => OnPropertyChanged(nameof(ConcurrencyText));
    partial void OnMaxObservedConcurrencyChanged(int value)
    {
        OnPropertyChanged(nameof(ConcurrencyText)); OnPropertyChanged(nameof(PeakText));
        OnPropertyChanged(nameof(ViolationsText)); OnPropertyChanged(nameof(AssertionHeld));
        OnPropertyChanged(nameof(AssertionStateText)); OnPropertyChanged(nameof(ConcurrencyInvariantText));
    }
    partial void OnViolationsChanged(int value)
    {
        OnPropertyChanged(nameof(ViolationsText)); OnPropertyChanged(nameof(AssertionHeld));
        OnPropertyChanged(nameof(AssertionStateText)); OnPropertyChanged(nameof(ConcurrencyInvariantText));
    }
    partial void OnFakeChannelCapacityChanged(int value) => OnPropertyChanged(nameof(ChannelCapacityText));
    partial void OnChannelWrittenChanged(int value) { OnPropertyChanged(nameof(ChannelText)); OnPropertyChanged(nameof(ChannelBuffered)); }
    partial void OnChannelReadChanged(int value) { OnPropertyChanged(nameof(ChannelText)); OnPropertyChanged(nameof(ChannelBuffered)); }
    partial void OnAsserterLimitChanged(int value)
    {
        OnPropertyChanged(nameof(ConcurrencyInvariantText));
        if (MaxObservedConcurrency > 0) Violations = MaxObservedConcurrency > AsserterLimit ? 1 : 0;
    }

    [RelayCommand]
    private void AdvanceClock(string amount)
    {
        var seconds = amount switch { "+1" => 1, "+10" => 10, "+60" => 60, _ => Math.Max(1, VirtualDelaySeconds) };
        _clock += TimeSpan.FromSeconds(seconds);
        ApplyVirtualTime();
        AddEvent("VirtualTimeProvider", "#" + Math.Min(Items, ItemsProcessed + 1),
            amount == "next" ? $"Advanced to next scheduled event (+{seconds} s)" : $"Advanced +{seconds} s · scheduled timers fired deterministically");
    }

    private void ApplyVirtualTime()
    {
        UpdateClock();
        ItemsProcessed = Math.Min(Items, (int)(_clock.TotalSeconds / Math.Max(1, VirtualDelaySeconds / 10.0)));
        var rate = ChaosEnabled ? FailureRatePercent / 100.0 : 0;
        InjectedFaults = Math.Min(ItemsProcessed, (int)Math.Round(ItemsProcessed * rate));
        Recovered = InjectedFaults;
        CurrentConcurrency = ItemsProcessed >= Items ? 0 : Math.Min(MaxConcurrency, Math.Max(1, ItemsProcessed));
        MaxObservedConcurrency = Math.Max(MaxObservedConcurrency, Math.Min(MaxConcurrency, Math.Max(1, ItemsProcessed)));
        Violations = MaxObservedConcurrency > AsserterLimit ? 1 : 0;
        ChannelWritten = Math.Min(ItemsProcessed * 2, 30);
        ChannelRead = Math.Max(0, ChannelWritten - Math.Min(FakeChannelCapacity, ChannelWritten / 4));
        OnPropertyChanged(nameof(ChannelBuffered));
        OnPropertyChanged(nameof(ChannelText));
        OnPropertyChanged(nameof(PeakText));
        OnPropertyChanged(nameof(ViolationsText));
        OnPropertyChanged(nameof(ConcurrencyText));
        OnPropertyChanged(nameof(AssertionHeld));
        OnPropertyChanged(nameof(AssertionStateText));
    }

    private void AddEvent(string component, string item, string detail)
    {
        EventRows.Insert(0, new TestEventRow(ClockText, component, item, detail));
        while (EventRows.Count > 30) EventRows.RemoveAt(EventRows.Count - 1);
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
        ItemsProcessed = 0;
        InjectedFaults = 0;
        Recovered = 0;
        CurrentConcurrency = 0;
        MaxObservedConcurrency = 0;
        Violations = 0;
        ChannelWritten = 0;
        ChannelRead = 0;
        EventRows.Clear();
        SelectedTab = 0;
        UpdateClock();
        OnPropertyChanged(nameof(ChannelBuffered));
        OnPropertyChanged(nameof(ChannelText));
        OnPropertyChanged(nameof(PeakText));
        OnPropertyChanged(nameof(ViolationsText));
        OnPropertyChanged(nameof(ConcurrencyText));
        OnPropertyChanged(nameof(AssertionHeld));
        OnPropertyChanged(nameof(AssertionStateText));
        OnPropertyChanged(nameof(ConcurrencyInvariantText));
    }

    protected override void OnStarted() => OnReset();

    protected override void OnTick()
    {
        _tick++;
        if (_tick % 2 != 0) return;
        _clock += TimeSpan.FromSeconds(Math.Max(1, VirtualDelaySeconds / 10));
        ApplyVirtualTime();
        if (InjectedFaults > 0 && EventRows.Count == 0)
            AddEvent("ChaosInjector", "#68", $"Injected TransientTimeoutException ({FailureRatePercent:0}% rate, {ArtificialDelayMs} ms delay)");
        if (ItemsProcessed >= Items)
            FinishRun();
    }

    protected override Task RunLibraryDemoAsync(CancellationToken cancellationToken) =>
        DemoExecutor.RunTestingAsync(cancellationToken, Items, MaxConcurrency, ChaosEnabled ? FailureRatePercent / 100.0 : 0, ArtificialDelayMs, VirtualDelaySeconds, FakeChannelCapacity, AsserterLimit);
}
