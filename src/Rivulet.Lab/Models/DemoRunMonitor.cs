using System.Diagnostics;
using Rivulet.Core.Resilience;
using Rivulet.Pipeline.Results;

namespace Rivulet.Lab.Models;

public sealed record DemoEventSnapshot(DateTime Timestamp, string Hook, int? ItemIndex, int Attempt, string Detail);

public sealed record DemoErrorSnapshot(
    int ItemIndex,
    int Attempt,
    string ExceptionType,
    string Message,
    bool IsTransient,
    bool IsFallback,
    DateTime Timestamp
);

public sealed record DemoCompletionSnapshot(int Index, double DurationMs, bool Failed, int Attempts);

public sealed record DemoActiveItemSnapshot(int Index, int Attempts, bool Retrying, double ElapsedMs);

public sealed record DemoStageSnapshot(
    string Name,
    int Started,
    int Completed,
    int Failed,
    int Retries,
    int Active,
    double ElapsedMs,
    double Throughput,
    double Utilization,
    double AvgLatencyMs,
    double P95Ms,
    long ItemsIn,
    long ItemsOut,
    int Concurrency,
    int QueueDepth
);

public sealed record DemoStageErrorSnapshot(
    string Stage,
    int Index,
    int Attempt,
    string ExceptionType,
    string Message,
    DateTime Timestamp
);

public sealed record DemoFileSnapshot(
    string Path,
    bool Active,
    bool Completed,
    bool Failed,
    long Bytes,
    long? Records,
    double ElapsedMs,
    DateTime StartedAt
);

public sealed record DemoHttpAttemptSnapshot(
    string Path,
    int Attempt,
    int StatusCode,
    string? RetryAfter,
    double ElapsedMs,
    DateTime Timestamp
);

public sealed record DemoDownloadSnapshot(
    string Path,
    long Bytes,
    long? TotalBytes,
    bool Resumed,
    long ResumeOffset,
    bool Completed
);

public sealed record DemoPollyAttemptSnapshot(
    int Item,
    int Attempt,
    double StartOffsetMs,
    double DurationMs,
    string Outcome,
    string Detail
);

public sealed record DemoOtelEventSnapshot(
    string Name,
    double OffsetMs,
    IReadOnlyList<KeyValuePair<string, string>> Tags
);

public sealed record DemoOtelSpanSnapshot(
    string Name,
    bool IsRoot,
    int? ItemIndex,
    double StartOffsetMs,
    double DurationMs,
    bool IsError,
    bool IsWarn,
    bool Completed,
    IReadOnlyList<KeyValuePair<string, string>> Tags,
    IReadOnlyList<DemoOtelEventSnapshot> Events
);

public sealed record DemoTestingEvent(TimeSpan VirtualTime, string Component, string Item, string Detail);

public sealed record DemoCsvPreviewRecord(string OrderId, string Customer, string Total, string Segment);

/// <summary>
///     Thread-safe live state for a single demo run. Populated by <c>DemoExecutor</c> from real
///     Rivulet hooks/callbacks and read by the view models on each UI tick.
/// </summary>
public sealed partial class DemoRunMonitor
{
    private readonly Lock _gate = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Dictionary<int, ItemState> _items = new();
    private readonly List<DemoEventSnapshot> _events = [];
    private readonly List<DemoErrorSnapshot> _errors = [];
    private readonly List<DemoCompletionSnapshot> _completions = [];
    private readonly List<double> _latenciesMs = [];
    private readonly Dictionary<string, StageState> _stages = new(StringComparer.Ordinal);
    private readonly List<DemoStageErrorSnapshot> _stageErrors = [];
    private readonly Dictionary<string, FileState> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _fileOrder = [];
    private readonly List<DemoHttpAttemptSnapshot> _httpAttempts = [];
    private readonly Dictionary<string, int> _httpAttemptCounters = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DownloadState> _downloads = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<DemoPollyAttemptSnapshot> _pollyAttempts = [];
    private readonly Dictionary<int, int> _pollyAttemptCounters = new();
    private readonly List<DemoOtelSpanSnapshot> _otelSpans = [];
    private readonly List<DemoTestingEvent> _testingEvents = [];
    private readonly List<DemoCsvPreviewRecord> _csvPreview = [];

    private int _started;
    private int _completed;
    private int _active;
    private int _maxActive;
    private int _errorsCount;
    private int _retries;
    private int _throttles;
    private int _drains;
    private int _fallbacks;
    private long _rowsMaterialized;
    private PipelineResult? _pipelineResult;
    private DateTime? _otelTraceStartUtc;
    private int _pollyActiveAttempts;
    private bool _isCompleted;
    private bool _isFailed;
    private Exception? _failure;

    private int _hostingProduced;
    private int _hostingProcessed;
    private int _hostingActive;
    private int _hostingErrors;
    private string? _hostingHealthStatus;
    private string? _hostingHealthDescription;
    private double? _hostingProbeElapsedSeconds;

    private int _testingItems;
    private int _testingFaults;
    private int _testingRecovered;
    private int _testingCurrentConcurrency;
    private int _testingMaxConcurrency;
    private int _testingChannelWritten;
    private int _testingChannelRead;
    private int _testingMaxBuffered;
    private int _testingPlannedWrites;
    private TimeSpan _testingVirtualTime;

    private string _circuitState = "Closed";
    private int? _adaptiveConcurrency;
    private TokenBucket? _tokenBucket;
    private int _inputQueueDepth;

    // Totals reported by library snapshots. Kept apart from the hook counters, because a snapshot can already include
    // an item whose hook has not run yet.
    private int _reportedStarted;
    private int _reportedCompleted;
    private int _reportedErrors;
    private int _reportedRetries;
    private int _reportedThrottles;
    private int _reportedDrains;

    internal TimeSpan Elapsed
    {
        get
        {
            lock (_gate) return _clock.Elapsed;
        }
    }

    internal bool IsCompleted
    {
        get
        {
            lock (_gate) return _isCompleted;
        }
    }

    internal bool IsFailed
    {
        get
        {
            lock (_gate) return _isFailed;
        }
    }

    internal Exception? Failure
    {
        get
        {
            lock (_gate) return _failure;
        }
    }

    internal int Started => Snapshot(() => Math.Max(_started, _reportedStarted));
    internal int Completed => Snapshot(() => Math.Max(_completed, _reportedCompleted));
    internal int Active => Snapshot(() => _active);
    internal int MaxActive => Snapshot(() => _maxActive);
    internal int ErrorCount => Snapshot(() => Math.Max(_errorsCount, _reportedErrors));
    internal int Retries => Snapshot(() => Math.Max(_retries, _reportedRetries));
    internal int Throttles => Snapshot(() => Math.Max(_throttles, _reportedThrottles));
    internal int DrainEvents => Snapshot(() => Math.Max(_drains, _reportedDrains));
    internal int Fallbacks => Snapshot(() => _fallbacks);
    internal double Throughput => ComputeThroughput();
    internal double AverageLatencyMs => ComputeAverageLatency();
    internal double P95LatencyMs => ComputeP95();

    internal long RowsMaterialized
    {
        get
        {
            lock (_gate) return _rowsMaterialized;
        }
    }

    internal int PollyActiveAttempts => Snapshot(() => _pollyActiveAttempts);
    internal string CircuitState => Snapshot(() => _circuitState);
    internal int? AdaptiveConcurrency => Snapshot(() => _adaptiveConcurrency);
    internal int InputQueueDepth => Snapshot(() => _inputQueueDepth);

    internal double? TokenBucketTokens
    {
        get
        {
            TokenBucket? bucket;
            lock (_gate) bucket = _tokenBucket;
            return bucket?.GetAvailableTokens();
        }
    }

    internal void AttachTokenBucket(TokenBucket bucket)
    {
        lock (_gate) _tokenBucket = bucket;
    }

    internal IReadOnlyList<DemoEventSnapshot> Events
    {
        get
        {
            lock (_gate) return _events.ToList();
        }
    }

    internal IReadOnlyList<DemoErrorSnapshot> Errors
    {
        get
        {
            lock (_gate) return _errors.ToList();
        }
    }

    internal IReadOnlyList<DemoCompletionSnapshot> Completions
    {
        get
        {
            lock (_gate) return _completions.ToList();
        }
    }

    internal IReadOnlyList<DemoActiveItemSnapshot> ActiveItems
    {
        get
        {
            lock (_gate) return BuildActiveItemsLocked(Stopwatch.GetTimestamp());
        }
    }

    internal PipelineResult? PipelineResult
    {
        get
        {
            lock (_gate) return _pipelineResult;
        }
    }

    internal IReadOnlyList<DemoStageSnapshot> Stages
    {
        get
        {
            lock (_gate) return BuildStageSnapshotsLocked();
        }
    }

    internal IReadOnlyList<DemoStageErrorSnapshot> StageErrors
    {
        get
        {
            lock (_gate) return _stageErrors.ToList();
        }
    }

    internal IReadOnlyList<DemoFileSnapshot> Files
    {
        get
        {
            lock (_gate) return BuildFileSnapshotsLocked(Stopwatch.GetTimestamp());
        }
    }

    internal IReadOnlyList<DemoHttpAttemptSnapshot> HttpAttempts
    {
        get
        {
            lock (_gate) return _httpAttempts.ToList();
        }
    }

    internal IReadOnlyList<DemoDownloadSnapshot> Downloads
    {
        get
        {
            lock (_gate) return BuildDownloadSnapshotsLocked();
        }
    }

    internal IReadOnlyList<DemoPollyAttemptSnapshot> PollyAttempts
    {
        get
        {
            lock (_gate) return _pollyAttempts.ToList();
        }
    }

    internal IReadOnlyList<DemoOtelSpanSnapshot> OtelSpans
    {
        get
        {
            lock (_gate) return _otelSpans.ToList();
        }
    }

    internal IReadOnlyList<DemoTestingEvent> TestingEvents
    {
        get
        {
            lock (_gate) return _testingEvents.ToList();
        }
    }

    internal IReadOnlyList<DemoCsvPreviewRecord> CsvPreview
    {
        get
        {
            lock (_gate) return _csvPreview.ToList();
        }
    }

    internal int TestingItems => Snapshot(() => _testingItems);
    internal int TestingFaults => Snapshot(() => _testingFaults);
    internal int TestingRecovered => Snapshot(() => _testingRecovered);
    internal int TestingCurrentConcurrency => Snapshot(() => _testingCurrentConcurrency);
    internal int TestingMaxConcurrency => Snapshot(() => _testingMaxConcurrency);
    internal int TestingChannelWritten => Snapshot(() => _testingChannelWritten);
    internal int TestingChannelRead => Snapshot(() => _testingChannelRead);
    internal int TestingMaxBuffered => Snapshot(() => _testingMaxBuffered);
    internal int TestingPlannedWrites => Snapshot(() => _testingPlannedWrites);

    internal TimeSpan TestingVirtualTime
    {
        get
        {
            lock (_gate) return _testingVirtualTime;
        }
    }

    internal int HostingProduced => Snapshot(() => _hostingProduced);
    internal int HostingProcessed => Snapshot(() => _hostingProcessed);
    internal int HostingActive => Snapshot(() => _hostingActive);
    internal int HostingErrors => Snapshot(() => _hostingErrors);
    internal string? HostingHealthStatus => Snapshot(() => _hostingHealthStatus);
    internal string? HostingHealthDescription => Snapshot(() => _hostingHealthDescription);
    internal double? HostingProbeElapsedSeconds => Snapshot(() => _hostingProbeElapsedSeconds);

    internal void MarkCompleted()
    {
        lock (_gate) _isCompleted = true;
    }

    internal void MarkFailed(Exception exception)
    {
        lock (_gate)
        {
            _failure ??= exception;
            _isFailed = true;
        }
    }

    internal void SetRowsMaterialized(long rows)
    {
        lock (_gate) _rowsMaterialized = rows;
    }

    internal void AddRowsMaterialized(long rows)
    {
        lock (_gate) _rowsMaterialized += rows;
    }
}
