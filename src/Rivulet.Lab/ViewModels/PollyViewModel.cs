using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Polly;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public sealed record PollyAttemptRow(
    string Item,
    string Attempt,
    string Outcome,
    string Duration,
    string Notes
);

public sealed class PollyRaceRow
{
    public string Item { get; init; } = string.Empty;
    public string Caption { get; init; } = string.Empty;
    public string Attempt1Label { get; init; } = "Attempt 1";
    public string Attempt2Label { get; init; } = "Attempt 2";
    public bool HasAttempt2 { get; init; }
    public double Bar1Left { get; init; }
    public double Bar1Width { get; init; }
    public string Bar1Text { get; init; } = string.Empty;
    public string Bar1Kind { get; init; } = "neutral";
    public double Bar2Left { get; init; }
    public double Bar2Width { get; init; }
    public string Bar2Text { get; init; } = string.Empty;
    public string Bar2Kind { get; init; } = "neutral";
    public double Bar2Top => 24;
    public double Bar1TextLeft => Bar1Left + 8;
    public double Bar2TextLeft => Bar2Left + 8;
    public bool Bar1Loser => Bar1Kind == "loser";
    public bool Bar1Hedge => Bar1Kind == "hedge";
    public bool Bar1Primary => Bar1Kind == "primary";
    public bool Bar1Retry => Bar1Kind == "retry";
    public bool Bar1Fail => Bar1Kind == "fail";
    public bool Bar1Policy => Bar1Kind == "policy";
    public bool Bar2Loser => Bar2Kind == "loser";
    public bool Bar2Hedge => Bar2Kind == "hedge";
    public bool Bar2Primary => Bar2Kind == "primary";
    public bool Bar2Retry => Bar2Kind == "retry";
    public bool Bar2Fail => Bar2Kind == "fail";
    public bool Bar2Policy => Bar2Kind == "policy";
    public bool IsWarn => Bar1Kind is "retry" or "fail" || Bar2Kind is "retry" or "fail";
}

// ReSharper disable once MemberCanBeInternal
public sealed partial class PollyViewModel : DemoViewModelBase
{
    private const double TimelineWidth = 470;
    private int _renderedAttempts;
    private int _renderedCompletions;

    [ObservableProperty]
    private string _integrationMode = PollyRunOptions.Default.IntegrationMode;
    [ObservableProperty]
    private int _selectedTab;
    [ObservableProperty]
    private int _hedgingDelayMs = PollyRunOptions.Default.HedgingDelayMs;
    [ObservableProperty]
    private int _maxAttempts = PollyRunOptions.Default.MaxAttempts;
    [ObservableProperty]
    private int _concurrency = PollyRunOptions.Default.Concurrency;
    [ObservableProperty]
    private string _resultRetry = PollyRunOptions.Default.ResultRetry;
    [ObservableProperty]
    private string _conversionMethod = PollyRunOptions.Default.ConversionMethod;
    [ObservableProperty]
    private int _retryCount = PollyRunOptions.Default.RetryCount;
    [ObservableProperty]
    private int _timeoutSeconds = PollyRunOptions.Default.TimeoutSeconds;
    [ObservableProperty]
    private int _completed;
    [ObservableProperty]
    private int _activeAttempts;
    [ObservableProperty]
    private int _hedgedWins;
    [ObservableProperty]
    private int _retries;
    [ObservableProperty]
    private int _errors;

    public override string PackageKey => "Polly";
    public override string PackageLabel => "Rivulet.Polly";
    public override string ScreenTitle => "Polly v8 hedging & resilience pipelines";
    public override string ScreenSubtitle => $"Parallel hedging races against slow tails with {PollyVersionText} retry, timeout, and result-predicate policies.";

    private const int TotalItems = DemoSpec.PollyItems;
    public bool IsApplyPolicy => IntegrationMode == "Apply policy";
    public bool IsHedging => IntegrationMode == "Hedging";
    public bool IsResultRetry => IntegrationMode == "Result retry";
    public bool IsConvert => IntegrationMode == "Convert to Polly";

    // ReSharper disable once MemberCanBeMadeStatic.Global
    public string PollyVersionText
    {
        get
        {
            var asm = typeof(ResiliencePipeline).Assembly;
            var info = PackageCatalog.TrimVersion(asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
            return $"Polly v{(string.IsNullOrWhiteSpace(info) ? asm.GetName().Version?.ToString(3) ?? "8" : info)}";
        }
    }

    public string CompletedText => $"{Completed} / {TotalItems}";
    public string ActiveText => $"{ActiveAttempts} active";
    public string HedgedWinsText => $"Hedged wins: {HedgedWins}";
    public string HedgedWinsDetail => MaxAttempts > 1 ? "Attempt 2 faster" : "hedging disabled (max attempts 1)";
    public string RetriesHint => $"{ResultRetry} backoff";
    public string ErrorsHint => "fault rate";

    public string PipelineChain => IntegrationMode switch
    {
        "Hedging" => $"Hedging ×{MaxAttempts} → Delay {HedgingDelayMs} ms",
        "Result retry" => $"ResultRetry({ResultRetry}) ×{RetryCount}",
        "Convert to Polly" => $"{ConversionMethod} → Retry ×{RetryCount} → Timeout {TimeoutSeconds} s",
        _ => $"Retry ×{RetryCount} → Timeout {TimeoutSeconds} s"
    };

    public string RaceTitle => IntegrationMode switch
    {
        "Hedging" => "Hedging race",
        "Result retry" => "Result retry",
        "Convert to Polly" => "Converted Polly pipeline",
        _ => "Policy execution"
    };

    public bool HasAttempts => AttemptRows.Count > 0;
    public bool HasNoAttempts => AttemptRows.Count == 0;
    public bool HasLogs => EventLines.Count > 0;
    public bool HasNoLogs => EventLines.Count == 0;
    public bool HasOutput => OutputLines.Count > 0;
    public bool HasNoOutput => OutputLines.Count == 0;
    public IReadOnlyList<string> ResultRetryOptions { get; } = ["HTTP 429", "HTTP 503", "TimeoutException", "Any transient error"];
    public IReadOnlyList<string> ConversionMethods { get; } = ["ToPollyRetryPipeline", "ToPollyTimeoutPipeline", "ToPollyCircuitBreakerPipeline", "ToPollyPipeline"];
    public ObservableCollection<PollyRaceRow> RaceRows { get; } = [];
    public ObservableCollection<PollyAttemptRow> AttemptRows { get; } = [];
    public ObservableCollection<string> EventLines { get; } = [];
    public ObservableCollection<string> OutputLines { get; } = [];

    public string CodeSnippet
    {
        get
        {
            var options = $"new ParallelOptionsRivulet {{ MaxDegreeOfParallelism = {Concurrency}, MaxRetries = {RetryCount}, BaseDelay = TimeSpan.FromMilliseconds({DemoSpec.PollyBaseDelayMs}) }}";
            return IntegrationMode switch
            {
                "Hedging" => CodeText.Lines(
                    "var results = await items.SelectParallelWithHedgingAsync(",
                    $"    FetchAsync, maxHedgedAttempts: {MaxAttempts - 1},",
                    $"    hedgingDelay: TimeSpan.FromMilliseconds({HedgingDelayMs}), options: {options}, cancellationToken: ct);"),
                "Result retry" => CodeText.Lines(
                    "var results = await items.SelectParallelWithResultRetryAsync(",
                    $"    FetchAsync, shouldRetry: ShouldRetryResult, maxRetries: {RetryCount},",
                    $"    delayBetweenRetries: TimeSpan.FromMilliseconds({DemoSpec.PollyRetryDelayMs}), options: {options}, cancellationToken: ct);"),
                "Convert to Polly" => CodeText.Lines(
                    $"var pipeline = {options}.{ConversionMethod}();",
                    $"var results = await items.SelectParallelWithPolicyAsync(FetchAsync, pipeline, {options}, ct);"),
                _ => CodeText.Lines(
                    "var pipeline = new ResiliencePipelineBuilder()",
                    $"    .AddRetry(new RetryStrategyOptions {{ MaxRetryAttempts = {RetryCount}, Delay = TimeSpan.FromMilliseconds({DemoSpec.PollyRetryDelayMs}) }})",
                    $"    .AddTimeout(TimeSpan.FromSeconds({TimeoutSeconds}))",
                    "    .Build();",
                    $"var results = await items.SelectParallelWithPolicyAsync(FetchAsync, pipeline, {options}, ct);")
            };
        }
    }

    public PollyViewModel() => OnReset();

    [RelayCommand]
    private void SetIntegrationMode(string mode) => IntegrationMode = mode;

    private void NotifyComputed()
    {
        OnPropertyChanged(nameof(IsApplyPolicy));
        OnPropertyChanged(nameof(IsHedging));
        OnPropertyChanged(nameof(IsResultRetry));
        OnPropertyChanged(nameof(IsConvert));
        OnPropertyChanged(nameof(PipelineChain));
        OnPropertyChanged(nameof(RaceTitle));
        OnPropertyChanged(nameof(CompletedText));
        OnPropertyChanged(nameof(ActiveText));
        OnPropertyChanged(nameof(HedgedWinsText));
        OnPropertyChanged(nameof(HedgedWinsDetail));
        OnPropertyChanged(nameof(RetriesHint));
        OnPropertyChanged(nameof(ErrorsHint));
        OnPropertyChanged(nameof(HasAttempts));
        OnPropertyChanged(nameof(HasNoAttempts));
        OnPropertyChanged(nameof(HasLogs));
        OnPropertyChanged(nameof(HasNoLogs));
        OnPropertyChanged(nameof(HasOutput));
        OnPropertyChanged(nameof(HasNoOutput));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    // ReSharper disable UnusedParameterInPartialMethod
    partial void OnIntegrationModeChanged(string value) => NotifyComputed();
    partial void OnRetryCountChanged(int value) => NotifyComputed();
    partial void OnTimeoutSecondsChanged(int value) => NotifyComputed();
    partial void OnHedgingDelayMsChanged(int value) => NotifyComputed();
    partial void OnMaxAttemptsChanged(int value) => NotifyComputed();
    partial void OnConcurrencyChanged(int value) => NotifyComputed();
    partial void OnResultRetryChanged(string value) => NotifyComputed();
    partial void OnConversionMethodChanged(string value) => NotifyComputed();
    partial void OnCompletedChanged(int value) => NotifyComputed();
    partial void OnActiveAttemptsChanged(int value) => NotifyComputed();
    partial void OnHedgedWinsChanged(int value) => NotifyComputed();
    partial void OnRetriesChanged(int value) => NotifyComputed();
    partial void OnErrorsChanged(int value) => NotifyComputed();

    // ReSharper restore UnusedParameterInPartialMethod

    protected override void OnReset()
    {
        _renderedAttempts = 0;
        _renderedCompletions = 0;
        Completed = 0;
        ActiveAttempts = 0;
        HedgedWins = 0;
        Retries = 0;
        Errors = 0;
        RaceRows.Clear();
        AttemptRows.Clear();
        EventLines.Clear();
        OutputLines.Clear();
        SelectedTab = 0;
        NotifyComputed();
    }

    protected override void OnStarted()
    {
        OnReset();
        BeginRun();
        NotifyComputed();
    }

    protected override void OnTick()
    {
        var monitor = Monitor;
        if (monitor is null)
        {
            FinishRun();
            return;
        }

        var attempts = monitor.PollyAttempts;
        Completed = Math.Min(TotalItems, monitor.Completed + monitor.ErrorCount);
        ActiveAttempts = monitor.PollyActiveAttempts;
        Retries = attempts.Count(static a => a.Attempt > 1);
        Errors = monitor.ErrorCount + monitor.Fallbacks;
        HedgedWins = IsHedging ? CountHedgedWins(attempts) : 0;

        while (_renderedAttempts < attempts.Count)
        {
            var attempt = attempts[_renderedAttempts++];
            AttemptRows.Add(new PollyAttemptRow(
                $"#{attempt.Item}",
                $"Attempt {attempt.Attempt}",
                ShortOutcome(attempt),
                string.Format(CultureInfo.InvariantCulture, "{0:0.0} ms", attempt.DurationMs),
                attempt.Detail));
            EventLines.Insert(
                0,
                string.Format(CultureInfo.InvariantCulture,
                    "[+{0:0} ms] polly.attempt item=#{1} attempt={2} outcome={3} · {4}",
                    attempt.StartOffsetMs + attempt.DurationMs,
                    attempt.Item,
                    attempt.Attempt,
                    attempt.Outcome,
                    attempt.Detail));
            while (EventLines.Count > 40)
                EventLines.RemoveAt(EventLines.Count - 1);
        }

        var completions = monitor.Completions;
        while (_renderedCompletions < completions.Count)
        {
            var completion = completions[_renderedCompletions++];
            OutputLines.Insert(0,
                string.Format(CultureInfo.InvariantCulture,
                    "#{0} → {1} · {2:0.0} ms",
                    completion.Index + 1,
                    completion.Failed ? "Failed" : "OK",
                    completion.DurationMs));
            while (OutputLines.Count > 40)
                OutputLines.RemoveAt(OutputLines.Count - 1);
        }

        RebuildRaceRows(attempts, monitor);
        NotifyComputed();

        if (!monitor.IsCompleted)
            return;

        ActiveAttempts = 0;
        NotifyComputed();
        FinishRun();
    }

    private static int CountHedgedWins(IEnumerable<DemoPollyAttemptSnapshot> attempts)
    {
        var wins = 0;
        foreach (var firstResult in from @group in attempts.GroupBy(static a => a.Item)
                                    select @group.OrderBy(static a => a.Attempt).ToArray()
                                    into ordered
                                    where ordered.Length >= 2
                                    select ordered.FirstOrDefault(static a => a.Outcome == "Result"))
        {
            if (firstResult is { Attempt: > 1 })
                wins++;
        }

        return wins;
    }

    private void RebuildRaceRows(IReadOnlyCollection<DemoPollyAttemptSnapshot> attempts, DemoRunMonitor monitor)
    {
        RaceRows.Clear();
        var maxEndMs = attempts.Count > 0 ? attempts.Max(static a => a.StartOffsetMs + a.DurationMs) : 0;
        var maxSpanMs = Math.Max(1, Math.Max(maxEndMs, monitor.Elapsed.TotalMilliseconds));
        var scale = TimelineWidth / maxSpanMs;

        foreach (var group in attempts.GroupBy(static a => a.Item).OrderBy(static g => g.Key))
        {
            var ordered = group.OrderBy(static a => a.Attempt).ToList();
            var shown = ordered.Count <= 2 ? ordered : ordered.TakeLast(2).ToList();
            var a1 = shown[0];
            var a2 = shown.Count > 1 ? shown[1] : null;
            var failedItem = monitor.Errors.Any(e => e.ItemIndex == group.Key - 1);

            RaceRows.Add(new PollyRaceRow
            {
                Item = $"#{group.Key} · /items/{group.Key}",
                Caption = $"{IntegrationMode} · {ordered.Count} attempt{(ordered.Count == 1 ? "" : "s")}",
                Attempt1Label = $"Attempt {a1.Attempt}",
                Attempt2Label = a2 is not null ? $"Attempt {a2.Attempt}" : "Attempt 2",
                HasAttempt2 = a2 is not null,
                Bar1Left = Math.Max(0, a1.StartOffsetMs * scale),
                Bar1Width = BarWidth(a1, scale, a1.StartOffsetMs * scale),
                Bar1Text = BarText(a1),
                Bar1Kind = BarKind(a1, failedItem, ordered),
                Bar2Left = a2 is not null ? Math.Max(0, a2.StartOffsetMs * scale) : 0,
                Bar2Width = a2 is not null ? BarWidth(a2, scale, a2.StartOffsetMs * scale) : 0,
                Bar2Text = a2 is not null ? BarText(a2) : string.Empty,
                Bar2Kind = a2 is not null ? BarKind(a2, failedItem, ordered) : "neutral"
            });
        }
    }

    private static double BarWidth(DemoPollyAttemptSnapshot attempt, double scale, double left) =>
        Math.Max(60, Math.Min(TimelineWidth - left, (attempt.DurationMs * scale) + 40));

    private static string BarText(DemoPollyAttemptSnapshot attempt) =>
        string.Format(CultureInfo.InvariantCulture, "{0} · {1:0.0} ms", ShortOutcome(attempt), attempt.DurationMs);

    private static string BarKind(DemoPollyAttemptSnapshot attempt, bool failedItem, IReadOnlyList<DemoPollyAttemptSnapshot> ordered) =>
        attempt.Outcome switch
        {
            "Canceled" => "loser",
            "Exception" => failedItem && attempt.Attempt == ordered[^1].Attempt ? "fail" : "retry",
            "Result" => attempt.Attempt > 1 && ordered.Count > 1 && ordered.Any(static a => a.Outcome == "Canceled") ? "hedge" : "primary",
            _ => "policy"
        };

    private static string ShortOutcome(DemoPollyAttemptSnapshot attempt) => attempt.Outcome switch
    {
        "Result" => $"Result {attempt.Detail}",
        "Exception" => attempt.Detail.Split(':')[0],
        "Canceled" => "Canceled",
        _ => attempt.Outcome
    };

    protected override Task RunLibraryDemoAsync(CancellationToken cancellationToken) =>
        RunMonitoredAsync((ct, monitor) => DemoExecutor.RunPollyAsync(
                ct,
                new PollyRunOptions(
                    IntegrationMode,
                    Concurrency,
                    RetryCount,
                    HedgingDelayMs,
                    MaxAttempts,
                    ResultRetry,
                    ConversionMethod,
                    TimeoutSeconds),
                monitor),
            cancellationToken);
}
