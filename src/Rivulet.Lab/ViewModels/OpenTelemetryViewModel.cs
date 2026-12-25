using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public partial class OpenTelemetryViewModel : DemoViewModelBase
{
    private int _tick;
    public override string PackageKey => "OpenTelemetry";
    public override string PackageLabel => "Rivulet.Diagnostics.OpenTelemetry";
    public override string ScreenTitle => "Trace how each item moves through Rivulet";
    public override string ScreenSubtitle => "Distributed Activity spans and Meter histograms exported over OTLP gRPC with per-item retry and fault tags.";
    public override string InfoText => "WithOpenTelemetryTracing wraps each operator in a Rivulet.<Operation> Activity and creates Rivulet.<Operation>.Item child spans. Retry, circuit-breaker, and adaptive-concurrency events are recorded as Activity events and tags, while RivuletMetricsExporter bridges EventCounters to Meter instruments.";

    [ObservableProperty] private string _operation = "FetchUrls";
    [ObservableProperty] private string _exportTarget = "OTLP · localhost:4317";
    [ObservableProperty] private bool _tracing = true;
    [ObservableProperty] private bool _retryEvents = true;
    [ObservableProperty] private bool _circuitEvents = true;
    [ObservableProperty] private bool _adaptiveEvents = true;
    [ObservableProperty] private int _items = 120;
    [ObservableProperty] private int _concurrency = 8;
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private double _traceDuration;
    [ObservableProperty] private int _itemsTraced;
    [ObservableProperty] private int _spanEvents;
    [ObservableProperty] private int _retries;
    [ObservableProperty] private int _errorSpans;

    public IReadOnlyList<string> ExportTargets { get; } = ["OTLP · localhost:4317", "Jaeger · http://localhost:14268", "Prometheus · :9090/metrics"];
    public string ActiveTraceMeta => TraceDuration > 0
        ? $"Rivulet.{Operation}  {TraceDuration:0.0} s · {ItemsTraced + 1} spans"
        : $"Rivulet.{Operation}  —";
    public string ItemsTracedText => ItemsTraced.ToString();
    public string SpanEventsText => SpanEvents > 0 ? $"{Retries} retries · {SpanEvents} state events" : "—";
    public string ErrorSpansText => ErrorSpans.ToString();
    public string ErrorSpanPercent => string.Format(CultureInfo.InvariantCulture, "{0:0.0}%", Items > 0 ? ErrorSpans * 100.0 / Items : 0);
    public string EventCountText => SpanEvents.ToString();
    public string TraceName => $"Rivulet.{Operation}";
    public string WorkersCaption => $"{Concurrency} workers";
    public string RecentTraceMeta => ItemsTraced > 0
        ? $"{ItemsTraced} items · {TraceDuration:0.0} s · {ErrorSpans} err"
        : "No trace yet — press Run";
    public string MetricsStartedText => ItemsTraced.ToString();
    public string MetricsCompletedText => Math.Max(0, ItemsTraced - ErrorSpans).ToString();
    public string MetricsRetriesText => Retries.ToString();
    public string MetricsFailuresText => ErrorSpans.ToString();
    public string MetricsErrorRateText => string.Format(CultureInfo.InvariantCulture, "{0:0.000}", ItemsTraced > 0 ? ErrorSpans / (double)ItemsTraced : 0);

    public OpenTelemetryViewModel() => OnReset();

    protected override void OnReset()
    {
        _tick = 0;
        TraceDuration = 0;
        ItemsTraced = 0;
        SpanEvents = 0;
        Retries = 0;
        ErrorSpans = 0;
        SelectedTab = 0;
        NotifyComputed();
    }

    protected override void OnStarted()
    {
        OnReset();
        NotifyComputed();
    }

    protected override void OnTick()
    {
        if (ItemsTraced >= Items)
        {
            FinishRun();
            return;
        }
        _tick++;
        TraceDuration = _tick * 0.1;
        ItemsTraced = Math.Min(Items, ItemsTraced + Math.Max(1, Concurrency / 2));
        if (ItemsTraced >= Items / 4 && Retries == 0)
        {
            Retries = 7;
            SpanEvents = AdaptiveEvents && CircuitEvents ? 2 : AdaptiveEvents || CircuitEvents ? 1 : 0;
        }
        if (ErrorSpans == 0 && ItemsTraced >= Items / 2) ErrorSpans = (int)Math.Max(1, Math.Round(Items * 0.025));
        NotifyComputed();
        if (ItemsTraced >= Items) FinishRun();
    }

    private void NotifyComputed()
    {
        OnPropertyChanged(nameof(ActiveTraceMeta));
        OnPropertyChanged(nameof(ItemsTracedText));
        OnPropertyChanged(nameof(SpanEventsText));
        OnPropertyChanged(nameof(ErrorSpansText));
        OnPropertyChanged(nameof(ErrorSpanPercent));
        OnPropertyChanged(nameof(EventCountText));
        OnPropertyChanged(nameof(TraceName));
        OnPropertyChanged(nameof(RecentTraceMeta));
        OnPropertyChanged(nameof(MetricsStartedText));
        OnPropertyChanged(nameof(MetricsCompletedText));
        OnPropertyChanged(nameof(MetricsRetriesText));
        OnPropertyChanged(nameof(MetricsFailuresText));
        OnPropertyChanged(nameof(MetricsErrorRateText));
    }

    partial void OnConcurrencyChanged(int value) => OnPropertyChanged(nameof(WorkersCaption));
    partial void OnOperationChanged(string value) => NotifyComputed();
    partial void OnTraceDurationChanged(double value) => NotifyComputed();
    partial void OnItemsChanged(int value) => NotifyComputed();
    partial void OnItemsTracedChanged(int value) => NotifyComputed();
    partial void OnSpanEventsChanged(int value) => NotifyComputed();
    partial void OnRetriesChanged(int value) => NotifyComputed();
    partial void OnErrorSpansChanged(int value) => NotifyComputed();
    partial void OnRetryEventsChanged(bool value) => NotifyComputed();
    partial void OnCircuitEventsChanged(bool value) => NotifyComputed();
    partial void OnAdaptiveEventsChanged(bool value) => NotifyComputed();

    protected override Task RunLibraryDemoAsync(CancellationToken ct) =>
        DemoExecutor.RunOpenTelemetryAsync(ct, Operation, Items, Concurrency, Tracing, RetryEvents, CircuitEvents, AdaptiveEvents);
}
