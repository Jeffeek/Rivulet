using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public sealed record HttpErrorRow(string Endpoint, string Exception, string Detail, string Time);

public partial class HttpViewModel : DemoViewModelBase
{
    private int _tick;
    public override string PackageKey => "Http";
    public override string PackageLabel => "Rivulet.Http";
    public override string ScreenTitle => "Parallel requests with retries & resumable downloads";
    public override string ScreenSubtitle => "IHttpClientFactory-backed request pool with Retry-After honoring, rate limiting, and Range-resume downloads.";
    public override string InfoText => "Rivulet.Http wraps HttpClient calls with bounded concurrency, retriable status-code handling, Retry-After respect, and Range-based resumable downloads via EnableResume and ValidateContentLength.";

    [ObservableProperty] private string _mode = "Requests";
    [ObservableProperty] private double _throughput;
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private int _concurrency = 6;
    [ObservableProperty] private int _retries = 3;
    [ObservableProperty] private int _rateLimit = 50;
    [ObservableProperty] private string _clientName = "api";
    [ObservableProperty] private string _endpoints = "GET .../items/1…6";
    [ObservableProperty] private string _retriableStatuses = "408, 429, 5xx";
    [ObservableProperty] private bool _enableResume = true;
    [ObservableProperty] private bool _validateContentLength = true;
    [ObservableProperty] private string _destinationFolder = "downloads/";
    [ObservableProperty] private int _requestsCompleted;
    [ObservableProperty] private int _activeRequests;
    [ObservableProperty] private int _retried;
    [ObservableProperty] private int _errors;
    [ObservableProperty] private bool _hasErrors;
    [ObservableProperty] private double _downloadProgress = 68;

    public int TotalRequests => 6;
    public bool IsRequests => Mode == "Requests";
    public bool IsDownloads => Mode == "Downloads";
    public string ThroughputText => string.Format(CultureInfo.InvariantCulture, "{0:0.0} req/s", Throughput);
    public string CompletedText => $"{RequestsCompleted} / {TotalRequests}";
    public string ActiveText => $"{ActiveRequests} active";
    public string BoardCaption => IsDownloads
        ? $"Pool · {Concurrency} connections  ·  Resume={(EnableResume ? "on" : "off")}  ·  ValidateContentLength={(ValidateContentLength ? "on" : "off")}"
        : $"Active: {ActiveRequests} · Rate limit: {RateLimit}/s";
    public string RateLimitCaption => $"{RateLimit}/s limit";
    public string CanvasTitle => IsDownloads ? "Download board" : "Request board";
    public ObservableCollection<HttpErrorRow> ErrorRows { get; } = [];

    public HttpViewModel() => OnReset();

    [RelayCommand]
    private void SetMode(string mode) => Mode = mode;
    partial void OnModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsRequests));
        OnPropertyChanged(nameof(IsDownloads));
        OnPropertyChanged(nameof(BoardCaption));
        OnPropertyChanged(nameof(CanvasTitle));
    }
    partial void OnThroughputChanged(double value) => OnPropertyChanged(nameof(ThroughputText));
    partial void OnRequestsCompletedChanged(int value) => OnPropertyChanged(nameof(CompletedText));
    partial void OnActiveRequestsChanged(int value) { OnPropertyChanged(nameof(ActiveText)); OnPropertyChanged(nameof(BoardCaption)); }
    partial void OnRateLimitChanged(int value) { OnPropertyChanged(nameof(RateLimitCaption)); OnPropertyChanged(nameof(BoardCaption)); }
    partial void OnConcurrencyChanged(int value) => OnPropertyChanged(nameof(BoardCaption));
    partial void OnEnableResumeChanged(bool value) => OnPropertyChanged(nameof(BoardCaption));
    partial void OnValidateContentLengthChanged(bool value) => OnPropertyChanged(nameof(BoardCaption));
    partial void OnErrorsChanged(int value) => OnPropertyChanged(nameof(ErrorRows));

    protected override void OnReset()
    {
        _tick = 0;
        Throughput = 0;
        RequestsCompleted = 0;
        ActiveRequests = 0;
        Retried = 0;
        Errors = 0;
        ErrorRows.Clear();
        DownloadProgress = 0;
        SelectedTab = 0;
    }

    protected override void OnStarted()
    {
        OnReset();
        ActiveRequests = Math.Min(Concurrency, TotalRequests);
        OnPropertyChanged(nameof(ActiveText));
    }

    protected override void OnTick()
    {
        if (RequestsCompleted >= TotalRequests)
        {
            FinishRun();
            return;
        }
        _tick++;
        if (_tick % 3 != 0) return;
        RequestsCompleted = Math.Min(TotalRequests, RequestsCompleted + 1);
        ActiveRequests = RequestsCompleted >= TotalRequests ? 0 : Math.Min(Concurrency, TotalRequests - RequestsCompleted);
        Throughput = 12 + RequestsCompleted * 1.4 + Math.Sin(_tick * 0.1) * 1.6;
        if (RequestsCompleted == 3) Retried = 2;
        if (RequestsCompleted == 5 && Errors == 0)
        {
            Errors++;
            ErrorRows.Add(new HttpErrorRow("GET /items/5", "TaskCanceledException", "Request exceeded 5,000 ms PerAttemptTimeout after 3 retries", DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)));
        }
        if (IsDownloads) DownloadProgress = Math.Min(100, DownloadProgress + 8);
        OnPropertyChanged(nameof(ActiveText));
        if (RequestsCompleted >= TotalRequests) FinishRun();
    }

    protected override Task RunLibraryDemoAsync(CancellationToken cancellationToken) =>
        DemoExecutor.RunHttpAsync(cancellationToken, Concurrency, Retries, RateLimit, Mode == "Downloads", EnableResume, ValidateContentLength);
}
