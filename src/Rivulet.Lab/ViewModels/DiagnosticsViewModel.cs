using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public sealed record AggregatorRow(string Metric, string Min, string Avg, string Max, string Cur);

public partial class DiagnosticsViewModel : DemoViewModelBase
{
    private int _tick;
    public override string PackageKey => "Diagnostics";
    public override string PackageLabel => "Rivulet.Diagnostics";
    public override string ScreenTitle => "Metric listeners, aggregation, Prometheus and health";
    public override string ScreenSubtitle => "Live EventCounters streamed through DiagnosticsBuilder to console, rotating file, JSON, Prometheus, and health probes.";
    public override string InfoText => "Rivulet publishes EventCounters through RivuletEventSource. DiagnosticsBuilder attaches listeners — console, rotating file, structured JSON, Prometheus, and MetricsAggregator — while RivuletHealthCheck evaluates thresholds.";

    [ObservableProperty] private int _items = 120;
    [ObservableProperty] private int _concurrency = 8;
    [ObservableProperty] private double _failureRate = 5;
    [ObservableProperty] private int _started;
    [ObservableProperty] private int _completed;
    [ObservableProperty] private int _retries;
    [ObservableProperty] private int _throttles;
    [ObservableProperty] private int _drainEvents;
    [ObservableProperty] private int _failures;
    [ObservableProperty] private double _aggregatorItemsPerSec;
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private bool _isConsoleOn = true;
    [ObservableProperty] private bool _isFileOn = true;
    [ObservableProperty] private bool _isJsonOn = true;
    [ObservableProperty] private bool _isPrometheusOn = true;
    [ObservableProperty] private bool _isAggregatorOn = true;
    [ObservableProperty] private double _maxErrorRate = 10;
    [ObservableProperty] private int _maxFailureCount = 1000;
    [ObservableProperty] private string _filePath = "metrics.log";
    [ObservableProperty] private int _rotateMb = 10;
    [ObservableProperty] private string _jsonPath = "metrics.json";
    [ObservableProperty] private int _aggregationWindowSeconds = 10;

    public string CompletedText => Completed.ToString();
    public string CompletedPercentText => string.Format(CultureInfo.InvariantCulture, "{0:0.0}%", Items > 0 ? Completed * 100.0 / Items : 0);
    public double ErrorRate => Items > 0 ? Failures * 100.0 / Items : 0;
    public string ErrorRateText => string.Format(CultureInfo.InvariantCulture, "{0:0.0}% error rate", ErrorRate);
    public bool IsHealthy => ErrorRate <= MaxErrorRate && Failures <= MaxFailureCount;
    public bool IsUnhealthy => !IsHealthy;
    public string HealthText => IsHealthy ? "Healthy" : "Unhealthy";
    public string HealthyThresholdText => $"{(IsHealthy ? "Healthy" : "Unhealthy")} (<{MaxErrorRate:0}%)";
    public string ErrorRateGaugeText => string.Format(CultureInfo.InvariantCulture, "{0:0.0}% / {1:0}%", ErrorRate, MaxErrorRate);
    public string FailureGaugeText => $"{Failures} / {MaxFailureCount}";
    public int ActiveSinks => (IsConsoleOn ? 1 : 0) + (IsFileOn ? 1 : 0) + (IsJsonOn ? 1 : 0) + (IsPrometheusOn ? 1 : 0) + (IsAggregatorOn ? 1 : 0);
    public string SinksText => $"{ActiveSinks} active sinks · 0 dropped";
    public string RateSummary => $"{FailureRate:0}% fault rate";
    public string RetriesThrottlesText => $"{Retries} retries · {Throttles} throttles";
    public string FilesizeText => $"{FilePath} · rotate {RotateMb} MB";
    public string JsonFileText => JsonPath;
    public string AggregatorTitle => $"MetricsAggregator ({AggregationWindowSeconds} s)";

    public ObservableCollection<AggregatorRow> AggregatorRows { get; } = [];

    public string PrometheusPreview =>
        "# HELP rivulet_items_started Total items started by Rivulet operators\n" +
        "# TYPE rivulet_items_started counter\n" +
        $"rivulet_items_started {Started}\n" +
        "# HELP rivulet_items_completed Total items completed successfully\n" +
        "# TYPE rivulet_items_completed counter\n" +
        $"rivulet_items_completed {Completed}\n" +
        "# HELP rivulet_retries_total Total retry attempts executed\n" +
        "# TYPE rivulet_retries_total counter\n" +
        $"rivulet_retries_total {Retries}\n" +
        "# HELP rivulet_failures_total Total failed items\n" +
        "# TYPE rivulet_failures_total counter\n" +
        $"rivulet_failures_total {Failures}\n" +
        "# HELP rivulet_throttle_events Total backpressure throttle events\n" +
        "# TYPE rivulet_throttle_events counter\n" +
        $"rivulet_throttle_events {Throttles}";

    public string JsonPreview =>
        $"{{\"timestamp\":\"{DateTime.Now:yyyy-MM-ddTHH:mm:ssZ}\",\"items-started\":{Started},\"items-completed\":{Completed},\"total-retries\":{Retries},\"total-failures\":{Failures}}}";

    public string ConsolePreview =>
        $"[{DateTime.Now:HH:mm:ss}] items-started={Started} items-completed={Completed} total-retries={Retries} total-failures={Failures} throttle-events={Throttles} drain-events={DrainEvents}";

    public DiagnosticsViewModel() => OnReset();

    protected override void OnReset()
    {
        _tick = 0;
        Started = 0;
        Completed = 0;
        Retries = 0;
        Throttles = 0;
        Failures = 0;
        DrainEvents = 0;
        AggregatorItemsPerSec = 0;
        AggregatorRows.Clear();
        UpdateAggregatorRows();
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
        if (Completed >= Items)
        {
            FinishRun();
            return;
        }
        _tick++;
        if (_tick % 2 != 0) return;
        Completed = Math.Min(Items, Completed + Math.Max(1, Concurrency / 2));
        Started = Math.Min(Items, Completed + (Completed < Items ? Math.Min(Concurrency, Items - Completed) : 0));
        var faultEvery = Math.Max(2, (int)Math.Round(100.0 / Math.Max(1, FailureRate)));
        if (Completed % faultEvery == 0 && Failures < Items)
        {
            Failures++;
            Retries += 1 + (Completed % 2);
        }
        if (FailureRate > 0 && Completed % Math.Max(5, faultEvery * 2) == 0 && Throttles < Items)
            Throttles++;
        AggregatorItemsPerSec = Completed / Math.Max(0.1, _tick * 0.1);
        UpdateAggregatorRows();
        if (Completed >= Items && DrainEvents == 0) DrainEvents = 1;
        if (Completed >= Items) FinishRun();
        NotifyComputed();
    }

    private void UpdateAggregatorRows()
    {
        AggregatorRows.Clear();
        var cur = AggregatorItemsPerSec;
        AggregatorRows.Add(new AggregatorRow("items/s", "0", $"{cur * 0.8:0.0}", $"{Math.Max(cur, cur * 1.1):0.0}", $"{cur:0.0}"));
        AggregatorRows.Add(new AggregatorRow("latency ms", "0", "0", "0", "0"));
        AggregatorRows.Add(new AggregatorRow("active", "0", "0", "0", "0"));
    }

    private void NotifyComputed()
    {
        OnPropertyChanged(nameof(CompletedText));
        OnPropertyChanged(nameof(CompletedPercentText));
        OnPropertyChanged(nameof(ErrorRate));
        OnPropertyChanged(nameof(ErrorRateText));
        OnPropertyChanged(nameof(IsHealthy));
        OnPropertyChanged(nameof(IsUnhealthy));
        OnPropertyChanged(nameof(HealthText));
        OnPropertyChanged(nameof(HealthyThresholdText));
        OnPropertyChanged(nameof(ErrorRateGaugeText));
        OnPropertyChanged(nameof(FailureGaugeText));
        OnPropertyChanged(nameof(ActiveSinks));
        OnPropertyChanged(nameof(SinksText));
        OnPropertyChanged(nameof(RateSummary));
        OnPropertyChanged(nameof(RetriesThrottlesText));
        OnPropertyChanged(nameof(PrometheusPreview));
        OnPropertyChanged(nameof(JsonPreview));
        OnPropertyChanged(nameof(ConsolePreview));
        OnPropertyChanged(nameof(FilesizeText));
        OnPropertyChanged(nameof(JsonFileText));
        OnPropertyChanged(nameof(AggregatorTitle));
    }

    partial void OnCompletedChanged(int value) => NotifyComputed();
    partial void OnRetriesChanged(int value) => NotifyComputed();
    partial void OnThrottlesChanged(int value) => NotifyComputed();
    partial void OnFailuresChanged(int value) => NotifyComputed();
    partial void OnItemsChanged(int value) => NotifyComputed();
    partial void OnStartedChanged(int value) => NotifyComputed();
    partial void OnConcurrencyChanged(int value) => NotifyComputed();
    partial void OnFailureRateChanged(double value) => NotifyComputed();
    partial void OnMaxErrorRateChanged(double value) => NotifyComputed();
    partial void OnMaxFailureCountChanged(int value) => NotifyComputed();
    partial void OnFilePathChanged(string value) => NotifyComputed();
    partial void OnRotateMbChanged(int value) => NotifyComputed();
    partial void OnJsonPathChanged(string value) => NotifyComputed();
    partial void OnAggregationWindowSecondsChanged(int value) => NotifyComputed();
    partial void OnIsConsoleOnChanged(bool value) => NotifyComputed();
    partial void OnIsFileOnChanged(bool value) => NotifyComputed();
    partial void OnIsJsonOnChanged(bool value) => NotifyComputed();
    partial void OnIsPrometheusOnChanged(bool value) => NotifyComputed();
    partial void OnIsAggregatorOnChanged(bool value) => NotifyComputed();

    protected override Task RunLibraryDemoAsync(CancellationToken ct) =>
        DemoExecutor.RunDiagnosticsAsync(ct, Items, Concurrency, FailureRate, IsConsoleOn, IsFileOn, IsJsonOn, IsPrometheusOn, IsAggregatorOn, AggregationWindowSeconds, MaxErrorRate, MaxFailureCount);
}
