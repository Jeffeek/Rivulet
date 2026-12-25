using CommunityToolkit.Mvvm.ComponentModel;

namespace Rivulet.Lab.Models;

public partial class StageItem : ObservableObject
{
    public StageItem(string name, string stageType, int concurrency, bool isBottleneck = false, bool isBatch = false)
    {
        Name = name;
        StageType = stageType;
        Concurrency = concurrency;
        _isBottleneck = isBottleneck;
        IsBatch = isBatch;
    }

    public string Name { get; }
    public string StageType { get; }
    public int Concurrency { get; }
    [ObservableProperty] private bool _isBottleneck;
    public bool IsBatch { get; }
    public string TypeLabel => StageType;
    public string Extra => IsBatch ? $"size {Concurrency}" : $"{Concurrency} workers";
    public bool IsSelectParallel => StageType == "SelectParallel";
    public bool IsBatchStage => IsBatch;
    public string ConcurrencyText => IsBatch ? $"size {Concurrency}" : $"×{Concurrency}";
    public string WorkerBadge => IsBatch ? $"{Concurrency}" : $"{Concurrency}";

    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private int _inCount;
    [ObservableProperty] private int _outCount;
    [ObservableProperty] private double _throughput;
    [ObservableProperty] private double _utilization;
    [ObservableProperty] private double _avgLatencyMs;
    [ObservableProperty] private double _p95Ms;
    [ObservableProperty] private int _bufferedAfter;
    [ObservableProperty] private int _bufferCapacityAfter;
    [ObservableProperty] private bool _isLast;
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private bool _isDrained;
    public bool IsNotLast => !IsLast;

    public string ThroughputText => string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.#}/s", Throughput);
    public string InOutText => $"In {InCount} · Out {OutCount}";
    public string UtilizationText => string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0}% util", Utilization);
    public string AvgLatencyText => string.Format(System.Globalization.CultureInfo.InvariantCulture, "Avg latency: {0:0.0} ms ·", AvgLatencyMs);
    public string P95Text => string.Format(System.Globalization.CultureInfo.InvariantCulture, "p95: {0:0} ms", P95Ms);
    public string BufferAfterText => $"{BufferedAfter}/{BufferCapacityAfter}";
    public string BatchFormingText => $"#{Math.Max(1, InCount / Math.Max(1, Concurrency))} ({InCount % Math.Max(1, Concurrency)}/{Concurrency})";
    public bool ShowBatchForming => IsBatch && IsActive;
    public bool IsBottleneckSelected => IsBottleneck && IsSelected;

    partial void OnIsLastChanged(bool value) => OnPropertyChanged(nameof(IsNotLast));
    partial void OnInCountChanged(int value)
    {
        OnPropertyChanged(nameof(InOutText));
        OnPropertyChanged(nameof(BatchFormingText));
    }
    partial void OnOutCountChanged(int value) => OnPropertyChanged(nameof(InOutText));
    partial void OnThroughputChanged(double value) => OnPropertyChanged(nameof(ThroughputText));
    partial void OnUtilizationChanged(double value) => OnPropertyChanged(nameof(UtilizationText));
    partial void OnAvgLatencyMsChanged(double value) => OnPropertyChanged(nameof(AvgLatencyText));
    partial void OnP95MsChanged(double value) => OnPropertyChanged(nameof(P95Text));
    partial void OnBufferedAfterChanged(int value) => OnPropertyChanged(nameof(BufferAfterText));
    partial void OnBufferCapacityAfterChanged(int value) => OnPropertyChanged(nameof(BufferAfterText));
    partial void OnIsActiveChanged(bool value) => OnPropertyChanged(nameof(ShowBatchForming));

    public System.Windows.Input.ICommand? SelectCommand { get; set; }
}

public sealed record PipelineErrorRow(string Stage, string Item, string Exception, string Detail, string Time);
public sealed record PipelineStageMetric(string Stage, string Type, string In, string Out, string Throughput, string Util);

public partial class PipelineBufferRow : ObservableObject
{
    public PipelineBufferRow(string edge, int buffered, int capacity, bool isBottleneck)
    {
        Edge = edge;
        Buffered = buffered;
        Capacity = capacity;
        IsBottleneck = isBottleneck;
    }

    public string Edge { get; }
    public int Buffered { get; }
    public int Capacity { get; }
    public bool IsBottleneck { get; }
    public string Text => $"{Buffered} / {Capacity}";
    public bool IsNormal => !IsBottleneck;
}
