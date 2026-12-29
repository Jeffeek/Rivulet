namespace Rivulet.Testing;

/// <summary>
///     Provides virtual time for testing, allowing fast-forward of time without actual delays.
/// </summary>
public sealed class VirtualTimeProvider : IDisposable
{
    // Internal so that a test can hold it to make CreateDelay race with Dispose.
    // ReSharper disable once InconsistentNaming
    internal readonly Lock _lock = new();
    private readonly PriorityQueue<TaskCompletionSource, TimeSpan> _scheduledTasks = new();
    private TimeSpan _currentTime = TimeSpan.Zero;
    private bool _disposed;

    /// <summary>
    ///     Gets the current virtual time.
    /// </summary>
    public TimeSpan CurrentTime
    {
        get
        {
            lock (_lock) return _currentTime;
        }
    }

    /// <summary>
    ///     Disposes the virtual time provider. Any tasks awaiting delays are canceled.
    /// </summary>
    public void Dispose()
    {
        List<TaskCompletionSource> tasksToCancel;

        lock (_lock)
        {
            if (_disposed) return;

            _disposed = true;
            tasksToCancel = DrainScheduledTasks();
        }

        Cancel(tasksToCancel);
    }

    /// <summary>
    ///     Advances virtual time by the specified duration and executes all scheduled tasks.
    /// </summary>
    /// <param name="duration">The amount of time to advance. Must be non-negative.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when duration is negative.</exception>
    public void AdvanceTime(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(duration), duration, "Duration cannot be negative.");

        ObjectDisposedException.ThrowIf(_disposed, nameof(VirtualTimeProvider));

        var tasksToExecute = new List<TaskCompletionSource>();

        lock (_lock)
        {
            var targetTime = _currentTime + duration;

            while (_scheduledTasks.TryPeek(out var tcs, out var executionTime))
            {
                if (executionTime > targetTime) break;

                _scheduledTasks.Dequeue();
                _currentTime = executionTime;
                tasksToExecute.Add(tcs);
            }

            _currentTime = targetTime;
        }

        // Complete tasks outside the lock to avoid blocking continuations
        foreach (var tcs in tasksToExecute) tcs.SetResult();
    }

    /// <summary>
    ///     Schedules a virtual delay that completes when time is advanced.
    /// </summary>
    /// <returns>A task that completes when the virtual time reaches the scheduled time.</returns>
    public Task CreateDelay(TimeSpan delay)
    {
        ObjectDisposedException.ThrowIf(_disposed, nameof(VirtualTimeProvider));

        // Zero or negative delays complete immediately
        if (delay <= TimeSpan.Zero) return Task.CompletedTask;

        var tcs = new TaskCompletionSource();

        lock (_lock)
        {
            // Re-check: a concurrent Dispose has already drained the queue, so this delay would never end.
            ObjectDisposedException.ThrowIf(_disposed, nameof(VirtualTimeProvider));
            _scheduledTasks.Enqueue(tcs, _currentTime + delay);
        }

        return tcs.Task;
    }

    /// <summary>
    ///     Resets virtual time to zero and cancels all scheduled tasks.
    ///     Any tasks awaiting delays will be canceled.
    /// </summary>
    // ReSharper disable once MemberCanBeInternal
    public void Reset()
    {
        List<TaskCompletionSource> tasksToCancel;

        lock (_lock)
        {
            tasksToCancel = DrainScheduledTasks();
            _currentTime = TimeSpan.Zero;
        }

        Cancel(tasksToCancel);
    }

    // Call under _lock.
    private List<TaskCompletionSource> DrainScheduledTasks()
    {
        var tasks = new List<TaskCompletionSource>();
        while (_scheduledTasks.TryDequeue(out var tcs, out _)) tasks.Add(tcs);

        return tasks;
    }

    // Call outside _lock, so continuations do not run under it.
    private static void Cancel(List<TaskCompletionSource> tasks)
    {
        foreach (var tcs in tasks) tcs.TrySetCanceled();
    }
}
