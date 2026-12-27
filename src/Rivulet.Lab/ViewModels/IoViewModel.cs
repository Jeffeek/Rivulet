using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public sealed record IoErrorRow(string File, string Exception, string Detail);

public sealed record IoFileDetailRow(
    string Path,
    string Size,
    string Stage,
    string Elapsed
);

public sealed class IoFileRow(string name) : FileStateRow(name);

public sealed class IoWorkerRow(string name) : WorkerLaneRow(name);

// ReSharper disable once MemberCanBeInternal
public sealed partial class IoViewModel : DemoViewModelBase
{
    private int _renderedErrors;
    private long _bytesProcessed;
    private readonly HashSet<string> _loggedFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _loggedFailures = new(StringComparer.OrdinalIgnoreCase);

    [ObservableProperty]
    private string _operation = "Transform";
    [ObservableProperty]
    private int _transformed;
    [ObservableProperty]
    private double _throughput;
    [ObservableProperty]
    private int _selectedTab;
    [ObservableProperty]
    private int _activeWorkers;
    [ObservableProperty]
    private int _errors;
    [ObservableProperty]
    private int _concurrency = IoRunOptions.Default.Concurrency;
    [ObservableProperty]
    private int _retries = IoRunOptions.Default.Retries;
    [ObservableProperty]
    private string _sourceDir = IoRunOptions.Default.SourceDir;
    [ObservableProperty]
    private string _targetDir = IoRunOptions.Default.TargetDir;
    [ObservableProperty]
    private string _globPattern = IoRunOptions.Default.GlobPattern;
    [ObservableProperty]
    private bool _atomicWrite = IoRunOptions.Default.AtomicWrite;
    [ObservableProperty]
    private bool _createDirectories = IoRunOptions.Default.CreateDirectories;
    [ObservableProperty]
    private bool _overwriteExisting = IoRunOptions.Default.OverwriteExisting;

    public override string PackageKey => "IO";
    public override string PackageLabel => "Rivulet.IO";
    public override string ScreenTitle => "Parallel file reads, writes & atomic transforms";
    public override string ScreenSubtitle => "Bounded-concurrency directory globbing with temp-file atomic replace and transient sharing-violation retries.";

    // ReSharper disable once MemberCanBeMadeStatic.Global
    public int TotalFiles => DemoSpec.IoFileCount;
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

    public string ErrorsDetail
    {
        get
        {
            if (Errors == 0)
                return "none";

            var kinds = ErrorRows.Select(static e => e.Exception.Replace("Exception", "", StringComparison.Ordinal)).Distinct().ToList();
            return string.Join(" / ", kinds);
        }
    }

    public bool HasNoErrors => Errors == 0;
    public string GlobCaption => $"Glob: {SourceDir}{GlobPattern}";
    public string FlowCaption => $"{SourceDir}{GlobPattern} → {TargetDir}{GlobPattern} · {(AtomicWrite ? "Atomic tmp → replace" : "Direct overwrite")}";
    public string WorkersCaption => $"Workers ({Concurrency} max · read → transform → write)";
    public string DestinationCaption => $"Destination: {TargetDir}";
    public string AtomicBadge => AtomicWrite ? "Atomic ON" : "Atomic OFF";
    public bool AtomicOn => AtomicWrite;
    public bool AtomicOff => !AtomicWrite;
    public string DestinationCommitTitle => AtomicWrite ? "tmp → replace commit" : "direct overwrite";

    public string DestinationCommitText => Transformed == 0
        ? "no file committed yet"
        : AtomicWrite
            ? $"{LatestFileName}.tmp → {LatestFileName}"
            : $"{LatestFileName} overwritten in place";

    public string LatestFileName => FileName(Math.Max(1, Transformed));
    public string BytesWrittenText => string.Format(CultureInfo.InvariantCulture, "{0:0.0} KB", _bytesProcessed / 1024.0);
    public string CompletedFilesText => Transformed.ToString(CultureInfo.InvariantCulture);

    public string OperationVerb => Operation switch
    {
        "Read" => "read",
        "Write" => "write",
        "Copy" => "copy",
        "Delete" => "delete",
        _ => "transform"
    };

    public ObservableCollection<IoErrorRow> ErrorRows { get; } = [];
    public ObservableCollection<IoFileRow> GlobRows { get; } = [];
    public ObservableCollection<IoWorkerRow> WorkerRows { get; } = [];
    public ObservableCollection<IoFileDetailRow> FileDetailRows { get; } = [];
    public ObservableCollection<string> OutputRows { get; } = [];

    public string CodeSnippet
    {
        get
        {
            var op = Operation switch
            {
                "Read" => "var contents = await files.ReadAllTextParallelAsync(options, ct);",
                "Write" => "await writes.WriteAllTextParallelAsync(options, ct);",
                "Copy" => $"await DirectoryParallelExtensions.CopyDirectoryFilesParallelAsync(\"{SourceDir}\", \"{TargetDir}\", \"{GlobPattern}\", SearchOption.TopDirectoryOnly, options, ct);",
                "Delete" => $"await DirectoryParallelExtensions.DeleteDirectoryFilesParallelAsync(\"{SourceDir}\", \"{GlobPattern}\", SearchOption.TopDirectoryOnly, options, ct);",
                _ => $"await DirectoryParallelExtensions.TransformDirectoryFilesParallelAsync(\"{SourceDir}\", \"{TargetDir}\", \"{GlobPattern}\", TransformAsync, SearchOption.TopDirectoryOnly, options, ct);"
            };
            return CodeText.Lines(
                "var options = new FileOperationOptions",
                "{",
                $"    CreateDirectoriesIfNotExist = {CreateDirectories.ToString().ToLowerInvariant()},",
                $"    OverwriteExisting = {OverwriteExisting.ToString().ToLowerInvariant()},",
                "    Encoding = Encoding.UTF8,",
                "    ParallelOptions = new ParallelOptionsRivulet",
                "    {",
                $"        MaxDegreeOfParallelism = {Concurrency}, MaxRetries = {Retries},",
                "        IsTransient = ex => ex is IOException or UnauthorizedAccessException",
                "    }",
                "};",
                op,
                $"// write mode: {(AtomicWrite ? "atomic tmp → File.Move(replace)" : "direct overwrite")}");
        }
    }

    internal IoViewModel() => OnReset();

    private string Extension
    {
        get
        {
            var ext = Path.GetExtension(GlobPattern);
            return string.IsNullOrWhiteSpace(ext) ? ".json" : ext;
        }
    }

    private string FileName(int index) => DemoSpec.IoFileName(index, Extension);

    [RelayCommand]
    private void SetOperation(string op) => Operation = op;

    // ReSharper disable UnusedParameterInPartialMethod
    partial void OnOperationChanged(string value)
    {
        OnPropertyChanged(nameof(IsRead));
        OnPropertyChanged(nameof(IsWrite));
        OnPropertyChanged(nameof(IsTransform));
        OnPropertyChanged(nameof(IsCopy));
        OnPropertyChanged(nameof(IsDelete));
        OnPropertyChanged(nameof(OperationVerb));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnTransformedChanged(int value)
    {
        OnPropertyChanged(nameof(TransformedText));
        OnPropertyChanged(nameof(DestinationCommitText));
        OnPropertyChanged(nameof(LatestFileName));
        OnPropertyChanged(nameof(BytesWrittenText));
        OnPropertyChanged(nameof(CompletedFilesText));
    }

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
        OnPropertyChanged(nameof(FlowCaption));
        OnPropertyChanged(nameof(AtomicBadge));
        OnPropertyChanged(nameof(AtomicOn));
        OnPropertyChanged(nameof(AtomicOff));
        OnPropertyChanged(nameof(DestinationCommitTitle));
        OnPropertyChanged(nameof(DestinationCommitText));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnGlobPatternChanged(string value)
    {
        OnPropertyChanged(nameof(GlobCaption));
        OnPropertyChanged(nameof(FlowCaption));
        OnPropertyChanged(nameof(CodeSnippet));
        OnPropertyChanged(nameof(DestinationCommitText));
        OnPropertyChanged(nameof(LatestFileName));
        if (IsStopped) RebuildRows();
    }

    partial void OnSourceDirChanged(string value)
    {
        OnPropertyChanged(nameof(GlobCaption));
        OnPropertyChanged(nameof(FlowCaption));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnTargetDirChanged(string value)
    {
        OnPropertyChanged(nameof(FlowCaption));
        OnPropertyChanged(nameof(DestinationCaption));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnConcurrencyChanged(int value)
    {
        OnPropertyChanged(nameof(WorkersCaption));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnRetriesChanged(int value) => OnPropertyChanged(nameof(CodeSnippet));
    partial void OnCreateDirectoriesChanged(bool value) => OnPropertyChanged(nameof(CodeSnippet));
    partial void OnOverwriteExistingChanged(bool value) => OnPropertyChanged(nameof(CodeSnippet));

    // ReSharper restore UnusedParameterInPartialMethod

    protected override void OnReset()
    {
        _renderedErrors = 0;
        _bytesProcessed = 0;
        _loggedFiles.Clear();
        _loggedFailures.Clear();
        Transformed = 0;
        Throughput = 0;
        ActiveWorkers = 0;
        Errors = 0;
        ErrorRows.Clear();
        OutputRows.Clear();
        FileDetailRows.Clear();
        SelectedTab = 0;
        RebuildRows();
    }

    private void RebuildRows()
    {
        GlobRows.Clear();
        for (var i = 0; i < TotalFiles; i++)
            GlobRows.Add(new IoFileRow(FileName(i + 1)));
        WorkerRows.Clear();
        var shown = Math.Min(Math.Max(1, Concurrency), 6);
        for (var i = 0; i < shown; i++) WorkerRows.Add(new IoWorkerRow($"W{i + 1}"));
        UpdateRows([], (HashSet<string>)[]);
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

        var files = monitor.Files;
        var errors = monitor.Errors;
        while (_renderedErrors < errors.Count)
        {
            var e = errors[_renderedErrors++];
            var name = e.ItemIndex >= 0 && e.ItemIndex < TotalFiles ? FileName(e.ItemIndex + 1) : "—";
            ErrorRows.Add(new IoErrorRow(Path.Combine(SourceDir, name), e.ExceptionType, e.Message));
        }

        Errors = errors.Count;
        ActiveWorkers = monitor.Active;
        _bytesProcessed = files.Sum(static f => f.Bytes);
        var seconds = monitor.Elapsed.TotalSeconds;
        Throughput = seconds > 0.05 ? _bytesProcessed / (1024.0 * 1024.0) / seconds : 0;

        // The file hook reports every failed attempt; an item is in the error list only once its retries are used up.
        var failedNames = errors.Select(e => FileName(e.ItemIndex + 1)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Transformed = CountCompletedLogicalFiles(files, failedNames);
        UpdateRows(files, failedNames);
        LogFileActivity(files, failedNames);

        if (!monitor.IsCompleted)
            return;

        ActiveWorkers = 0;
        UpdateRows(files, failedNames);
        FinishRun();
    }

    private int CountCompletedLogicalFiles(IReadOnlyList<DemoFileSnapshot> files, IReadOnlySet<string> failedNames)
    {
        var count = 0;
        for (var i = 0; i < TotalFiles; i++)
        {
            var name = FileName(i + 1);
            if (failedNames.Contains(name) || files.Any(f => string.Equals(Path.GetFileName(f.Path), name, StringComparison.OrdinalIgnoreCase) && f is { Completed: true, Failed: false }))
                count++;
        }

        return count;
    }

    private void LogFileActivity(IEnumerable<DemoFileSnapshot> files, IReadOnlySet<string> failedNames)
    {
        foreach (var file in files)
        {
            var name = Path.GetFileName(file.Path);
            var displayPath = Operation is "Read" or "Delete"
                ? Path.Combine(SourceDir, name)
                : Path.Combine(TargetDir, name);

            if (failedNames.Contains(name))
            {
                if (_loggedFailures.Add(name)) AddOutput($"{displayPath} ← failed after {Retries} retries");
                continue;
            }

            if (!file.Completed || file.Failed || !_loggedFiles.Add(file.Path))
                continue;

            var size = string.Format(CultureInfo.InvariantCulture, "{0:0.0} KB", file.Bytes / 1024.0);
            AddOutput(AtomicWrite
                ? $"{displayPath} ← written atomically (tmp → File.Move overwrite) · {size}"
                : $"{displayPath} ← overwritten directly · {size}");
        }
    }

    private void AddOutput(string line)
    {
        OutputRows.Insert(0, line);
        while (OutputRows.Count > 20) OutputRows.RemoveAt(OutputRows.Count - 1);
    }

    private void UpdateRows(IReadOnlyList<DemoFileSnapshot> files, IReadOnlySet<string> failedNames)
    {
        for (var i = 0; i < GlobRows.Count; i++)
        {
            var row = GlobRows[i];
            var name = FileName(i + 1);
            var matches = files
                .Where(f => string.Equals(Path.GetFileName(f.Path), name, StringComparison.OrdinalIgnoreCase))
                .ToList();
            var failed = failedNames.Contains(name);
            var done = matches.Any(static f => f is { Completed: true, Failed: false });
            var active = matches.Any(static f => f.Active || f.Failed);
            row.IsDone = done || failed;
            row.IsActive = active && !row.IsDone;
            row.IsQueued = row is { IsDone: false, IsActive: false };
            row.StateText = failed ? "Failed" : row.IsDone ? "Done" : row.IsActive ? "In flight" : "Queued";
        }

        var activeFiles = files
            .Where(static f => f.Active)
            .Select(static f => Path.GetFileName(f.Path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        for (var j = 0; j < WorkerRows.Count; j++)
        {
            var worker = WorkerRows[j];
            if (activeFiles.Count == 0 || j >= Concurrency)
            {
                worker.File = "—";
                worker.Progress = 0;
                worker.IsActive = false;
                worker.IsWarn = false;
                continue;
            }

            var file = activeFiles[j % activeFiles.Count];
            worker.File = file;
            worker.Progress = 0;
            worker.IsActive = true;
            worker.IsWarn = false;
        }

        FileDetailRows.Clear();
        foreach (var file in files.OrderByDescending(static f => f.StartedAt).Take(2))
        {
            var stage = file.Failed
                ? failedNames.Contains(Path.GetFileName(file.Path))
                    ? "failed"
                    : "retrying"
                : file.Completed
                    ? OperationVerb + "ed"
                    : file.Active
                        ? "in flight"
                        : "queued";
            FileDetailRows.Add(new IoFileDetailRow(
                Path.Combine(Operation is "Read" or "Delete" ? SourceDir : TargetDir, Path.GetFileName(file.Path)),
                string.Format(CultureInfo.InvariantCulture, "{0:0.0} KB", file.Bytes / 1024.0),
                stage,
                string.Format(CultureInfo.InvariantCulture, "{0:0} ms", file.ElapsedMs)));
        }
    }

    protected override Task RunLibraryDemoAsync(CancellationToken cancellationToken) =>
        RunMonitoredAsync((ct, monitor) => DemoExecutor.RunIoAsync(
                ct,
                new IoRunOptions(
                    Operation,
                    Concurrency,
                    Retries,
                    CreateDirectories,
                    OverwriteExisting,
                    GlobPattern,
                    SourceDir,
                    TargetDir,
                    AtomicWrite),
                monitor),
            cancellationToken);
}
