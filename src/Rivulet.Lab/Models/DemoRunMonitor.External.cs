using System.Diagnostics;
using Rivulet.IO.Base;

namespace Rivulet.Lab.Models;

public sealed partial class DemoRunMonitor
{
    internal void FileStarted(string path)
    {
        lock (_gate)
        {
            if (!_files.TryGetValue(path, out var file))
            {
                file = new FileState();
                _files[path] = file;
                _fileOrder.Add(path);
            }

            file.StartTicks = Stopwatch.GetTimestamp();
            file.EndTicks = 0;
            file.Bytes = 0;
            file.Records = null;
            file.Failed = false;
            file.StartedAt = DateTime.Now;
        }
    }

    internal void FileCompleted(string path, FileOperationResult result)
    {
        lock (_gate)
        {
            if (!_files.TryGetValue(path, out var file))
            {
                file = new FileState();
                _files[path] = file;
                _fileOrder.Add(path);
            }

            file.EndTicks = Stopwatch.GetTimestamp();
            file.Bytes = result.BytesProcessed;
            file.Records = result.RecordCount;
        }
    }

    internal void FileFailed(string path)
    {
        lock (_gate)
        {
            if (!_files.TryGetValue(path, out var file))
            {
                file = new FileState();
                _files[path] = file;
                _fileOrder.Add(path);
            }

            file.EndTicks = Stopwatch.GetTimestamp();
            file.Failed = true;
        }
    }

    internal void HttpAttempt(string path, int statusCode, string? retryAfter, double elapsedMs)
    {
        lock (_gate)
        {
            var attempt = _httpAttemptCounters.GetValueOrDefault(path) + 1;
            _httpAttemptCounters[path] = attempt;
            _httpAttempts.Add(new DemoHttpAttemptSnapshot(
                path,
                attempt,
                statusCode,
                retryAfter,
                elapsedMs,
                DateTime.Now));
        }
    }

    internal void DownloadProgress(Uri uri, long bytes, long? totalBytes)
    {
        var path = uri.AbsolutePath;
        lock (_gate)
        {
            var state = GetDownloadLocked(path);
            state.Bytes = Math.Max(state.Bytes, bytes);
            if (totalBytes.HasValue) state.TotalBytes = totalBytes;
        }
    }

    internal void DownloadResumed(Uri uri, long offset)
    {
        var path = uri.AbsolutePath;
        lock (_gate)
        {
            var state = GetDownloadLocked(path);
            state.Resumed = true;
            state.ResumeOffset = offset;
        }
    }

    internal void DownloadCompleted(Uri uri, long bytes)
    {
        var path = uri.AbsolutePath;
        lock (_gate)
        {
            var state = GetDownloadLocked(path);
            state.Bytes = Math.Max(state.Bytes, bytes);
            state.TotalBytes ??= bytes;
            state.Completed = true;
        }
    }

    internal int PollyAttemptStarted(int item)
    {
        lock (_gate)
        {
            var attempt = _pollyAttemptCounters.GetValueOrDefault(item) + 1;
            _pollyAttemptCounters[item] = attempt;
            _pollyActiveAttempts++;
            return attempt;
        }
    }

    internal void PollyAttemptCompleted(int item, int attempt, double startOffsetMs, string outcome, string detail)
    {
        lock (_gate)
        {
            _pollyActiveAttempts = Math.Max(0, _pollyActiveAttempts - 1);
            var duration = Math.Max(0, _clock.Elapsed.TotalMilliseconds - startOffsetMs);
            _pollyAttempts.Add(new DemoPollyAttemptSnapshot(
                item,
                attempt,
                startOffsetMs,
                duration,
                outcome,
                detail));
        }
    }

    internal void OtelActivityStarted(Activity activity)
    {
        lock (_gate)
        {
            var start = activity.StartTimeUtc;
            if (_otelTraceStartUtc is null || start < _otelTraceStartUtc.Value)
                _otelTraceStartUtc = start;
        }
    }

    internal void OtelActivityStopped(Activity activity)
    {
        lock (_gate)
        {
            var traceStart = _otelTraceStartUtc ?? activity.StartTimeUtc;
            var startOffset = Math.Max(0, (activity.StartTimeUtc - traceStart).TotalMilliseconds);
            var duration = activity.Duration.TotalMilliseconds;
            var tags = activity.TagObjects
                .Select(static tag => new KeyValuePair<string, string>(tag.Key, FormatTagValue(tag.Value)))
                .ToList();
            var events = activity.Events
                .Select(e => new DemoOtelEventSnapshot(
                    e.Name,
                    Math.Max(0, (e.Timestamp - traceStart).TotalMilliseconds),
                    e.Tags?.Select(static tag => new KeyValuePair<string, string>(tag.Key, FormatTagValue(tag.Value))).ToList() ?? []))
                .ToList();

            int? itemIndex = null;
            var itemTag = activity.TagObjects.FirstOrDefault(static tag => tag.Key == "rivulet.item_index");
            if (itemTag.Key is not null && int.TryParse(FormatTagValue(itemTag.Value), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var index))
                itemIndex = index;

            var isRoot = itemIndex is null && activity.Parent is null;
            var hasRetry = events.Any(static e => string.Equals(e.Name, "retry", StringComparison.OrdinalIgnoreCase));
            var isError = activity.Status == ActivityStatusCode.Error;
            var isNonTransient = activity.TagObjects.Any(static tag => tag is ("rivulet.error.transient", false));
            _otelSpans.Add(new DemoOtelSpanSnapshot(
                activity.DisplayName,
                isRoot,
                itemIndex,
                startOffset,
                duration,
                isError && itemIndex is not null,
                hasRetry || (isError && !isNonTransient),
                true,
                tags,
                events));
        }
    }

    private static string FormatTagValue(object? value) =>
        value switch
        {
            null => string.Empty,
            IFormattable formattable => formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty
        };
}
