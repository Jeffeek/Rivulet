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
    private const double TimelineWidth = 380;
    private const double DefaultAxisMaxMs = 2000;
    private DemoOtelSpanSnapshot? _selectedSpan;
    private double _axisMaxMs = DefaultAxisMaxMs;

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
    public string ErrorSpanPercent => string.Format(CultureInfo.InvariantCulture, "{0:0.0}%", ItemsTraced > 0 ? ErrorSpans * 100.0 / ItemsTraced : 0);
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

    public string AxisLabel1 => FormatMs(_axisMaxMs * 0.25);
    public string AxisLabel2 => FormatMs(_axisMaxMs * 0.5);
    public string AxisLabel3 => FormatMs(_axisMaxMs * 0.75);
    public string AxisLabelEnd => FormatMs(_axisMaxMs);

    public ObservableCollection<OtelTraceRow> RecentTraces { get; } = [];
    public ObservableCollection<OtelSpanRow> SpanRows { get; } = [];
    public ObservableCollection<OtelTagRow> SpanTags { get; } = [];
    public ObservableCollection<string> SpanEventsList { get; } = [];
    public string SelectedSpanTitle => $"TAGS · {(_selectedSpan?.Name ?? $"RIVULET.{Operation.ToUpperInvariant()}.ITEM").ToUpperInvariant()}";
    public int SelectedItemIndex => _selectedSpan?.ItemIndex ?? 0;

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
        _selectedSpan = null;
        _axisMaxMs = DefaultAxisMaxMs;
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
        NotifyAxis();
        UpdateDetails(null);
        NotifyComputed();
    }

    protected override void OnStarted()
    {
        OnReset();
        BeginRun();
        NotifyComputed();
    }

    protected override void OnTick()
    {
        var monitor = Monitor;
        if (monitor is null)
        {
            FinishRun();
            return;
        }

        var spans = monitor.OtelSpans;
        Retries = monitor.Retries;

        if (Tracing)
        {
            var itemSpans = spans.Where(static s => s.ItemIndex is not null).ToList();
            var itemIds = itemSpans.Select(static s => s.ItemIndex!.Value).Distinct().ToList();
            ItemsTraced = itemIds.Count;
            ErrorSpans = itemSpans
                .Where(static s => s is { IsError: true, Completed: true })
                .Select(static s => s.ItemIndex!.Value)
                .Distinct()
                .Count();
            SpanEvents = spans.Sum(static s => s.Events.Count(static e => !string.Equals(e.Name, "retry", StringComparison.OrdinalIgnoreCase)));
            var root = spans.FirstOrDefault(static s => s.IsRoot);
            var maxEnd = spans.Count > 0 ? spans.Max(static s => s.StartOffsetMs + (s.Completed ? s.DurationMs : Math.Max(s.DurationMs, 0))) : 0;
            TraceDuration = root is not null
                ? (root.Completed ? root.DurationMs : Math.Max(root.DurationMs, monitor.Elapsed.TotalMilliseconds)) / 1000.0
                : maxEnd / 1000.0;
        }
        else
        {
            ItemsTraced = 0;
            ErrorSpans = 0;
            SpanEvents = 0;
            TraceDuration = 0;
        }

        UpdateSpans(monitor);
        UpdateDetails(monitor);
        UpdateTraces(monitor);
        NotifyComputed();

        if (monitor.IsCompleted)
            FinishRun();
    }

    private void UpdateSpans(DemoRunMonitor? monitor)
    {
        SpanRows.Clear();
        _selectedSpan = null;
        if (!Tracing)
        {
            _axisMaxMs = DefaultAxisMaxMs;
            MoreSpansText = "Tracing is disabled — no spans recorded.";
            NotifyAxis();
            return;
        }

        var spans = monitor?.OtelSpans ?? [];
        if (spans.Count == 0)
        {
            MoreSpansText = monitor?.IsCompleted == true ? "No activities were recorded for this run." : string.Empty;
            NotifyAxis();
            return;
        }

        var maxMs = spans.Max(static s => s.StartOffsetMs + s.DurationMs);
        _axisMaxMs = Math.Max(50, Math.Ceiling(Math.Max(1, maxMs) / 50.0) * 50.0);
        var scale = TimelineWidth / _axisMaxMs;
        NotifyAxis();

        var root = spans.FirstOrDefault(static s => s.IsRoot);
        var children = spans
            .Where(static s => !s.IsRoot)
            .OrderBy(static s => s.StartOffsetMs)
            .ThenBy(static s => s.ItemIndex ?? int.MaxValue)
            .ToList();

        if (root is not null)
            SpanRows.Add(ToRow(root, scale, 0));

        const int maxChildren = 8;
        foreach (var child in children.Take(maxChildren))
            SpanRows.Add(ToRow(child, scale, 0));

        var hidden = Math.Max(0, children.Count - maxChildren);
        MoreSpansText = hidden > 0 ? $"  +{hidden} more child spans" : string.Empty;

        _selectedSpan = children.FirstOrDefault(static s => s is { IsError: true, Completed: true })
                        ?? children.FirstOrDefault(static s => s.IsWarn)
                        ?? children.FirstOrDefault()
                        ?? root;
    }

    private static OtelSpanRow ToRow(DemoOtelSpanSnapshot span, double scale, double leftOffset)
    {
        var left = leftOffset + (span.StartOffsetMs * scale);
        var width = Math.Max(3, span.DurationMs * scale);
        var name = span.ItemIndex is { } index ? $"  {span.Name} #{index + 1}" : span.Name;
        var retriesTag = span.Tags.FirstOrDefault(static t => t.Key == "rivulet.retries");
        var hasRetryMarker = !string.IsNullOrEmpty(retriesTag.Value) && retriesTag.Value != "0";
        var hasStateEvent = span.Events.Any(static e => !string.Equals(e.Name, "retry", StringComparison.OrdinalIgnoreCase)
                                                        && !string.Equals(e.Name, "exception", StringComparison.OrdinalIgnoreCase));
        var marker = hasRetryMarker
            ? $"rivulet.retries={retriesTag.Value}"
            : span.IsError
                ? "Error · non-transient"
                : hasStateEvent
                    ? span.Events.First(static e => !e.Name.Equals("retry", StringComparison.OrdinalIgnoreCase)).Name
                    : string.Empty;
        return new OtelSpanRow
        {
            Name = name,
            IsRoot = span.IsRoot,
            IsChild = !span.IsRoot,
            Left = left,
            Width = Math.Max(3, Math.Min(width, TimelineWidth - left)),
            IsError = span is { IsError: true, Completed: true },
            IsWarn = span.IsWarn || !span.Completed,
            HasMarker = marker.Length > 0,
            MarkerLeft = left + Math.Max(3, width) + 4,
            MarkerText = marker,
            StatusText = !span.Completed ? "Running" : span.IsError ? "Error" : "Ok"
        };
    }

    private void UpdateDetails(DemoRunMonitor? monitor)
    {
        SpanTags.Clear();
        SpanEventsList.Clear();
        var selected = _selectedSpan;
        if (selected is null)
        {
            NotifyComputed();
            return;
        }

        foreach (var tag in selected.Tags)
            SpanTags.Add(new OtelTagRow(tag.Key, tag.Value, tag.Key == "rivulet.error.transient" && string.Equals(tag.Value, "False", StringComparison.OrdinalIgnoreCase)));

        var root = monitor?.OtelSpans.FirstOrDefault(static s => s.IsRoot);
        var exportTag = root?.Tags.FirstOrDefault(static t => t.Key == "export.target");
        if (!string.IsNullOrEmpty(exportTag?.Value) || root is null)
            SpanTags.Add(new OtelTagRow("export.target", exportTag?.Value ?? ExportTarget, false));

        foreach (var e in selected.Events)
        {
            var tagText = e.Tags.Count > 0
                ? " (" + string.Join(", ", e.Tags.Select(static t => $"{t.Key}={t.Value}")) + ")"
                : string.Empty;
            SpanEventsList.Add(string.Format(CultureInfo.InvariantCulture, "[+{0:0.000}s] · {1}{2}", e.OffsetMs / 1000.0, e.Name, tagText));
        }
    }

    private void UpdateTraces(DemoRunMonitor? monitor)
    {
        RecentTraces.Clear();
        if (Tracing && (monitor?.OtelSpans.Count ?? 0) > 0)
        {
            var root = monitor?.OtelSpans.FirstOrDefault(static s => s.IsRoot);
            RecentTraces.Add(new OtelTraceRow(root?.Name ?? TraceName, RecentTraceMeta, true));
        }

        OnPropertyChanged(nameof(HasTraces));
        OnPropertyChanged(nameof(HasNoTraces));
    }

    private static string FormatMs(double ms) => string.Format(CultureInfo.InvariantCulture, "{0:0} ms", ms);

    private void NotifyAxis()
    {
        OnPropertyChanged(nameof(AxisLabel1));
        OnPropertyChanged(nameof(AxisLabel2));
        OnPropertyChanged(nameof(AxisLabel3));
        OnPropertyChanged(nameof(AxisLabelEnd));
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
        UpdateSpans(Monitor);
        UpdateDetails(Monitor);
        UpdateTraces(Monitor);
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
        UpdateSpans(Monitor);
        UpdateDetails(Monitor);
        UpdateTraces(Monitor);
        NotifyComputed();
    }

    // ReSharper restore UnusedParameterInPartialMethod

    protected override Task RunLibraryDemoAsync(CancellationToken ct) =>
        RunMonitoredAsync((token, monitor) => DemoExecutor.RunOpenTelemetryAsync(
                token,
                new OpenTelemetryRunOptions(
                    Operation,
                    ExportTarget,
                    Tracing,
                    RetryEvents,
                    CircuitEvents,
                    AdaptiveEvents,
                    Items,
                    Concurrency),
                monitor),
            ct);
}
