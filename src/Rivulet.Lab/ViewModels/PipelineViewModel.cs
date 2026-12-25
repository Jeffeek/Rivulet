using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

// ReSharper disable once MemberCanBeInternal
public sealed partial class PipelineViewModel : DemoViewModelBase
{
    private int _tickCounter;
    private readonly HashSet<int> _emittedErrors = [];

    [ObservableProperty]
    private int _completed;
    [ObservableProperty]
    private double _throughput;
    [ObservableProperty]
    private string _etaText = "--:--";
    [ObservableProperty]
    private string _elapsedText = "00:00.0";
    [ObservableProperty]
    private int _bufferCount;
    [ObservableProperty]
    private int _errors;
    [ObservableProperty]
    private string _executionMode = PipelinePresets.Resilient.ExecutionMode;
    [ObservableProperty]
    private string _selectedPipeline = DemoSpec.DefaultPipelineName;
    [ObservableProperty]
    private int _selectedTab;
    [ObservableProperty]
    private string _selectedStageName = "ParseContent";
    [ObservableProperty]
    private int _pipelineRetries = PipelinePresets.Resilient.Retries;
    [ObservableProperty]
    private int _circuitBreakerThreshold = PipelinePresets.Resilient.CircuitBreakerThreshold;
    [ObservableProperty]
    private int _rateLimitPerSecond = PipelinePresets.Resilient.RateLimitPerSecond;
    [ObservableProperty]
    private bool _isResilienceExpanded;
    [ObservableProperty]
    private int _bufferCapacity = PipelinePresets.Resilient.BufferCapacity;

    public IReadOnlyList<string> Pipelines { get; } = [.. PipelinePresets.All.Select(static p => p.Name)];
    public ObservableCollection<StageItem> Stages { get; } = [];
    public ObservableCollection<PipelineErrorRow> ErrorRows { get; } = [];
    public ObservableCollection<PipelineStageMetric> StageMetrics { get; } = [];
    public ObservableCollection<PipelineBufferRow> BufferRows { get; } = [];

    internal PipelineViewModel() => OnReset();

    public override string PackageKey => "Pipeline";
    public override string PackageLabel => "Rivulet.Pipeline";
    public override string ScreenTitle => "Multi-stage pipeline with per-stage concurrency";
    public override string ScreenSubtitle => "Composed multi-stage pipeline with bounded inter-stage channels and stage-level worker pools.";

    private const int Total = DemoSpec.PipelineItems;
    public bool IsExecuteAsync => ExecutionMode == "ExecuteAsync";
    public bool IsExecuteStream => ExecutionMode == "ExecuteStreamAsync";
    public double Percent => Completed * 100.0 / Total;
    public string ProgressText => string.Format(CultureInfo.InvariantCulture, "{0} / {1} · {2:0.0}%", Completed, Total, Percent);
    public string StageCountText => $"Stages ({Stages.Count})";
    private StageItem? SelectedStage => Stages.FirstOrDefault(s => s.Name == SelectedStageName) ?? Stages.FirstOrDefault();
    private int BatchSize => Stages.FirstOrDefault(static s => s.IsBatch)?.Concurrency ?? 5;

    public string SelectedStageDetailConcurrency
    {
        get
        {
            var s = SelectedStage;
            if (s is null) return "Concurrency: —";
            if (s.IsBatch) return $"Concurrency: 1 · size {s.Concurrency}";

            var active = Math.Min(s.Concurrency, Math.Max(1, ActiveWorkersFor(s)));
            return $"Concurrency: {active}/{s.Concurrency}{(s.Concurrency > 0 && active >= s.Concurrency ? " saturated" : " active")}";
        }
    }

    public string SelectedStageDetailUtil => SelectedStage is null ? "(idle)" : string.Format(CultureInfo.InvariantCulture, "({0:0}% util)", SelectedStage.Utilization);
    public string SelectedStageLatency => SelectedStage is null ? "Avg latency: — ·" : string.Format(CultureInfo.InvariantCulture, "Avg latency: {0:0.0} ms ·", SelectedStage.AvgLatencyMs);
    public string SelectedStageP95 => SelectedStage is null ? "p95: — ms" : string.Format(CultureInfo.InvariantCulture, "p95: {0:0} ms", SelectedStage.P95Ms);
    public string SelectedStageBufferCapacityText => $"ChannelBoundedCapacity: {BufferCapacity} ·";
    public string SelectedStageBackpressureText => BufferRows.Any(static b => b.Buffered > 0) ? "Backpressure active" : "Backpressure idle";
    public string ResilienceSummary => $"{PipelineRetries} retries · CB {CircuitBreakerThreshold} · {RateLimitPerSecond}/s";
    public string BufferSummary => $"Buffer {BufferCount} / {BufferCapacity}";
    public string EtaLine => $"ETA {EtaText} · {Stages.Count} stages";
    public string ThroughputText => string.Format(CultureInfo.InvariantCulture, "{0:0} items/s", Throughput);
    public string BatchesText => (BatchSize > 0 ? Completed / BatchSize : 0).ToString(CultureInfo.InvariantCulture);
    public string BatchDetailText => $"row batches · size {BatchSize}";
    public string BufferText => $"Buffer {BufferCount} / {BufferCapacity}";
    public string ErrorPercentText => string.Format(CultureInfo.InvariantCulture, "{0:0.0}% fail", Errors * 100.0 / Total);
    public string ErrorTabHeader => $"Errors {Errors}";
    public string BottleneckCaption => $"{Stages.FirstOrDefault(static s => s.IsBottleneck)?.Name ?? Stages.FirstOrDefault()?.Name ?? "—"} cap";

    public string ErrorStagesText
    {
        get
        {
            var stages = ErrorRows.Select(static r => r.Stage).Where(static s => !string.IsNullOrWhiteSpace(s)).Distinct().ToList();
            return stages.Count switch
            {
                0 => "No stage errors",
                1 => stages[0],
                _ => $"Stage {string.Join(", ", Stages.Select(static (s, i) => (s, i)).Where(x => stages.Contains(x.s.Name)).Select(static x => (x.i + 1).ToString(CultureInfo.InvariantCulture)))}"
            };
        }
    }

    public string StageFlowCaption => $"{SelectedPipeline} · {Total} items";

    public string CodeSnippet
    {
        get
        {
            List<string> lines =
            [
                $"var pipeline = PipelineBuilder.Create<int>(new PipelineOptions {{ Name = \"{SelectedPipeline}\", DefaultStageOptions = new ParallelOptionsRivulet {{ ChannelCapacity = {BufferCapacity} }} }})",
                .. Stages.Select(s => s.StageType switch
                    {
                        "WhereParallel" => $".WhereParallel(static x => x >= 0, StageOptions({s.Concurrency}), \"{s.Name}\")",
                        "Batch" or "BatchSelectParallel" =>
                            $".BatchSelectParallel({s.Concurrency}, static (batch, _) => ValueTask.FromResult(batch.Sum()), options: StageOptions({s.Concurrency}), name: \"{s.Name}\")",
                        "SelectManyParallel" =>
                            $".SelectManyParallel(static (x, _) => ValueTask.FromResult<IEnumerable<int>>([x]), StageOptions({s.Concurrency}), \"{s.Name}\")",
                        "Tap" => $".Tap(static (_, _) => ValueTask.CompletedTask, StageOptions({s.Concurrency}), \"{s.Name}\")",
                        "Buffer" => $".Buffer({BufferCapacity}, \"{s.Name}\")",
                        "Throttle" => $".Throttle({RateLimitPerSecond}, name: \"{s.Name}\")",
                        _ => $".SelectParallel(ProcessAsync, StageOptions({s.Concurrency}), \"{s.Name}\")"
                    })
                    .Select(static call => "    " + call)
            ];

            if (PipelineRetries > 0)
                lines.Add($"    .WithRetries({PipelineRetries}, TimeSpan.FromMilliseconds({DemoSpec.PipelineRetryDelayMs}))");
            if (CircuitBreakerThreshold > 0)
                lines.Add($"    .WithCircuitBreaker({CircuitBreakerThreshold}, TimeSpan.FromSeconds({DemoSpec.PipelineCircuitOpenSeconds}))");
            if (RateLimitPerSecond > 0)
                lines.Add($"    .WithRateLimit({RateLimitPerSecond}, {RateLimitPerSecond})");
            lines.Add("    .Build();");
            lines.Add(ExecutionMode == "ExecuteStreamAsync"
                ? "await foreach (var result in pipeline.ExecuteStreamAsync(items.ToAsyncEnumerable(), ct)) { … }"
                : "await pipeline.ExecuteAsync(items, ct);");
            return CodeText.Lines([.. lines]);
        }
    }

    private static int ActiveWorkersFor(StageItem stage) =>
        stage.IsActive ? stage.Concurrency : 0;

    private void RestoreStages(IEnumerable<(string Name, string Type, int Concurrency, bool IsBottleneck)> specs)
    {
        Stages.Clear();
        foreach (var (name, type, concurrency, bottleneck) in specs)
        {
            Stages.Add(new StageItem(name, type, concurrency, isBottleneck: bottleneck, isBatch: type == "Batch")
            {
                SelectCommand = SelectStageCommand
            });
        }

        RefreshStageLayout();
        SelectStage(string.IsNullOrWhiteSpace(SelectedStageName) ? Stages.FirstOrDefault()?.Name ?? "" : SelectedStageName);
    }

    private void RefreshStageLayout()
    {
        EnsureLastFlags();
        UpdateStageMetrics();
        OnPropertyChanged(nameof(StageCountText));
        OnPropertyChanged(nameof(EtaLine));
        OnPropertyChanged(nameof(BatchDetailText));
        OnPropertyChanged(nameof(CodeSnippet));
        OnPropertyChanged(nameof(BottleneckCaption));
        OnPropertyChanged(nameof(BufferText));
        OnPropertyChanged(nameof(BufferSummary));
        OnPropertyChanged(nameof(ErrorStagesText));
    }

    private void RestoreDefaultStages()
    {
        SelectedStageName = "ParseContent";
        RestorePresetStages(PipelinePresets.Resilient);
    }

    private void RestorePresetStages(PipelineRunOptions preset) =>
        RestoreStages(preset.Stages.Select(static (s, i) => (s.Name, s.StageType, s.Concurrency, i == 1)));

    private void EnsureLastFlags()
    {
        for (var i = 0; i < Stages.Count; i++)
        {
            Stages[i].IsLast = i == Stages.Count - 1;
            Stages[i].BufferCapacityAfter = BufferCapacity;
        }
    }

    [RelayCommand]
    private void SetExecutionMode(string mode) => ExecutionMode = mode;

    [RelayCommand]
    private void SelectStage(string name)
    {
        if (string.IsNullOrEmpty(name)) return;

        SelectedStageName = name;
        foreach (var s in Stages)
            s.IsSelected = s.Name == name;
        NotifySelection();
    }

    [RelayCommand]
    private void AddStage(string stageType)
    {
        if (!IsStopped)
            return;

        var index = Stages.Count(s => s.Name.StartsWith(stageType, StringComparison.OrdinalIgnoreCase)) + 1;
        var name = $"{stageType}_{index}";
        var concurrency = stageType switch
        {
            "Batch" or "BatchSelectParallel" => 5,
            "SelectParallel" or "WhereParallel" or "SelectManyParallel" => 4,
            _ => 1
        };
        var stage = new StageItem(name, stageType, concurrency, isBottleneck: false, isBatch: stageType == "Batch")
        {
            SelectCommand = SelectStageCommand
        };
        Stages.Add(stage);
        RefreshStageLayout();
        SelectStage(name);
    }

    [RelayCommand]
    private void ToggleResilience() => IsResilienceExpanded = !IsResilienceExpanded;

    // ReSharper disable UnusedParameterInPartialMethod
    partial void OnPipelineRetriesChanged(int value)
    {
        OnPropertyChanged(nameof(ResilienceSummary));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnCircuitBreakerThresholdChanged(int value)
    {
        OnPropertyChanged(nameof(ResilienceSummary));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnRateLimitPerSecondChanged(int value)
    {
        OnPropertyChanged(nameof(ResilienceSummary));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnBufferCapacityChanged(int value)
    {
        OnPropertyChanged(nameof(BufferSummary));
        EnsureLastFlags();
        NotifyComputed();
    }

    partial void OnSelectedPipelineChanged(string value)
    {
        OnPropertyChanged(nameof(StageFlowCaption));
        OnPropertyChanged(nameof(CodeSnippet));
        if (!IsStopped) return;

        var preset = PipelinePresets.For(value);
        ExecutionMode = preset.ExecutionMode;
        PipelineRetries = preset.Retries;
        CircuitBreakerThreshold = preset.CircuitBreakerThreshold;
        RateLimitPerSecond = preset.RateLimitPerSecond;
        BufferCapacity = preset.BufferCapacity;
        RestorePresetStages(preset);

        NotifyComputed();
    }

    // ReSharper restore UnusedParameterInPartialMethod

    protected override void OnReset()
    {
        _tickCounter = 0;
        _emittedErrors.Clear();
        Completed = 0;
        Throughput = 0;
        EtaText = "--:--";
        ElapsedText = "00:00.0";
        BufferCount = 0;
        Errors = 0;
        ErrorRows.Clear();
        StageMetrics.Clear();
        BufferRows.Clear();
        SelectedTab = 0;
        if (SelectedPipeline != DemoSpec.DefaultPipelineName)
            SelectedPipeline = DemoSpec.DefaultPipelineName;
        RestoreDefaultStages();
        UpdateStageMetrics();
        NotifyComputed();
    }

    private void ResetState()
    {
        _tickCounter = 0;
        _emittedErrors.Clear();
        Completed = 0;
        Throughput = 0;
        EtaText = "--:--";
        ElapsedText = "00:00.0";
        BufferCount = 0;
        Errors = 0;
        ErrorRows.Clear();
        foreach (var s in Stages)
        {
            s.InCount = 0;
            s.OutCount = 0;
            s.Throughput = 0;
            s.Utilization = 0;
            s.AvgLatencyMs = 0;
            s.P95Ms = 0;
            s.BufferedAfter = 0;
            s.IsActive = false;
            s.IsDrained = false;
        }

        UpdateStageMetrics();
        NotifyComputed();
    }

    protected override void OnStarted()
    {
        ResetState();
        BufferCount = Math.Min(BufferCapacity, 8);
        EnsureLastFlags();
        NotifyComputed();
    }

    protected override void OnTick()
    {
        if (Completed >= Total)
        {
            FinishRun();
            return;
        }

        _tickCounter++;
        var elapsed = ElapsedSeconds;
        var bottleneck = Stages.FirstOrDefault(static s => s.IsBottleneck) ?? Stages.FirstOrDefault();
        var bottleneckCap = Math.Max(1, bottleneck?.Concurrency ?? 4);
        var step = Math.Max(1, bottleneckCap);
        Completed = Math.Min(Total, Completed + step);
        Throughput = Completed / Math.Max(0.1, elapsed);
        EtaText = TimeSpan.FromSeconds(Math.Max(0, Total - Completed) / Math.Max(1, Throughput)).ToString(TimeFormats.Elapsed, CultureInfo.InvariantCulture);
        ElapsedText = TimeSpan.FromSeconds(elapsed).ToString(TimeFormats.Elapsed, CultureInfo.InvariantCulture);

        for (var e = 1; e <= 2; e++)
        {
            var at = e == 1 ? 12 : 48;
            if (Completed < at || !_emittedErrors.Add(e) || Stages.Count <= 0)
                continue;

            Errors++;
            var stage1 = Stages[0].Name;
            var stage2 = Stages.Count > 1 ? Stages[1].Name : stage1;
            ErrorRows.Insert(0,
                e == 1
                    ? new PipelineErrorRow(
                        stage1,
                        "#87",
                        "HttpRequestException",
                        $"404 Not Found after {PipelineRetries} retries · https://feeds.example.com/rss/87",
                        DateTime.Now.ToString(TimeFormats.Clock, CultureInfo.InvariantCulture)
                    )
                    : new PipelineErrorRow(
                        stage2,
                        "#114",
                        "JsonException",
                        "Unexpected token '<' at byte 0 (HTML error page returned)",
                        DateTime.Now.ToString(TimeFormats.Clock, CultureInfo.InvariantCulture)
                    )
            );
        }

        UpdateStageMetrics();

        BufferCount = BufferRows.Count > 0 ? BufferRows.Max(static b => b.Buffered) : 0;
        if (Completed < Total && Completed % 5 == 0)
            Throughput *= (0.98 + (0.02 * Math.Sin(_tickCounter * 0.3)));

        NotifyComputed();
        if (Completed < Total) return;

        foreach (var s in Stages)
        {
            s.IsActive = false;
            s.IsDrained = true;
        }

        FinishRun();
    }

    private void UpdateStageMetrics()
    {
        StageMetrics.Clear();
        BufferRows.Clear();

        var plan = BuildStageCounts(Completed);
        var elapsed = ElapsedSeconds;
        var stageThroughputs = new double[Stages.Count];
        var stageUtils = new double[Stages.Count];
        for (var i = 0; i < Stages.Count; i++)
        {
            stageThroughputs[i] = elapsed > 0.05 ? plan[i].Out / elapsed : 0;
            stageUtils[i] = ComputeUtilization(Stages[i], stageThroughputs[i]);
        }

        var maxUtilIndex = -1;
        var maxUtil = 0.0;
        for (var i = 0; i < Stages.Count; i++)
        {
            if (!(stageUtils[i] > maxUtil))
                continue;

            maxUtil = stageUtils[i];
            maxUtilIndex = i;
        }

        for (var i = 0; i < Stages.Count; i++)
        {
            var s = Stages[i];
            var (inCount, outCount) = plan[i];
            var util = stageUtils[i];
            var avg = ComputeAvgLatency(s);
            var p95 = avg * 2.3;
            var isBusiest = maxUtilIndex == i && Throughput > 0;
            if (Throughput > 0)
                s.IsBottleneck = isBusiest && Stages.Count > 1;
            s.InCount = inCount;
            s.OutCount = outCount;
            s.Throughput = stageThroughputs[i];
            s.Utilization = util;
            s.AvgLatencyMs = avg;
            s.P95Ms = p95;
            s.IsActive = Completed is < Total and > 0 && i <= Math.Max(0, (int)((double)Completed / Total * Stages.Count));
            s.IsDrained = Completed >= Total || (Completed > 0 && !s.IsActive);
            s.IsLast = i == Stages.Count - 1;
            s.BufferCapacityAfter = BufferCapacity;
            if (!s.IsLast)
            {
                var buffered = (int)Math.Min(BufferCapacity, Math.Round(Throughput * (s.IsBottleneck ? 0.22 : 0.09)));
                s.BufferedAfter = buffered;
                BufferRows.Add(new PipelineBufferRow($"{s.Name} → {Stages[i + 1].Name}", buffered, BufferCapacity));
            }
            else
                s.BufferedAfter = 0;

            StageMetrics.Add(new PipelineStageMetric(
                s.Name,
                s.TypeLabel,
                inCount.ToString("N0", CultureInfo.InvariantCulture),
                outCount.ToString("N0", CultureInfo.InvariantCulture),
                string.Format(CultureInfo.InvariantCulture, "{0:0.#}/s", s.Throughput),
                s.IsBatch
                    ? $"size {s.Concurrency}"
                    : string.Format(CultureInfo.InvariantCulture, "{0:0}% util{1}", util, s.IsBottleneck ? " · saturated" : "")));
        }

        NotifySelection();
    }

    private List<(int In, int Out)> BuildStageCounts(int completed)
    {
        var result = new List<(int In, int Out)>(Stages.Count);
        var current = completed;
        for (var i = 0; i < Stages.Count; i++)
        {
            var s = Stages[i];
            var input = current;
            int output;
            if (i == 0) output = (int)Math.Round(input * (1 - (Math.Min(1, Errors) / Math.Max(1.0, Total * 2.0))));
            else if (s.StageType == "WhereParallel") output = (int)Math.Round(input * 0.9);
            else if (s.IsBatch) output = input / Math.Max(1, s.Concurrency);
            else if (s.StageType == "SelectManyParallel") output = input * 2;
            else output = input;
            result.Add((input, output));
            current = output;
        }

        return result;
    }

    private static double ComputeUtilization(StageItem s, double stageThroughput)
    {
        if (stageThroughput <= 0.01)
            return 0;

        var capacity = Math.Max(1, s.Concurrency * 18.0);
        return Math.Min(100, stageThroughput / capacity * 100.0);
    }

    private static double ComputeAvgLatency(StageItem s)
    {
        if (s.IsBatch)
            return 8;
        if (s.StageType is "Tap" or "Buffer" or "Throttle")
            return 4;

        return 12 + (780.0 / Math.Max(1, s.Concurrency * s.Concurrency));
    }

    private void NotifySelection()
    {
        OnPropertyChanged(nameof(SelectedStageDetailConcurrency));
        OnPropertyChanged(nameof(SelectedStageDetailUtil));
        OnPropertyChanged(nameof(SelectedStageLatency));
        OnPropertyChanged(nameof(SelectedStageP95));
        OnPropertyChanged(nameof(SelectedStageBufferCapacityText));
        OnPropertyChanged(nameof(SelectedStageBackpressureText));
    }

    // ReSharper disable UnusedParameterInPartialMethod
    partial void OnCompletedChanged(int value) => NotifyComputed();
    partial void OnThroughputChanged(double value) => NotifyComputed();
    partial void OnBufferCountChanged(int value) => NotifyComputed();

    partial void OnExecutionModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsExecuteAsync));
        OnPropertyChanged(nameof(IsExecuteStream));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnErrorsChanged(int value) => NotifyComputed();
    partial void OnEtaTextChanged(string value) => NotifyComputed();

    // ReSharper restore UnusedParameterInPartialMethod

    private void NotifyComputed()
    {
        OnPropertyChanged(nameof(Percent));
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(EtaLine));
        OnPropertyChanged(nameof(ThroughputText));
        OnPropertyChanged(nameof(BatchesText));
        OnPropertyChanged(nameof(BatchDetailText));
        OnPropertyChanged(nameof(BufferText));
        OnPropertyChanged(nameof(ErrorTabHeader));
        OnPropertyChanged(nameof(ErrorPercentText));
        OnPropertyChanged(nameof(BufferSummary));
        OnPropertyChanged(nameof(BottleneckCaption));
        OnPropertyChanged(nameof(ErrorStagesText));
        OnPropertyChanged(nameof(StageFlowCaption));
        OnPropertyChanged(nameof(SelectedStageDetailConcurrency));
        OnPropertyChanged(nameof(SelectedStageDetailUtil));
        OnPropertyChanged(nameof(SelectedStageLatency));
        OnPropertyChanged(nameof(SelectedStageP95));
        OnPropertyChanged(nameof(SelectedStageBufferCapacityText));
        OnPropertyChanged(nameof(SelectedStageBackpressureText));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    protected override Task RunLibraryDemoAsync(CancellationToken cancellationToken) =>
        DemoExecutor.RunPipelineAsync(
            cancellationToken,
            new PipelineRunOptions(
                SelectedPipeline,
                Stages.Select(static s => new PipelineStageSpec(s.Name, s.StageType, s.Concurrency)).ToList(),
                ExecutionMode,
                PipelineRetries,
                CircuitBreakerThreshold,
                RateLimitPerSecond,
                BufferCapacity
            )
        );
}
