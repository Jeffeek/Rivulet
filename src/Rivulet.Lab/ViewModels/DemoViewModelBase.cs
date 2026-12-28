using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Avalonia.Media;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

/// <summary>Common run/pause/reset state and timer for a package demo screen.</summary>
public abstract partial class DemoViewModelBase : ObservableObject
{
    /// <summary>UI refresh interval shared by every demo screen.</summary>
    public const int TickIntervalMs = 100;

    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = new();
    private CancellationTokenSource? _runCts;
    private bool _runEndedBeforeTick;
    private Task? _runTask;

    /// <summary>Live state populated by <see cref="DemoExecutor" /> from the real library run.</summary>
    /// <remarks>Volatile: pool threads read it right after checking the run token, and Start() cancels before it assigns.</remarks>
    protected DemoRunMonitor? Monitor
    {
        get => Volatile.Read(ref field);
        private set => Volatile.Write(ref field, value);
    }

    /// <summary>Completes when every library run started by this screen, including canceled ones still cleaning up, has ended.</summary>
    internal Task RunCompletion => _runTask ?? Task.CompletedTask;

    /// <summary>Creates a fresh live-state monitor for the upcoming run.</summary>
    protected void BeginRun() => Monitor = new DemoRunMonitor();

    [
        ObservableProperty,
        NotifyPropertyChangedFor(nameof(StateText)),
        NotifyPropertyChangedFor(nameof(PrimaryActionLabel)),
        NotifyPropertyChangedFor(nameof(IsPaused)),
        NotifyPropertyChangedFor(nameof(PrimaryIconGeometry)),
        NotifyPropertyChangedFor(nameof(IsStopped)),
        NotifyPropertyChangedFor(nameof(HasStatePill)),
        NotifyPropertyChangedFor(nameof(IsFlowing))
    ]
    private bool _isRunning;

    [
        ObservableProperty,
        NotifyPropertyChangedFor(nameof(StateText)),
        NotifyPropertyChangedFor(nameof(PauseActionLabel)),
        NotifyPropertyChangedFor(nameof(PauseIconGeometry)),
        NotifyPropertyChangedFor(nameof(IsFlowing))
    ]
    private bool _isPaused;

    protected DemoViewModelBase()
    {
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(TickIntervalMs), DispatcherPriority.Background, (_, _) => OnTimerTick());
        _timer.Stop();
    }

    public abstract string PackageKey { get; }
    public abstract string PackageLabel { get; }
    public abstract string ScreenTitle { get; }
    public abstract string ScreenSubtitle { get; }

    public string StateText => IsPaused ? "Paused" : IsRunning ? "Running" : "Idle";
    public string PrimaryActionLabel => IsRunning ? "Stop" : "Run";
    public string PauseActionLabel => IsPaused ? "Resume" : "Pause";
    private static readonly Geometry PlayGeometry = Geometry.Parse("M8 5v14l11-7z");
    private static readonly Geometry StopGeometry = Geometry.Parse("M6 6h12v12H6z");
    private static readonly Geometry PauseGeometry = Geometry.Parse("M6 19h4V5H6v14zm8-14v14h4V5h-4z");

    public Geometry PrimaryIconGeometry => IsRunning ? StopGeometry : PlayGeometry;
    public Geometry PauseIconGeometry => IsPaused ? PlayGeometry : PauseGeometry;
    public static Geometry ResetIconGeometry { get; } = Geometry.Parse("M17.65 6.35A7.95 7.95 0 0 0 12 4a8 8 0 1 0 7.73 10h-2.08A6 6 0 1 1 12 6c1.66 0 3.14.69 4.22 1.78L13 11h7V4l-2.35 2.35z");

    public bool HasStatePill => IsRunning;
    public bool IsStopped => !IsRunning;
    public bool IsFlowing => IsRunning && !IsPaused;

    protected CancellationToken RunToken => (_runCts ??= new()).Token;

    /// <summary>Wall-clock time spent running (pauses and navigation away excluded).</summary>
    protected double ElapsedSeconds => _clock.Elapsed.TotalSeconds;

    /// <summary>Called when the screen becomes visible.</summary>
    public void Activate()
    {
        // Leaving the screen canceled the library run and it cannot be resumed, so begin a fresh one.
        if (IsFlowing) Start();

        OnActivated();
    }

    /// <summary>Called before navigating away; stops timers and cancels background work.</summary>
    internal void Deactivate()
    {
        _clock.Stop();
        _timer.Stop();
        CancelRun();
        OnDeactivated();
    }

    private void CancelRun()
    {
        try
        {
            _runCts?.Cancel();
        }
        catch
        {
            // ignored
        }

        _runCts?.Dispose();
        _runCts = null;
    }

    [RelayCommand]
    private void PrimaryAction()
    {
        if (IsRunning) Stop();
        else Start();
    }

    [RelayCommand]
    private void PauseAction()
    {
        if (!IsRunning) return;

        if (IsPaused && _runCts is null)
        {
            // The run was canceled by leaving the screen while paused.
            Start();
            return;
        }

        IsPaused = !IsPaused;
        if (IsPaused)
        {
            _clock.Stop();
            _timer.Stop();
        }
        else
        {
            _clock.Start();
            _timer.Start();
        }

        OnPropertyChanged(nameof(HasStatePill));
    }

    [RelayCommand]
    private void Reset()
    {
        _clock.Reset();
        _timer.Stop();
        CancelRun();
        IsPaused = false;
        IsRunning = false;
        Monitor = null;
        OnReset();
    }

    internal void Stop()
    {
        _clock.Stop();
        _timer.Stop();
        CancelRun();
        IsRunning = false;
        IsPaused = false;
        OnStopped();
    }

    private void Start()
    {
        CancelRun();
        _clock.Restart();
        IsRunning = true;
        IsPaused = false;
        OnStarted();
        _timer.Start();
        StartLibraryExercise();
    }

    /// <summary>
    ///     Stops a run that reached its natural end without clearing the stats. A run that ended while the current
    ///     tick was reading the monitor finishes on the next tick, so the final totals are never stale.
    /// </summary>
    protected void FinishRun()
    {
        if (!_runEndedBeforeTick) return;

        _clock.Stop();
        _timer.Stop();
        CancelRun();
        IsPaused = false;
        IsRunning = false;
        OnStopped();
    }

    private void StartLibraryExercise()
    {
        var token = RunToken;
        var run = Task.Run(() => RunLibraryDemoAsync(token), CancellationToken.None);
        // A restarted run can begin while the canceled one is still cleaning up; track both, never an ever-growing chain.
        _runTask = _runTask is { IsCompleted: false } previous ? Task.WhenAll(previous, run) : run;
    }

    /// <summary>Runs the real library call bound to the current monitor and records completion/failure.</summary>
    protected async Task RunMonitoredAsync(
        Func<CancellationToken, DemoRunMonitor, Task> run,
        CancellationToken cancellationToken
    )
    {
        // Read the monitor before the token: Start() cancels the old token before it assigns the new monitor, so a
        // canceled run can never go on to complete the next run's monitor.
        var monitor = Monitor;
        if (monitor is null || cancellationToken.IsCancellationRequested) return;

        try
        {
            await run(cancellationToken, monitor).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException || cancellationToken.IsCancellationRequested)
        {
            // Stop / navigation canceled the demo run; collecting error modes wrap the cancellation in an AggregateException.
        }
        catch (Exception ex)
        {
            monitor.MarkFailed(ex);
        }
        finally
        {
            monitor.MarkCompleted();
        }
    }

    /// <summary>Override to pass the current configuration snapshot into the real library call.</summary>
    protected virtual Task RunLibraryDemoAsync(CancellationToken cancellationToken) =>
        DemoExecutor.RunAsync(PackageKey, cancellationToken);

    private void OnTimerTick()
    {
        if (!IsRunning || IsPaused)
            return;

        _runEndedBeforeTick = Monitor is not { IsCompleted: false };
        OnTick();
    }

    protected virtual void OnActivated() { }
    protected virtual void OnDeactivated() { }
    protected virtual void OnStarted() { }
    protected virtual void OnStopped() { }
    protected virtual void OnReset() { }
    protected virtual void OnTick() { }
}
