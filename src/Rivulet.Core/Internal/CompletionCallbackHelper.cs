using System.Runtime.CompilerServices;

namespace Rivulet.Core.Internal;

/// <summary>
///     Runs callbacks that report work already done, and remembers their exceptions so that the work is not retried.
/// </summary>
internal static class CompletionCallbackHelper
{
    private static readonly ConditionalWeakTable<Exception, object> Failures = [];

    internal static async ValueTask InvokeAsync(Func<ValueTask> callback)
    {
        try
        {
            await callback().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Failures.TryAdd(ex, Failures);
            throw;
        }
    }

    /// <summary>
    ///     Checks if the exception came from a completion callback, so retrying would repeat finished work.
    /// </summary>
    internal static bool IsCallbackFailure(Exception exception) => Failures.TryGetValue(exception, out _);
}
