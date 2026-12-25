using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rivulet.Core;
using Rivulet.Csv;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public sealed record CsvErrorRow(
    string File,
    string Row,
    string Exception,
    string Detail
);

public sealed partial class CsvSourceRow(string name, int total) : ObservableObject
{
    [ObservableProperty]
    private int _processed;
    [ObservableProperty]
    private string _stateText = "Queued";
    [ObservableProperty]
    private bool _isDone;
    [ObservableProperty]
    private bool _isActive;
    [ObservableProperty]
    private bool _isQueued = true;
    [ObservableProperty]
    private bool _hasError;

    public string Name { get; } = name;
    public int Total { get; } = total;
    public string RowsText => string.Format(CultureInfo.InvariantCulture, "{0:N0} / {1:N0} rows", Processed, Total);
    public double Percent => Total > 0 ? Processed * 100.0 / Total : 0;
    public string PercentText => string.Format(CultureInfo.InvariantCulture, "{0:0}%", Percent);

    // ReSharper disable once UnusedParameterInPartialMethod
    partial void OnProcessedChanged(int value)
    {
        OnPropertyChanged(nameof(RowsText));
        OnPropertyChanged(nameof(Percent));
        OnPropertyChanged(nameof(PercentText));
    }
}

public sealed partial class CsvWorkerRow(string name) : ObservableObject
{
    [ObservableProperty]
    private string _file = "—";
    [ObservableProperty]
    private string _stateText = "Idle";
    [ObservableProperty]
    private double _progress;
    [ObservableProperty]
    private bool _isWarn;
    [ObservableProperty]
    private bool _isActive;

    public string Name { get; } = name;
    public string ProgressText => string.Format(CultureInfo.InvariantCulture, "{0:0}%", Progress);
    public string Label => $"{Name} · {File}";

    // ReSharper disable UnusedParameterInPartialMethod
    partial void OnProgressChanged(double value) => OnPropertyChanged(nameof(ProgressText));

    partial void OnStateTextChanged(string value)
    {
        if (File == "—")
            OnPropertyChanged(nameof(Label));
    }

    partial void OnFileChanged(string value) => OnPropertyChanged(nameof(Label));
    // ReSharper restore UnusedParameterInPartialMethod
}

public sealed partial class CsvOutputRow(string name) : ObservableObject
{
    [ObservableProperty]
    private int _written;

    public string Name { get; } = name;
    public string WrittenText => string.Format(CultureInfo.InvariantCulture, "{0:N0} written", Written);

    // ReSharper disable once UnusedParameterInPartialMethod
    partial void OnWrittenChanged(int value) => OnPropertyChanged(nameof(WrittenText));
}

public sealed record CsvPreviewRow(
    string OrderId,
    string Customer,
    string Total,
    string Segment
);

public sealed partial class CsvViewModel : DemoViewModelBase
{
    private int _tick;

    [ObservableProperty]
    private int _rowsProcessed;
    [ObservableProperty]
    private string _mode = "Transform";
    [ObservableProperty]
    private bool _streamOrdered = true;
    [ObservableProperty]
    private bool _isMultiType = true;
    [ObservableProperty]
    private int _selectedTab;
    [ObservableProperty]
    private int _activeWorkers;
    [ObservableProperty]
    private int _errors;
    [ObservableProperty]
    private int _concurrency = 4;
    [ObservableProperty]
    private int _retries = 3;
    [ObservableProperty]
    private int _bufferSize = 81920;
    [ObservableProperty]
    private bool _header = true;
    [ObservableProperty]
    private string _culture = "Invariant";
    [ObservableProperty]
    private string _encoding = "UTF-8";
    [ObservableProperty]
    private ErrorMode _errorMode = ErrorMode.CollectAndContinue;

    private readonly int[] _fileProgress = new int[4];
    public override string PackageKey => "Csv";
    public override string PackageLabel => "Rivulet.Csv";
    public override string ScreenTitle => "Parallel CSV parse, transform and write";
    public override string ScreenSubtitle => "Streaming CsvHelper-backed file workers mapping Order records to EnrichedOrder with ordered output.";

    // ReSharper disable once MemberCanBeMadeStatic.Global
    // ReSharper disable once MemberCanBePrivate.Global
    public int TotalRows => 12000;
    public int RowErrors => Errors;
    public string ProcessedText => string.Format(CultureInfo.InvariantCulture, "{0:N0} / {1:N0}", RowsProcessed, TotalRows);
    public string PercentText => string.Format(CultureInfo.InvariantCulture, "{0:0}%", RowsProcessed * 100.0 / TotalRows);
    public double Percent => RowsProcessed * 100.0 / TotalRows;
    public bool IsParse => Mode == "Parse";
    public bool IsTransform => Mode == "Transform";
    public bool IsWrite => Mode == "Write";
    public bool HasErrors => Errors > 0;
    public bool HasNoErrors => Errors == 0;
    public string FilesCountText => InputFiles.Count.ToString(CultureInfo.InvariantCulture);

    public string MappingText => !IsMultiType
        ? (IsTransform
            ? "Order"
            : "Order (single type)")
        : Mode switch
        {
            "Parse" => "Order + EnrichedOrder",
            "Write" => "Order → copy",
            _ => "Order → EnrichedOrder"
        };

    public string StreamLabel => StreamOrdered ? "Stream · Ordered" : "Stream · Unordered";

    public string FlowCaption
    {
        get
        {
            var ordered = StreamOrdered.ToString().ToLowerInvariant();
            return Mode switch
            {
                "Parse" => $"Parse · OrderedOutput: {ordered}",
                "Write" => $"Parse → Write · OrderedOutput: {ordered}",
                _ => $"Parse → Transform → Write · OrderedOutput: {ordered}"
            };
        }
    }

    public string WorkerCaption => $"Worker lanes ({Concurrency} max · {ActiveWorkers} active)";
    public string ActiveWorkersText => $"{ActiveWorkers} active workers";
    public string OutputCaption => IsParse ? "Parsed records (in memory)" : IsTransform ? "Output files (enriched)" : "Output files (copy)";
    public string MultiTypeLabel => IsMultiType ? "2 types (Order → Enriched)" : "1 type (Order)";
    public string EncodingBadge => Encoding;

    public IReadOnlyList<string> Cultures { get; } = ["Invariant", "en-US", "de-DE", "fr-FR"];
    public IReadOnlyList<string> Encodings { get; } = ["UTF-8", "UTF-8 BOM", "ASCII", "Latin1"];
    public IReadOnlyList<string> ErrorModes { get; } = ["CollectAndContinue", "FailFast", "BestEffort"];
    public ObservableCollection<string> InputFiles { get; } = ["orders-2025-q1.csv", "orders-2025-q2.csv", "orders-2025-q3.csv", "orders-2025-q4.csv"];
    public ObservableCollection<CsvErrorRow> ErrorRows { get; } = [];
    public ObservableCollection<CsvSourceRow> SourceRows { get; } = [];
    public ObservableCollection<CsvWorkerRow> WorkerRows { get; } = [];
    public ObservableCollection<CsvOutputRow> OutputRows { get; } = [];
    public ObservableCollection<CsvPreviewRow> PreviewRows { get; } = [];

    public string CodeSnippet
    {
        get
        {
            var cultureExpr = Culture == "Invariant" ? "CultureInfo.InvariantCulture" : $"CultureInfo.GetCultureInfo(\"{Culture}\")";
            var encExpr = Encoding switch
            {
                "UTF-8 BOM" => "new UTF8Encoding(true)",
                "ASCII" => "Encoding.ASCII",
                "Latin1" => "Encoding.Latin1",
                _ => "new UTF8Encoding(false)"
            };
            var call = IsParse
                ? (IsMultiType
                    ? $"var parsed = await reads.{nameof(CsvParallelExtensions.ParseCsvParallelGroupedAsync)}(enrichedReads, options, ct);"
                    : $"var parsed = await reads.{nameof(CsvParallelExtensions.ParseCsvParallelAsync)}<Order>(options, ct);")
                : IsWrite
                    ? "await fileWrites.WriteCsvParallelAsync(options, ct);"
                    : "await pairs.TransformCsvParallelAsync(Enrich, options, ct);";
            return CodeText.Lines(
                "var options = new CsvOperationOptions",
                "{",
                $"    Culture = {cultureExpr},",
                $"    Encoding = {encExpr},",
                $"    BufferSize = {BufferSize},",
                $"    FileConfiguration = new CsvFileConfiguration {{ ReaderConfigurationAction = r => r with {{ HasHeader = {Header.ToString().ToLowerInvariant()} }} }},",
                $"    ParallelOptions = new {nameof(ParallelOptionsRivulet)}",
                "    {",
                $"        MaxDegreeOfParallelism = {Concurrency}, MaxRetries = {Retries}, OrderedOutput = {StreamOrdered.ToString().ToLowerInvariant()},",
                $"        ErrorMode = ErrorMode.{ErrorMode}",
                "    }",
                "};",
                call);
        }
    }

    public CsvViewModel() => OnReset();

    [RelayCommand]
    private void SetMode(string mode) => Mode = mode;

    // ReSharper disable UnusedParameterInPartialMethod
    partial void OnModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsParse));
        OnPropertyChanged(nameof(IsTransform));
        OnPropertyChanged(nameof(IsWrite));
        OnPropertyChanged(nameof(MappingText));
        OnPropertyChanged(nameof(FlowCaption));
        OnPropertyChanged(nameof(OutputCaption));
        OnPropertyChanged(nameof(CodeSnippet));
        RebuildPreview();
        UpdateOutputRows();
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
        OnPropertyChanged(nameof(RowErrors));
    }

    partial void OnActiveWorkersChanged(int value)
    {
        OnPropertyChanged(nameof(ActiveWorkersText));
        OnPropertyChanged(nameof(WorkerCaption));
    }

    partial void OnConcurrencyChanged(int value)
    {
        OnPropertyChanged(nameof(WorkerCaption));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnIsMultiTypeChanged(bool value)
    {
        OnPropertyChanged(nameof(MappingText));
        OnPropertyChanged(nameof(MultiTypeLabel));
        OnPropertyChanged(nameof(CodeSnippet));
        RebuildPreview();
    }

    partial void OnStreamOrderedChanged(bool value)
    {
        OnPropertyChanged(nameof(StreamLabel));
        OnPropertyChanged(nameof(FlowCaption));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnEncodingChanged(string value) => OnPropertyChanged(nameof(EncodingBadge));
    partial void OnCultureChanged(string value) => OnPropertyChanged(nameof(CodeSnippet));
    partial void OnBufferSizeChanged(int value) => OnPropertyChanged(nameof(CodeSnippet));
    partial void OnHeaderChanged(bool value) => OnPropertyChanged(nameof(CodeSnippet));
    partial void OnRetriesChanged(int value) => OnPropertyChanged(nameof(CodeSnippet));
    partial void OnErrorModeChanged(ErrorMode value) => OnPropertyChanged(nameof(CodeSnippet));

    // ReSharper restore UnusedParameterInPartialMethod

    protected override void OnReset()
    {
        _tick = 0;
        Array.Clear(_fileProgress);
        RowsProcessed = 0;
        ActiveWorkers = 0;
        Errors = 0;
        ErrorRows.Clear();
        SelectedTab = 0;
        BuildRows();
        UpdateOutputRows();
        RebuildPreview();
    }

    private void BuildRows()
    {
        SourceRows.Clear();
        foreach (var fileName in InputFiles)
            SourceRows.Add(new CsvSourceRow(fileName, 3000));

        WorkerRows.Clear();
        var shown = Math.Min(Math.Max(1, Concurrency), 8);
        for (var i = 0; i < shown; i++)
            WorkerRows.Add(new CsvWorkerRow($"Worker {i + 1}"));
    }

    private void UpdateOutputRows()
    {
        OutputRows.Clear();
        if (IsParse)
        {
            var row = new CsvOutputRow("In-memory parsed records") { Written = RowsProcessed };
            OutputRows.Add(row);
            return;
        }

        for (var i = 0; i < InputFiles.Count; i++)
        {
            var name = IsTransform ? $"enriched-q{i + 1}.csv" : $"copy-q{i + 1}.csv";
            var written = _fileProgress[i] - (i == 3 ? Errors : 0);
            OutputRows.Add(new CsvOutputRow(name) { Written = Math.Max(0, written) });
        }
    }

    private void RebuildPreview()
    {
        PreviewRows.Clear();
        var segment = IsMultiType;
        for (var i = 1; i <= 3; i++)
        {
            PreviewRows.Add(new CsvPreviewRow(
                $"#{10040 + i}",
                i switch { 1 => "Contoso Ltd", 2 => "Northwind", _ => "Fabrikam" },
                (i * 117.25m).ToString(Culture == "de-DE" ? "N2" : "F2", Culture == "Invariant" ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(Culture)),
                segment ? i switch { 1 => "Enterprise", 2 => "SMB", _ => "Retail" } : "—"));
        }
    }

    protected override void OnStarted()
    {
        OnReset();
        ActiveWorkers = Math.Min(Concurrency, InputFiles.Count);
        UpdateRows();
    }

    protected override void OnTick()
    {
        if (RowsProcessed >= TotalRows)
        {
            FinishRun();
            return;
        }

        _tick++;
        if (_tick % 2 != 0)
            return;

        var modeWeight = Mode switch
        {
            "Transform" => 1.0,
            "Parse" => 1.3,
            _ => 0.8
        };
        var step = (int)Math.Max(40, 30 * Math.Max(1, Concurrency) * modeWeight);
        RowsProcessed = Math.Min(TotalRows, RowsProcessed + step);

        // Distribute progress across up to `Concurrency` files at a time.
        var remaining = step;
        var active = Math.Min(Concurrency, InputFiles.Count);
        var guard = 0;
        while (remaining > 0 && guard++ < InputFiles.Count * 4)
        {
            var openFiles = Enumerable.Range(0, InputFiles.Count).Where(i => _fileProgress[i] < 3000).Take(active).ToList();
            if (openFiles.Count == 0)
                break;

            var share = Math.Max(1, remaining / openFiles.Count);
            foreach (var i in openFiles)
            {
                var add = Math.Min(share, Math.Min(remaining, 3000 - _fileProgress[i]));
                _fileProgress[i] += add;
                remaining -= add;
                if (remaining <= 0) break;
            }
        }

        ActiveWorkers = RowsProcessed >= TotalRows ? 0 : Math.Min(Concurrency, Enumerable.Range(0, InputFiles.Count).Count(i => _fileProgress[i] < 3000));

        if (Errors == 0 && RowsProcessed >= 2200)
        {
            Errors++;
            ErrorRows.Add(new CsvErrorRow("orders-2025-q4.csv", "412", "TypeConverterException", "Cannot convert 'N/A' to Decimal at column 'TotalAmount'"));
            if (ErrorMode == ErrorMode.FailFast)
            {
                UpdateRows();
                FinishRun();
                return;
            }
        }

        if (Errors == 1 && RowsProcessed >= Math.Max(4000, TotalRows / 2))
        {
            Errors++;
            ErrorRows.Add(new CsvErrorRow("orders-2025-q4.csv", "889", "MissingFieldException", "Expected 6 fields, found 5 at line 889"));
            if (ErrorMode == ErrorMode.FailFast)
            {
                UpdateRows();
                FinishRun();
                return;
            }
        }

        UpdateRows();
        if (RowsProcessed >= TotalRows) FinishRun();
    }

    private void UpdateRows()
    {
        for (var i = 0; i < SourceRows.Count && i < InputFiles.Count; i++)
        {
            var row = SourceRows[i];
            var processed = _fileProgress[i];
            row.Processed = processed;
            var hasError = i == 3 && Errors > 0;
            row.HasError = hasError;
            row.IsDone = processed >= 3000;
            row.IsActive = processed is > 0 and < 3000;
            row.IsQueued = processed == 0;
            row.StateText = row.IsDone ? (hasError ? $"{Errors} errors" : "Done") : row.IsActive ? "Writing" : "Queued";
        }

        var openFiles = Enumerable.Range(0, InputFiles.Count).Where(i => _fileProgress[i] < 3000).ToList();
        for (var j = 0; j < WorkerRows.Count; j++)
        {
            var worker = WorkerRows[j];
            if (RowsProcessed >= TotalRows || openFiles.Count == 0 || j >= Concurrency)
            {
                worker.StateText = "Done";
                worker.File = "—";
                worker.Progress = 100;
                worker.IsActive = false;
                worker.IsWarn = false;
                continue;
            }

            var fileIdx = openFiles[j % openFiles.Count];
            var p = _fileProgress[fileIdx] * 100.0 / 3000.0;
            var errorWarn = fileIdx == 3 && Errors > 0;
            worker.File = InputFiles[fileIdx];
            worker.Progress = Math.Clamp(p, 0, 100);
            worker.IsWarn = errorWarn;
            worker.IsActive = true;
            worker.StateText = errorWarn
                ? $"Parse (2 row errors) · {InputFiles[fileIdx]}"
                : $"Parse → Transform → Write · {InputFiles[fileIdx]}";
        }

        UpdateOutputRows();
    }

    protected override Task RunLibraryDemoAsync(CancellationToken cancellationToken) =>
        DemoExecutor.RunCsvAsync(
            cancellationToken,
            new CsvRunOptions(
                Concurrency,
                Retries,
                StreamOrdered,
                IsMultiType,
                Header,
                Culture,
                Encoding,
                BufferSize,
                ErrorMode,
                Mode)
        );
}
