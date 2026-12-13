namespace Rivulet.Base.Tests;

public static class DeadlineExtensions
{
    // ReSharper disable once UnusedMember.Global
    public static void ApplyDeadline(DateTime deadlineUtc, Action action, Func<bool> additionalConditional)
    {
        while (DateTime.UtcNow < deadlineUtc && additionalConditional()) action();
    }

    public static async Task ApplyDeadlineAsync(DateTime deadlineUtc, Func<Task> task, Func<bool> additionalConditional)
    {
        while (DateTime.UtcNow < deadlineUtc && additionalConditional()) await task();
    }

    /// <summary>
    ///     Token source linked to <paramref name="cancellationToken" /> that also cancels after <paramref name="timeout" />,
    ///     so a hang surfaces as a failure instead of blocking the run.
    /// </summary>
    public static CancellationTokenSource Deadline(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        return cts;
    }
}
