using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public sealed record AggregatorRow(
    string Metric,
    string Min,
    string Avg,
    string Max,
    string Cur
);

public sealed class ListenerCardRow(string name, string caption, bool isOn)
{
    public string Name { get; } = name;
    public string Caption { get; } = caption;
    public bool IsOn { get; } = isOn;
    public bool IsOff => !IsOn;
}

public sealed partial class DiagnosticsViewModel : DemoViewModelBase
{
    private int _tick;
    private readonly Queue<double> _throughputSamples = new();
    private readonly Queue<double> _latencySamples = new();
    private readonly Queue<double> _activeSamples = new();

    [ObservableProperty]
    private int _items = DiagnosticsRunOptions.Default.Items;
    [ObservableProperty]
    private int _concurrency = DiagnosticsRunOptions.Default.Concurrency;
    [ObservableProperty]
    private double _failureRate = DiagnosticsRunOptions.Default.FailureRate;
    [ObservableProperty]
    private int _started;
    [ObservableProperty]
    private int _completed;
    [ObservableProperty]
    private int _retries;
    [ObservableProperty]
    private int _throttles;
    [ObservableProperty]
    private int _drainEvents;
    [ObservableProperty]
    private int _failures;
    [ObservableProperty]
    private int _activeWorkers;
    [ObservableProperty]
    private double _aggregatorItemsPerSec;
    [ObservableProperty]
    private int _selectedTab;
    [ObservableProperty]
    private bool _isConsoleOn = DiagnosticsRunOptions.Default.Console;
    [ObservableProperty]
    private bool _isFileOn = DiagnosticsRunOptions.Default.File;
    [ObservableProperty]
    private bool _isJsonOn = DiagnosticsRunOptions.Default.Json;
    [ObservableProperty]
    private bool _isPrometheusOn = DiagnosticsRunOptions.Default.Prometheus;
    [ObservableProperty]
    private bool _isAggregatorOn = DiagnosticsRunOptions.Default.Aggregator;
    [ObservableProperty]
    private double _maxErrorRate = DiagnosticsRunOptions.Default.MaxErrorRate;
    [ObservableProperty]
    private int _maxFailureCount = DiagnosticsRunOptions.Default.MaxFailureCount;
    [ObservableProperty]
    private string _filePath = DiagnosticsRunOptions.Default.FilePath;
    [ObservableProperty]
    private int _rotateMb = DiagnosticsRunOptions.Default.RotateMb;
    [ObservableProperty]
    private string _jsonPath = DiagnosticsRunOptions.Default.JsonPath;
    [ObservableProperty]
    private int _aggregationWindowSeconds = DiagnosticsRunOptions.Default.AggregationWindowSeconds;
    [ObservableProperty]
    private int _pollIntervalMs = DiagnosticsRunOptions.Default.PollIntervalMs;

    public override string PackageKey => "Diagnostics";
    public override string PackageLabel => "Rivulet.Diagnostics";
    public override string ScreenTitle => "Metric listeners, aggregation, Prometheus and health";
    public override string ScreenSubtitle => "Live EventCounters streamed through DiagnosticsBuilder to console, rotating file, JSON, Prometheus, and health probes.";
    public string CompletedText => Completed.ToString(CultureInfo.InvariantCulture);
    public string CompletedPercentText => string.Format(CultureInfo.InvariantCulture, "{0:0.0}%", Items > 0 ? Completed * 100.0 / Items : 0);
    public double ErrorRate => HasMetrics ? Failures * 100.0 / Math.Max(1, Started) : 0;
    public bool HasMetrics => Started > 0;
    public string ErrorRateText => string.Format(CultureInfo.InvariantCulture, "{0:0.0}% error rate", ErrorRate);
    public bool IsUnhealthy => HasMetrics && Failures >= MaxFailureCount;
    public bool IsDegraded => HasMetrics && !IsUnhealthy && ErrorRate >= MaxErrorRate;
    public bool IsHealthy => !IsUnhealthy && !IsDegraded;
    public string HealthText => IsUnhealthy ? "Unhealthy" : IsDegraded ? "Degraded" : "Healthy";

    public string HealthyThresholdText => IsUnhealthy
        ? $"Unhealthy (≥ {MaxFailureCount} failures)"
        : IsDegraded
            ? string.Format(CultureInfo.InvariantCulture, "Degraded (≥{0:0}% error rate)", MaxErrorRate)
            : string.Format(CultureInfo.InvariantCulture, "Healthy (<{0:0}% error rate)", MaxErrorRate);

    public string ErrorRateGaugeText => string.Format(CultureInfo.InvariantCulture, "{0:0.0}% / {1:0}%", ErrorRate, MaxErrorRate);
    public string FailureGaugeText => $"{Failures} / {MaxFailureCount}";
    public double ErrorRateGaugeValue => ErrorRate;
    public double ErrorRateGaugeMax => Math.Max(1, MaxErrorRate);
    public double FailureGaugeValue => Failures;
    public double FailureGaugeMax => Math.Max(1, MaxFailureCount);
    public int ActiveSinks => (IsConsoleOn ? 1 : 0) + (IsFileOn ? 1 : 0) + (IsJsonOn ? 1 : 0) + (IsPrometheusOn ? 1 : 0) + (IsAggregatorOn ? 1 : 0);
    public string SinksText => $"{ActiveSinks} active sinks · {PollIntervalMs:N0} ms poll";
    public string PollIntervalText => string.Format(CultureInfo.InvariantCulture, "{0:N0} ms poll", PollIntervalMs);
    public string RateSummary => string.Format(CultureInfo.InvariantCulture, "{0:0}% fault rate", FailureRate);
    public string RetriesThrottlesText => $"{Retries} retries · {Throttles} throttles";
    public string FilesizeText => $"{FilePath} · rotate {RotateMb} MB";
    public string JsonFileText => JsonPath;
    public string AggregatorTitle => $"MetricsAggregator ({AggregationWindowSeconds} s)";
    private string AggregatorWindowText => $"window {AggregationWindowSeconds} s";

    public ObservableCollection<AggregatorRow> AggregatorRows { get; } = [];
    public ObservableCollection<ListenerCardRow> ListenerCards { get; } = [];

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
        $"{{\"timestamp\":\"{DateTime.UtcNow.ToString(TimeFormats.UtcIso, CultureInfo.InvariantCulture)}\",\"items-started\":{Started},\"items-completed\":{Completed},\"total-retries\":{Retries},\"total-failures\":{Failures}}}";

    public string ConsolePreview =>
        $"[{DateTime.UtcNow.ToString(TimeFormats.LocalLog, CultureInfo.InvariantCulture)}] items-started={Started} items-completed={Completed} total-retries={Retries} total-failures={Failures} throttle-events={Throttles} drain-events={DrainEvents}";

    public string CodeSnippet
    {
        get
        {
            var lines = new List<string> { "using var builder = new DiagnosticsBuilder()" };
            if (IsConsoleOn) lines.Add("    .AddConsoleListener()");
            if (IsFileOn) lines.Add($"    .AddFileListener(\"{FilePath}\", maxFileSizeBytes: {Math.Max(1, RotateMb)}L * 1024 * 1024)");
            if (IsJsonOn) lines.Add($"    .AddStructuredLogListener(\"{JsonPath}\")");
            if (IsPrometheusOn) lines.Add("    .AddPrometheusExporter(out var exporter)");
            if (IsAggregatorOn) lines.Add($"    .AddMetricsAggregator(TimeSpan.FromSeconds({AggregationWindowSeconds}))");
            if (IsPrometheusOn)
                lines.Add($"    .AddHealthCheck(exporter, new RivuletHealthCheckOptions {{ ErrorRateThreshold = {Math.Clamp(MaxErrorRate, 0, 100) / 100.0:0.###}, FailureCountThreshold = {MaxFailureCount} }})");
            lines.Add("    .Build();");
            lines.Add($"// Progress/Metrics report interval: {PollIntervalMs} ms");
            return CodeText.Lines([.. lines]);
        }
    }

    internal DiagnosticsViewModel()
    {
        RefreshCards();
        OnReset();
    }

    private void RefreshCards()
    {
        var cards = new[]
        {
            new ListenerCardRow("Console", IsConsoleOn ? "stdout · EventCounter stream" : "disabled", IsConsoleOn),
            new ListenerCardRow("File", IsFileOn ? FilesizeText : "disabled", IsFileOn),
            new ListenerCardRow("Structured JSON", IsJsonOn ? $"{JsonPath} · NDJSON" : "disabled", IsJsonOn),
            new ListenerCardRow("Prometheus", IsPrometheusOn ? "Export() scrape text" : "disabled", IsPrometheusOn),
            new ListenerCardRow("MetricsAggregator", IsAggregatorOn ? AggregatorWindowText : "disabled", IsAggregatorOn)
        };
        ListenerCards.Clear();
        foreach (var c in cards)
            ListenerCards.Add(c);
    }

    protected override void OnReset()
    {
        _tick = 0;
        Started = 0;
        Completed = 0;
        Retries = 0;
        Throttles = 0;
        Failures = 0;
        DrainEvents = 0;
        ActiveWorkers = 0;
        AggregatorItemsPerSec = 0;
        _throughputSamples.Clear();
        _latencySamples.Clear();
        _activeSamples.Clear();
        AggregatorRows.Clear();
        UpdateAggregatorRows();
        RefreshCards();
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

        var step = Math.Min(Items - Completed, Math.Max(1, Concurrency / 2));
        Completed += step;
        Started = Math.Min(Items, Completed + (Completed < Items ? Math.Min(Concurrency, Items - Completed) : 0));
        ActiveWorkers = Completed >= Items ? 0 : Math.Min(Concurrency, Math.Max(1, Math.Min(Started - Completed + 1, Concurrency)));
        var faultEvery = Math.Max(2, (int)Math.Round(100.0 / Math.Max(1, FailureRate)));
        var shouldFault = FailureRate > 0 && Completed >= faultEvery && Completed / faultEvery > Failures && Failures < Items;
        if (shouldFault)
        {
            Failures++;
            Retries += 1 + (Completed % 2);
        }

        if (FailureRate > 0 && Throttles < Math.Max(1, Concurrency / 2) && Completed % Math.Max(5, faultEvery * 2) == 0 && Completed < Items)
            Throttles++;
        AggregatorItemsPerSec = Completed / Math.Max(0.1, ElapsedSeconds);

        var window = Math.Max(1, AggregationWindowSeconds * 5);
        Enqueue(_throughputSamples, AggregatorItemsPerSec, window);
        Enqueue(_latencySamples, 18 + ((Completed % 7) * 2.5) + (120.0 / Math.Max(1, Concurrency)), window);
        Enqueue(_activeSamples, ActiveWorkers, window);

        UpdateAggregatorRows();
        if (Completed >= Items && DrainEvents == 0)
            DrainEvents = 1;
        if (Completed >= Items)
            FinishRun();
        NotifyComputed();
    }

    private static void Enqueue(Queue<double> q, double value, int max)
    {
        q.Enqueue(value);
        while (q.Count > max)
            q.Dequeue();
    }

    private void UpdateAggregatorRows()
    {
        AggregatorRows.Clear();
        AggregatorRows.Add(Row("items/s", _throughputSamples, "0.0"));
        AggregatorRows.Add(Row("latency ms", _latencySamples, "0.0"));
        AggregatorRows.Add(Row("active", _activeSamples, "0"));
    }

    private static AggregatorRow Row(string name, Queue<double> samples, string format)
    {
        if (samples.Count == 0)
            return new AggregatorRow(name, "—", "—", "—", "—");

        var arr = samples.ToArray();
        return new AggregatorRow(
            name,
            arr.Min().ToString(format, CultureInfo.InvariantCulture),
            arr.Average().ToString(format, CultureInfo.InvariantCulture),
            arr.Max().ToString(format, CultureInfo.InvariantCulture),
            arr[^1].ToString(format, CultureInfo.InvariantCulture));
    }

    private void NotifyComputed()
    {
        OnPropertyChanged(nameof(CompletedText));
        OnPropertyChanged(nameof(CompletedPercentText));
        OnPropertyChanged(nameof(ErrorRate));
        OnPropertyChanged(nameof(HasMetrics));
        OnPropertyChanged(nameof(ErrorRateText));
        OnPropertyChanged(nameof(IsHealthy));
        OnPropertyChanged(nameof(IsDegraded));
        OnPropertyChanged(nameof(IsUnhealthy));
        OnPropertyChanged(nameof(HealthText));
        OnPropertyChanged(nameof(HealthyThresholdText));
        OnPropertyChanged(nameof(ErrorRateGaugeText));
        OnPropertyChanged(nameof(ErrorRateGaugeValue));
        OnPropertyChanged(nameof(ErrorRateGaugeMax));
        OnPropertyChanged(nameof(FailureGaugeText));
        OnPropertyChanged(nameof(FailureGaugeValue));
        OnPropertyChanged(nameof(FailureGaugeMax));
        OnPropertyChanged(nameof(ActiveSinks));
        OnPropertyChanged(nameof(SinksText));
        OnPropertyChanged(nameof(PollIntervalText));
        OnPropertyChanged(nameof(RateSummary));
        OnPropertyChanged(nameof(RetriesThrottlesText));
        OnPropertyChanged(nameof(PrometheusPreview));
        OnPropertyChanged(nameof(JsonPreview));
        OnPropertyChanged(nameof(ConsolePreview));
        OnPropertyChanged(nameof(FilesizeText));
        OnPropertyChanged(nameof(JsonFileText));
        OnPropertyChanged(nameof(AggregatorTitle));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    // ReSharper disable UnusedParameterInPartialMethod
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

    partial void OnFilePathChanged(string value)
    {
        RefreshCards();
        NotifyComputed();
    }

    partial void OnRotateMbChanged(int value)
    {
        RefreshCards();
        NotifyComputed();
    }

    partial void OnJsonPathChanged(string value)
    {
        RefreshCards();
        NotifyComputed();
    }

    partial void OnAggregationWindowSecondsChanged(int value)
    {
        RefreshCards();
        NotifyComputed();
    }

    partial void OnPollIntervalMsChanged(int value) => NotifyComputed();

    partial void OnIsConsoleOnChanged(bool value)
    {
        RefreshCards();
        NotifyComputed();
    }

    partial void OnIsFileOnChanged(bool value)
    {
        RefreshCards();
        NotifyComputed();
    }

    partial void OnIsJsonOnChanged(bool value)
    {
        RefreshCards();
        NotifyComputed();
    }

    partial void OnIsPrometheusOnChanged(bool value)
    {
        RefreshCards();
        NotifyComputed();
    }

    partial void OnIsAggregatorOnChanged(bool value)
    {
        RefreshCards();
        NotifyComputed();
    }

    // ReSharper restore UnusedParameterInPartialMethod

    protected override Task RunLibraryDemoAsync(CancellationToken ct) =>
        DemoExecutor.RunDiagnosticsAsync(
            ct,
            new DiagnosticsRunOptions(
                Items,
                Concurrency,
                FailureRate,
                IsConsoleOn,
                IsFileOn,
                IsJsonOn,
                IsPrometheusOn,
                IsAggregatorOn,
                AggregationWindowSeconds,
                MaxErrorRate,
                MaxFailureCount,
                FilePath,
                RotateMb,
                JsonPath,
                PollIntervalMs
            )
        );
}
