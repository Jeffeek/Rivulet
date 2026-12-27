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

public sealed partial class CsvSourceRow(string name, int total) : FileStateRow(name)
{
    [ObservableProperty]
    private int _processed;
    [ObservableProperty]
    private bool _hasError;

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

public sealed class CsvWorkerRow(string name) : WorkerLaneRow(name);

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
    private int _renderedErrors;
    private string _previewSignature = string.Empty;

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
    private int _concurrency = CsvRunOptions.Default.Concurrency;
    [ObservableProperty]
    private int _retries = CsvRunOptions.Default.Retries;
    [ObservableProperty]
    private int _bufferSize = CsvRunOptions.Default.BufferSize;
    [ObservableProperty]
    private bool _header = CsvRunOptions.Default.Header;
    [ObservableProperty]
    private string _culture = CsvRunOptions.Default.Culture;
    [ObservableProperty]
    private string _encoding = CsvRunOptions.Default.EncodingName;
    [ObservableProperty]
    private ErrorMode _errorMode = CsvRunOptions.Default.ErrorMode;

    public override string PackageKey => "Csv";
    public override string PackageLabel => "Rivulet.Csv";
    public override string ScreenTitle => "Parallel CSV parse, transform and write";
    public override string ScreenSubtitle => "Streaming CsvHelper-backed file workers mapping Order records to EnrichedOrder with ordered output.";

    // ReSharper disable once MemberCanBeMadeStatic.Global
    // ReSharper disable once MemberCanBePrivate.Global
    public int TotalRows => DemoSpec.CsvTotalRows;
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

    public IReadOnlyList<string> Cultures { get; } = [DemoSpec.DefaultCsvCulture, "en-US", "de-DE", "fr-FR"];
    public IReadOnlyList<string> Encodings { get; } = [DemoSpec.DefaultCsvEncoding, "UTF-8 BOM", "ASCII", "Latin1"];
    public IReadOnlyList<ErrorMode> ErrorModes { get; } = [.. Enum.GetValues<ErrorMode>()];

    public ObservableCollection<string> InputFiles { get; } =
        [.. Enumerable.Range(1, DemoSpec.CsvFileCount).Select(static i => DemoSpec.CsvInputFileName(i))];

    public ObservableCollection<CsvErrorRow> ErrorRows { get; } = [];
    public ObservableCollection<CsvSourceRow> SourceRows { get; } = [];
    public ObservableCollection<CsvWorkerRow> WorkerRows { get; } = [];
    public ObservableCollection<CsvOutputRow> OutputRows { get; } = [];
    public ObservableCollection<CsvPreviewRow> PreviewRows { get; } = [];

    public string CodeSnippet
    {
        get
        {
            var cultureExpr = DemoSpec.CsvCultureExpression(Culture);
            var encExpr = DemoSpec.CsvEncodingExpression(Encoding);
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
        _renderedErrors = 0;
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
            SourceRows.Add(new CsvSourceRow(fileName, DemoSpec.CsvRowsPerFile));

        WorkerRows.Clear();
        var shown = Math.Min(Math.Max(1, Concurrency), 8);
        for (var i = 0; i < shown; i++)
            WorkerRows.Add(new CsvWorkerRow($"Worker {i + 1}"));
    }

    private void UpdateOutputRows() => UpdateOutputRows(Monitor);

    private void UpdateOutputRows(DemoRunMonitor? monitor)
    {
        var expected = IsParse ? 1 : InputFiles.Count;
        var firstName = IsParse ? "In-memory parsed records" : DemoSpec.CsvOutputFileName(IsTransform ? "enriched" : "copy", 1);
        if (OutputRows.Count != expected || OutputRows[0].Name != firstName)
        {
            OutputRows.Clear();
            if (IsParse)
                OutputRows.Add(new CsvOutputRow(firstName));
            else
            {
                for (var i = 0; i < InputFiles.Count; i++)
                    OutputRows.Add(new CsvOutputRow(DemoSpec.CsvOutputFileName(IsTransform ? "enriched" : "copy", i + 1)));
            }
        }

        if (IsParse)
        {
            OutputRows[0].Written = RowsProcessed;
            return;
        }

        var files = monitor?.Files ?? [];
        foreach (var row in OutputRows)
        {
            var name = row.Name;
            var file = files.FirstOrDefault(f => string.Equals(Path.GetFileName(f.Path), name, StringComparison.OrdinalIgnoreCase));
            row.Written = (int)Math.Min(int.MaxValue, file?.Records ?? 0);
        }
    }

    private void RebuildPreview()
    {
        PreviewRows.Clear();
        _previewSignature = string.Empty;
    }

    private void UpdatePreview(DemoRunMonitor monitor)
    {
        var preview = monitor.CsvPreview;
        var signature = string.Join("|", preview.Select(static p => $"{p.OrderId},{p.Customer},{p.Total},{p.Segment}"));
        if (string.Equals(signature, _previewSignature, StringComparison.Ordinal))
            return;

        _previewSignature = signature;
        PreviewRows.Clear();
        foreach (var p in preview)
            PreviewRows.Add(new CsvPreviewRow(p.OrderId, p.Customer, p.Total, p.Segment));
    }

    protected override void OnStarted()
    {
        OnReset();
        BeginRun();
    }

    protected override void OnTick()
    {
        var monitor = Monitor;
        if (monitor is null)
        {
            FinishRun();
            return;
        }

        UpdateRows(monitor);
        UpdatePreview(monitor);

        var errors = monitor.Errors;
        while (_renderedErrors < errors.Count)
        {
            var e = errors[_renderedErrors++];
            var fileName = e.ItemIndex >= 0 && e.ItemIndex < InputFiles.Count
                ? InputFiles[e.ItemIndex]
                : "—";
            ErrorRows.Add(new CsvErrorRow(fileName, "—", e.ExceptionType, e.Message));
        }

        Errors = errors.Count;

        if (monitor.IsCompleted)
            FinishRun();
    }

    private void UpdateRows(DemoRunMonitor monitor)
    {
        var files = monitor.Files;
        var inputFiles = files
            .Where(f => InputFiles.Contains(Path.GetFileName(f.Path), StringComparer.OrdinalIgnoreCase))
            .ToList();

        var errorFileNames = monitor.Errors
            .Where(static e => e.ItemIndex >= 0)
            .Select(static e => e.ItemIndex)
            .Where(i => i < InputFiles.Count)
            .Select(i => InputFiles[i])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        long processed = 0;
        for (var i = 0; i < SourceRows.Count && i < InputFiles.Count; i++)
        {
            var row = SourceRows[i];
            var file = inputFiles.FirstOrDefault(f => string.Equals(Path.GetFileName(f.Path), InputFiles[i], StringComparison.OrdinalIgnoreCase));
            var records = (int)Math.Min(int.MaxValue, file?.Records ?? 0);
            var hasError = file?.Failed == true || errorFileNames.Contains(InputFiles[i]);
            if (file?.Records is { } count) processed += count;
            row.Processed = records;
            row.HasError = hasError;
            row.IsDone = file?.Completed == true || hasError;
            row.IsActive = file?.Active == true && !hasError;
            row.IsQueued = file is null || row is { IsDone: false, IsActive: false };
            row.StateText = hasError
                ? "Failed"
                : row.IsActive
                    ? "Reading / writing"
                    : row.IsDone
                        ? "Done"
                        : "Queued";
        }

        RowsProcessed = (int)Math.Min(int.MaxValue, processed);
        ActiveWorkers = monitor.Active;

        var activeFiles = files.Where(static f => f.Active).ToList();
        for (var j = 0; j < WorkerRows.Count; j++)
        {
            var worker = WorkerRows[j];
            if (monitor.IsCompleted || activeFiles.Count == 0 || j >= Concurrency)
            {
                worker.StateText = "Idle";
                worker.File = "—";
                worker.Progress = 0;
                worker.IsActive = false;
                worker.IsWarn = false;
                continue;
            }

            var file = activeFiles[j % activeFiles.Count];
            worker.File = Path.GetFileName(file.Path);
            worker.Progress = 0;
            worker.IsWarn = false;
            worker.IsActive = true;
            worker.StateText = $"Active · {Path.GetFileName(file.Path)}";
        }

        UpdateOutputRows(monitor);
    }

    protected override Task RunLibraryDemoAsync(CancellationToken cancellationToken) =>
        RunMonitoredAsync((ct, monitor) => DemoExecutor.RunCsvAsync(
                ct,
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
                    Mode),
                monitor),
            cancellationToken);
}
