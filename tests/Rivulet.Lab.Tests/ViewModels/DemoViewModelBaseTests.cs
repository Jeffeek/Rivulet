using Rivulet.Lab.Models;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Tests.ViewModels;

public sealed class DemoViewModelBaseTests
{
    private static readonly TimeSpan QuietWindow = TimeSpan.FromMilliseconds(3 * DemoViewModelBase.TickIntervalMs);

    [Fact]
    public Task NewScreen_IsIdle() => Ui.Run(static () =>
    {
        var vm = new ProbeViewModel();

        vm.StateText.ShouldBe("Idle");
        vm.PrimaryActionLabel.ShouldBe("Run");
        vm.PauseActionLabel.ShouldBe("Pause");
        vm.IsStopped.ShouldBeTrue();
        vm.HasStatePill.ShouldBeFalse();
        vm.IsFlowing.ShouldBeFalse();
        vm.Elapsed.ShouldBe(0);
    });

    [Fact]
    public Task PrimaryAction_TogglesBetweenRunningAndStopped() => Ui.Run(static async () =>
    {
        var vm = new ProbeViewModel { Work = UntilCancelled };
        var playIcon = vm.PrimaryIconGeometry;

        vm.PrimaryActionCommand.Execute(null);

        vm.StateText.ShouldBe("Running");
        vm.PrimaryActionLabel.ShouldBe("Stop");
        vm.IsStopped.ShouldBeFalse();
        vm.HasStatePill.ShouldBeTrue();
        vm.IsFlowing.ShouldBeTrue();
        vm.PrimaryIconGeometry.ShouldNotBeSameAs(playIcon);
        await Ui.WaitUntil(() => vm is { LibraryRuns: 1, Ticks: > 0, Elapsed: > 0 });
        var token = vm.Token;
        var monitor = vm.CurrentMonitor.ShouldNotBeNull();
        token.IsCancellationRequested.ShouldBeFalse();

        vm.PrimaryActionCommand.Execute(null);

        vm.StateText.ShouldBe("Idle");
        vm.PrimaryIconGeometry.ShouldBeSameAs(playIcon);
        token.IsCancellationRequested.ShouldBeTrue();
        vm.Token.IsCancellationRequested.ShouldBeFalse();
        vm.Calls.ShouldBe(["Started", "Stopped"]);
        await Ui.WaitUntil(() => monitor.IsCompleted);
        monitor.IsFailed.ShouldBeFalse();
    });

    [Fact]
    public Task PauseAction_WhenIdle_DoesNothing() => Ui.Run(static () =>
    {
        var vm = new ProbeViewModel();

        vm.PauseActionCommand.Execute(null);

        vm.IsPaused.ShouldBeFalse();
        vm.StateText.ShouldBe("Idle");
    });

    [Fact]
    public Task PauseAction_SuspendsTicksAndClockUntilResumed() => Ui.Run(static async () =>
    {
        var vm = new ProbeViewModel { Work = UntilCancelled };
        var pauseIcon = vm.PauseIconGeometry;
        vm.PrimaryActionCommand.Execute(null);
        await Ui.WaitUntil(() => vm.Ticks > 0);

        vm.PauseActionCommand.Execute(null);

        vm.StateText.ShouldBe("Paused");
        vm.PauseActionLabel.ShouldBe("Resume");
        vm.IsRunning.ShouldBeTrue();
        vm.IsFlowing.ShouldBeFalse();
        vm.PauseIconGeometry.ShouldNotBeSameAs(pauseIcon);
        var ticks = vm.Ticks;
        var elapsed = vm.Elapsed;
        await Task.Delay(QuietWindow, TestContext.Current.CancellationToken);
        vm.Ticks.ShouldBe(ticks);
        vm.Elapsed.ShouldBe(elapsed);

        vm.PauseActionCommand.Execute(null);

        vm.StateText.ShouldBe("Running");
        vm.PauseActionLabel.ShouldBe("Pause");
        vm.PauseIconGeometry.ShouldBeSameAs(pauseIcon);
        await Ui.WaitUntil(() => vm.Ticks > ticks && vm.Elapsed > elapsed);
        vm.PrimaryActionCommand.Execute(null);
    });

    [Fact]
    public Task Reset_WhilePaused_CancelsRunAndClearsClock() => Ui.Run(static async () =>
    {
        var vm = new ProbeViewModel { Work = UntilCancelled };
        vm.PrimaryActionCommand.Execute(null);
        await Ui.WaitUntil(() => vm.Elapsed > 0);
        vm.PauseActionCommand.Execute(null);
        var token = vm.Token;

        vm.ResetCommand.Execute(null);

        vm.StateText.ShouldBe("Idle");
        vm.IsPaused.ShouldBeFalse();
        vm.Elapsed.ShouldBe(0);
        token.IsCancellationRequested.ShouldBeTrue();
        vm.Calls.ShouldBe(["Started", "Reset"]);
    });

    [Fact]
    public Task FinishRun_StopsWithoutResetting() => Ui.Run(static async () =>
    {
        var vm = new ProbeViewModel { FinishWhenCompleted = true };

        vm.PrimaryActionCommand.Execute(null);
        await Ui.WaitUntil(() => !vm.IsRunning);

        vm.Calls.ShouldBe(["Started", "Stopped"]);
        vm.Elapsed.ShouldBeGreaterThan(0);
        vm.CurrentMonitor.ShouldNotBeNull().IsFailed.ShouldBeFalse();
    });

    [Fact]
    public Task LibraryFailure_IsCapturedOnMonitor() => Ui.Run(static async () =>
    {
        var failure = new InvalidOperationException("boom");
        var vm = new ProbeViewModel { FinishWhenCompleted = true, Work = (_, _) => Task.FromException(failure) };

        vm.PrimaryActionCommand.Execute(null);
        await Ui.WaitUntil(() => !vm.IsRunning);

        var monitor = vm.CurrentMonitor.ShouldNotBeNull();
        monitor.IsFailed.ShouldBeTrue();
        monitor.Failure.ShouldBeSameAs(failure);
    });

    [Fact]
    public Task RunMonitored_WithoutBeginRun_SkipsWork() => Ui.Run(static async () =>
    {
        var worked = false;
        var vm = new ProbeViewModel
        {
            Begin = false,
            Work = (_, _) =>
            {
                worked = true;
                return Task.CompletedTask;
            }
        };

        vm.PrimaryActionCommand.Execute(null);
        await Ui.WaitUntil(() => vm.FinishedRuns == 1);

        worked.ShouldBeFalse();
        vm.CurrentMonitor.ShouldBeNull();
        vm.PrimaryActionCommand.Execute(null);
    });

    [Fact]
    public Task DeactivateThenActivate_WhileRunning_CancelsAndRestartsLibraryRun() => Ui.Run(static async () =>
    {
        var vm = new ProbeViewModel { Work = UntilCancelled };
        vm.PrimaryActionCommand.Execute(null);
        await Ui.WaitUntil(() => vm.LibraryRuns == 1);
        var token = vm.Token;

        vm.Deactivate();

        token.IsCancellationRequested.ShouldBeTrue();
        vm.IsRunning.ShouldBeTrue();
        var elapsed = vm.Elapsed;
        var ticks = vm.Ticks;
        await Task.Delay(QuietWindow, TestContext.Current.CancellationToken);
        vm.Elapsed.ShouldBe(elapsed);
        vm.Ticks.ShouldBe(ticks);

        vm.Activate();

        await Ui.WaitUntil(() => vm.LibraryRuns == 2);
        vm.Token.IsCancellationRequested.ShouldBeFalse();
        vm.Calls.ShouldBe(["Started", "Deactivated", "Started", "Activated"]);
        vm.PrimaryActionCommand.Execute(null);
    });

    [
        Theory,
        InlineData(false),
        InlineData(true)
    ]
    public Task Activate_WhenIdleOrPaused_DoesNotStartLibraryRun(bool paused) => Ui.Run(async () =>
    {
        var vm = new ProbeViewModel { Work = UntilCancelled };
        if (paused)
        {
            vm.PrimaryActionCommand.Execute(null);
            vm.PauseActionCommand.Execute(null);
            await Ui.WaitUntil(() => vm.LibraryRuns == 1);
        }

        var runs = vm.LibraryRuns;

        vm.Activate();
        await Task.Delay(QuietWindow, TestContext.Current.CancellationToken);

        vm.LibraryRuns.ShouldBe(runs);
        vm.Calls[^1].ShouldBe("Activated");
        vm.ResetCommand.Execute(null);
    });

    [
        Theory,
        InlineData(nameof(DemoViewModelBase.StateText)),
        InlineData(nameof(DemoViewModelBase.PrimaryActionLabel)),
        InlineData(nameof(DemoViewModelBase.PrimaryIconGeometry)),
        InlineData(nameof(DemoViewModelBase.IsStopped)),
        InlineData(nameof(DemoViewModelBase.HasStatePill)),
        InlineData(nameof(DemoViewModelBase.IsFlowing))
    ]
    public Task Start_RaisesDependentPropertyChanged(string property) => Ui.Run(() =>
    {
        var vm = new ProbeViewModel { Work = UntilCancelled };
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.PrimaryActionCommand.Execute(null);

        raised.ShouldContain(property);
        vm.PrimaryActionCommand.Execute(null);
    });

    [Fact]
    public Task FinishRun_RunEndsDuringTick_WaitsForATickWithFinalData() => Ui.Run(static async () =>
    {
        var vm = new ProbeViewModel { Work = UntilCancelled, FinishWhenCompleted = true, CompleteDuringTick = true };

        vm.PrimaryActionCommand.Execute(null);
        await Ui.WaitUntil(() => !vm.IsRunning);

        vm.Ticks.ShouldBe(2);
    });

    [Fact]
    public Task Resume_AfterLeavingWhilePaused_StartsAFreshRun() => Ui.Run(static async () =>
    {
        var vm = new ProbeViewModel { Work = UntilCancelled };
        vm.PrimaryActionCommand.Execute(null);
        await Ui.WaitUntil(() => vm.LibraryRuns == 1);
        vm.PauseActionCommand.Execute(null);
        var first = vm.CurrentMonitor;
        vm.Deactivate();
        vm.Activate();
        vm.StateText.ShouldBe("Paused");

        vm.PauseActionCommand.Execute(null);

        vm.StateText.ShouldBe("Running");
        vm.CurrentMonitor.ShouldNotBeSameAs(first);
        await Ui.WaitUntil(() => vm.LibraryRuns == 2);
        vm.PrimaryActionCommand.Execute(null);
    });

    [Fact]
    public Task Reset_DiscardsTheMonitor() => Ui.Run(static () =>
    {
        var vm = new ProbeViewModel { Work = UntilCancelled };
        vm.PrimaryActionCommand.Execute(null);

        vm.ResetCommand.Execute(null);

        vm.CurrentMonitor.ShouldBeNull();
    });

    [Fact]
    public Task Stop_WhenTheLibraryAggregatesCancellation_IsNotAFailure() => Ui.Run(static async () =>
    {
        var vm = new ProbeViewModel
        {
            Work = static async (token, monitor) =>
            {
                await UntilCancelled(token, monitor).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                throw new AggregateException(new OperationCanceledException(token));
            }
        };
        vm.PrimaryActionCommand.Execute(null);
        await Ui.WaitUntil(() => vm.LibraryRuns == 1);
        var monitor = vm.CurrentMonitor.ShouldNotBeNull();

        vm.PrimaryActionCommand.Execute(null);
        await Ui.WaitUntil(() => vm.FinishedRuns == 1);

        monitor.IsFailed.ShouldBeFalse();
    });

    [Fact]
    public Task RunMonitored_CanceledRunStartingLate_LeavesTheNextRunsMonitorAlone() => Ui.Run(static async () =>
    {
        var vm = new ProbeViewModel { Work = UntilCancelled };
        vm.PrimaryActionCommand.Execute(null);
        await Ui.WaitUntil(() => vm.LibraryRuns == 1);
        var monitor = vm.CurrentMonitor.ShouldNotBeNull();
        var worked = false;

        // What a run canceled before its pool thread got going sees: its own canceled token and the newer monitor.
        await vm.RunMonitoredDirectly((_, _) =>
            {
                worked = true;
                return Task.CompletedTask;
            },
            new CancellationToken(true));

        worked.ShouldBeFalse();
        monitor.IsCompleted.ShouldBeFalse();
        vm.PrimaryActionCommand.Execute(null);
    });

    [Fact]
    public Task RunCompletion_AfterRestart_CoversTheCanceledRunsCleanup() => Ui.Run(static async () =>
    {
        var runs = 0;
        var cleanups = 0;
        var vm = new ProbeViewModel
        {
            Work = async (token, _) =>
            {
                var run = Interlocked.Increment(ref runs);
                await Task.Delay(Timeout.Infinite, token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                // The first run is still cleaning up well after the second one has ended.
                if (run == 1) await Task.Delay(QuietWindow, CancellationToken.None).ConfigureAwait(false);
                // ReSharper disable once AccessToModifiedClosure
                Interlocked.Increment(ref cleanups);
            }
        };
        vm.PrimaryActionCommand.Execute(null);
        await Ui.WaitUntil(() => Volatile.Read(ref runs) == 1);
        vm.Deactivate();
        vm.Activate();
        await Ui.WaitUntil(() => Volatile.Read(ref runs) == 2);
        vm.PrimaryActionCommand.Execute(null);

        await vm.RunCompletion.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Volatile.Read(ref cleanups).ShouldBe(2);
    });

    internal static Task RunToCompletion(DemoViewModelBase vm)
    {
        vm.PrimaryActionCommand.Execute(null);
        return Ui.WaitUntil(() => !vm.IsRunning);
    }

    private static Task UntilCancelled(CancellationToken token, DemoRunMonitor monitor) =>
        Task.Delay(Timeout.Infinite, token);

    private sealed class ProbeViewModel : DemoViewModelBase
    {
        private int _finishedRuns;
        private int _libraryRuns;

        public List<string> Calls { get; } = [];
        public Func<CancellationToken, DemoRunMonitor, Task> Work { get; init; } = static (_, _) => Task.CompletedTask;
        public bool Begin { get; init; } = true;
        public bool FinishWhenCompleted { get; init; }
        public bool CompleteDuringTick { get; init; }
        public int Ticks { get; private set; }
        public int LibraryRuns => Volatile.Read(ref _libraryRuns);
        public int FinishedRuns => Volatile.Read(ref _finishedRuns);
        public double Elapsed => ElapsedSeconds;
        public CancellationToken Token => RunToken;
        public DemoRunMonitor? CurrentMonitor => Monitor;

        public Task RunMonitoredDirectly(Func<CancellationToken, DemoRunMonitor, Task> run, CancellationToken token) =>
            RunMonitoredAsync(run, token);

        public override string PackageKey => "Probe";
        public override string PackageLabel => "Probe";
        public override string ScreenTitle => "Probe";
        public override string ScreenSubtitle => "Probe";

        protected override async Task RunLibraryDemoAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _libraryRuns);
            await RunMonitoredAsync(Work, cancellationToken);
            Interlocked.Increment(ref _finishedRuns);
        }

        protected override void OnStarted()
        {
            Calls.Add("Started");
            if (Begin) BeginRun();
        }

        protected override void OnTick()
        {
            Ticks++;
            if (CompleteDuringTick) Monitor?.MarkCompleted();
            if (FinishWhenCompleted && Monitor?.IsCompleted == true) FinishRun();
        }

        protected override void OnStopped() => Calls.Add("Stopped");
        protected override void OnReset() => Calls.Add("Reset");
        protected override void OnActivated() => Calls.Add("Activated");
        protected override void OnDeactivated() => Calls.Add("Deactivated");
    }
}
