using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public partial class HostingViewModel : DemoViewModelBase
{
    private int _tick;
    private int _published;
    private double _probeAgeSeconds;
    private bool _hasProbed;
    private double _secondsSinceSuccess;
    private double _lastProbeAt;
    private double _lastSuccessAt;

    [ObservableProperty]
    private string _namedProfile = HostingRunOptions.Default.Profile;
    [ObservableProperty]
    private bool _isHostRunning;
    [ObservableProperty]
    private int _processed;
    [ObservableProperty]
    private int _selectedTab;
    [ObservableProperty]
    private int _activeWorkers;
    [ObservableProperty]
    private int _queueDepth;
    [ObservableProperty]
    private int _errors;
    [ObservableProperty]
    private string _workerService = HostingRunOptions.Default.WorkerService;
    [ObservableProperty]
    private string _configurationSource = HostingRunOptions.Default.ConfigurationSource;
    [ObservableProperty]
    private bool _reloadOnChange = HostingRunOptions.Default.ReloadOnChange;

    public const int ShutdownTimeoutSeconds = DemoSpec.HostingShutdownTimeoutSeconds;
    public const double ErrorRateThresholdPercent = DemoSpec.HostingErrorRateThresholdPercent;
    public const int UnhealthyFailureThreshold = DemoSpec.HostingUnhealthyFailureThreshold;

    public override string PackageKey => "Hosting";
    public override string PackageLabel => "Rivulet.Hosting";
    public override string ScreenTitle => "Generic Host worker service & health checks";
    public override string ScreenSubtitle => "Microsoft.Extensions.Hosting integration with DI profiles, IConfiguration binding, graceful drain, and /health probes (simulated host state · real DI/worker path exercised on Run).";
    public bool IsHighThroughput => NamedProfile == HostingProfiles.HighThroughput.Name;
    public bool IsLowLatency => NamedProfile == HostingProfiles.LowLatency.Name;
    private HostingProfile ActiveProfile => HostingProfiles.For(NamedProfile);
    public string UptimeText => TimeSpan.FromSeconds(ElapsedSeconds).ToString(TimeFormats.DurationHms, CultureInfo.InvariantCulture);
    public string ProcessedText => Processed.ToString("N0", CultureInfo.InvariantCulture);
    public string HostStateText => IsHostRunning ? "Running" : "Stopped";
    public bool IsHostStopped => !IsHostRunning;
    public string DrainText => IsHostRunning ? "Draining on stop enabled" : "Host stopped";
    public string ActiveWorkersText => $"{ActiveWorkers} / {MaxDop}";
    public string QueueText => $"Queue {QueueDepth}";
    public string HostButtonText => IsHostRunning ? "Stop host" : "Host stopped";
    public string PublishButtonText => IsHostRunning ? "Publish item" : "Start host to publish";
    public string MaxDopText => MaxDop.ToString(CultureInfo.InvariantCulture);
    public string MaxDopOptionText => MaxDop.ToString(CultureInfo.InvariantCulture);
    public string RateLimitText => $"{ActiveProfile.TokensPerSecond}/s · burst {ActiveProfile.BurstCapacity}";
    public string ErrorModeText => ActiveProfile.ErrorMode;
    public string ProfileChip => NamedProfile;
    public int MaxDop => ActiveProfile.MaxDegreeOfParallelism;
    public string AddRivuletLine => $"AddRivulet(\"{NamedProfile}\", configuration)";
    public string HostedServiceLine => $"AddHostedService · {WorkerService}";
    public string ConfigBindingCaption => $"{ConfigurationSource} → ParallelOptionsRivulet · ReloadOnChange={(ReloadOnChange ? "on" : "off")}";
    public string HeaderLifecycleCaption => $"IHostApplicationLifetime · GracefulShutdownTimeout {ShutdownTimeoutSeconds} s";
    public string ShutdownTimeoutText => $"GracefulShutdownTimeout {ShutdownTimeoutSeconds} s";

    public bool IsUnhealthy => Errors >= UnhealthyFailureThreshold;
    public bool IsDegraded => !IsUnhealthy && HealthErrorRate >= ErrorRateThresholdPercent && Processed > 0;
    public bool IsHealthy => !IsUnhealthy && !IsDegraded;
    public string HealthText => IsUnhealthy ? "Unhealthy" : IsDegraded ? "Degraded" : "Healthy";
    public double HealthErrorRate => Processed > 0 ? Errors * 100.0 / Processed : 0;
    public string HealthErrorRateValue => string.Format(CultureInfo.InvariantCulture, "{0:0.0}%", HealthErrorRate);
    public string HealthErrorRateText => string.Format(CultureInfo.InvariantCulture, "{0:0.0}% error rate", HealthErrorRate);

    public string HealthThresholdText => string.Format(CultureInfo.InvariantCulture,
        "RivuletHealthCheck · status {0} · thresholds: error rate {1:0}% · failures {2}",
        HealthText,
        ErrorRateThresholdPercent,
        UnhealthyFailureThreshold
    );

    public string HealthDetailText => string.Format(CultureInfo.InvariantCulture,
        "Error rate {0:0.0}% {1} threshold {2:0}% · consecutive failures {3} / {4}",
        HealthErrorRate,
        HealthErrorRate >= ErrorRateThresholdPercent ? "above" : "below",
        ErrorRateThresholdPercent,
        Errors,
        UnhealthyFailureThreshold
    );

    public string ConsecutiveFailuresText => $"ConsecutiveFailures {Errors} · TimeSinceLastSuccess {TimeSpan.FromSeconds(_secondsSinceSuccess).ToString(TimeFormats.DurationHms, CultureInfo.InvariantCulture)}";

    public string LastProbeText => _hasProbed
        ? string.Format(CultureInfo.InvariantCulture, "Last probe {0:0.0} s ago", _probeAgeSeconds)
        : "Last probe —";

    public string ConfigurationJson
    {
        get
        {
            var values = ActiveProfile;
            if (ConfigurationSource == "environment variables")
            {
                return string.Join('\n',
                    $"Rivulet__{NamedProfile}__MaxDegreeOfParallelism={values.MaxDegreeOfParallelism}",
                    $"Rivulet__{NamedProfile}__ErrorMode={values.ErrorMode}",
                    $"Rivulet__{NamedProfile}__RateLimit__TokensPerSecond={values.TokensPerSecond}",
                    $"Rivulet__{NamedProfile}__RateLimit__BurstCapacity={values.BurstCapacity}",
                    $"Rivulet__ReloadOnChange={(ReloadOnChange ? "true" : "false")}");
            }

            return $"{{ \"Rivulet\": {{ \"{NamedProfile}\": {{ \"MaxDegreeOfParallelism\": {values.MaxDegreeOfParallelism}, \"RateLimit\": {{ \"TokensPerSecond\": {values.TokensPerSecond}, \"BurstCapacity\": {values.BurstCapacity} }}, \"ErrorMode\": \"{values.ErrorMode}\" }} }}, \"ReloadOnChange\": {(ReloadOnChange ? "true" : "false")}, \"Source\": \"{ConfigurationSource}\" }}";
        }
    }

    public IReadOnlyList<string> WorkerServices { get; } = ["ParallelWorkerService<DataItem, ProcessedItem>", "ParallelBackgroundService<DataItem>"];
    public IReadOnlyList<string> ConfigSources { get; } = ["appsettings.json", "appsettings.Production.json", "environment variables"];
    public ObservableCollection<string> HostLog { get; } = [];

    public string CodeSnippet => CodeText.Lines(
        $"builder.Configuration.Sources.Add({ConfigurationSource});",
        $"builder.Services.AddRivulet(\"{NamedProfile}\", builder.Configuration);",
        "builder.Services.AddHostedService<DataProcessorWorker>();",
        "builder.Services.AddHealthChecks().AddCheck<RivuletHealthCheck>(\"rivulet\");",
        $"// ReloadOnChange = {ReloadOnChange.ToString().ToLowerInvariant()}",
        "public sealed class DataProcessorWorker(IOptionsMonitor<ParallelOptionsRivulet> options, ILogger<DataProcessorWorker> logger)",
        $"    : {(WorkerService.StartsWith("ParallelBackgroundService") ? "ParallelBackgroundService<DataItem>" : "ParallelWorkerService<DataItem, ProcessedItem>")}(logger, options.Get(\"{NamedProfile}\"));");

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
        _secondsSinceSuccess = 0;
        _lastSuccessAt = ElapsedSeconds;
        var line = $"{DateTime.Now.ToString(TimeFormats.ClockHms, CultureInfo.InvariantCulture)} [INF] Published DataItem #{_published} · inbound channel depth {QueueDepth}";
        HostLog.Insert(0, line);
        TrimLog();
        OnPropertyChanged(nameof(QueueText));
        OnPropertyChanged(nameof(HostStateText));
    }

    [RelayCommand]
    private void StopHost()
    {
        if (IsHostRunning)
            Stop();
    }

    // ReSharper disable UnusedParameterInPartialMethod
    partial void OnNamedProfileChanged(string value) => NotifyHost();

    partial void OnProcessedChanged(int value)
    {
        OnPropertyChanged(nameof(ProcessedText));
        NotifyHealth();
    }

    partial void OnActiveWorkersChanged(int value) => OnPropertyChanged(nameof(ActiveWorkersText));
    partial void OnQueueDepthChanged(int value) => OnPropertyChanged(nameof(QueueText));
    partial void OnErrorsChanged(int value) => NotifyHealth();
    partial void OnIsHostRunningChanged(bool value) => NotifyHost();

    partial void OnWorkerServiceChanged(string value)
    {
        OnPropertyChanged(nameof(HostedServiceLine));
        OnPropertyChanged(nameof(CodeSnippet));
        RefreshLogHeader();
    }

    partial void OnConfigurationSourceChanged(string value)
    {
        OnPropertyChanged(nameof(ConfigBindingCaption));
        OnPropertyChanged(nameof(ConfigurationJson));
        OnPropertyChanged(nameof(CodeSnippet));
        RefreshLogHeader();
    }

    partial void OnReloadOnChangeChanged(bool value)
    {
        OnPropertyChanged(nameof(ConfigBindingCaption));
        OnPropertyChanged(nameof(ConfigurationJson));
        OnPropertyChanged(nameof(CodeSnippet));
        RefreshLogHeader();
    }

    // ReSharper restore UnusedParameterInPartialMethod

    private void RefreshLogHeader()
    {
        if (!IsHostRunning)
            return;

        HostLog.Insert(0, $"{DateTime.Now.ToString(TimeFormats.ClockHms, CultureInfo.InvariantCulture)} [INF] Config reloaded · {ConfigurationSource} · ReloadOnChange={(ReloadOnChange ? "on" : "off")}");
        TrimLog();
    }

    private void TrimLog()
    {
        while (HostLog.Count > 40)
            HostLog.RemoveAt(HostLog.Count - 1);
    }

    private void NotifyHealth()
    {
        OnPropertyChanged(nameof(IsHealthy));
        OnPropertyChanged(nameof(IsDegraded));
        OnPropertyChanged(nameof(IsUnhealthy));
        OnPropertyChanged(nameof(HealthText));
        OnPropertyChanged(nameof(HealthErrorRate));
        OnPropertyChanged(nameof(HealthErrorRateValue));
        OnPropertyChanged(nameof(HealthErrorRateText));
        OnPropertyChanged(nameof(HealthThresholdText));
        OnPropertyChanged(nameof(HealthDetailText));
        OnPropertyChanged(nameof(ConsecutiveFailuresText));
    }

    private void NotifyHost()
    {
        OnPropertyChanged(nameof(IsHighThroughput));
        OnPropertyChanged(nameof(IsLowLatency));
        OnPropertyChanged(nameof(HostStateText));
        OnPropertyChanged(nameof(IsHostStopped));
        OnPropertyChanged(nameof(DrainText));
        OnPropertyChanged(nameof(ActiveWorkersText));
        OnPropertyChanged(nameof(HostButtonText));
        OnPropertyChanged(nameof(PublishButtonText));
        OnPropertyChanged(nameof(MaxDopText));
        OnPropertyChanged(nameof(MaxDopOptionText));
        OnPropertyChanged(nameof(RateLimitText));
        OnPropertyChanged(nameof(ErrorModeText));
        OnPropertyChanged(nameof(ProfileChip));
        OnPropertyChanged(nameof(AddRivuletLine));
        OnPropertyChanged(nameof(HostedServiceLine));
        OnPropertyChanged(nameof(ConfigBindingCaption));
        OnPropertyChanged(nameof(ConfigurationJson));
        OnPropertyChanged(nameof(LastProbeText));
        OnPropertyChanged(nameof(CodeSnippet));
        NotifyHealth();
    }

    protected override void OnReset()
    {
        _tick = 0;
        _published = 0;
        _probeAgeSeconds = 0;
        _hasProbed = false;
        _secondsSinceSuccess = 0;
        _lastProbeAt = 0;
        _lastSuccessAt = 0;
        IsHostRunning = false;
        Processed = 0;
        ActiveWorkers = 0;
        QueueDepth = 0;
        Errors = 0;
        HostLog.Clear();
        SelectedTab = 0;
        NotifyHost();
        OnPropertyChanged(nameof(UptimeText));
        OnPropertyChanged(nameof(LastProbeText));
        OnPropertyChanged(nameof(ConsecutiveFailuresText));
    }

    protected override void OnStarted()
    {
        OnReset();
        IsHostRunning = true;
        ActiveWorkers = Math.Min(34, MaxDop);
        QueueDepth = Math.Min(240, MaxDop * 5);
        var workerShort = WorkerService.StartsWith("ParallelBackgroundService") ? "ParallelBackgroundService<DataItem>" : "ParallelWorkerService<DataItem, ProcessedItem>";
        HostLog.Insert(0, $"{DateTime.Now.ToString(TimeFormats.ClockHms, CultureInfo.InvariantCulture)} [INF] Rivulet.Hosting: {workerShort} started with profile \"{NamedProfile}\" · config {ConfigurationSource} (ReloadOnChange={(ReloadOnChange ? "on" : "off")})");
        NotifyHost();
    }

    protected override void OnTick()
    {
        if (!IsHostRunning) return;

        _tick++;
        var elapsed = ElapsedSeconds;
        _probeAgeSeconds = elapsed - _lastProbeAt;
        _secondsSinceSuccess = elapsed - _lastSuccessAt;
        if (_tick % 10 == 0)
        {
            _hasProbed = true;
            _lastProbeAt = elapsed;
            _probeAgeSeconds = 0;
            OnPropertyChanged(nameof(LastProbeText));
        }

        if (_tick % 2 == 0)
        {
            var added = Math.Max(1, Math.Min(QueueDepth, MaxDop / 10));
            QueueDepth = Math.Max(0, QueueDepth - added);
            Processed += added;
            _lastSuccessAt = elapsed;
            _secondsSinceSuccess = 0;

            ActiveWorkers = Math.Min(MaxDop, Math.Max(1, ActiveWorkers + (QueueDepth > 20 ? 1 : -1)));
        }

        if (_tick % 50 == 25)
        {
            Errors++;
            HostLog.Insert(0, $"{DateTime.Now.ToString(TimeFormats.ClockHms, CultureInfo.InvariantCulture)} [WRN] RivuletHealthCheck: transient worker error #{Errors} · status {HealthText}");
            TrimLog();
        }

        OnPropertyChanged(nameof(UptimeText));
        OnPropertyChanged(nameof(LastProbeText));
        OnPropertyChanged(nameof(ConsecutiveFailuresText));
        NotifyHealth();
    }

    protected override void OnStopped()
    {
        if (!IsHostRunning) return;

        HostLog.Insert(0, $"{DateTime.Now.ToString(TimeFormats.ClockHms, CultureInfo.InvariantCulture)} [INF] Graceful shutdown requested · draining inbound channel (timeout {ShutdownTimeoutSeconds} s)");
        TrimLog();
        IsHostRunning = false;
        ActiveWorkers = 0;
        NotifyHost();
    }

    protected override Task RunLibraryDemoAsync(CancellationToken cancellationToken) =>
        DemoExecutor.RunHostingAsync(
            cancellationToken,
            new HostingRunOptions(
                NamedProfile,
                WorkerService,
                ConfigurationSource,
                ReloadOnChange
            )
        );
}
