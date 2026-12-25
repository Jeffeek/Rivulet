using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rivulet.Core;
using Rivulet.Core.Resilience;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public sealed class CoreWorker : ObservableObject
{
    public CoreWorker(string name, string item, string state, string kind = "idle", string attempts = "")
    {
        Name = name;
        Item = item;
        State = state;
        Kind = kind;
        Attempts = attempts;
    }

    public string Name { get; set; }
    public string Item { get; set; }
    public string State { get; set; }
    public string Kind { get; set; }
    public string Attempts { get; set; }
    public bool IsRunning => Kind == "run";
    public bool IsWarn => Kind is "warn" or "fail";
    public bool IsWarnState => Kind == "warn";
    public bool IsIdle => Kind == "idle";
    public bool IsFail => Kind == "fail";
    public bool HasItem => Item != "—";
    public IBrush? DotBrush => Kind switch
    {
        "run" => Brushes.LightSkyBlue,
        "warn" => Brushes.Orange,
        "fail" => Brushes.IndianRed,
        _ => Brushes.Gray
    };
}

public sealed class CoreErrorRow(string item, string attempt, string exception, string target, string outcome, bool outcomeWarn, bool outcomeCyan, string time)
{
    public string Item { get; } = item;
    public string Attempt { get; } = attempt;
    public string Exception { get; } = exception;
    public string Target { get; } = target;
    public string Outcome { get; } = outcome;
    public bool OutcomeWarn { get; } = outcomeWarn;
    public bool OutcomeCyan { get; } = outcomeCyan;
    public bool OutcomeNeutral => !OutcomeWarn && !OutcomeCyan;
    public string Time { get; } = time;
}

public sealed class CoreEventRow(string time, string hook, string item, string detail)
{
    public string Time { get; } = time;
    public string Hook { get; } = hook;
    public string Item { get; } = item;
    public string Detail { get; } = detail;
}

public partial class CoreViewModel : DemoViewModelBase
{
    private int _tickCounter;
    private double _elapsedSeconds;
    private int _startedCount;
    private readonly HashSet<int> _emittedErrorItems = [];

    public override string PackageKey => "Core";
    public override string PackageLabel => "Rivulet.Core";
    public override string ScreenTitle => "Retry storm with bounded concurrency";
    public override string ScreenSubtitle => "120 synthetic HTTP payloads dispatched through a bounded channel with Buffered retries and backoff.";
    public override string InfoText => "Rivulet bounds concurrency with a Channel-backed queue and runs each item through adaptive concurrency, rate limiting, the circuit breaker, and retry/backoff. This demo processes 120 synthetic HTTP payloads with the configured worker, retry and resilience options.";

    [ObservableProperty] private int _completed;
    public int Total => 120;
    [ObservableProperty] private int _activeWorkers;
    [ObservableProperty] private double _throughput;
    [ObservableProperty] private int _errors;
    [ObservableProperty] private int _retries;
    [ObservableProperty] private int _queueDepth;
    [ObservableProperty] private int _tokenBucket = 200;
    [ObservableProperty] private int _backpressure;
    [ObservableProperty] private int _p95;
    [ObservableProperty] private string _elapsedText = "00:00.0";
    [ObservableProperty] private string _etaText = "--:--";
    [ObservableProperty] private string _clockText = "—";
    [ObservableProperty] private bool _isAdaptiveOn;
    [ObservableProperty] private int _workers = 8;
    [ObservableProperty] private int _maxRetries = 3;
    [ObservableProperty] private int _baseDelayMs = 200;
    [ObservableProperty] private string _selectedOperator = "SelectParallelAsync";
    [ObservableProperty] private string _selectedScenario = "Retry storm";
    [ObservableProperty] private string _selectedBackoff = "ExponentialJitter";
    [ObservableProperty] private string _selectedErrorMode = "Collect";
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private bool _isRateLimitOn = true;
    [ObservableProperty] private double _rateTokensPerSecond = 100;
    [ObservableProperty] private int _rateBurst = 200;
    [ObservableProperty] private bool _isCircuitOn = true;
    [ObservableProperty] private int _circuitFailureThreshold = 5;
    [ObservableProperty] private int _circuitOpenTimeoutSeconds = 30;
    [ObservableProperty] private bool _isOrderedOutput;
    [ObservableProperty] private int _channelCapacity = 1024;
    [ObservableProperty] private int _perItemTimeoutMs = 5000;
    [ObservableProperty] private bool _isFallbackEnabled = true;
    [ObservableProperty] private bool _isHooksEnabled = true;
    [ObservableProperty] private bool _rateLimitExpanded;
    [ObservableProperty] private bool _circuitExpanded;
    [ObservableProperty] private bool _advancedExpanded;

    public IReadOnlyList<string> Operators { get; } = ["SelectParallelAsync", "SelectParallelStreamAsync", "ForEachParallelAsync", "BatchParallelAsync", "BatchParallelStreamAsync"];
    public IReadOnlyList<string> Scenarios { get; } = ["Retry storm", "Basic parallel map", "Rate limit (token bucket)", "Circuit breaker", "Adaptive concurrency (AIMD)", "Streaming backpressure", "Ordered output", "Error modes & fallback"];
    public IReadOnlyList<string> BackoffStrategies { get; } = ["ExponentialJitter", "Exponential", "DecorrelatedJitter", "Linear", "LinearJitter"];
    public IReadOnlyList<string> ErrorModeOptions { get; } = ["FailFast", "Collect", "BestEffort"];

    public bool IsFailFast => SelectedErrorMode == "FailFast";
    public bool IsCollect => SelectedErrorMode == "Collect";
    public bool IsBestEffort => SelectedErrorMode == "BestEffort";

    public double PercentComplete => Completed * 100.0 / Total;
    public string ProgressText => string.Format(CultureInfo.InvariantCulture, "{0} / {1} · {2:0.0}%", Completed, Total, PercentComplete);
    public string EtaElapsedText => $"ETA {EtaText} · elapsed {ElapsedText}";
    public string ActiveText => $"{ActiveWorkers} / {Workers}";
    public string ActiveDetail => $"{Math.Min(ActiveWorkers, Total - Completed)} active · {Math.Max(0, ActiveWorkers - (Total - Completed - ActiveWorkers))} backoff";
    public string ThroughputText => string.Format(CultureInfo.InvariantCulture, "{0:0.0} items/s", Throughput);
    public string P95Text => $"p95 {P95} ms";
    public string ErrorPercentText => string.Format(CultureInfo.InvariantCulture, "{0:0.0}% fail", Total > 0 ? Errors * 100.0 / Total : 0);
    public string ErrorRateMetricText => string.Format(CultureInfo.InvariantCulture, "{0:0.0}%", Total > 0 ? Errors * 100.0 / Total : 0);
    public string RetriesText => $"{Retries} retries";
    public string WorkersLabel => $"MaxDegreeOfParallelism = {Workers}";
    public string QueueText => $"{QueueDepth} / {ChannelCapacity}";
    public string ProducerRemaining => $"{Math.Max(0, Total - Completed - QueueDepth - ActiveWorkers)} remaining";
    public string QueueMoreText => $"+{Math.Max(0, QueueDepth - 3)} queued";
    public string CircuitText => "Closed";
    public string OrderedText => IsOrderedOutput ? "true" : "false";
    public string ErrorTabHeader => $"Errors {Errors}";
    public string CodeSnippetWorkers => Workers.ToString();
    public string BaseDelayText => $"{BaseDelayMs} ms";
    public string RateLimitSummary => IsRateLimitOn ? $"{RateTokensPerSecond:0}/s · {RateBurst}" : "Off";
    public string CircuitSummary => IsCircuitOn ? $"{CircuitFailureThreshold} err · {CircuitOpenTimeoutSeconds} s" : "Off";
    public string AdvancedSummary => $"Cap {ChannelCapacity}";

    public IReadOnlyList<double> ThroughputHistory { get; } = [22.4, 26.1, 24.8, 29.3, 27.5, 33.0, 35.2];

    public ObservableCollection<CoreWorker> WorkersList { get; } = [];
    public ObservableCollection<string> QueuedTokens { get; } = [];
    public ObservableCollection<string> ResultTokens { get; } = [];
    public ObservableCollection<CoreErrorRow> ErrorRows { get; } = [];
    public ObservableCollection<CoreEventRow> EventRows { get; } = [];

    public CoreViewModel()
    {
        OnReset();
    }

    protected override void OnReset()
    {
        _tickCounter = 0;
        _elapsedSeconds = 0;
        _startedCount = 0;
        _emittedErrorItems.Clear();
        Completed = 0;
        ActiveWorkers = 0;
        Throughput = 0;
        Errors = 0;
        Retries = 0;
        QueueDepth = 0;
        TokenBucket = (int)Math.Min(RateBurst, 200);
        Backpressure = 0;
        P95 = 0;
        ElapsedText = "00:00.0";
        EtaText = "--:--";
        ClockText = "—";
        ErrorRows.Clear();
        EventRows.Clear();
        QueuedTokens.Clear();
        ResultTokens.Clear();
        RebuildIdleWorkers();
        SelectedTab = 0;
        NotifyComputed();
    }

    protected override void OnStarted()
    {
        OnReset();
        _elapsedSeconds = 0;
        _startedCount = 0;
        ClockText = DateTime.Now.ToString("HH':'mm':'ss'.'fff", CultureInfo.InvariantCulture);
        QueueDepth = Math.Min(ChannelCapacity, Total);
        TokenBucket = (int)Math.Min(RateBurst, 200);
        NotifyComputed();
    }

    private void RebuildIdleWorkers()
    {
        WorkersList.Clear();
        var shown = Math.Min(Workers, 12);
        for (var i = 0; i < shown; i++)
            WorkersList.Add(new CoreWorker($"W{i + 1}", "—", "Idle", "idle"));
        if (Workers > shown)
            WorkersList.Add(new CoreWorker($"+{Workers - shown}", "more", "Idle", "idle"));
    }

    private void UpdateLiveWorkers()
    {
        var remaining = Total - Completed;
        var active = remaining > 0 ? Math.Min(Workers, Math.Min(remaining, Math.Max(1, Workers - 2))) : 0;
        if (remaining > 0 && remaining < Workers) active = remaining;
        ActiveWorkers = active;
        WorkersList.Clear();
        var shown = Math.Min(Workers, 12);
        for (var i = 0; i < shown; i++)
        {
            if (i < active)
            {
                var item = ((Completed + i + QueueDepth + 1) % Total) + 1;
                var isRetry = active > 2 && i == 2 && Errors > 0;
                var isThrottled = IsRateLimitOn && i == 4 && Errors > 1;
                if (isRetry)
                    WorkersList.Add(new CoreWorker($"W{i + 1}", $"#{item}", $"Retry {Math.Min(MaxRetries, 2)}/{MaxRetries + 1} · {BaseDelayMs} ms", "warn"));
                else if (isThrottled)
                    WorkersList.Add(new CoreWorker($"W{i + 1}", $"#{item}", "Throttled", "warn"));
                else
                    WorkersList.Add(new CoreWorker($"W{i + 1}", $"#{item}", "Running", "run"));
            }
            else
                WorkersList.Add(new CoreWorker($"W{i + 1}", "—", "Idle", "idle"));
        }
        if (Workers > shown)
            WorkersList.Add(new CoreWorker($"+{Workers - shown} more", "—", "Idle", "idle"));
    }

    protected override void OnTick()
    {
        _tickCounter++;
        if (Completed >= Total)
        {
            FinishRun();
            return;
        }

        _elapsedSeconds += 0.1;
        if (Completed == 0)
        {
            ClockText = DateTime.Now.ToString("HH':'mm':'ss'.'fff", CultureInfo.InvariantCulture);
            EventRows.Add(new CoreEventRow(ClockText, "OnStartItemAsync", "#1", "Worker W1 picked item from bounded channel"));
        }

        // The simulation advances at a pace derived from the configured worker pool.
        var interval = Math.Max(1, Math.Max(1, Workers / 4));
        if (_tickCounter % interval != 0)
            return;

        var errorsPossible = SelectedErrorMode != "FailFast" || Errors == 0;
        Completed = Math.Min(Total, Completed + 1);
        _startedCount = Math.Min(Total, Math.Max(_startedCount, Completed + Math.Max(0, ActiveWorkers)));
        QueueDepth = Math.Max(0, Math.Min(ChannelCapacity, Total - Completed - Math.Max(0, Workers / 2)));
        Throughput = Completed / Math.Max(0.1, _elapsedSeconds);
        P95 = Completed > 0 ? 180 + (int)(Throughput * 2.2) : 0;
        TokenBucket = IsRateLimitOn ? (int)Math.Max(0, Math.Min(RateBurst, TokenBucket - 1 + RateTokensPerSecond * 0.1)) : (int)Math.Min(RateBurst, 200);
        UpdateLiveWorkers();

        if (Completed == 3 || Completed == 7 || Completed == 11)
            if (IsRateLimitOn) Backpressure++;

        var errorAt = SelectedErrorMode == "BestEffort" ? new[] { 4, 9 } : new[] { 9, 42, 57 };
        if (errorsPossible && errorAt.Contains(Completed) && _emittedErrorItems.Add(Completed) && Errors < Math.Min(3, Total))
        {
            Errors++;
            Retries += Math.Min(MaxRetries, 1 + (Completed % 2));
            var item = "#" + Completed;
            var transient = Completed % 2 != 0;
            var target = "https://api.contoso-telemetry.internal/items/" + Completed;
            var exception = transient ? "HttpRequestException…" : "InvalidOperationException…";
            var outcome = transient ? (IsFallbackEnabled && Completed == 57 ? "OnFallback returned" : $"Retrying in {BaseDelayMs} ms") : "Terminal failure";
            ErrorRows.Insert(0, new CoreErrorRow(item, $"{Math.Min(MaxRetries, 2)} / {MaxRetries + 1}", exception, target, outcome, transient && outcome.StartsWith("Retrying"), !transient && outcome == "OnFallback returned", ClockText));
            EventRows.Insert(0, new CoreEventRow(ClockText, "OnErrorAsync", item, exception + " (transient=" + (transient ? "true" : "false") + ")"));
            if (transient)
                EventRows.Insert(0, new CoreEventRow(ClockText, "OnRetryAsync", item, $"Attempt 2 / {MaxRetries + 1} · backoff {BaseDelayMs} ms"));
        }

        if (Completed % 3 == 0)
        {
            var result = string.Format(CultureInfo.InvariantCulture, "#{0} · {1} ms", Completed, Math.Max(12, P95 / 4));
            ResultTokens.Insert(0, result);
            while (ResultTokens.Count > 3) ResultTokens.RemoveAt(ResultTokens.Count - 1);
            EventRows.Insert(0, new CoreEventRow(ClockText, "OnCompleteItemAsync", "#" + Completed, $"Completed in {Math.Max(12, P95 / 4)} ms"));
            while (EventRows.Count > 8) EventRows.RemoveAt(EventRows.Count - 1);
        }

        if (QueuedTokens.Count < 3)
        {
            var next = Completed + Math.Max(1, ActiveWorkers) + QueuedTokens.Count + 1;
            if (next <= Total) QueuedTokens.Add($"#{next} · Queued");
        }

        ElapsedText = TimeSpan.FromSeconds(_elapsedSeconds).ToString(@"mm\:ss\.f", CultureInfo.InvariantCulture);
        var remaining = Math.Max(0, Total - Completed);
        EtaText = Throughput > 0.1 ? TimeSpan.FromSeconds(remaining / Throughput).ToString(@"mm\:ss\.f", CultureInfo.InvariantCulture) : "--:--";
        ClockText = DateTime.Now.ToString("HH':'mm':'ss'.'fff", CultureInfo.InvariantCulture);
        NotifyComputed();

        if (Completed >= Total)
            FinishRun();
    }

    private void NotifyComputed()
    {
        OnPropertyChanged(nameof(PercentComplete));
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(EtaElapsedText));
        OnPropertyChanged(nameof(ActiveText));
        OnPropertyChanged(nameof(ActiveDetail));
        OnPropertyChanged(nameof(WorkersLabel));
        OnPropertyChanged(nameof(ThroughputText));
        OnPropertyChanged(nameof(P95Text));
        OnPropertyChanged(nameof(ErrorPercentText));
        OnPropertyChanged(nameof(ErrorRateMetricText));
        OnPropertyChanged(nameof(RetriesText));
        OnPropertyChanged(nameof(QueueText));
        OnPropertyChanged(nameof(ProducerRemaining));
        OnPropertyChanged(nameof(QueueMoreText));
        OnPropertyChanged(nameof(ErrorTabHeader));
        OnPropertyChanged(nameof(IsFailFast));
        OnPropertyChanged(nameof(IsCollect));
        OnPropertyChanged(nameof(IsBestEffort));
        OnPropertyChanged(nameof(BaseDelayText));
        OnPropertyChanged(nameof(RateLimitSummary));
        OnPropertyChanged(nameof(CircuitSummary));
        OnPropertyChanged(nameof(AdvancedSummary));
        OnPropertyChanged(nameof(OrderedText));
        OnPropertyChanged(nameof(CodeSnippetWorkers));
    }

    partial void OnCompletedChanged(int value) => NotifyComputed();
    partial void OnErrorsChanged(int value) => NotifyComputed();
    partial void OnRetriesChanged(int value) => NotifyComputed();
    partial void OnQueueDepthChanged(int value) => NotifyComputed();
    partial void OnActiveWorkersChanged(int value) => NotifyComputed();
    partial void OnThroughputChanged(double value) => NotifyComputed();
    partial void OnWorkersChanged(int value)
    {
        NotifyComputed();
        if (IsStopped && ActiveWorkers == 0) RebuildIdleWorkers();
    }
    partial void OnElapsedTextChanged(string value) => NotifyComputed();
    partial void OnEtaTextChanged(string value) => NotifyComputed();
    partial void OnSelectedErrorModeChanged(string value) => NotifyComputed();
    partial void OnP95Changed(int value) => NotifyComputed();
    partial void OnBaseDelayMsChanged(int value) => NotifyComputed();
    partial void OnChannelCapacityChanged(int value) => NotifyComputed();
    partial void OnIsRateLimitOnChanged(bool value) => NotifyComputed();
    partial void OnRateTokensPerSecondChanged(double value) => NotifyComputed();
    partial void OnRateBurstChanged(int value) => NotifyComputed();
    partial void OnIsCircuitOnChanged(bool value) => NotifyComputed();
    partial void OnCircuitFailureThresholdChanged(int value) => NotifyComputed();
    partial void OnCircuitOpenTimeoutSecondsChanged(int value) => NotifyComputed();
    partial void OnIsOrderedOutputChanged(bool value) => NotifyComputed();

    partial void OnSelectedScenarioChanged(string value)
    {
        if (!IsStopped) return;
        switch (value)
        {
            case "Basic parallel map":
                Workers = 8; MaxRetries = 0; SelectedErrorMode = "FailFast"; SelectedBackoff = "Exponential";
                IsAdaptiveOn = false; IsRateLimitOn = false; IsCircuitOn = false; IsOrderedOutput = false;
                break;
            case "Rate limit (token bucket)":
                Workers = 8; MaxRetries = 3; SelectedErrorMode = "Collect"; IsAdaptiveOn = false;
                IsRateLimitOn = true; RateTokensPerSecond = 100; RateBurst = 200; IsCircuitOn = true;
                break;
            case "Circuit breaker":
                IsCircuitOn = true; CircuitFailureThreshold = 5; CircuitOpenTimeoutSeconds = 30;
                IsRateLimitOn = true; Workers = 8; MaxRetries = 3;
                break;
            case "Adaptive concurrency (AIMD)":
                IsAdaptiveOn = true; Workers = 8; MaxRetries = 3; SelectedErrorMode = "Collect";
                IsRateLimitOn = true; IsCircuitOn = true; IsOrderedOutput = false;
                break;
            case "Streaming backpressure":
                ChannelCapacity = 16; IsOrderedOutput = false; IsAdaptiveOn = false; Workers = 8;
                break;
            case "Ordered output":
                IsOrderedOutput = true; Workers = 8;
                break;
            case "Error modes & fallback":
                SelectedErrorMode = "BestEffort"; IsFallbackEnabled = true; MaxRetries = 3; Workers = 8;
                break;
            default:
                Workers = 8; MaxRetries = 3; BaseDelayMs = 200; SelectedBackoff = "ExponentialJitter";
                SelectedErrorMode = "Collect"; IsAdaptiveOn = false; IsRateLimitOn = true; RateTokensPerSecond = 100; RateBurst = 200;
                IsCircuitOn = true; CircuitFailureThreshold = 5; CircuitOpenTimeoutSeconds = 30; IsOrderedOutput = false; ChannelCapacity = 1024;
                break;
        }
    }

    [RelayCommand]
    private void SetErrorMode(string mode) => SelectedErrorMode = mode;

    [RelayCommand]
    private void ToggleSection(string section)
    {
        switch (section)
        {
            case "rate": RateLimitExpanded = !RateLimitExpanded; break;
            case "circuit": CircuitExpanded = !CircuitExpanded; break;
            case "advanced": AdvancedExpanded = !AdvancedExpanded; break;
        }
    }

    protected override Task RunLibraryDemoAsync(CancellationToken cancellationToken) =>
        DemoExecutor.RunCoreAsync(cancellationToken, new CoreRunOptions(
            Workers, MaxRetries, BaseDelayMs, SelectedBackoff, SelectedErrorMode,
            IsRateLimitOn, RateTokensPerSecond, RateBurst,
            IsCircuitOn, CircuitFailureThreshold, CircuitOpenTimeoutSeconds,
            IsOrderedOutput, ChannelCapacity, IsAdaptiveOn, SelectedOperator));
}
