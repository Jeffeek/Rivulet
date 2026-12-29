using Microsoft.Extensions.Logging;

namespace Rivulet.Hosting.Internal;

/// <summary>
///     Helper methods for background service execution with standardized error handling.
/// </summary>
internal static class BackgroundServiceExecutionHelper
{
    /// <summary>
    ///     Executes background service work with standardized error handling and logging.
    /// </summary>
    /// <param name="work">The async work to execute.</param>
    /// <param name="serviceName">Name of the service for logging context.</param>
    /// <param name="logger">Logger instance for error and cancellation logging.</param>
    /// <param name="cancellationToken">Cancellation token for graceful shutdown.</param>
    /// <returns>A task representing the async execution.</returns>
    /// <remarks>
    ///     This method provides consistent error handling across background services:
    ///     - OperationCanceledException raised while <paramref name="cancellationToken" /> is cancelled is caught and
    ///     logged as informational (expected shutdown)
    ///     - AggregateException with nothing but cancellations, as ErrorMode.CollectAndContinue throws when stopped while
    ///     items run, is handled the same way
    ///     - All other exceptions, including other cancellations such as item timeouts, are logged as errors and
    ///     re-thrown for host handling
    /// </remarks>
    internal static async Task ExecuteWithErrorHandlingAsync(
        Func<CancellationToken, Task> work,
        string serviceName,
        ILogger logger,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await work(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation("{ServiceName} is stopping", serviceName);
        }
        catch (AggregateException ex) when (cancellationToken.IsCancellationRequested &&
                                            ex.Flatten().InnerExceptions.All(static e => e is OperationCanceledException))
        {
            // Logged with the exception: an item timeout from before the shutdown looks the same as a cancellation.
            logger.LogInformation(ex, "{ServiceName} is stopping", serviceName);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled exception in {ServiceName}", serviceName);
            throw;
        }
    }
}
