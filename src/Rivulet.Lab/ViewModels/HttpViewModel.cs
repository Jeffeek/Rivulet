using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public sealed record HttpErrorRow(
    string Endpoint,
    string Exception,
    string Detail,
    string Time
);

public sealed partial class HttpRequestRow(string path) : ObservableObject
{
    [ObservableProperty]
    private string _meta = "—";
    [ObservableProperty]
    private string _statusText = "Queued";
    [ObservableProperty]
    private string _kind = "pending";

    // ReSharper disable once MemberCanBeMadeStatic.Global
    public string Method => "GET";
    public string Path { get; } = path;
    public string UrlText => $"GET {Path}";
    public bool IsOk => Kind == "ok";
    public bool IsWarn => Kind == "warn";
    public bool IsFail => Kind == "fail";
    public bool IsRunning => Kind == "run";
    public bool IsPending => Kind == "pending";
    public bool HasKind => Kind != "pending";

    internal void NotifyDerived()
    {
        OnPropertyChanged(nameof(IsOk));
        OnPropertyChanged(nameof(IsWarn));
        OnPropertyChanged(nameof(IsFail));
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsPending));
        OnPropertyChanged(nameof(HasKind));
    }
}

// ReSharper disable once MemberCanBeInternal
public sealed partial class HttpViewModel : DemoViewModelBase
{
    private int _renderedErrors;
    private long _downloadDoneBytes;
    private long _downloadTotalBytes;
    private readonly Dictionary<string, int> _loggedAttempts = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _loggedCompletions = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _loggedResumes = new(StringComparer.OrdinalIgnoreCase);

    [ObservableProperty]
    private string _mode = "Requests";
    [ObservableProperty]
    private double _throughput;
    [ObservableProperty]
    private int _selectedTab;
    [ObservableProperty]
    private int _concurrency = HttpRunOptions.Default.Concurrency;
    [ObservableProperty]
    private int _retries = HttpRunOptions.Default.Retries;
    [ObservableProperty]
    private int _rateLimit = HttpRunOptions.Default.RateLimit;
    [ObservableProperty]
    private string _clientName = HttpRunOptions.Default.ClientName;
    [ObservableProperty]
    private string _endpoints = HttpRunOptions.Default.Endpoints;
    [ObservableProperty]
    private string _retriableStatuses = HttpRunOptions.Default.RetriableStatuses;
    [ObservableProperty]
    private bool _enableResume = HttpRunOptions.Default.EnableResume;
    [ObservableProperty]
    private bool _validateContentLength = HttpRunOptions.Default.ValidateContentLength;
    [ObservableProperty]
    private string _destinationFolder = HttpRunOptions.Default.DestinationFolder;
    [ObservableProperty]
    private int _requestsCompleted;
    [ObservableProperty]
    private int _activeRequests;
    [ObservableProperty]
    private int _retried;
    [ObservableProperty]
    private int _errors;
    [ObservableProperty]
    private double _downloadProgress;

    public override string PackageKey => "Http";
    public override string PackageLabel => "Rivulet.Http";
    public override string ScreenTitle => "Parallel requests with retries & resumable downloads";
    public override string ScreenSubtitle => "IHttpClientFactory-backed request pool with Retry-After honoring, rate limiting, and Range-resume downloads.";
    public int TotalRequests => BoardRows.Count;
    public bool IsRequests => Mode == "Requests";
    public bool IsDownloads => Mode == "Downloads";
    public bool IsNotDownloads => !IsDownloads;
    public string ThroughputText => string.Format(CultureInfo.InvariantCulture, "{0:0.0} req/s", Throughput);
    public string CompletedText => $"{RequestsCompleted} / {TotalRequests}";
    public string ActiveText => $"{ActiveRequests} active";

    public string BoardCaption => IsDownloads
        ? $"Resume={(EnableResume ? "on" : "off")}  ·  ValidateContentLength={(ValidateContentLength ? "on" : "off")}"
        : $"Active: {ActiveRequests} · Rate limit: {RateLimit}/s";

    public string RateLimitCaption => $"{RateLimit}/s limit";
    public string CanvasTitle => IsDownloads ? "Download board" : "Request board";
    public string PoolCaption => $"Pool · {Concurrency} connections";
    public string RetriedHint => string.IsNullOrWhiteSpace(RetriableStatuses) ? "none" : RetriableStatuses;
    public string ErrorHint => Errors > 0 ? (ErrorRows.FirstOrDefault()?.Exception.Replace("Exception", "", StringComparison.Ordinal) ?? "error") : "none";
    public bool HasErrors => Errors > 0;
    public bool HasNoErrors => Errors == 0;
    public string ResumeBadgeText => EnableResume ? "Resume enabled" : "Resume disabled";
    public bool ResumeEnabled => EnableResume;
    public bool ResumeDisabled => !EnableResume;
    public string DownloadFileName => $"{DestinationFolder.Trim('/')}/{DemoSpec.HttpDownloadFileName(1)}";

    public string DownloadSizeText => string.Format(
        CultureInfo.InvariantCulture,
        "{0:0.00} MB / {1:0.00} MB",
        _downloadDoneBytes / (1024.0 * 1024.0),
        _downloadTotalBytes / (1024.0 * 1024.0));

    public string DownloadPercentText => string.Format(CultureInfo.InvariantCulture, "{0:0}%", DownloadProgress);
    public string ClientCaption => string.IsNullOrWhiteSpace(ClientName) ? "default client" : $"\"{ClientName}\"";

    public ObservableCollection<HttpErrorRow> ErrorRows { get; } = [];
    public ObservableCollection<HttpRequestRow> BoardRows { get; } = [];
    public ObservableCollection<HttpRequestRow> RequestRows => BoardRows;
    public ObservableCollection<string> RetryLog { get; } = [];

    public string CodeSnippet
    {
        get
        {
            var statuses = string.Join(", ",
                DemoExecutor.ParseStatusTokens(RetriableStatuses).Select(static t => t == "5xx"
                    ? "HttpStatusCode.ServiceUnavailable"
                    : int.TryParse(t, out var c)
                        ? $"((HttpStatusCode){c})"
                        : "HttpStatusCode.ServiceUnavailable"));
            var mode = IsDownloads
                ? CodeText.Lines(
                    "var downloads = uris.Select((u, i) => (u, Path.Combine(root, $\"file-{i + 1}.bin\")));",
                    "await downloads.DownloadParallelAsync(client, new StreamingDownloadOptions",
                    "{",
                    "    HttpOptions = options,",
                    $"    EnableResume = {EnableResume.ToString().ToLowerInvariant()},",
                    $"    ValidateContentLength = {ValidateContentLength.ToString().ToLowerInvariant()},",
                    "    OverwriteExisting = true",
                    "}, ct);")
                : "var responses = await uris.GetParallelAsync(client, options, ct);";
            return CodeText.Lines(
                "var options = new HttpOptions",
                "{",
                "    ParallelOptions = new ParallelOptionsRivulet",
                "    {",
                $"        MaxDegreeOfParallelism = {Concurrency}, MaxRetries = {Retries},",
                $"        RateLimit = new RateLimitOptions {{ TokensPerSecond = {RateLimit} }}",
                "    },",
                $"    RetriableStatusCodes = [{statuses}],",
                "    RespectRetryAfterHeader = true,",
                $"    RequestTimeout = TimeSpan.FromMilliseconds({DemoExecutor.HttpRequestTimeoutMs})",
                "};",
                $"// Named client \"{ClientName}\" · endpoints: {Endpoints}",
                mode);
        }
    }

    internal HttpViewModel() => OnReset();

    [RelayCommand]
    private void SetMode(string mode) => Mode = mode;

    // ReSharper disable UnusedParameterInPartialMethod
    partial void OnModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsRequests));
        OnPropertyChanged(nameof(IsDownloads));
        OnPropertyChanged(nameof(IsNotDownloads));
        OnPropertyChanged(nameof(BoardCaption));
        OnPropertyChanged(nameof(CanvasTitle));
        OnPropertyChanged(nameof(CodeSnippet));
        RebuildRows();
    }

    partial void OnThroughputChanged(double value) => OnPropertyChanged(nameof(ThroughputText));
    partial void OnRequestsCompletedChanged(int value) => OnPropertyChanged(nameof(CompletedText));

    partial void OnActiveRequestsChanged(int value)
    {
        OnPropertyChanged(nameof(ActiveText));
        OnPropertyChanged(nameof(BoardCaption));
    }

    partial void OnRateLimitChanged(int value)
    {
        OnPropertyChanged(nameof(RateLimitCaption));
        OnPropertyChanged(nameof(BoardCaption));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnConcurrencyChanged(int value)
    {
        OnPropertyChanged(nameof(BoardCaption));
        OnPropertyChanged(nameof(PoolCaption));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnRetriesChanged(int value) => OnPropertyChanged(nameof(CodeSnippet));

    partial void OnEnableResumeChanged(bool value)
    {
        OnPropertyChanged(nameof(BoardCaption));
        OnPropertyChanged(nameof(ResumeBadgeText));
        OnPropertyChanged(nameof(ResumeEnabled));
        OnPropertyChanged(nameof(ResumeDisabled));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnValidateContentLengthChanged(bool value)
    {
        OnPropertyChanged(nameof(BoardCaption));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnErrorsChanged(int value)
    {
        OnPropertyChanged(nameof(HasErrors));
        OnPropertyChanged(nameof(HasNoErrors));
        OnPropertyChanged(nameof(ErrorHint));
    }

    partial void OnRetriedChanged(int value) => OnPropertyChanged(nameof(RetriedHint));

    partial void OnDownloadProgressChanged(double value)
    {
        OnPropertyChanged(nameof(DownloadSizeText));
        OnPropertyChanged(nameof(DownloadPercentText));
    }

    partial void OnEndpointsChanged(string value)
    {
        if (IsStopped)
            RebuildRows();
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnRetriableStatusesChanged(string value)
    {
        OnPropertyChanged(nameof(RetriedHint));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnClientNameChanged(string value)
    {
        OnPropertyChanged(nameof(ClientCaption));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnDestinationFolderChanged(string value) => OnPropertyChanged(nameof(DownloadFileName));

    // ReSharper restore UnusedParameterInPartialMethod

    private List<string> CurrentPaths() => IsDownloads
        ? [.. Enumerable.Range(1, DemoSpec.HttpFileCount).Select(static i => DemoSpec.HttpDownloadPath(i))]
        : DemoExecutor.ParseEndpointPaths(Endpoints);

    private void RebuildRows()
    {
        BoardRows.Clear();
        foreach (var p in CurrentPaths())
            BoardRows.Add(new HttpRequestRow(p));
        OnPropertyChanged(nameof(TotalRequests));
        OnPropertyChanged(nameof(CompletedText));
        foreach (var r in BoardRows) RaiseRow(r);
    }

    private static void RaiseRow(HttpRequestRow r) => r.NotifyDerived();

    protected override void OnReset()
    {
        _renderedErrors = 0;
        _downloadDoneBytes = 0;
        _downloadTotalBytes = 0;
        _loggedAttempts.Clear();
        _loggedCompletions.Clear();
        _loggedResumes.Clear();
        Throughput = 0;
        RequestsCompleted = 0;
        ActiveRequests = 0;
        Retried = 0;
        Errors = 0;
        ErrorRows.Clear();
        RetryLog.Clear();
        DownloadProgress = 0;
        SelectedTab = 0;
        RebuildRows();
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

        var attempts = monitor.HttpAttempts;
        LogNewAttempts(attempts);

        var errors = monitor.Errors;
        while (_renderedErrors < errors.Count)
        {
            var e = errors[_renderedErrors++];
            var path = e.ItemIndex >= 0 && e.ItemIndex < BoardRows.Count ? BoardRows[e.ItemIndex].Path : "—";
            ErrorRows.Insert(0,
                new HttpErrorRow(
                    $"GET {path}",
                    e.ExceptionType,
                    e.Message,
                    e.Timestamp.ToString(TimeFormats.Clock, CultureInfo.InvariantCulture)));
        }

        Errors = errors.Count;
        Retried = attempts.Count(static a => a.Attempt > 1);
        ActiveRequests = monitor.Active;
        Throughput = monitor.Throughput;
        RequestsCompleted = Math.Min(TotalRequests, monitor.Completed + monitor.ErrorCount);

        if (IsDownloads)
            UpdateDownloadRows(monitor);
        else
            UpdateRequestRows(monitor, attempts);

        if (!monitor.IsCompleted)
            return;

        ActiveRequests = 0;
        FinishRun();
    }

    private void LogNewAttempts(IEnumerable<DemoHttpAttemptSnapshot> attempts)
    {
        foreach (var attempt in from attempt in attempts
                                let seen = _loggedAttempts.GetValueOrDefault(attempt.Path)
                                where attempt.Attempt > seen
                                select attempt)
        {
            _loggedAttempts[attempt.Path] = attempt.Attempt;
            var status = attempt.StatusCode == 0 ? "ERR" : attempt.StatusCode.ToString(CultureInfo.InvariantCulture);
            var retryAfter = attempt.RetryAfter is { } after ? $" · Retry-After {after}s" : string.Empty;
            RetryLog.Insert(0,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "[{0}] GET {1} · attempt {2} · {3}{4} · {5:0} ms",
                    attempt.Timestamp.ToString(TimeFormats.Clock, CultureInfo.InvariantCulture),
                    attempt.Path,
                    attempt.Attempt,
                    status,
                    retryAfter,
                    attempt.ElapsedMs));
        }

        TrimLog();
    }

    private void UpdateRequestRows(DemoRunMonitor monitor, IReadOnlyList<DemoHttpAttemptSnapshot> attempts)
    {
        var completions = monitor.Completions;
        var errors = monitor.Errors;
        foreach (var (row, index) in BoardRows.Select(static (r, i) => (r, i)))
        {
            var pathAttempts = attempts.Where(a => string.Equals(a.Path, row.Path, StringComparison.OrdinalIgnoreCase)).ToList();
            var failed = errors.Any(e => e.ItemIndex == index);
            var completed = completions.Any(c => c.Index == index && !c.Failed);
            var active = monitor.ActiveItems.Any(a => a.Index == index);
            var last = pathAttempts.Count > 0 ? pathAttempts[^1] : null;

            if (failed)
            {
                row.Kind = "fail";
                row.StatusText = last is { StatusCode: not 0 } ? StatusLabel(last.StatusCode) : "Failed";
                row.Meta = last is not null
                    ? string.Format(CultureInfo.InvariantCulture, "Attempt {0} · {1:0} ms", last.Attempt, last.ElapsedMs)
                    : "Failed";
            }
            else if (completed && last is not null)
            {
                row.Kind = pathAttempts.Count > 1 ? "warn" : "ok";
                row.StatusText = pathAttempts.Count > 1
                    ? string.Join(" → ", pathAttempts.Select(static a => a.StatusCode == 200 ? "200" : StatusLabel(a.StatusCode)))
                    : StatusLabel(last.StatusCode);
                var retryAfter = pathAttempts.FirstOrDefault(static a => a.RetryAfter is not null)?.RetryAfter;
                row.Meta = retryAfter is not null
                    ? string.Format(CultureInfo.InvariantCulture, "Attempt {0} · Retry-After {1}s · {2:0} ms", last.Attempt, retryAfter, last.ElapsedMs)
                    : string.Format(CultureInfo.InvariantCulture, "{0:0} ms", last.ElapsedMs);
            }
            else if (active || last is not null)
            {
                row.Kind = "run";
                row.StatusText = last is { StatusCode: not 0 } ? StatusLabel(last.StatusCode) : "Running";
                row.Meta = last is not null
                    ? string.Format(CultureInfo.InvariantCulture, "Attempt {0} · {1:0} ms", last.Attempt, last.ElapsedMs)
                    : "In flight";
            }
            else
            {
                row.Kind = "pending";
                row.StatusText = "Queued";
                row.Meta = "—";
            }

            RaiseRow(row);
        }
    }

    private void UpdateDownloadRows(DemoRunMonitor monitor)
    {
        var downloads = monitor.Downloads;
        long done = 0;
        long total = 0;
        var activeItems = monitor.ActiveItems;
        foreach (var (row, index) in BoardRows.Select(static (r, i) => (r, i)))
        {
            var download = downloads.FirstOrDefault(d => string.Equals(d.Path, row.Path, StringComparison.OrdinalIgnoreCase));
            if (download is null)
            {
                row.Kind = activeItems.Any(a => a.Index == index) ? "run" : "pending";
                row.StatusText = row.Kind == "run" ? "Downloading" : "Queued";
                row.Meta = "—";
                RaiseRow(row);
                continue;
            }

            done += download.Bytes;
            total += download.TotalBytes ?? download.Bytes;

            if (download.Completed)
            {
                row.Kind = "ok";
                row.StatusText = download.Resumed ? "206 Partial" : "200 OK";
                row.Meta = string.Format(CultureInfo.InvariantCulture, "{0:0.0} KB · {1}", download.Bytes / 1024.0, download.Resumed ? $"resumed @ {download.ResumeOffset}" : "fresh");
                if (_loggedCompletions.Add(row.Path))
                {
                    RetryLog.Insert(0,
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "[{0}] GET {1} · {2} · {3:0.0} KB{4}",
                            DateTime.Now.ToString(TimeFormats.Clock, CultureInfo.InvariantCulture),
                            row.Path,
                            row.StatusText,
                            download.Bytes / 1024.0,
                            download.Resumed
                                ? $" · Range resume offset {download.ResumeOffset}"
                                : string.Empty));
                }
            }
            else if (download.Bytes > 0 || activeItems.Any(a => a.Index == index))
            {
                row.Kind = "run";
                row.StatusText = "Downloading";
                row.Meta = download.TotalBytes is { } t
                    ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} / {1:0.0} KB", download.Bytes / 1024.0, t / 1024.0)
                    : string.Format(CultureInfo.InvariantCulture, "{0:0.0} KB", download.Bytes / 1024.0);
                if (download.Resumed && _loggedResumes.Add(row.Path))
                {
                    RetryLog.Insert(0,
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "[{0}] GET {1} · Range resume from {2} bytes",
                            DateTime.Now.ToString(TimeFormats.Clock, CultureInfo.InvariantCulture),
                            row.Path,
                            download.ResumeOffset));
                }
            }
            else
            {
                row.Kind = "pending";
                row.StatusText = "Queued";
                row.Meta = "—";
            }

            RaiseRow(row);
        }

        _downloadDoneBytes = done;
        _downloadTotalBytes = total;
        DownloadProgress = total > 0 ? Math.Min(100, done * 100.0 / total) : 0;
        OnPropertyChanged(nameof(DownloadSizeText));
        OnPropertyChanged(nameof(DownloadPercentText));
        TrimLog();
    }

    private static string StatusLabel(int code) => code switch
    {
        0 => "Failed",
        200 => "200 OK",
        429 => "429 Too Many Requests",
        503 => "503 Service Unavailable",
        _ => code.ToString(CultureInfo.InvariantCulture)
    };

    private void TrimLog()
    {
        while (RetryLog.Count > 40)
            RetryLog.RemoveAt(RetryLog.Count - 1);
    }

    protected override Task RunLibraryDemoAsync(CancellationToken cancellationToken) =>
        RunMonitoredAsync((ct, monitor) => DemoExecutor.RunHttpAsync(
                ct,
                new HttpRunOptions(
                    Concurrency,
                    Retries,
                    RateLimit,
                    IsDownloads,
                    EnableResume,
                    ValidateContentLength,
                    ClientName,
                    Endpoints,
                    RetriableStatuses,
                    DestinationFolder),
                monitor),
            cancellationToken);
}
