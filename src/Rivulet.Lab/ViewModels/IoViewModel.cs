using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public sealed record IoErrorRow(string File, string Exception, string Detail);

public partial class IoViewModel : DemoViewModelBase
{
    private int _tick;
    public override string PackageKey => "IO";
    public override string PackageLabel => "Rivulet.IO";
    public override string ScreenTitle => "Parallel file reads, writes & atomic transforms";
    public override string ScreenSubtitle => "Bounded-concurrency directory globbing with temp-file atomic replace and transient sharing-violation retries.";
    public override string InfoText => "Rivulet.IO provides parallel file and directory operations — read, write, transform, copy, and delete — with glob patterns, CreateDirectoriesIfNotExist, OverwriteExisting, atomic temp-file replacement, and per-file retries.";

    [ObservableProperty] private string _operation = "Transform";
    [ObservableProperty] private int _transformed;
    [ObservableProperty] private double _throughput;
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private int _activeWorkers;
    [ObservableProperty] private int _errors;
    [ObservableProperty] private int _concurrency = 4;
    [ObservableProperty] private int _retries = 2;
    [ObservableProperty] private string _sourceDir = "data/";
    [ObservableProperty] private string _targetDir = "processed/";
    [ObservableProperty] private string _globPattern = "*.json";
    [ObservableProperty] private bool _atomicWrite = true;
    [ObservableProperty] private bool _createDirectories = true;
    [ObservableProperty] private bool _overwriteExisting = true;

    public int TotalFiles => 24;
    public bool IsRead => Operation == "Read";
    public bool IsWrite => Operation == "Write";
    public bool IsTransform => Operation == "Transform";
    public bool IsCopy => Operation == "Copy";
    public bool IsDelete => Operation == "Delete";
    public string ThroughputText => string.Format(CultureInfo.InvariantCulture, "{0:0.0} MB/s", Throughput);
    public string TransformedText => $"{Transformed} / {TotalFiles}";
    public string ActiveWorkersText => $"{ActiveWorkers} active";
    public string WriteModeText => AtomicWrite ? "Atomic" : "Direct";
    public string WriteModeDetail => AtomicWrite ? "tmp → replace" : "overwrite in place";
    public string ErrorsDetail => Errors > 0 ? "Access / JSON" : "none";
    public bool HasNoErrors => Errors == 0;
    public ObservableCollection<IoErrorRow> ErrorRows { get; } = [];

    public IoViewModel() => OnReset();

    [RelayCommand]
    private void SetOperation(string op) => Operation = op;

    partial void OnOperationChanged(string value)
    {
        OnPropertyChanged(nameof(IsRead));
        OnPropertyChanged(nameof(IsWrite));
        OnPropertyChanged(nameof(IsTransform));
        OnPropertyChanged(nameof(IsCopy));
        OnPropertyChanged(nameof(IsDelete));
    }
    partial void OnTransformedChanged(int value) => OnPropertyChanged(nameof(TransformedText));
    partial void OnActiveWorkersChanged(int value) => OnPropertyChanged(nameof(ActiveWorkersText));
    partial void OnThroughputChanged(double value) => OnPropertyChanged(nameof(ThroughputText));
    partial void OnErrorsChanged(int value)
    {
        OnPropertyChanged(nameof(ErrorsDetail));
        OnPropertyChanged(nameof(HasNoErrors));
    }
    partial void OnAtomicWriteChanged(bool value)
    {
        OnPropertyChanged(nameof(WriteModeText));
        OnPropertyChanged(nameof(WriteModeDetail));
    }

    protected override void OnReset()
    {
        _tick = 0;
        Transformed = 0;
        Throughput = 0;
        ActiveWorkers = 0;
        Errors = 0;
        ErrorRows.Clear();
        SelectedTab = 0;
    }

    protected override void OnStarted()
    {
        OnReset();
        ActiveWorkers = Math.Min(Concurrency, TotalFiles);
    }

    protected override void OnTick()
    {
        if (Transformed >= TotalFiles)
        {
            FinishRun();
            return;
        }
        _tick++;
        if (_tick % 2 != 0) return;
        Transformed = Math.Min(TotalFiles, Transformed + 1);
        ActiveWorkers = Transformed >= TotalFiles ? 0 : Math.Min(Concurrency, TotalFiles - Transformed);
        Throughput = Math.Max(0.4, 0.8 * Math.Max(1, ActiveWorkers) * (Operation == "Delete" ? 2.0 : Operation == "Read" ? 1.4 : 1.0));
        if (Errors == 0 && Transformed >= 4)
        {
            Errors++;
            ErrorRows.Add(new IoErrorRow(Path.Combine(SourceDir, "event-009.json"), "IOException", "Sharing violation persisted after 2 retries (locked by external process)"));
        }
        if (Errors == 1 && Transformed >= 8)
        {
            Errors++;
            ErrorRows.Add(new IoErrorRow(Path.Combine(SourceDir, "event-014.json"), "JsonException", "Unexpected end of file at line 182"));
        }
        if (Transformed >= TotalFiles) FinishRun();
    }

    protected override Task RunLibraryDemoAsync(CancellationToken cancellationToken) =>
        DemoExecutor.RunIoAsync(cancellationToken, Concurrency, Retries, CreateDirectories, OverwriteExisting, GlobPattern);
}
