using System.Diagnostics;
using System.Net;
using Rivulet.Core;

namespace Rivulet.Http.Internal;

/// <summary>
///     Internal helper to reduce code duplication in HTTP operations.
/// </summary>
internal static class HttpHelper
{
    private const string RetryAfterKey = "Rivulet.RetryAfter";

    /// <summary>
    ///     Stores the Retry-After delay of a 429 or 503 response on the exception, so the retry policy can use it.
    /// </summary>
    public static void AttachRetryAfter(HttpRequestException exception, HttpResponseMessage response, HttpOptions options)
    {
        if (!options.RespectRetryAfterHeader ||
            response.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable))
            return;

        var header = response.Headers.RetryAfter;
        var delay = header?.Delta ?? (header?.Date - DateTimeOffset.UtcNow);
        if (delay is { } value)
            exception.Data[RetryAfterKey] = value > TimeSpan.Zero ? value : TimeSpan.Zero;
    }

    /// <summary>
    ///     Gets the delay stored by <see cref="AttachRetryAfter" />, or null if there is none.
    /// </summary>
    public static TimeSpan? GetRetryAfter(Exception exception) => exception.Data[RetryAfterKey] as TimeSpan?;

    /// <summary>
    ///     Initializes HTTP options and gets merged parallel options.
    /// </summary>
    public static (HttpOptions options, ParallelOptionsRivulet parallelOptions) InitializeOptions(HttpOptions? options)
    {
        options ??= new();
        var parallelOptions = options.GetMergedParallelOptions();
        return (options, parallelOptions);
    }

    /// <summary>
    ///     Creates HttpClient from factory, using named client if specified.
    /// </summary>
    public static HttpClient CreateClient(IHttpClientFactory httpClientFactory, string? clientName) =>
        string.IsNullOrEmpty(clientName)
            ? httpClientFactory.CreateClient()
            : httpClientFactory.CreateClient(clientName);

    /// <summary>
    ///     Initializes progress tracking state for streaming downloads.
    /// </summary>
    public static (long bytesDownloaded, byte[] buffer, long lastProgressReport, long progressIntervalTicks)
        InitializeProgressTracking(StreamingDownloadOptions options, long existingFileSize = 0)
    {
        var bytesDownloaded = existingFileSize;
        var buffer = new byte[options.BufferSize];
        var lastProgressReport = Stopwatch.GetTimestamp();
        var progressIntervalTicks = options.ProgressInterval.Ticks;

        return (bytesDownloaded, buffer, lastProgressReport, progressIntervalTicks);
    }

    /// <summary>
    ///     Checks if progress should be reported and invokes callback if needed.
    ///     Returns updated lastProgressReport value.
    /// </summary>
    public static async ValueTask<long> ReportProgressIfNeededAsync(
        StreamingDownloadOptions options,
        Uri uri,
        long bytesDownloaded,
        long? totalBytes,
        long lastProgressReport,
        long progressIntervalTicks
    )
    {
        if (options.OnProgressAsync is null)
            return lastProgressReport;

        var elapsed = Stopwatch.GetTimestamp() - lastProgressReport;
        if (elapsed < progressIntervalTicks * (Stopwatch.Frequency / TimeSpan.TicksPerSecond))
            return lastProgressReport;

        await options.OnProgressAsync(uri, bytesDownloaded, totalBytes).ConfigureAwait(false);

        return Stopwatch.GetTimestamp();
    }
}
