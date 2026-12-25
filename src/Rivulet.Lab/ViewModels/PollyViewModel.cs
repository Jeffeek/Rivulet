using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public sealed record PollyAttemptRow(string Item, string Attempt, string Outcome, string Duration, string Notes);

public partial class PollyViewModel : DemoViewModelBase
{
    private int _tick;
    public override string PackageKey => "Polly";
    public override string PackageLabel => "Rivulet.Polly";
    public override string ScreenTitle => "Polly v8 hedging & resilience pipelines";
    public override string ScreenSubtitle => "Parallel hedging races against slow tails with Polly v8 retry, timeout, and result-predicate policies.";
    public override string InfoText => "Rivulet.Polly integrates Polly v8 ResiliencePipeline per worker item: apply any policy with SelectParallelWithPolicyAsync, run hedging races, use result-predicate retries, or convert ParallelOptionsRivulet to a Polly pipeline with ToPollyRetryPipeline.";

    [ObservableProperty] private string _integrationMode = "Hedging";
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private int _hedgingDelayMs = 100;
    [ObservableProperty] private int _maxAttempts = 2;
    [ObservableProperty] private int _concurrency = 8;
    [ObservableProperty] private string _resultRetry = "HTTP 429";
    [ObservableProperty] private string _conversionMethod = "ToPollyRetryPipeline";
    [ObservableProperty] private int _retryCount = 3;
    [ObservableProperty] private int _timeoutSeconds = 2;
    [ObservableProperty] private int _completed;
    [ObservableProperty] private int _activeAttempts;
    [ObservableProperty] private int _hedgedWins;
    [ObservableProperty] private int _retries;
    [ObservableProperty] private int _errors;

    public int TotalItems => 16;
    public bool IsApplyPolicy => IntegrationMode == "Apply policy";
    public bool IsHedging => IntegrationMode == "Hedging";
    public bool IsResultRetry => IntegrationMode == "Result retry";
    public bool IsConvert => IntegrationMode == "Convert to Polly";
    public string CompletedText => $"{Completed} / {TotalItems}";
    public string ActiveText => $"{ActiveAttempts} active";
    public string PipelineChain => $"Retry ×{RetryCount} → Timeout {TimeoutSeconds} s";
    public bool HasAttempts => AttemptRows.Count > 0;
    public bool HasNoAttempts => AttemptRows.Count == 0;
    public IReadOnlyList<string> ResultRetryOptions { get; } = ["HTTP 429", "HTTP 503", "TimeoutException", "Any transient error"];
    public IReadOnlyList<string> ConversionMethods { get; } = ["ToPollyRetryPipeline", "ToPollyTimeoutPipeline", "ToPollyCircuitBreakerPipeline", "ToPollyPipeline"];
    public ObservableCollection<PollyAttemptRow> AttemptRows { get; } = [];

    public PollyViewModel() => OnReset();
    [RelayCommand] private void SetIntegrationMode(string mode) => IntegrationMode = mode;
    partial void OnIntegrationModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsApplyPolicy)); OnPropertyChanged(nameof(IsHedging));
        OnPropertyChanged(nameof(IsResultRetry)); OnPropertyChanged(nameof(IsConvert));
    }
    partial void OnRetryCountChanged(int value) => OnPropertyChanged(nameof(PipelineChain));
    partial void OnTimeoutSecondsChanged(int value) => OnPropertyChanged(nameof(PipelineChain));
    partial void OnCompletedChanged(int value) => OnPropertyChanged(nameof(CompletedText));
    partial void OnActiveAttemptsChanged(int value) => OnPropertyChanged(nameof(ActiveText));
    partial void OnHedgingDelayMsChanged(int value) { }
    partial void OnMaxAttemptsChanged(int value) { }

    private void NotifyAttempts()
    {
        OnPropertyChanged(nameof(HasAttempts));
        OnPropertyChanged(nameof(HasNoAttempts));
    }

    protected override void OnReset()
    {
        _tick = 0;
        Completed = 0;
        ActiveAttempts = 0;
        HedgedWins = 0;
        Retries = 0;
        Errors = 0;
        AttemptRows.Clear();
        NotifyAttempts();
        SelectedTab = 0;
    }

    protected override void OnStarted()
    {
        OnReset();
        ActiveAttempts = Math.Min(Concurrency, TotalItems);
        OnPropertyChanged(nameof(ActiveText));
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
        ActiveAttempts = Completed >= TotalItems ? 0 : Math.Min(Concurrency, (TotalItems - Completed) * Math.Max(1, MaxAttempts));
        if (Completed <= 4) HedgedWins = Math.Min(Completed, HedgedWins + (Completed % 2 == 0 ? 1 : 0));
        if (Completed == 3)
        {
            AttemptRows.Add(new PollyAttemptRow("#11", "Attempt 2", "Hedged win (200)", "140 ms", $"Attempt 1 cancelled after {HedgingDelayMs * 2} ms hedge completed"));
        }
        if (Completed == 6)
        {
            AttemptRows.Add(new PollyAttemptRow("#12", "Attempt 1", "Primary win (200)", "174 ms", $"Attempt 2 cancelled at {HedgingDelayMs / 2} ms"));
        }
        if (Completed == 9 && Retries == 0)
        {
            Retries++;
            AttemptRows.Add(new PollyAttemptRow("#14", "Retry 1/3", ResultRetry, $"{HedgingDelayMs} ms", $"Result-predicate retry triggered by Polly ResiliencePipeline ({ResultRetry})"));
        }
        NotifyAttempts();
        OnPropertyChanged(nameof(ActiveText));
        if (Completed >= TotalItems) FinishRun();
    }

    protected override Task RunLibraryDemoAsync(CancellationToken cancellationToken) =>
        DemoExecutor.RunPollyAsync(cancellationToken, Concurrency, RetryCount);
}
