using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public sealed class OtelSpanRow
{
    public string Name { get; init; } = string.Empty;
    public bool IsChild { get; init; }
    public bool IsError { get; init; }
    public bool IsWarn { get; init; }
    public bool IsRoot { get; init; }
    public double Left { get; init; }
    public double Width { get; init; }
    public bool HasMarker { get; init; }
    public double MarkerLeft { get; init; }
    public string MarkerText { get; init; } = string.Empty;
    public string StatusText { get; init; } = string.Empty;
    public double Top => IsRoot ? 8 : 7;
    public double StatusLeft => Left + Width + 6;
    public double MarkerTextLeft => MarkerLeft + 12;
    public bool IsRootRow => IsRoot;
    public bool IsStatusError => IsError;
    public bool IsStatusWarn => IsWarn;
}

public sealed class OtelTraceRow(string name, string meta, bool isSelected)
{
    public string Name { get; } = name;
    public string Meta { get; } = meta;
    public bool IsSelected { get; } = isSelected;
}

public sealed record OtelTagRow(string Key, string Value, bool IsError);

public sealed partial class OpenTelemetryViewModel : DemoViewModelBase
{
    private int _processed;

    [ObservableProperty]
    private string _operation = OpenTelemetryRunOptions.Default.Operation;
    [ObservableProperty]
    private string _exportTarget = OpenTelemetryRunOptions.Default.ExportTarget;
    [ObservableProperty]
    private bool _tracing = OpenTelemetryRunOptions.Default.Tracing;
    [ObservableProperty]
    private bool _retryEvents = OpenTelemetryRunOptions.Default.RetryEvents;
    [ObservableProperty]
    private bool _circuitEvents = OpenTelemetryRunOptions.Default.CircuitEvents;
    [ObservableProperty]
    private bool _adaptiveEvents = OpenTelemetryRunOptions.Default.AdaptiveEvents;
    [ObservableProperty]
    private int _items = OpenTelemetryRunOptions.Default.Items;
    [ObservableProperty]
    private int _concurrency = OpenTelemetryRunOptions.Default.Concurrency;
    [ObservableProperty]
    private int _selectedTab;
    [ObservableProperty]
    private double _traceDuration;
    [ObservableProperty]
    private int _itemsTraced;
    [ObservableProperty]
    private int _spanEvents;
    [ObservableProperty]
    private int _retries;
    [ObservableProperty]
    private int _errorSpans;
    [ObservableProperty]
    private string _moreSpansText = string.Empty;

    public IReadOnlyList<string> ExportTargets { get; } = [DemoSpec.DefaultOtelExportTarget, "Jaeger · http://localhost:14268", "Prometheus · :9090/metrics"];
    public override string PackageKey => "OpenTelemetry";
    public override string PackageLabel => "Rivulet.Diagnostics.OpenTelemetry";
    public override string ScreenTitle => "Trace how each item moves through Rivulet";
    public override string ScreenSubtitle => "Distributed Activity spans and Meter histograms exported over OTLP gRPC with per-item retry and fault tags.";

    public string ExportTargetShort => ExportTarget.StartsWith("OTLP", StringComparison.OrdinalIgnoreCase)
        ? "OTLP :4317"
        : ExportTarget.StartsWith("Jaeger", StringComparison.OrdinalIgnoreCase)
            ? "Jaeger :14268"
            : "Prometheus :9090";

    public string ActiveTraceMeta => TraceDuration > 0
        ? string.Format(CultureInfo.InvariantCulture, "Rivulet.{0}  {1:0.0} s · {2} spans", Operation, TraceDuration, ItemsTraced + (Tracing ? 1 : 0))
        : $"Rivulet.{Operation}  —";

    public string ItemsTracedText => ItemsTraced.ToString(CultureInfo.InvariantCulture);

    public string SpanEventsText => SpanEvents > 0
        ? $"{Retries} retries · {SpanEvents} state events"
        : Retries > 0
            ? $"{Retries} retries · 0 state events"
            : "—";

    public string ErrorSpansText => ErrorSpans.ToString(CultureInfo.InvariantCulture);
    public string ErrorSpanPercent => string.Format(CultureInfo.InvariantCulture, "{0:0.0}%", Items > 0 ? ErrorSpans * 100.0 / Items : 0);
    public string EventCountText => SpanEvents.ToString(CultureInfo.InvariantCulture);
    public string TraceName => $"Rivulet.{Operation}";
    public string WorkersCaption => $"{Concurrency} workers";

    public string RecentTraceMeta => !Tracing
        ? "Tracing disabled"
        : ItemsTraced > 0
            ? string.Format(CultureInfo.InvariantCulture, "{0} items · {1:0.0} s · {2} err", ItemsTraced, TraceDuration, ErrorSpans)
            : "No trace yet — press Run";

    public string MetricsStartedText => ItemsTraced.ToString(CultureInfo.InvariantCulture);
    public string MetricsCompletedText => Math.Max(0, ItemsTraced - ErrorSpans).ToString(CultureInfo.InvariantCulture);
    public string MetricsRetriesText => Retries.ToString(CultureInfo.InvariantCulture);
    public string MetricsFailuresText => ErrorSpans.ToString(CultureInfo.InvariantCulture);
    public string MetricsErrorRateText => string.Format(CultureInfo.InvariantCulture, "{0:0.000}", ItemsTraced > 0 ? ErrorSpans / (double)ItemsTraced : 0);

    public string InstrumentationBadge
    {
        get
        {
            var parts = new List<string>();
            if (Tracing) parts.Add("Tracing");
            if (RetryEvents) parts.Add("Retries");
            if (CircuitEvents) parts.Add("CB");
            if (AdaptiveEvents) parts.Add("AIMD");
            return parts.Count == 0 ? "None" : string.Join(" + ", parts);
        }
    }

    public string ErrorSpanHint => ErrorSpans > 0 ? "non-transient" : "none";
    public bool HasTraces => RecentTraces.Count > 0;
    public bool HasNoTraces => RecentTraces.Count == 0;

    public ObservableCollection<OtelTraceRow> RecentTraces { get; } = [];
    public ObservableCollection<OtelSpanRow> SpanRows { get; } = [];
    public ObservableCollection<OtelTagRow> SpanTags { get; } = [];
    public ObservableCollection<string> SpanEventsList { get; } = [];
    public string SelectedSpanTitle => $"TAGS · RIVULET.{Operation.ToUpperInvariant()}.ITEM #{SelectedItemIndex}";
    public int SelectedItemIndex => ErrorSpans > 0 && Tracing ? 2 : Retries > 0 && Tracing ? 1 : 0;

    public string CodeSnippet
    {
        get
        {
            var retries = RetryEvents ? 1 : 0;
            var cb = CircuitEvents ? "    CircuitBreaker = new CircuitBreakerOptions { FailureThreshold = 1 }," : "    CircuitBreaker = null,";
            var adaptive = AdaptiveEvents ? $"    AdaptiveConcurrency = new AdaptiveConcurrencyOptions {{ MinConcurrency = 1, MaxConcurrency = {Concurrency} }}," : "    AdaptiveConcurrency = null,";
            var tracing = Tracing ? $"    .WithOpenTelemetryTracingAndRetries(\"{Operation}\", trackRetries: {RetryEvents.ToString().ToLowerInvariant()})" : "    // tracing disabled";
            return CodeText.Lines(
                "var options = new ParallelOptionsRivulet",
                "{",
                $"    MaxDegreeOfParallelism = {Concurrency}, MaxRetries = {retries},",
                cb,
                adaptive,
                "}",
                tracing,
                $"// Export target: {ExportTarget}",
                "await items.SelectParallelAsync(ProcessAsync, options, ct);",
                "using var metrics = new RivuletMetricsExporter();");
        }
    }

    internal OpenTelemetryViewModel() => OnReset();

    protected override void OnReset()
    {
        _processed = 0;
        TraceDuration = 0;
        ItemsTraced = 0;
        SpanEvents = 0;
        Retries = 0;
        ErrorSpans = 0;
        MoreSpansText = string.Empty;
        SpanRows.Clear();
        RecentTraces.Clear();
        SpanTags.Clear();
        SpanEventsList.Clear();
        SelectedTab = 0;
        UpdateDetails();
        NotifyComputed();
    }

    protected override void OnStarted()
    {
        OnReset();
        NotifyComputed();
    }

    protected override void OnTick()
    {
        if (_processed >= Items)
        {
            FinishRun();
            return;
        }

        TraceDuration = ElapsedSeconds;
        _processed = Math.Min(Items, _processed + Math.Max(1, Concurrency / 2));
        ItemsTraced = Tracing ? _processed : 0;

        if (Tracing && _processed >= Items / 4 && Retries == 0 && RetryEvents)
            Retries = (Items + DemoSpec.OtelRetryEvery - 1) / DemoSpec.OtelRetryEvery;
        if (Tracing && _processed >= Items / 4 && SpanEvents == 0) SpanEvents = (CircuitEvents ? 2 : 0) + (AdaptiveEvents ? 3 : 0);
        if (ErrorSpans == 0 && _processed >= Items / 2)
            ErrorSpans = Tracing ? (Items + DemoSpec.OtelErrorEvery - 1) / DemoSpec.OtelErrorEvery : 0;

        UpdateSpans();
        UpdateDetails();
        UpdateTraces();
        NotifyComputed();
        if (_processed >= Items) FinishRun();
    }

    private void UpdateSpans()
    {
        SpanRows.Clear();
        if (!Tracing)
        {
            MoreSpansText = "Tracing is disabled — no spans recorded.";
            return;
        }

        var rootWidth = 330 * Math.Min(1, TraceDuration / 1.8);
        SpanRows.Add(new OtelSpanRow
        {
            Name = TraceName,
            IsRoot = true,
            Left = 0,
            Width = Math.Max(4, rootWidth),
            StatusText = _processed >= Items ? "Ok" : "Running"
        });

        SpanRows.Add(new OtelSpanRow { Name = $"  {TraceName}.Item #0", IsChild = true, Left = 4, Width = 32 });
        SpanRows.Add(new OtelSpanRow
        {
            Name = $"  {TraceName}.Item #1",
            IsChild = true,
            Left = 46,
            Width = Retries > 0 ? 76 : 34,
            IsWarn = Retries > 0,
            MarkerText = Retries > 0 ? "rivulet.retries=1" : string.Empty,
            HasMarker = Retries > 0,
            MarkerLeft = 46 + 84
        });
        SpanRows.Add(new OtelSpanRow
        {
            Name = $"  {TraceName}.Item #2",
            IsChild = true,
            Left = 68,
            Width = 86,
            IsError = ErrorSpans > 0,
            IsWarn = ErrorSpans == 0,
            MarkerText = ErrorSpans > 0 ? "Error · non-transient" : string.Empty,
            HasMarker = ErrorSpans > 0,
            MarkerLeft = 68 + 92
        });
        SpanRows.Add(new OtelSpanRow { Name = $"  {TraceName}.Item #3", IsChild = true, Left = 104, Width = 58 });
        SpanRows.Add(new OtelSpanRow
        {
            Name = $"  {TraceName}.Item #4",
            IsChild = true,
            Left = 150,
            Width = 68,
            HasMarker = AdaptiveEvents && SpanEvents > 0,
            MarkerLeft = 150 + 74,
            MarkerText = AdaptiveEvents && SpanEvents > 0 ? $"AIMD {Concurrency}→{Math.Max(1, Concurrency - 2)}" : string.Empty
        });
        SpanRows.Add(new OtelSpanRow
        {
            Name = $"  {TraceName}.Item #5",
            IsChild = true,
            Left = 200,
            Width = 58,
            HasMarker = CircuitEvents && SpanEvents > 0,
            MarkerLeft = 200 + 64,
            MarkerText = CircuitEvents && SpanEvents > 0 ? "CB HalfOpen" : string.Empty
        });
        SpanRows.Add(new OtelSpanRow { Name = $"  {TraceName}.Item #6", IsChild = true, Left = 246, Width = 54 });

        var hidden = Math.Max(0, ItemsTraced - 6);
        MoreSpansText = hidden > 0 ? $"  +{hidden} more child spans" : string.Empty;
    }

    private void UpdateDetails()
    {
        SpanTags.Clear();
        SpanEventsList.Clear();
        var idx = SelectedItemIndex;
        SpanTags.Add(new OtelTagRow("rivulet.item_index", idx.ToString(CultureInfo.InvariantCulture), false));
        SpanTags.Add(new OtelTagRow("rivulet.retries", (ErrorSpans > 0 && idx == 2 ? 2 : Retries > 0 ? 1 : 0).ToString(CultureInfo.InvariantCulture), false));
        SpanTags.Add(new OtelTagRow("rivulet.error.transient", ErrorSpans > 0 && idx == 2 ? "false" : "true", ErrorSpans > 0 && idx == 2));
        SpanTags.Add(new OtelTagRow("rivulet.items_processed", Math.Max(0, ItemsTraced - ErrorSpans).ToString(CultureInfo.InvariantCulture), false));
        SpanTags.Add(new OtelTagRow("export.target", ExportTarget, false));

        if (ErrorSpans > 0 && idx == 2)
        {
            SpanEventsList.Add("Exception: System.InvalidOperationException: Non-transient schema mismatch");
            SpanEventsList.Add("[00:00.142] · retry.scheduled (attempt 1, 100 ms)");
            SpanEventsList.Add("[00:00.284] · exception (recorded on Activity)");
        }
        else if (Retries > 0 && idx == 1)
        {
            SpanEventsList.Add("[00:00.061] · retry.scheduled (attempt 1, 100 ms)");
            SpanEventsList.Add("[00:00.132] · rivulet.retries = 1");
        }
        else
        {
            SpanEventsList.Add($"[00:00.040] · span completed · {Operation} item #{idx} processed");
            if (AdaptiveEvents && SpanEvents > 0)
                SpanEventsList.Add($"[00:00.080] · adaptive_concurrency.change {Concurrency} → {Math.Max(1, Concurrency - 2)}");
            if (CircuitEvents && SpanEvents > 0)
                SpanEventsList.Add("[00:00.120] · circuit_breaker.state_change HalfOpen");
        }
    }

    private void UpdateTraces()
    {
        RecentTraces.Clear();
        if (Tracing)
            RecentTraces.Add(new OtelTraceRow(TraceName, RecentTraceMeta, true));
        OnPropertyChanged(nameof(HasTraces));
        OnPropertyChanged(nameof(HasNoTraces));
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
        OnPropertyChanged(nameof(ExportTargetShort));
        OnPropertyChanged(nameof(InstrumentationBadge));
        OnPropertyChanged(nameof(ErrorSpanHint));
        OnPropertyChanged(nameof(SelectedSpanTitle));
        OnPropertyChanged(nameof(SelectedItemIndex));
        OnPropertyChanged(nameof(CodeSnippet));
        OnPropertyChanged(nameof(WorkersCaption));
    }

    // ReSharper disable UnusedParameterInPartialMethod
    partial void OnConcurrencyChanged(int value) => NotifyComputed();

    partial void OnOperationChanged(string value)
    {
        UpdateSpans();
        UpdateDetails();
        UpdateTraces();
        NotifyComputed();
    }

    partial void OnTraceDurationChanged(double value) => NotifyComputed();
    partial void OnItemsChanged(int value) => NotifyComputed();
    partial void OnItemsTracedChanged(int value) => NotifyComputed();
    partial void OnSpanEventsChanged(int value) => NotifyComputed();
    partial void OnRetriesChanged(int value) => NotifyComputed();
    partial void OnErrorSpansChanged(int value) => NotifyComputed();
    partial void OnRetryEventsChanged(bool value) => NotifyComputed();
    partial void OnCircuitEventsChanged(bool value) => NotifyComputed();
    partial void OnAdaptiveEventsChanged(bool value) => NotifyComputed();
    partial void OnExportTargetChanged(string value) => NotifyComputed();

    partial void OnTracingChanged(bool value)
    {
        UpdateSpans();
        UpdateDetails();
        UpdateTraces();
        NotifyComputed();
    }

    // ReSharper restore UnusedParameterInPartialMethod

    protected override Task RunLibraryDemoAsync(CancellationToken ct) =>
        DemoExecutor.RunOpenTelemetryAsync(
            ct,
            new OpenTelemetryRunOptions(
                Operation,
                ExportTarget,
                Tracing,
                RetryEvents,
                CircuitEvents,
                AdaptiveEvents,
                Items,
                Concurrency
            )
        );
}
