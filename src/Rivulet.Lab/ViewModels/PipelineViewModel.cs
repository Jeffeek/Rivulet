using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public partial class PipelineViewModel : DemoViewModelBase
{
    private int _tickCounter;
    [ObservableProperty] private int _completed = 156;
    public int Total => 240;
    [ObservableProperty] private double _throughput = 64;
    [ObservableProperty] private string _etaText = "00:01.4";
    [ObservableProperty] private string _elapsedText = "00:01.9";
    [ObservableProperty] private int _bufferCount = 22;
    [ObservableProperty] private int _errors = 2;
    [ObservableProperty] private string _executionMode = "ExecuteAsync";
    [ObservableProperty] private string _selectedPipeline = "ResilientPipeline";
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private string _selectedStageName = "ParseContent";
    [ObservableProperty] private int _pipelineRetries = 2;
    [ObservableProperty] private int _circuitBreakerThreshold = 5;
    [ObservableProperty] private int _rateLimitPerSecond = 100;
    [ObservableProperty] private bool _isResilienceExpanded;
    [ObservableProperty] private int _bufferCapacity = 100;

    public override string PackageKey => "Pipeline";
    public override string PackageLabel => "Rivulet.Pipeline";
    public override string ScreenTitle => "Multi-stage pipeline with per-stage concurrency";
    public override string ScreenSubtitle => "Composed 4-stage pipeline with bounded inter-stage channels and stage-level worker pools.";
    public override string InfoText => "PipelineBuilder composes typed stages connected by bounded channels. Each stage runs its own ParallelOptionsRivulet pool, so a slow stage (the bottleneck) applies backpressure upstream instead of buffering unbounded data.";

    public IReadOnlyList<string> ExecutionModes { get; } = ["ExecuteAsync", "ExecuteStreamAsync"];
    public IReadOnlyList<string> Pipelines { get; } = ["ResilientPipeline", "StreamingPipeline", "BatchIngest"];
    public ObservableCollection<StageItem> Stages { get; } =
    [
        new("FetchUrls", "SelectParallel", 8),
        new("ParseContent", "SelectParallel", 4, isBottleneck: true),
        new("Batch", "Batch", 5, isBatch: true),
        new("SaveBatch", "SelectParallel", 2)
    ];
    public IReadOnlyList<string> AddStageTypes { get; } = ["SelectParallel", "WhereParallel", "Batch", "BatchSelectParallel", "SelectManyParallel", "Tap", "Buffer", "Throttle"];
    public ObservableCollection<PipelineErrorRow> ErrorRows { get; } = [];
    public IReadOnlyList<PipelineStageMetric> StageMetrics { get; } =
    [
        new("FetchUrls", "SelectParallel", "240", "198", "72/s", "41% util"),
        new("ParseContent", "SelectParallel", "190", "168", "64/s", "98% util · saturated"),
        new("Batch", "Batch", "168", "31", "12.8/s", "size 5"),
        new("SaveBatch", "SelectParallel", "31", "156", "12.4/s", "62% util")
    ];

    public PipelineViewModel()
    {
        foreach (var stage in Stages)
        {
            stage.SelectCommand = SelectStageCommand;
            stage.IsSelected = stage.Name == "ParseContent";
        }
        OnReset();
    }

    public bool IsExecuteAsync => ExecutionMode == "ExecuteAsync";
    public bool IsExecuteStream => ExecutionMode == "ExecuteStreamAsync";
    public double Percent => Completed * 100.0 / Total;
    public string ProgressText => string.Format(CultureInfo.InvariantCulture, "{0} / {1} · {2:0.0}%", Completed, Total, Percent);
    public string StageCountText => $"Stages ({Stages.Count})";
    public string SelectedStageDetailConcurrency => SelectedStageName switch
    {
        "ParseContent" => "Concurrency: 4/4 saturated",
        "FetchUrls" => "Concurrency: 8/8 active",
        "Batch" => "Concurrency: 1 · size 5",
        "SaveBatch" => "Concurrency: 2/2 active",
        _ => "Concurrency: 4 workers"
    };
    public string SelectedStageDetailUtil => SelectedStageName switch
    {
        "ParseContent" => "(98% util)",
        "FetchUrls" => "(41% util)",
        "Batch" => "(forming #32)",
        "SaveBatch" => "(62% util)",
        _ => "(idle)"
    };
    public string SelectedStageLatency => SelectedStageName switch
    {
        "ParseContent" => "Avg latency: 61.8 ms ·",
        "FetchUrls" => "Avg latency: 18.2 ms ·",
        "Batch" => "Flush window: 250 ms ·",
        "SaveBatch" => "Avg latency: 34.0 ms ·",
        _ => "Avg latency: 22.0 ms ·"
    };
    public string SelectedStageP95 => SelectedStageName switch
    {
        "ParseContent" => "p95: 142 ms",
        "FetchUrls" => "p95: 44 ms",
        "Batch" => "p95: 8 ms",
        "SaveBatch" => "p95: 71 ms",
        _ => "p95: 60 ms"
    };
    public string ResilienceSummary => $"Retry {PipelineRetries} · CB {CircuitBreakerThreshold}";
    public string BufferSummary => $"Buffer {BufferCount} / {BufferCapacity}";
    public string EtaLine => $"ETA {EtaText} · 4 stages";
    public string ThroughputText => $"{Throughput:0} items/s";
    public string BatchesText => (Completed / 10).ToString(CultureInfo.InvariantCulture);
    public string BufferText => $"Buffer {BufferCount} / {BufferCapacity}";
    public string ErrorsText => Errors.ToString();
    public string ErrorPercentText => string.Format(CultureInfo.InvariantCulture, "{0:0.0}% fail", Errors * 100.0 / Total);
    public string ErrorTabHeader => $"Errors {Errors}";

    [RelayCommand]
    private void SetExecutionMode(string mode) => ExecutionMode = mode;

    [RelayCommand]
    private void SelectStage(string name)
    {
        SelectedStageName = name;
        foreach (var s in Stages) s.IsSelected = s.Name == name;
        OnPropertyChanged(nameof(SelectedStageDetailConcurrency));
        OnPropertyChanged(nameof(SelectedStageDetailUtil));
        OnPropertyChanged(nameof(SelectedStageLatency));
        OnPropertyChanged(nameof(SelectedStageP95));
    }

    [RelayCommand]
    private void AddStage(string stageType)
    {
        if (!IsStopped) return;
        var index = Stages.Count(s => s.Name.StartsWith(stageType, StringComparison.OrdinalIgnoreCase)) + 1;
        var name = $"{stageType}_{index}";
        var concurrency = stageType switch
        {
            "Batch" => 5,
            "Throttle" => 1,
            "Tap" => 1,
            "Buffer" => 1,
            _ => 4
        };
        var stage = new StageItem(name, stageType, concurrency, isBatch: stageType == "Batch")
        {
            SelectCommand = SelectStageCommand
        };
        Stages.Add(stage);
        OnPropertyChanged(nameof(StageCountText));
        SelectStage(name);
    }

    [RelayCommand]
    private void ToggleResilience() => IsResilienceExpanded = !IsResilienceExpanded;

    partial void OnPipelineRetriesChanged(int value) => OnPropertyChanged(nameof(ResilienceSummary));
    partial void OnCircuitBreakerThresholdChanged(int value) => OnPropertyChanged(nameof(ResilienceSummary));
    partial void OnBufferCapacityChanged(int value) => OnPropertyChanged(nameof(BufferSummary));

    protected override void OnReset()
    {
        _tickCounter = 0;
        Completed = 0;
        Throughput = 0;
        EtaText = "--:--";
        ElapsedText = "00:00.0";
        BufferCount = 0;
        Errors = 0;
        ErrorRows.Clear();
        SelectedTab = 0;
        NotifyComputed();
    }

    protected override void OnStarted()
    {
        OnReset();
        BufferCount = Math.Min(BufferCapacity, 8);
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
        if (_tickCounter % 2 != 0) return;
        Completed = Math.Min(Total, Completed + 1);
        Throughput = 56 + Math.Sin(_tickCounter * 0.08) * 8 + Math.Min(8, PipelineRetries);
        BufferCount = Math.Min(BufferCapacity, 8 + (int)(Throughput / 4) + (_tickCounter % 5));
        EtaText = TimeSpan.FromSeconds(Math.Max(0, Total - Completed) / Math.Max(1, Throughput)).ToString(@"mm\:ss\.f", CultureInfo.InvariantCulture);
        ElapsedText = TimeSpan.FromSeconds(_tickCounter * 0.1).ToString(@"mm\:ss\.f", CultureInfo.InvariantCulture);
        if (Completed == 3 || Completed == 12)
        {
            Errors++;
            ErrorRows.Insert(0, Completed == 3
                ? new PipelineErrorRow("FetchUrls", "#87", "HttpRequestException", "404 Not Found after 2 retries · https://feeds.example.com/rss/87", "14:04:10.419")
                : new PipelineErrorRow("ParseContent", "#114", "JsonException", "Unexpected token '<' at byte 0 (HTML error page returned)", "14:04:11.208"));
        }
        NotifyComputed();
        if (Completed >= Total) FinishRun();
    }

    partial void OnCompletedChanged(int value) => NotifyComputed();
    partial void OnThroughputChanged(double value) => NotifyComputed();
    partial void OnBufferCountChanged(int value) => NotifyComputed();
    partial void OnExecutionModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsExecuteAsync));
        OnPropertyChanged(nameof(IsExecuteStream));
    }
    partial void OnErrorsChanged(int value) => NotifyComputed();
    partial void OnEtaTextChanged(string value) => NotifyComputed();

    private void NotifyComputed()
    {
        OnPropertyChanged(nameof(Percent));
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(EtaLine));
        OnPropertyChanged(nameof(ThroughputText));
        OnPropertyChanged(nameof(BatchesText));
        OnPropertyChanged(nameof(BufferText));
        OnPropertyChanged(nameof(ErrorTabHeader));
        OnPropertyChanged(nameof(ErrorPercentText));
        OnPropertyChanged(nameof(BufferSummary));
    }

    protected override Task RunLibraryDemoAsync(CancellationToken cancellationToken) =>
        DemoExecutor.RunPipelineAsync(cancellationToken, SelectedPipeline, PipelineRetries);
}
