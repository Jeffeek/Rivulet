using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rivulet.Core;
using Rivulet.Core.Resilience;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public sealed class CoreWorker(
    string name,
    string item = "—",
    string state = "Idle",
    string kind = "idle"
) : ObservableObject
{
    public string Name { get; set; } = name;
    public string Item { get; set; } = item;
    public string State { get; set; } = state;
    public string Kind { get; } = kind;
    public bool IsRunning => Kind == "run";
    public bool IsWarn => Kind is "warn" or "fail";
    public bool IsWarnState => Kind == "warn";
    public bool IsIdle => Kind == "idle";
    public bool IsFail => Kind == "fail";
    public bool HasItem => Item != "—";
}

public sealed class CoreErrorRow(
    string item,
    string attempt,
    string exception,
    string target,
    string outcome,
    bool outcomeWarn,
    bool outcomeCyan,
    string time
)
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

internal sealed class CoreEventRow(
    string time,
    string hook,
    string item,
    string detail
)
{
    public string Time { get; } = time;
    public string Hook { get; } = hook;
    public string Item { get; } = item;
    public string Detail { get; } = detail;
}

internal sealed partial class CoreViewModel : DemoViewModelBase
{
    private int _tickCounter;
    private int _enqueued;
    private int _backoffWorkers;
    private int _consecutiveFailures;
    private bool _circuitOpen;
    private double _circuitOpenedAt;
    private int _halfOpenSuccesses;
    private readonly List<double> _history = [];
    private readonly HashSet<int> _emittedErrorItems = [];

    private const int TotalItems = DemoSpec.CoreItems;
    private const int FailEveryTransient = DemoSpec.CoreFailEveryTransient;
    private const int FailEveryPermanent = DemoSpec.CoreFailEveryPermanent;

    public override string PackageKey => "Core";
    public override string PackageLabel => "Rivulet.Core";
    public override string ScreenTitle => "Retry storm with bounded concurrency";
    public override string ScreenSubtitle => "120 synthetic HTTP payloads dispatched through a bounded channel with Buffered retries and backoff.";

    [ObservableProperty]
    private int _completed;
    [ObservableProperty]
    private int _activeWorkers;
    [ObservableProperty]
    private double _throughput;
    [ObservableProperty]
    private int _errors;
    [ObservableProperty]
    private int _retries;
    [ObservableProperty]
    private int _queueDepth;
    [ObservableProperty]
    private int _tokenBucket;
    [ObservableProperty]
    private int _backpressure;
    [ObservableProperty]
    private int _p95;
    [ObservableProperty]
    private string _elapsedText = "00:00.0";
    [ObservableProperty]
    private string _etaText = "--:--";
    [ObservableProperty]
    private string _clockText = "—";
    [ObservableProperty]
    private bool _isAdaptiveOn;
    [ObservableProperty]
    private int _workers = CoreRunOptions.Default.MaxDegreeOfParallelism;
    [ObservableProperty]
    private int _maxRetries = CoreRunOptions.Default.MaxRetries;
    [ObservableProperty]
    private int _baseDelayMs = CoreRunOptions.Default.BaseDelayMs;
    [ObservableProperty]
    private string _selectedOperator = CoreRunOptions.Default.Operator;
    [ObservableProperty]
    private string _selectedScenario = "Retry storm";
    [ObservableProperty]
    private BackoffStrategy _selectedBackoff = CoreRunOptions.Default.BackoffStrategy;
    [ObservableProperty]
    private ErrorMode _selectedErrorMode = CoreRunOptions.Default.ErrorMode;
    [ObservableProperty]
    private int _selectedTab;
    [ObservableProperty]
    private bool _isRateLimitOn = CoreRunOptions.Default.RateLimitEnabled;
    [ObservableProperty]
    private double _rateTokensPerSecond = CoreRunOptions.Default.TokensPerSecond;
    [ObservableProperty]
    private int _rateBurst = CoreRunOptions.Default.BurstCapacity;
    [ObservableProperty]
    private bool _isCircuitOn = CoreRunOptions.Default.CircuitBreakerEnabled;
    [ObservableProperty]
    private int _circuitFailureThreshold = CoreRunOptions.Default.FailureThreshold;
    [ObservableProperty]
    private int _circuitOpenTimeoutSeconds = CoreRunOptions.Default.OpenTimeoutSeconds;
    [ObservableProperty]
    private bool _isOrderedOutput = CoreRunOptions.Default.OrderedOutput;
    [ObservableProperty]
    private int _channelCapacity = CoreRunOptions.Default.ChannelCapacity;
    [ObservableProperty]
    private int _perItemTimeoutMs = CoreRunOptions.Default.PerItemTimeoutMs;
    [ObservableProperty]
    private bool _isFallbackEnabled = CoreRunOptions.Default.IsFallbackEnabled;
    [ObservableProperty]
    private bool _isHooksEnabled = CoreRunOptions.Default.IsHooksEnabled;
    [ObservableProperty]
    private bool _rateLimitExpanded;
    [ObservableProperty]
    private bool _circuitExpanded;
    [ObservableProperty]
    private bool _advancedExpanded;
    [ObservableProperty]
    private IReadOnlyList<double> _throughputHistory = [];

    public IReadOnlyList<string> Operators { get; } = ["SelectParallelAsync", "SelectParallelStreamAsync", "ForEachParallelAsync", "BatchParallelAsync", "BatchParallelStreamAsync"];

    // ReSharper disable once MemberCanBeMadeStatic.Global
    public IReadOnlyList<string> Scenarios => PackageCatalog.CoreScenarios;
    public IReadOnlyList<BackoffStrategy> BackoffStrategies { get; } = [.. Enum.GetValues<BackoffStrategy>()];
    public IReadOnlyList<ErrorMode> ErrorModeOptions { get; } = [.. Enum.GetValues<ErrorMode>()];

    public bool IsFailFast => SelectedErrorMode == ErrorMode.FailFast;
    public bool IsCollect => SelectedErrorMode == ErrorMode.CollectAndContinue;
    public bool IsBestEffort => SelectedErrorMode == ErrorMode.BestEffort;

    // ReSharper disable once MemberCanBeMadeStatic.Global
    public int Total => TotalItems;
    public double PercentComplete => Completed * 100.0 / Total;
    public string ProgressText => string.Format(CultureInfo.InvariantCulture, "{0} / {1} · {2:0.0}%", Completed, Total, PercentComplete);
    public string EtaElapsedText => $"ETA {EtaText} · {ElapsedText}";
    public string ActiveText => $"{ActiveWorkers} / {Workers}";
    public string ActiveDetail => $"{Math.Max(0, ActiveWorkers - _backoffWorkers)} active · {_backoffWorkers} backoff";
    public string ThroughputText => string.Format(CultureInfo.InvariantCulture, "{0:0.0} items/s", Throughput);
    public string P95Text => $"p95 {P95} ms";
    public string ErrorPercentText => string.Format(CultureInfo.InvariantCulture, "{0:0.0}% fail", Total > 0 ? Errors * 100.0 / Total : 0);
    public string ErrorRateMetricText => string.Format(CultureInfo.InvariantCulture, "{0:0.0}%", Total > 0 ? Errors * 100.0 / Total : 0);
    public string RetriesText => $"{Retries} retries";
    public string WorkersLabel => $"MaxDegreeOfParallelism = {Workers}";
    public string QueueText => $"{QueueDepth} / {ChannelCapacity}";
    public string ProducerRemaining => $"{Math.Max(0, Total - _enqueued)} remaining";
    public string QueueMoreText => $"+{Math.Max(0, QueueDepth - 3)} queued";
    public string CircuitText => !IsCircuitOn ? "Off" : _circuitOpen ? "Open" : _halfOpenSuccesses > 0 || IsHalfOpen ? "HalfOpen" : "Closed";
    public bool IsCircuitClosed => IsCircuitOn && !_circuitOpen && !IsHalfOpen;
    public bool IsCircuitOpen => IsCircuitOn && _circuitOpen;
    public bool IsCircuitHalfOpen => IsCircuitOn && IsHalfOpen;
    private bool IsHalfOpen => IsCircuitOn && _openTimeoutElapsed;
    private bool _openTimeoutElapsed;
    public string OrderedText => IsOrderedOutput ? "true" : "false";
    public string ErrorTabHeader => $"Errors {Errors}";
    public string BaseDelayText => $"{BaseDelayMs} ms";
    public string RateLimitSummary => IsRateLimitOn ? string.Format(CultureInfo.InvariantCulture, "{0:0}/s · {1}", RateTokensPerSecond, RateBurst) : "Off";
    public string TokenBucketText => IsRateLimitOn ? $"{TokenBucket} / {RateBurst}" : "Off";
    public int TokenBucketMax => Math.Max(1, RateBurst);
    public string CircuitSummary => IsCircuitOn ? $"{CircuitFailureThreshold} err · {CircuitOpenTimeoutSeconds} s" : "Off";
    public string AdvancedSummary => $"Cap {ChannelCapacity}";

    public string AdaptiveHint => FormattableString.Invariant(
        $"1–{Math.Max(1, Workers)} · {DemoSpec.CoreAdaptiveTargetLatencyMs} ms · ≥ {DemoSpec.CoreAdaptiveMinSuccessRate * 100:0}%");

    // ReSharper disable once MemberCanBeMadeStatic.Global
    public string FaultDescription => string.Format(
        CultureInfo.InvariantCulture,
        "Injects transient 503s on every {0} item ({1:0.0}%) and non-transient faults on every {2} item ({3:0.0}%).",
        Ordinal(FailEveryTransient),
        100.0 / FailEveryTransient,
        Ordinal(FailEveryPermanent),
        100.0 / FailEveryPermanent
    );

    private static string Ordinal(int n)
    {
        if (n % 100 is 11 or 12 or 13)
            return $"{n}th";

        return (n % 10)
            switch
            {
                1 => $"{n}st",
                2 => $"{n}nd",
                3 => $"{n}rd",
                _ => $"{n}th"
            };
    }

    public ObservableCollection<CoreWorker> WorkersList { get; } = [];
    public ObservableCollection<string> QueuedTokens { get; } = [];
    public ObservableCollection<string> ResultTokens { get; } = [];
    public ObservableCollection<CoreErrorRow> ErrorRows { get; } = [];
    public ObservableCollection<CoreEventRow> EventRows { get; } = [];

    public string CodeSnippet => CodeText.Lines(
        "var options = new ParallelOptionsRivulet",
        "{",
        $"    MaxDegreeOfParallelism = {Workers},",
        $"    ErrorMode = ErrorMode.{SelectedErrorMode},",
        $"    MaxRetries = {MaxRetries}, BaseDelay = TimeSpan.FromMilliseconds({BaseDelayMs}),",
        $"    BackoffStrategy = BackoffStrategy.{SelectedBackoff},",
        $"    PerItemTimeout = TimeSpan.FromMilliseconds({PerItemTimeoutMs}),",
        $"    ChannelCapacity = {ChannelCapacity}, OrderedOutput = {OrderedText},",
        IsRateLimitOn ? $"    RateLimit = new RateLimitOptions {{ TokensPerSecond = {RateTokensPerSecond:0}, BurstCapacity = {RateBurst} }}," : "    RateLimit = null,",
        IsCircuitOn ? $"    CircuitBreaker = new CircuitBreakerOptions {{ FailureThreshold = {CircuitFailureThreshold}, OpenTimeout = TimeSpan.FromSeconds({CircuitOpenTimeoutSeconds}) }}," : "    CircuitBreaker = null,",
        IsAdaptiveOn ? $"    AdaptiveConcurrency = new AdaptiveConcurrencyOptions {{ MinConcurrency = 1, MaxConcurrency = {Math.Max(2, Workers)} }}," : "    AdaptiveConcurrency = null,",
        IsFallbackEnabled ? "    OnFallback = static (index, ex) => 0," : "    OnFallback = null,",
        IsHooksEnabled ? "    OnStartItemAsync = OnStart, OnRetryAsync = OnRetry, OnErrorAsync = OnError, OnCompleteItemAsync = OnComplete" : "    // lifecycle hooks disabled",
        "};",
        SelectedOperator switch
        {
            "ForEachParallelAsync" => "await items.ForEachParallelAsync(ProcessAsync, options, ct);",
            "BatchParallelAsync" => $"await items.BatchParallelAsync(batchSize: {BatchSizeFor(Workers)}, ProcessBatchAsync, options, ct);",
            "SelectParallelStreamAsync" => "await foreach (var r in items.SelectParallelStreamAsync(ProcessAsync, options, ct)) { … }",
            "BatchParallelStreamAsync" => $"await foreach (var r in items.BatchParallelStreamAsync({BatchSizeFor(Workers)}, ProcessBatchAsync, options, ct)) {{ … }}",
            _ => "var results = await items.SelectParallelAsync(ProcessAsync, options, ct);"
        });

    private static int BatchSizeFor(int workers) => Math.Clamp(workers, 2, 10);

    public CoreViewModel() => OnReset();

    protected override void OnReset()
    {
        _tickCounter = 0;
        _enqueued = 0;
        _backoffWorkers = 0;
        _consecutiveFailures = 0;
        _circuitOpen = false;
        _openTimeoutElapsed = false;
        _circuitOpenedAt = 0;
        _halfOpenSuccesses = 0;
        _history.Clear();
        _emittedErrorItems.Clear();
        Completed = 0;
        ActiveWorkers = 0;
        Throughput = 0;
        Errors = 0;
        Retries = 0;
        QueueDepth = 0;
        TokenBucket = 0;
        Backpressure = 0;
        P95 = 0;
        ElapsedText = "00:00.0";
        EtaText = "--:--";
        ClockText = "—";
        ThroughputHistory = [];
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
        ClockText = DateTime.Now.ToString(TimeFormats.Clock, CultureInfo.InvariantCulture);
        _enqueued = Math.Min(Total, ChannelCapacity);
        ActiveWorkers = Math.Min(Workers, Total);
        TokenBucket = IsRateLimitOn ? RateBurst : 0;
        if (IsHooksEnabled)
            EventRows.Insert(0, new CoreEventRow(ClockText, "OnStartItemAsync", "#1", "Worker W1 picked item from bounded channel"));
        UpdateLiveWorkers();
        UpdateQueue();
        NotifyComputed();
    }

    private void RebuildIdleWorkers()
    {
        WorkersList.Clear();
        var shown = Math.Min(Workers, 12);
        for (var i = 0; i < shown; i++)
            WorkersList.Add(new CoreWorker($"W{i + 1}"));
        if (Workers > shown)
            WorkersList.Add(new CoreWorker($"+{Workers - shown}", "more"));
    }

    private void UpdateLiveWorkers()
    {
        WorkersList.Clear();
        var shown = Math.Min(Workers, 12);
        for (var i = 0; i < shown; i++)
        {
            if (i < ActiveWorkers)
            {
                var item = Math.Min(Total, Completed + ActiveWorkers + 1 + i);
                var isRetry = _backoffWorkers > 0 && i == 0;
                var isThrottled = IsRateLimitOn && TokenBucket <= 0 && i == 1 && ActiveWorkers > 1;
                if (isRetry && IsHooksEnabled)
                    WorkersList.Add(new CoreWorker($"W{i + 1}", $"#{item}", $"Retry {Math.Min(MaxRetries, 1)}/{MaxRetries + 1} · {BaseDelayMs} ms", "warn"));
                else if (isThrottled)
                    WorkersList.Add(new CoreWorker($"W{i + 1}", $"#{item}", "Throttled", "warn"));
                else
                    WorkersList.Add(new CoreWorker($"W{i + 1}", $"#{item}", "Running", "run"));
            }
            else
                WorkersList.Add(new CoreWorker($"W{i + 1}"));
        }

        if (Workers > shown)
            WorkersList.Add(new CoreWorker($"+{Workers - shown} more"));
    }

    private void UpdateQueue() => QueueDepth = Math.Max(0, Math.Min(ChannelCapacity, _enqueued - Completed - ActiveWorkers));

    protected override void OnTick()
    {
        if (Completed >= Total)
        {
            FinishRun();
            return;
        }

        _tickCounter++;
        ClockText = DateTime.Now.ToString(TimeFormats.Clock, CultureInfo.InvariantCulture);

        var remaining = Total - Completed;
        var effectiveWorkers = Math.Max(1, Workers);
        if (IsAdaptiveOn)
            effectiveWorkers = Math.Clamp((int)Math.Round(Workers * (0.75 + (0.25 * Math.Sin(_tickCounter * 0.25)))), 1, Workers);
        var budget = Math.Min(remaining, Math.Max(1, (int)Math.Ceiling(effectiveWorkers / 2.0)));
        budget = Math.Min(budget, Math.Max(0, _enqueued - Completed));
        if (budget == 0 && _enqueued < Total)
        {
            _enqueued = Math.Min(Total, _enqueued + Math.Max(1, Workers));
            budget = Math.Min(Total - Completed, Math.Min(effectiveWorkers, _enqueued - Completed));
        }

        var processed = 0;
        for (var step = 0; step < budget; step++)
        {
            var itemNo = Completed + 1;

            // Circuit breaker progression: Closed → Open → HalfOpen → Closed.
            if (_circuitOpen && IsCircuitOn)
            {
                if (ElapsedSeconds - _circuitOpenedAt >= CircuitOpenTimeoutSeconds)
                {
                    _circuitOpen = false;
                    _openTimeoutElapsed = true;
                }
            }

            if (itemNo % FailEveryPermanent == 0)
            {
                Errors++;
                _consecutiveFailures++;
                const string ex = "InvalidOperationException…";
                var outcome = IsFallbackEnabled ? "OnFallback returned" : "Terminal failure";
                AddErrorRow(itemNo, ex, outcome, transient: false);
                if (IsHooksEnabled)
                    EventRows.Insert(0, new CoreEventRow(ClockText, "OnErrorAsync", $"#{itemNo}", ex + " (transient=false)"));
            }
            else if (itemNo % FailEveryTransient == 0)
            {
                if (IsHalfOpen)
                {
                    _halfOpenSuccesses++;
                    if (_halfOpenSuccesses >= 2)
                    {
                        _openTimeoutElapsed = false;
                        _halfOpenSuccesses = 0;
                        _consecutiveFailures = 0;
                    }
                }
                else if (IsCircuitOn && _circuitOpen)
                {
                    Errors++;
                    AddErrorRow(itemNo, "CircuitBreakerOpenException…", "Circuit open — fail fast", transient: true, outcomeWarn: false);
                    if (IsHooksEnabled)
                        EventRows.Insert(0, new CoreEventRow(ClockText, "OnErrorAsync", $"#{itemNo}", "CircuitBreakerOpenException (transient=false)"));
                }
                else if (MaxRetries > 0)
                {
                    Retries += Math.Min(MaxRetries, 1);
                    if (IsHooksEnabled)
                    {
                        EventRows.Insert(0, new CoreEventRow(ClockText, "OnErrorAsync", $"#{itemNo}", "HttpRequestException… (transient=true)"));
                        EventRows.Insert(0, new CoreEventRow(ClockText, "OnRetryAsync", $"#{itemNo}", $"Attempt 2 / {MaxRetries + 1} · backoff {BaseDelayMs} ms"));
                    }

                    _consecutiveFailures++;
                }
                else
                {
                    Errors++;
                    _consecutiveFailures++;
                    AddErrorRow(itemNo, "HttpRequestException…", "Retries exhausted", transient: true);
                    if (IsHooksEnabled)
                        EventRows.Insert(0, new CoreEventRow(ClockText, "OnErrorAsync", $"#{itemNo}", "HttpRequestException… (transient=true)"));
                }
            }
            else if (IsHalfOpen)
            {
                _halfOpenSuccesses++;
                if (_halfOpenSuccesses >= 2)
                {
                    _openTimeoutElapsed = false;
                    _halfOpenSuccesses = 0;
                    _consecutiveFailures = 0;
                }
            }

            if (IsCircuitOn && !_circuitOpen && !IsHalfOpen && _consecutiveFailures >= CircuitFailureThreshold)
            {
                _circuitOpen = true;
                _circuitOpenedAt = ElapsedSeconds;
            }

            Completed++;
            processed++;

            if (!IsFailFast || Errors <= 0)
                continue;

            AddResultToken(itemNo);
            break;
        }

        if (IsFailFast && Errors > 0)
        {
            FinishRun();
            ElapsedText = TimeSpan.FromSeconds(ElapsedSeconds).ToString(TimeFormats.Elapsed, CultureInfo.InvariantCulture);
            Throughput = Completed / Math.Max(0.1, ElapsedSeconds);
            P95 = Completed > 0 ? 120 + (int)(Throughput * 1.5) : 0;
            ActiveWorkers = 0;
            UpdateQueue();
            _backoffWorkers = 0;
            UpdateLiveWorkers();
            NotifyComputed();
            return;
        }

        // Producer refills the bounded channel up to ChannelCapacity.
        var room = ChannelCapacity - Math.Max(0, _enqueued - Completed - Math.Min(effectiveWorkers, Math.Max(0, Total - Completed)));
        if (room > 0 && _enqueued < Total)
            _enqueued = Math.Min(Total, _enqueued + Math.Min(room, Math.Max(1, Workers)));

        ActiveWorkers = Math.Min(Math.Min(Workers, effectiveWorkers), Math.Max(0, Total - Completed));
        _backoffWorkers = _consecutiveFailures > 0 && MaxRetries > 0 && !_circuitOpen && _tickCounter % 3 != 0
            ? Math.Min(1, Math.Max(0, ActiveWorkers - 1))
            : 0;
        ActiveWorkers = Math.Max(0, ActiveWorkers - _backoffWorkers);

        UpdateQueue();
        Throughput = Completed / Math.Max(0.1, ElapsedSeconds);
        P95 = Completed > 0 ? 120 + (int)(Throughput * 1.5) : 0;

        if (IsRateLimitOn)
        {
            var refill = RateTokensPerSecond * 0.1;
            var before = TokenBucket;
            var after = Math.Clamp(before + refill - processed, 0, RateBurst);
            TokenBucket = (int)Math.Round(after);
            if (after < 1 && processed > 0)
            {
                Backpressure++;
                if (IsHooksEnabled)
                    EventRows.Insert(0, new CoreEventRow(ClockText, "OnThrottleAsync", "—", $"Token bucket exhausted ({RateTokensPerSecond:0}/s) — producer throttled"));
            }
        }
        else
            TokenBucket = 0;

        if (processed > 0 && Completed % Math.Max(1, Workers / 2) == 0)
        {
            AddResultToken(Completed);
            if (IsHooksEnabled)
                EventRows.Insert(0, new CoreEventRow(ClockText, "OnCompleteItemAsync", $"#{Completed}", $"Completed in {Math.Max(12, P95 / 4)} ms"));
        }

        UpdateLiveWorkers();
        var desiredTokens = new List<string>(3);
        for (var i = 0; i < Math.Min(3, Math.Max(0, QueueDepth)); i++)
        {
            var next = Math.Min(Total, Completed + ActiveWorkers + i + 1);
            if (next <= Total && next > Completed) desiredTokens.Add($"#{next} · Queued");
        }

        SyncTokens(QueuedTokens, desiredTokens);

        ElapsedText = TimeSpan.FromSeconds(ElapsedSeconds).ToString(TimeFormats.Elapsed, CultureInfo.InvariantCulture);
        var left = Math.Max(0, Total - Completed);
        EtaText = Throughput > 0.1 ? TimeSpan.FromSeconds(left / Throughput).ToString(TimeFormats.Elapsed, CultureInfo.InvariantCulture) : "--:--";

        if (Throughput > 0)
        {
            _history.Add(Throughput);
            while (_history.Count > 14) _history.RemoveAt(0);
            ThroughputHistory = _history.ToArray();
        }

        NotifyComputed();

        if (Completed < Total)
            return;

        ActiveWorkers = 0;
        _backoffWorkers = 0;
        QueueDepth = 0;
        UpdateLiveWorkers();
        NotifyComputed();
        FinishRun();
    }

    private static void SyncTokens(IList<string> target, IReadOnlyList<string> desired)
    {
        var common = Math.Min(target.Count, desired.Count);
        for (var i = 0; i < common; i++)
        {
            if (!string.Equals(target[i], desired[i], StringComparison.InvariantCultureIgnoreCase))
                target[i] = desired[i];
        }

        while (target.Count > desired.Count)
            target.RemoveAt(target.Count - 1);
        for (var i = common; i < desired.Count; i++)
            target.Add(desired[i]);
    }

    private void AddResultToken(int itemNo)
    {
        var result = string.Format(CultureInfo.InvariantCulture, "#{0} · {1} ms", itemNo, Math.Max(12, P95 / 4));
        ResultTokens.Insert(0, result);
        while (ResultTokens.Count > 3)
            ResultTokens.RemoveAt(ResultTokens.Count - 1);
    }

    private void AddErrorRow(
        int itemNo,
        string exception,
        string outcome,
        bool transient,
        bool outcomeWarn = true
    )
    {
        if (!_emittedErrorItems.Add(itemNo)) return;

        var target = "https://api.contoso-telemetry.internal/items/" + itemNo;
        var outcomeCyan = !transient && IsFallbackEnabled;
        ErrorRows.Insert(
            0,
            new CoreErrorRow(
                $"#{itemNo}",
                $"{Math.Min(MaxRetries, 2)} / {MaxRetries + 1}",
                exception,
                target,
                outcome,
                outcomeWarn && !outcomeCyan,
                outcomeCyan,
                ClockText)
        );
        while (ErrorRows.Count > 50)
            ErrorRows.RemoveAt(ErrorRows.Count - 1);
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
        OnPropertyChanged(nameof(TokenBucketText));
        OnPropertyChanged(nameof(TokenBucketMax));
        OnPropertyChanged(nameof(CircuitSummary));
        OnPropertyChanged(nameof(AdvancedSummary));
        OnPropertyChanged(nameof(OrderedText));
        OnPropertyChanged(nameof(CircuitText));
        OnPropertyChanged(nameof(IsCircuitClosed));
        OnPropertyChanged(nameof(IsCircuitOpen));
        OnPropertyChanged(nameof(IsCircuitHalfOpen));
        OnPropertyChanged(nameof(AdaptiveHint));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    // ReSharper disable UnusedParameterInPartialMethod
    partial void OnCompletedChanged(int value) => NotifyComputed();
    partial void OnErrorsChanged(int value) => NotifyComputed();
    partial void OnRetriesChanged(int value) => NotifyComputed();
    partial void OnQueueDepthChanged(int value) => NotifyComputed();
    partial void OnActiveWorkersChanged(int value) => NotifyComputed();
    partial void OnThroughputChanged(double value) => NotifyComputed();

    partial void OnWorkersChanged(int value)
    {
        NotifyComputed();
        if (IsStopped && ActiveWorkers == 0)
            RebuildIdleWorkers();
    }

    partial void OnElapsedTextChanged(string value) => NotifyComputed();
    partial void OnEtaTextChanged(string value) => NotifyComputed();
    partial void OnSelectedErrorModeChanged(ErrorMode value) => NotifyComputed();
    partial void OnP95Changed(int value) => NotifyComputed();
    partial void OnBaseDelayMsChanged(int value) => NotifyComputed();
    partial void OnChannelCapacityChanged(int value) => NotifyComputed();
    partial void OnIsRateLimitOnChanged(bool value) => NotifyComputed();
    partial void OnRateTokensPerSecondChanged(double value) => NotifyComputed();
    partial void OnRateBurstChanged(int value) => NotifyComputed();
    partial void OnTokenBucketChanged(int value) => NotifyComputed();
    partial void OnIsCircuitOnChanged(bool value) => NotifyComputed();
    partial void OnCircuitFailureThresholdChanged(int value) => NotifyComputed();
    partial void OnCircuitOpenTimeoutSecondsChanged(int value) => NotifyComputed();
    partial void OnIsOrderedOutputChanged(bool value) => NotifyComputed();
    partial void OnIsAdaptiveOnChanged(bool value) => NotifyComputed();
    partial void OnPerItemTimeoutMsChanged(int value) => NotifyComputed();
    partial void OnIsFallbackEnabledChanged(bool value) => NotifyComputed();
    partial void OnIsHooksEnabledChanged(bool value) => NotifyComputed();
    partial void OnMaxRetriesChanged(int value) => NotifyComputed();
    partial void OnSelectedOperatorChanged(string value) => NotifyComputed();
    partial void OnSelectedBackoffChanged(BackoffStrategy value) => NotifyComputed();

    partial void OnSelectedScenarioChanged(string value)
    {
        if (!IsStopped) return;

        switch (value)
        {
            case "Basic parallel map":
                Workers = 8;
                MaxRetries = 0;
                SelectedErrorMode = ErrorMode.FailFast;
                SelectedBackoff = BackoffStrategy.Exponential;
                IsAdaptiveOn = false;
                IsRateLimitOn = false;
                IsCircuitOn = false;
                IsOrderedOutput = false;
            break;
            case "Rate limit (token bucket)":
                Workers = 8;
                MaxRetries = 3;
                SelectedErrorMode = ErrorMode.CollectAndContinue;
                IsAdaptiveOn = false;
                IsRateLimitOn = true;
                RateTokensPerSecond = 100;
                RateBurst = 200;
                IsCircuitOn = true;
            break;
            case "Circuit breaker":
                IsCircuitOn = true;
                CircuitFailureThreshold = 5;
                CircuitOpenTimeoutSeconds = 30;
                IsRateLimitOn = true;
                Workers = 8;
                MaxRetries = 3;
            break;
            case "Adaptive concurrency (AIMD)":
                IsAdaptiveOn = true;
                Workers = 8;
                MaxRetries = 3;
                SelectedErrorMode = ErrorMode.CollectAndContinue;
                IsRateLimitOn = true;
                IsCircuitOn = true;
                IsOrderedOutput = false;
            break;
            case "Streaming backpressure":
                ChannelCapacity = 16;
                IsOrderedOutput = false;
                IsAdaptiveOn = false;
                Workers = 8;
            break;
            case "Ordered output":
                IsOrderedOutput = true;
                Workers = 8;
            break;
            case "Error modes & fallback":
                SelectedErrorMode = ErrorMode.BestEffort;
                IsFallbackEnabled = true;
                MaxRetries = 3;
                Workers = 8;
            break;
            default:
                Workers = 8;
                MaxRetries = 3;
                BaseDelayMs = 200;
                SelectedBackoff = BackoffStrategy.ExponentialJitter;
                SelectedErrorMode = ErrorMode.CollectAndContinue;
                IsAdaptiveOn = false;
                IsRateLimitOn = true;
                RateTokensPerSecond = 100;
                RateBurst = 200;
                IsCircuitOn = true;
                CircuitFailureThreshold = 5;
                CircuitOpenTimeoutSeconds = 30;
                IsOrderedOutput = false;
                ChannelCapacity = 1024;
            break;
        }
    }
    // ReSharper restore UnusedParameterInPartialMethod

    [RelayCommand]
    private void SetErrorMode(ErrorMode mode) => SelectedErrorMode = mode;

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
        DemoExecutor.RunCoreAsync(
            cancellationToken,
            new CoreRunOptions(
                Workers,
                MaxRetries,
                BaseDelayMs,
                SelectedBackoff,
                SelectedErrorMode,
                IsRateLimitOn,
                RateTokensPerSecond,
                RateBurst,
                IsCircuitOn,
                CircuitFailureThreshold,
                CircuitOpenTimeoutSeconds,
                IsOrderedOutput,
                ChannelCapacity,
                IsAdaptiveOn,
                SelectedOperator,
                PerItemTimeoutMs,
                IsFallbackEnabled,
                IsHooksEnabled)
        );
}
