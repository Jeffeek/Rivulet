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
    private int _tick;
    private double _elapsedSeconds;
    private const int DownloadTotalMb = 208;

    [ObservableProperty]
    private string _mode = "Requests";
    [ObservableProperty]
    private double _throughput;
    [ObservableProperty]
    private int _selectedTab;
    [ObservableProperty]
    private int _concurrency = 6;
    [ObservableProperty]
    private int _retries = 3;
    [ObservableProperty]
    private int _rateLimit = 50;
    [ObservableProperty]
    private string _clientName = "api";
    [ObservableProperty]
    private string _endpoints = "/items/1..6";
    [ObservableProperty]
    private string _retriableStatuses = "408, 429, 5xx";
    [ObservableProperty]
    private bool _enableResume = true;
    [ObservableProperty]
    private bool _validateContentLength = true;
    [ObservableProperty]
    private string _destinationFolder = "downloads/";
    [ObservableProperty]
    private int _requestsCompleted;
    [ObservableProperty]
    private int _activeRequests;
    [ObservableProperty]
    private int _retried;
    [ObservableProperty]
    private int _errors;
    [ObservableProperty]
    private bool _hasErrors;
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
    public bool HasNoErrors => Errors == 0;
    public string ResumeBadgeText => EnableResume ? "Resume enabled" : "Resume disabled";
    public bool ResumeEnabled => EnableResume;
    public bool ResumeDisabled => !EnableResume;
    public string DownloadFileName => $"{DestinationFolder.Trim('/')}/archive-2025-q1.tar.gz";
    public string DownloadSizeText => string.Format(CultureInfo.InvariantCulture, "{0:0} MB / {1} MB", DownloadProgress * DownloadTotalMb / 100.0, DownloadTotalMb);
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
                ParseStatusTokens(RetriableStatuses).Select(static t => t.EndsWith("00", StringComparison.OrdinalIgnoreCase) && t.StartsWith('5')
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
        ? [.. Enumerable.Range(1, 6).Select(static i => $"/downloads/file-{i}.bin")]
        : ParsePaths(Endpoints);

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

    private static List<string> ParsePaths(string? endpoints)
    {
        var result = new List<string>();
        var text = (endpoints ?? string.Empty).Trim();
        if (text.StartsWith("GET ", StringComparison.OrdinalIgnoreCase))
            text = text[4..];
        foreach (var raw in text.Split([',', ';', '\n', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var token = raw;
            var rangeIdx = token.IndexOf("..", StringComparison.Ordinal);
            if (rangeIdx > 0)
            {
                var prefix = token[..rangeIdx];
                var digits = prefix.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray();
                var head = prefix[..^digits.Length];
                if (digits.Length > 0 && int.TryParse(new string(digits), out var from) && int.TryParse(token[(rangeIdx + 2)..], out var to) && to >= from)
                {
                    for (var i = from; i <= to; i++)
                        result.Add($"{head}{i}");
                    continue;
                }
            }

            if (!token.StartsWith('/'))
                token = "/" + token;
            result.Add(token);
        }

        return result.Count == 0 ? ["/items/1", "/items/2", "/items/3", "/items/4", "/items/5", "/items/6"] : result;
    }

    private static IEnumerable<string> ParseStatusTokens(string? text) =>
        (text ?? string.Empty).Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(static t => t.ToLowerInvariant().Replace("xx", "00"));

    private static bool IsRetriable(IEnumerable<string> tokens, int code)
    {
        foreach (var t in tokens)
        {
            switch (t)
            {
                case "500" when code is >= 500 and <= 599:
                case "400" when code is >= 400 and <= 499:
                    return true;
            }

            if (int.TryParse(t, out var c) && c == code)
                return true;
        }

        return false;
    }

    protected override void OnReset()
    {
        _tick = 0;
        _elapsedSeconds = 0;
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
        ActiveRequests = Math.Min(Concurrency, TotalRequests);
        OnPropertyChanged(nameof(ActiveText));
        OnPropertyChanged(nameof(BoardCaption));
    }

    protected override void OnTick()
    {
        if (RequestsCompleted >= TotalRequests)
        {
            FinishRun();
            return;
        }

        _tick++;
        _elapsedSeconds += 0.1;
        if (_tick % 3 != 0)
            return;

        var index = RequestsCompleted;
        RequestsCompleted = Math.Min(TotalRequests, RequestsCompleted + 1);
        ActiveRequests = RequestsCompleted >= TotalRequests ? 0 : Math.Min(Concurrency, TotalRequests - RequestsCompleted);
        Throughput = RequestsCompleted / Math.Max(0.1, _elapsedSeconds);

        if (index < BoardRows.Count)
            CompleteRow(BoardRows[index]);

        DownloadProgress = Math.Min(100, RequestsCompleted * 100.0 / Math.Max(1, TotalRequests));

        // Mark remaining queued rows as running when there is capacity.
        for (var i = RequestsCompleted; i < BoardRows.Count; i++)
        {
            var row = BoardRows[i];
            if (row.Kind != "pending" || i - RequestsCompleted >= ActiveRequests)
                continue;

            row.Kind = "run";
            row.Meta = "In flight";
            row.StatusText = "Running";
            RaiseRow(row);
        }

        OnPropertyChanged(nameof(ActiveText));
        OnPropertyChanged(nameof(BoardCaption));
        if (RequestsCompleted >= TotalRequests)
            FinishRun();
    }

    private void CompleteRow(HttpRequestRow row)
    {
        var now = DateTime.Now.ToString("HH':'mm':'ss'.'fff", CultureInfo.InvariantCulture);
        if (IsDownloads)
        {
            var resumed = EnableResume && Retried == 0 && row.Path.EndsWith("file-1.bin", StringComparison.Ordinal);
            row.Kind = "ok";
            row.Meta = resumed ? "206 Partial · resumed" : "200 OK";
            row.StatusText = "200 OK";
            RaiseRow(row);
            RetryLog.Insert(0, $"[{now}] GET {row.Path} · {(resumed ? "Range resume (206 Partial Content)" : "200 OK")} · {DownloadSizeText}");
            TrimLog();
            return;
        }

        var tokens = ParseStatusTokens(RetriableStatuses).ToList();
        if (row.Path.Contains("items/3", StringComparison.Ordinal) || row.Path.Contains("items/4", StringComparison.Ordinal))
        {
            var code = row.Path.Contains("items/3", StringComparison.Ordinal) ? 429 : 503;
            var retriable = IsRetriable(tokens, code);
            if (retriable && Retries > 0)
            {
                Retried++;
                row.Kind = "warn";
                row.StatusText = code == 429 ? "429 → 200 OK" : "503 → 200 OK";
                row.Meta = code == 429 ? "Attempt 2/3 · Retry-After 1s" : "Attempt 2/3 · Retry-After 0s";
                RetryLog.Insert(0, $"[{now}] {row.Path} · {code} Retry-After · attempt 1/{Retries + 1} sleeping · then 200 OK");
            }
            else
            {
                Errors++;
                row.Kind = "fail";
                row.StatusText = code == 429 ? "429 Too Many Requests" : "503 Service Unavailable";
                row.Meta = retriable ? "Retries exhausted" : "Non-retriable status";
                ErrorRows.Insert(0,
                    new HttpErrorRow(
                        $"GET {row.Path}",
                        "HttpRequestException",
                        retriable
                            ? $"HTTP {code} after {Retries} retries exhausted → OnHttpErrorAsync"
                            : $"HTTP {code} is not in RetriableStatusCodes",
                        now));
                RetryLog.Insert(0, $"[{now}] {row.Path} · {code} · {row.Meta} → OnHttpErrorAsync");
            }

            RaiseRow(row);
            TrimLog();
            return;
        }

        if (row.Path.Contains("items/5", StringComparison.Ordinal))
        {
            Errors++;
            row.Kind = "fail";
            row.StatusText = "Timeout";
            row.Meta = $"{DemoExecutor.HttpRequestTimeoutMs:N0} ms";
            ErrorRows.Insert(0, new HttpErrorRow($"GET {row.Path}", "TaskCanceledException", $"Request exceeded {DemoExecutor.HttpRequestTimeoutMs:N0} ms RequestTimeout → OnHttpErrorAsync", now));
            RetryLog.Insert(0, $"[{now}] {row.Path} · Timeout {DemoExecutor.HttpRequestTimeoutMs:N0} ms · retries exhausted → OnHttpErrorAsync");
            RaiseRow(row);
            TrimLog();
            return;
        }

        row.Kind = "ok";
        row.StatusText = "200 OK";
        row.Meta = string.Format(CultureInfo.InvariantCulture, "{0:0} ms", 42 + ((row.Path.Length * 7) % 80));
        RaiseRow(row);
    }

    private void TrimLog()
    {
        while (RetryLog.Count > 40)
            RetryLog.RemoveAt(RetryLog.Count - 1);
    }

    protected override Task RunLibraryDemoAsync(CancellationToken cancellationToken) =>
        DemoExecutor.RunHttpAsync(
            cancellationToken,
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
                DestinationFolder
            )
        );
}
