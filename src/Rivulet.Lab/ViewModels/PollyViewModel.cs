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
    private int _tick;
    private readonly List<PlannedPollyRow> _plan = [];
    private int _revealed;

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
                    $"    FetchAsync, maxHedgedAttempts: {MaxAttempts},",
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

    private sealed record PlannedPollyRow(
        PollyRaceRow Race,
        PollyAttemptRow Attempt,
        string Event,
        string Output,
        bool HedgedWin,
        bool Retry,
        bool Error
    );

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
        _tick = 0;
        _revealed = 0;
        _plan.Clear();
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
        BuildPlan();
        ActiveAttempts = Math.Min(Concurrency, TotalItems * Math.Max(1, MaxAttempts));
        NotifyComputed();
    }

    private void BuildPlan()
    {
        _plan.Clear();
        var now = DateTime.Now.ToString(TimeFormats.Clock, CultureInfo.InvariantCulture);
        var scale = 470.0 / Math.Max(320, (HedgingDelayMs * 2) + 240);
        var delayMs = Math.Max(0, HedgingDelayMs);
        var hedgeLeft = delayMs * scale;
        var hedgeWidth = Math.Max(38, 140 * scale);

        if (IsHedging)
        {
            if (MaxAttempts >= 2)
            {
                // ReSharper disable BadListLineBreaks
                AddHedgeRow("#11", "/items/11", hedgeLeft, hedgeWidth, 240, 140, hedgedWins: true, now);
                AddHedgeRow("#13", "/items/13", hedgeLeft, hedgeWidth, 246, 146, hedgedWins: true, now);
                AddPrimaryRow("#12", "/items/12", hedgeLeft, 174, 250, now);
            }
            else
            {
                AddPrimaryRow("#11", "/items/11", 0, 240, 240, now);
                AddPrimaryRow("#12", "/items/12", 0, 174, 250, now);
                // ReSharper restore BadListLineBreaks
            }

            if (RetryCount > 0)
                AddRetryRow("#14", "/items/14", now);
        }
        else if (IsResultRetry)
        {
            for (var i = 11; i <= 14; i++)
            {
                var failsFirst = i is 12 or 14;
                if (failsFirst && RetryCount > 0)
                {
                    var width = Math.Max(90, 110 * scale);
                    var row = new PollyRaceRow
                    {
                        Item = $"#{i} · /items/{i}", Caption = $"result predicate: {ResultRetry}",
                        Attempt1Label = ResultRetry, Attempt2Label = $"Retry 1/{RetryCount}", HasAttempt2 = true,
                        Bar1Left = 0, Bar1Width = width, Bar1Text = $"{ResultRetry} · predicate true", Bar1Kind = "retry",
                        Bar2Left = 30, Bar2Width = 160, Bar2Text = "200 OK · retried result", Bar2Kind = "primary"
                    };
                    _plan.Add(new PlannedPollyRow(row,
                        new PollyAttemptRow(
                            $"#{i}",
                            $"Retry 1/{RetryCount}",
                            $"{ResultRetry} → 200 OK",
                            "96 ms",
                            $"Result-predicate retry triggered by Polly ResiliencePipeline ({ResultRetry})"
                        ),
                        $"[{now}] retry.result item=#{i} predicate={ResultRetry} attempt=1/{RetryCount}",
                        $"#{i} → 200 OK (result retry) · 96 ms",
                        false,
                        true,
                        false)
                    );
                }
                else
                {
                    var row = new PollyRaceRow
                    {
                        Item = $"#{i} · /items/{i}",
                        Caption = "first result accepted",
                        Attempt1Label = "Attempt 1",
                        HasAttempt2 = false,
                        Bar1Left = 0,
                        Bar1Width = 180,
                        Bar1Text = "200 OK · result accepted",
                        Bar1Kind = "primary"
                    };
                    _plan.Add(new PlannedPollyRow(row,
                        new PollyAttemptRow(
                            $"#{i}",
                            "Attempt 1",
                            "200 OK",
                            "64 ms",
                            "No retry needed"
                        ),
                        $"[{now}] result.accepted item=#{i} value=200",
                        $"#{i} → 200 OK (primary) · 64 ms",
                        false,
                        false,
                        false));
                }
            }
        }
        else if (IsConvert)
        {
            var captions = ConversionMethod switch
            {
                "ToPollyTimeoutPipeline" => ($"Timeout {TimeoutSeconds} s", "Per-item timeout pipeline"),
                "ToPollyCircuitBreakerPipeline" => ("CircuitBreaker", "FailureThreshold = 5 · OpenTimeout"),
                "ToPollyPipeline" => ($"Timeout + CB + Retry ×{RetryCount}", "Full ParallelOptionsRivulet conversion"),
                _ => ($"Retry ×{RetryCount}", "ParallelOptionsRivulet → Polly retry pipeline")
            };
            for (var i = 11; i <= 13; i++)
            {
                var retried = RetryCount > 0 && i == 12;
                var row = new PollyRaceRow
                {
                    Item = $"#{i} · /items/{i}", Caption = $"{ConversionMethod} · {captions.Item2}",
                    Attempt1Label = captions.Item1, HasAttempt2 = retried,
                    Bar1Left = 0, Bar1Width = retried ? 200 : 170,
                    Bar1Text = retried ? "transient fault · retry" : "200 OK", Bar1Kind = retried ? "retry" : "primary",
                    Bar2Left = 40, Bar2Width = 170, Bar2Text = "200 OK · recovered", Bar2Kind = "primary"
                };
                _plan.Add(new PlannedPollyRow(
                    row,
                    new PollyAttemptRow(
                        $"#{i}",
                        retried ? $"Retry 1/{RetryCount}" : "Attempt 1",
                        retried ? "Recovered (200)" : "200 OK",
                        retried ? "84 ms" : "52 ms",
                        retried ? $"{ConversionMethod} pipeline retried a transient fault" : $"{captions.Item1} pipeline completed"
                    ),
                    $"[{now}] polly.pipeline item=#{i} method={ConversionMethod} attempt={(retried ? 2 : 1)}",
                    $"#{i} → 200 OK ({ConversionMethod}) · {(retried ? "84" : "52")} ms",
                    false,
                    retried,
                    false)
                );
            }
        }
        else
        {
            for (var i = 11; i <= 13; i++)
            {
                var fails = i == 13;
                var row = new PollyRaceRow
                {
                    Item = $"#{i} · /items/{i}", Caption = $"Retry ×{RetryCount} → Timeout {TimeoutSeconds} s",
                    Attempt1Label = "Attempt 1", HasAttempt2 = fails && RetryCount > 0,
                    Bar1Left = 0, Bar1Width = fails ? 140 : 160,
                    Bar1Text = fails ? (RetryCount > 0 ? "transient fault" : $"Timeout {TimeoutSeconds} s") : "200 OK",
                    Bar1Kind = fails ? (RetryCount > 0 ? "retry" : "fail") : "primary",
                    Bar2Left = 160, Bar2Width = 120, Bar2Text = fails ? "200 OK · recovered" : string.Empty, Bar2Kind = "primary"
                };
                _plan.Add(new PlannedPollyRow(row,
                    new PollyAttemptRow(
                        $"#{i}",
                        fails && RetryCount > 0
                            ? $"Retry 1/{RetryCount}"
                            : "Attempt 1",
                        fails && RetryCount == 0
                            ? "TimeoutException"
                            : "200 OK",
                        fails
                            ? "72 ms"
                            : "48 ms",
                        fails
                            ? $"Retry ×{RetryCount} then Timeout {TimeoutSeconds} s"
                            : "Policy completed"),
                    $"[{now}] policy.execute item=#{i} attempt={(fails && RetryCount > 0 ? 2 : 1)} timeout={TimeoutSeconds}s",
                    $"#{i} → {(fails && RetryCount == 0 ? "TimeoutException" : "200 OK")} · {(fails ? "72" : "48")} ms",
                    false,
                    fails && RetryCount > 0,
                    fails && RetryCount == 0));
            }
        }
    }

    private void AddHedgeRow(
        string item,
        string path,
        double hedgeLeft,
        double hedgeWidth,
        int loserMs,
        int winnerMs,
        bool hedgedWins,
        string now
    )
    {
        var loserWidth = Math.Min(470 - hedgeLeft - hedgeWidth - 30, Math.Max(120, loserMs * (470.0 / 320)));
        var row = new PollyRaceRow
        {
            Item = $"{item} · {path}",
            Caption = $"+{HedgingDelayMs} ms hedge",
            Attempt1Label = "Attempt 1",
            Attempt2Label = "Attempt 2",
            HasAttempt2 = true,
            Bar1Left = 0,
            Bar1Width = Math.Max(120, loserWidth),
            Bar1Text = $"Cancelled — loser ({loserMs} ms)",
            Bar1Kind = "loser",
            Bar2Left = hedgeLeft,
            Bar2Width = hedgeWidth,
            Bar2Text = "200 OK · Winner",
            Bar2Kind = "hedge"
        };
        _plan.Add(new PlannedPollyRow(
                row,
                new PollyAttemptRow(
                    item,
                    "Attempt 2",
                    "Hedged win (200)",
                    $"{winnerMs} ms",
                    $"Attempt 1 cancelled after {loserMs} ms; hedge launched at +{HedgingDelayMs} ms"
                ),
                $"[{now}] hedge.launched item={item} attempt=2 delay={HedgingDelayMs} ms",
                $"{item} → 200 OK (hedge) · {winnerMs} ms",
                hedgedWins,
                false,
                false
            )
        );
    }

    private void AddPrimaryRow(
        string item,
        string path,
        double hedgeLeft,
        int winnerMs,
        int loserMs,
        string now
    )
    {
        var winnerWidth = Math.Max(120, winnerMs * 1.45);
        var hedgeWidth = Math.Max(48, (loserMs - winnerMs) * 0.9);
        var row = new PollyRaceRow
        {
            Item = $"{item} · {path}",
            Caption = $"+{HedgingDelayMs} ms hedge",
            Attempt1Label = "Attempt 1",
            Attempt2Label = "Attempt 2",
            HasAttempt2 = MaxAttempts >= 2,
            Bar1Left = 0,
            Bar1Width = winnerWidth,
            Bar1Text = "200 OK · Primary won",
            Bar1Kind = "primary",
            Bar2Left = Math.Max(0, hedgeLeft - (hedgeWidth * 0.4)),
            Bar2Width = hedgeWidth,
            Bar2Text = "Cancelled — loser",
            Bar2Kind = "loser"
        };
        _plan.Add(new PlannedPollyRow(
                row,
                new PollyAttemptRow(
                    item,
                    "Attempt 1",
                    "Primary win (200)",
                    $"{winnerMs} ms",
                    $"Attempt 2 cancelled at {Math.Max(0, HedgingDelayMs - (loserMs - winnerMs))} ms"
                ),
                $"[{now}] hedge.winner item={item} winner=attempt1",
                $"{item} → 200 OK (primary) · {winnerMs} ms",
                false,
                false,
                false
            )
        );
    }

    private void AddRetryRow(string item, string path, string now)
    {
        var row = new PollyRaceRow
        {
            Item = $"{item} · {path}",
            Caption = ResultRetry,
            Attempt1Label = "Attempt 1",
            Attempt2Label = $"Retry 1/{RetryCount}",
            HasAttempt2 = false,
            Bar1Left = 0,
            Bar1Width = 300,
            Bar1Text = $"{ResultRetry} · Backoff {DemoSpec.PollyRetryDelayMs} ms",
            Bar1Kind = "retry"
        };
        _plan.Add(new PlannedPollyRow(
                row,
                new PollyAttemptRow(
                    item,
                    $"Retry 1/{RetryCount}",
                    ResultRetry,
                    $"{DemoSpec.PollyRetryDelayMs} ms",
                    $"Result-predicate retry triggered by Polly ResiliencePipeline ({ResultRetry})"
                ),
                $"[{now}] retry.result item={item} status=429 attempt=1/{RetryCount}",
                $"{item} → {ResultRetry} retry ×{RetryCount}",
                false,
                true,
                false
            )
        );
    }

    protected override void OnTick()
    {
        if (Completed >= TotalItems)
        {
            FinishRun();
            return;
        }

        _tick++;
        if (_tick % 3 != 0) return;

        Completed = Math.Min(TotalItems, Completed + 1);
        ActiveAttempts = Completed >= TotalItems ? 0 : Math.Min(Concurrency * Math.Max(1, MaxAttempts), (TotalItems - Completed) * Math.Max(1, MaxAttempts));
        var targetReveal = (int)Math.Ceiling(Completed * (double)_plan.Count / TotalItems);
        while (_revealed < _plan.Count && _revealed < targetReveal)
        {
            var p = _plan[_revealed++];
            RaceRows.Add(p.Race);
            AttemptRows.Add(p.Attempt);
            EventLines.Insert(0, p.Event);
            OutputLines.Insert(0, p.Output);
            if (p.HedgedWin) HedgedWins++;
            if (p.Retry) Retries++;
            if (p.Error) Errors++;
        }

        NotifyComputed();
        if (Completed >= TotalItems)
            FinishRun();
    }

    protected override Task RunLibraryDemoAsync(CancellationToken cancellationToken) =>
        DemoExecutor.RunPollyAsync(
            cancellationToken,
            new PollyRunOptions(
                IntegrationMode,
                Concurrency,
                RetryCount,
                HedgingDelayMs,
                MaxAttempts,
                ResultRetry,
                ConversionMethod,
                TimeoutSeconds
            )
        );
}
