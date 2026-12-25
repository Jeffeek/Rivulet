using CommunityToolkit.Mvvm.ComponentModel;

namespace Rivulet.Lab.Models;

public partial class StageItem : ObservableObject
{
    public StageItem(string name, string stageType, int concurrency, bool isBottleneck = false, bool isBatch = false, string? extra = null)
    {
        Name = name;
        StageType = stageType;
        Concurrency = concurrency;
        IsBottleneck = isBottleneck;
        IsBatch = isBatch;
        Extra = extra ?? (stageType == "Batch" ? $"batch · size {concurrency}" : stageType);
    }

    public string Name { get; }
    public string StageType { get; }
    public int Concurrency { get; }
    public bool IsBottleneck { get; }
    public bool IsBatch { get; }
    public string TypeLabel => StageType switch { "SelectParallel" => "SelectParallel", "Batch" => "Batch", _ => StageType };
    public string Extra { get; }
    public bool IsSelectParallel => StageType == "SelectParallel";
    public bool IsBatchStage => StageType == "Batch";
    public string ConcurrencyText => IsBatch ? "" : Concurrency.ToString();

    [ObservableProperty] private bool _isSelected;
    public System.Windows.Input.ICommand? SelectCommand { get; set; }
}

public sealed record PipelineErrorRow(string Stage, string Item, string Exception, string Detail, string Time);
public sealed record PipelineStageMetric(string Stage, string Type, string In, string Out, string Throughput, string Util);
