using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public partial class HostingViewModel : DemoViewModelBase
{
    private int _tick;
    private int _seconds;
    private int _published;
    public override string PackageKey => "Hosting";
    public override string PackageLabel => "Rivulet.Hosting";
    public override string ScreenTitle => "Generic Host worker service & health checks";
    public override string ScreenSubtitle => "Microsoft.Extensions.Hosting integration with DI profiles, IConfiguration binding, graceful drain, and /health probes.";
    public override string InfoText => "Rivulet.Hosting registers named ParallelOptionsRivulet profiles via AddRivulet, binds them from IConfiguration, and provides ParallelWorkerService / ParallelBackgroundService with graceful drain plus health checks.";

    [ObservableProperty] private string _namedProfile = "HighThroughput";
    [ObservableProperty] private bool _isHostRunning;
    [ObservableProperty] private int _processed;
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private int _activeWorkers;
    [ObservableProperty] private int _queueDepth;
    [ObservableProperty] private int _errors;
    [ObservableProperty] private string _workerService = "ParallelWorkerService<DataItem, ProcessedItem>";
    [ObservableProperty] private string _configurationSource = "appsettings.json";
    [ObservableProperty] private bool _reloadOnChange = true;

    public bool IsHighThroughput => NamedProfile == "HighThroughput";
    public bool IsLowLatency => NamedProfile == "LowLatency";
    public string UptimeText => TimeSpan.FromSeconds(_seconds).ToString(@"hh\:mm\:ss");
    public string ProcessedText => Processed.ToString("N0", CultureInfo.InvariantCulture);
    public string HostStateText => IsHostRunning ? "Running" : "Stopped";
    public string DrainText => IsHostRunning ? "Draining on stop enabled" : "Host stopped";
    public string ActiveWorkersText => $"{ActiveWorkers} / {MaxDop}";
    public string QueueText => $"Queue {QueueDepth}";
    public string HostButtonText => "Stop host";
    public string PublishButtonText => "Publish item";
    public string MaxDopText => MaxDop.ToString();
    public string MaxDopOptionText => MaxDop.ToString();
    public string RateLimitText => IsHighThroughput ? "500/s · burst 1000" : "100/s · burst 100";
    public string ErrorModeText => IsHighThroughput ? "CollectAndContinue" : "FailFast";
    public string ProfileChip => NamedProfile;
    public int MaxDop => IsHighThroughput ? 50 : 12;
    public string AddRivuletLine => $"AddRivulet(\"{NamedProfile}\")";
    public string HealthText => Errors > 10 ? "Degraded" : "Healthy";
    public double HealthErrorRate => Processed > 0 ? Errors * 100.0 / Processed : 0;
    public string HealthErrorRateValue => string.Format(CultureInfo.InvariantCulture, "{0:0.0}%", HealthErrorRate);
    public string HealthErrorRateText => string.Format(CultureInfo.InvariantCulture, "{0:0.0}% error rate", HealthErrorRate);
    public string LastProbeText => _seconds > 0 ? $"Last probe {TimeSpan.FromSeconds(_seconds).ToString(@"hh\:mm\:ss")}" : "Last probe —";
    public string ConfigurationJson => IsHighThroughput
        ? "{\"Rivulet\": { \"HighThroughput\": { \"MaxDegreeOfParallelism\": 50, \"RateLimit\": { \"TokensPerSecond\": 500, \"BurstCapacity\": 1000 }, \"ErrorMode\": \"CollectAndContinue\" } } }"
        : "{\"Rivulet\": { \"LowLatency\": { \"MaxDegreeOfParallelism\": 12, \"RateLimit\": { \"TokensPerSecond\": 100, \"BurstCapacity\": 100 }, \"ErrorMode\": \"FailFast\" } } }";
    public IReadOnlyList<string> WorkerServices { get; } = ["ParallelWorkerService<DataItem, ProcessedItem>", "ParallelBackgroundService<DataItem>"];
    public IReadOnlyList<string> ConfigSources { get; } = ["appsettings.json", "appsettings.Production.json", "environment variables"];
    public ObservableCollection<string> HostLog { get; } = [];

    public HostingViewModel() => OnReset();

    [RelayCommand]
    private void SetProfile(string profile)
    {
        if (!IsStopped) return;
        NamedProfile = profile;
    }

    [RelayCommand]
    private void PublishItem()
    {
        if (!IsHostRunning) return;
        _published++;
        QueueDepth++;
        Processed++;
        var line = $"{DateTime.Now:HH:mm:ss} [INF] Published DataItem #{_published} · inbound channel depth {QueueDepth}";
        HostLog.Add(line);
        if (HostLog.Count > 40) HostLog.RemoveAt(0);
        OnPropertyChanged(nameof(QueueText));
        OnPropertyChanged(nameof(HostStateText));
    }

    [RelayCommand]
    private void StopHost()
    {
        if (IsHostRunning) Stop();
    }

    partial void OnNamedProfileChanged(string value) => NotifyHost();
    partial void OnProcessedChanged(int value) => OnPropertyChanged(nameof(ProcessedText));
    partial void OnActiveWorkersChanged(int value) => OnPropertyChanged(nameof(ActiveWorkersText));
    partial void OnQueueDepthChanged(int value) => OnPropertyChanged(nameof(QueueText));
    partial void OnIsHostRunningChanged(bool value) => NotifyHost();

    private void NotifyHost()
    {
        OnPropertyChanged(nameof(IsHighThroughput));
        OnPropertyChanged(nameof(IsLowLatency));
        OnPropertyChanged(nameof(HostStateText));
        OnPropertyChanged(nameof(DrainText));
        OnPropertyChanged(nameof(ActiveWorkersText));
        OnPropertyChanged(nameof(HostButtonText));
        OnPropertyChanged(nameof(MaxDopText));
        OnPropertyChanged(nameof(MaxDopOptionText));
        OnPropertyChanged(nameof(RateLimitText));
        OnPropertyChanged(nameof(ErrorModeText));
        OnPropertyChanged(nameof(ProfileChip));
        OnPropertyChanged(nameof(AddRivuletLine));
        OnPropertyChanged(nameof(HealthText));
        OnPropertyChanged(nameof(HealthErrorRate));
        OnPropertyChanged(nameof(HealthErrorRateValue));
        OnPropertyChanged(nameof(HealthErrorRateText));
        OnPropertyChanged(nameof(LastProbeText));
        OnPropertyChanged(nameof(ConfigurationJson));
    }

    protected override void OnReset()
    {
        _tick = 0;
        _seconds = 0;
        _published = 0;
        IsHostRunning = false;
        Processed = 0;
        ActiveWorkers = 0;
        QueueDepth = 0;
        Errors = 0;
        HostLog.Clear();
        SelectedTab = 0;
        NotifyHost();
    }

    protected override void OnStarted()
    {
        OnReset();
        IsHostRunning = true;
        ActiveWorkers = Math.Min(34, MaxDop);
        QueueDepth = 240;
        HostLog.Add($"{DateTime.Now:HH:mm:ss} [INF] Rivulet.Hosting: {WorkerService} started with profile \"{NamedProfile}\"");
        NotifyHost();
    }

    protected override void OnTick()
    {
        if (!IsHostRunning) return;
        _tick++;
        if (_tick % 10 == 0) _seconds++;
        if (_tick % 2 == 0)
        {
            var added = Math.Max(1, Math.Min(QueueDepth, MaxDop / 10));
            QueueDepth = Math.Max(0, QueueDepth - added);
            Processed += added;
            ActiveWorkers = Math.Min(MaxDop, Math.Max(1, ActiveWorkers + (QueueDepth > 20 ? 1 : -1)));
        }
        if (_tick % 50 == 25)
        {
            Errors++;
            HostLog.Add($"{DateTime.Now:HH:mm:ss} [WRN] RivuletHealthCheck: transient worker error #{Errors} · status {(Errors > 10 ? "Degraded" : "Healthy")}");
            OnPropertyChanged(nameof(HealthText));
            OnPropertyChanged(nameof(HealthErrorRate));
            OnPropertyChanged(nameof(HealthErrorRateValue));
            OnPropertyChanged(nameof(HealthErrorRateText));
        }
        OnPropertyChanged(nameof(UptimeText));
        OnPropertyChanged(nameof(LastProbeText));
    }

    protected override void OnStopped()
    {
        if (!IsHostRunning) return;
        HostLog.Add($"{DateTime.Now:HH:mm:ss} [INF] Graceful shutdown requested · draining inbound channel");
        IsHostRunning = false;
        ActiveWorkers = 0;
        NotifyHost();
    }

    protected override Task RunLibraryDemoAsync(CancellationToken cancellationToken) =>
        DemoExecutor.RunHostingAsync(cancellationToken, NamedProfile);
}
