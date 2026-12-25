using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public sealed record CsvErrorRow(string File, string Row, string Exception, string Detail);

public partial class CsvViewModel : DemoViewModelBase
{
    private int _tick;
    public override string PackageKey => "Csv";
    public override string PackageLabel => "Rivulet.Csv";
    public override string ScreenTitle => "Parallel CSV parse, transform and write";
    public override string ScreenSubtitle => "Streaming CsvHelper-backed file workers mapping Order records to EnrichedOrder with ordered output.";
    public override string InfoText => "Rivulet.Csv runs parallel CSV parsing, writing, and transform pipelines over CsvHelper. Records can be mapped between types ([CsvRecord] classes), with per-file delimiter configuration, streaming output, retries, and error modes.";

    [ObservableProperty] private int _rowsProcessed;
    [ObservableProperty] private string _mode = "Transform";
    [ObservableProperty] private bool _streamOrdered = true;
    [ObservableProperty] private bool _isMultiType = true;
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private int _activeWorkers;
    [ObservableProperty] private int _errors;
    [ObservableProperty] private int _concurrency = 4;
    [ObservableProperty] private int _retries = 3;
    [ObservableProperty] private int _bufferSize = 81920;
    [ObservableProperty] private bool _header = true;
    [ObservableProperty] private string _culture = "Invariant";
    [ObservableProperty] private string _encoding = "UTF-8";
    [ObservableProperty] private string _errorMode = "CollectAndContinue";

    public int TotalRows => 12000;
    public string ProcessedText => $"{RowsProcessed:N0} / {TotalRows:N0}";
    public string PercentText => $"{RowsProcessed * 100.0 / TotalRows:0}%";
    public double Percent => RowsProcessed * 100.0 / TotalRows;
    public bool IsParse => Mode == "Parse";
    public bool IsTransform => Mode == "Transform";
    public bool IsWrite => Mode == "Write";
    public bool HasErrors => Errors > 0;
    public bool HasNoErrors => Errors == 0;

    public IReadOnlyList<string> Cultures { get; } = ["Invariant", "en-US", "de-DE", "fr-FR"];
    public IReadOnlyList<string> Encodings { get; } = ["UTF-8", "UTF-8 BOM", "ASCII", "Latin1"];
    public IReadOnlyList<string> ErrorModes { get; } = ["CollectAndContinue", "FailFast", "BestEffort"];
    public IReadOnlyList<string> InputFiles { get; } = ["orders-2025-q1.csv", "orders-2025-q2.csv", "orders-2025-q3.csv"];
    public ObservableCollection<CsvErrorRow> ErrorRows { get; } = [];

    public CsvViewModel()
    {
        OnReset();
    }

    [RelayCommand]
    private void SetMode(string mode) => Mode = mode;

    partial void OnModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsParse));
        OnPropertyChanged(nameof(IsTransform));
        OnPropertyChanged(nameof(IsWrite));
    }
    partial void OnRowsProcessedChanged(int value)
    {
        OnPropertyChanged(nameof(ProcessedText));
        OnPropertyChanged(nameof(PercentText));
        OnPropertyChanged(nameof(Percent));
    }
    partial void OnErrorsChanged(int value)
    {
        OnPropertyChanged(nameof(HasErrors));
        OnPropertyChanged(nameof(HasNoErrors));
    }
    partial void OnActiveWorkersChanged(int value) => OnPropertyChanged(nameof(ActiveWorkersText));
    public string ActiveWorkersText => $"{ActiveWorkers} active workers";

    protected override void OnReset()
    {
        _tick = 0;
        RowsProcessed = 0;
        ActiveWorkers = 0;
        Errors = 0;
        ErrorRows.Clear();
        SelectedTab = 0;
        OnPropertyChanged(nameof(ActiveWorkersText));
    }

    protected override void OnStarted()
    {
        OnReset();
        ActiveWorkers = Math.Min(Concurrency, 4);
        OnPropertyChanged(nameof(ActiveWorkersText));
    }

    protected override void OnTick()
    {
        if (RowsProcessed >= TotalRows)
        {
            FinishRun();
            return;
        }
        _tick++;
        if (_tick % 2 != 0) return;
        var modeWeight = Mode == "Transform" ? 1.0 : Mode == "Parse" ? 1.3 : 0.8;
        var step = (int)Math.Max(40, 30 * Math.Max(1, Concurrency) * modeWeight);
        RowsProcessed = Math.Min(TotalRows, RowsProcessed + step);
        ActiveWorkers = RowsProcessed >= TotalRows ? 0 : Math.Min(Concurrency, 4);
        OnPropertyChanged(nameof(ActiveWorkersText));

        if (Errors == 0 && RowsProcessed >= 2200)
        {
            Errors++;
            ErrorRows.Add(new CsvErrorRow("orders-2025-q4.csv", "412", "TypeConverterException", "Cannot convert 'N/A' to Decimal at column 'TotalAmount'"));
        }
        if (Errors == 1 && RowsProcessed >= Math.Max(4000, TotalRows / 2))
        {
            Errors++;
            ErrorRows.Add(new CsvErrorRow("orders-2025-q4.csv", "889", "MissingFieldException", "Expected 6 fields, found 5 at line 889"));
        }

        if (RowsProcessed >= TotalRows) FinishRun();
    }

    protected override Task RunLibraryDemoAsync(CancellationToken cancellationToken) =>
        DemoExecutor.RunCsvAsync(cancellationToken, Concurrency, Retries, StreamOrdered, IsMultiType, Header, Culture, BufferSize);
}
