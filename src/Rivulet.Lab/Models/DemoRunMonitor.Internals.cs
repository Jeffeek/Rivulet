using System.Diagnostics;

namespace Rivulet.Lab.Models;

public sealed partial class DemoRunMonitor
{
    private T Snapshot<T>(Func<T> read)
    {
        lock (_gate) return read();
    }

    private double ComputeThroughput()
    {
        lock (_gate)
        {
            var seconds = _clock.Elapsed.TotalSeconds;
            return seconds > 0.01 ? _completed / seconds : 0;
        }
    }

    private double ComputeAverageLatency()
    {
        lock (_gate) return _latenciesMs.Count > 0 ? _latenciesMs.Average() : 0;
    }

    private double ComputeP95()
    {
        lock (_gate)
        {
            if (_latenciesMs.Count == 0)
                return 0;

            var sorted = _latenciesMs.OrderBy(static v => v).ToArray();
            var index = (int)Math.Ceiling(sorted.Length * 0.95) - 1;
            return sorted[Math.Clamp(index, 0, sorted.Length - 1)];
        }
    }

    private void AddEventLocked(string hook, int? index, int attempt, string detail)
    {
        _events.Add(new DemoEventSnapshot(DateTime.Now, hook, index, attempt, detail));
        if (_events.Count > 250) _events.RemoveRange(0, _events.Count - 250);
    }

    private List<DemoActiveItemSnapshot> BuildActiveItemsLocked(long now) =>
    [
        .. _items.OrderBy(static kv => kv.Value.StartTicks)
            .Where(static kv => !kv.Value.Finished && kv.Value.StartTicks != 0)
            .Select(kv => new DemoActiveItemSnapshot(
                kv.Key,
                kv.Value.Attempts,
                kv.Value.Retrying,
                Stopwatch.GetElapsedTime(kv.Value.StartTicks, now).TotalMilliseconds))
    ];

    private StageState GetStageLocked(string name)
    {
        if (_stages.TryGetValue(name, out var stage))
            return stage;

        stage = new StageState();
        _stages[name] = stage;

        return stage;
    }

    private List<DemoStageSnapshot> BuildStageSnapshotsLocked()
    {
        var now = Stopwatch.GetTimestamp();
        var result = new List<DemoStageSnapshot>(_stages.Count);
        foreach (var (name, stage) in _stages)
        {
            var elapsedMs = stage.FinalElapsedMs
                            ?? (stage.FirstStartTicks > 0
                                ? Stopwatch.GetElapsedTime(stage.FirstStartTicks, stage.LastActivityTicks > 0 ? stage.LastActivityTicks : now).TotalMilliseconds
                                : 0);
            var elapsedSeconds = elapsedMs / 1000.0;
            var itemsIn = stage.FinalItemsIn ?? stage.Started;
            var itemsOut = stage.FinalItemsOut ?? stage.Completed;
            var failed = Math.Max(stage.Failed, (int)(stage.FinalFailed ?? 0));
            var retries = Math.Max(stage.Retries, (int)(stage.FinalRetries ?? 0));
            var throughput = elapsedSeconds > 0.001 ? itemsOut / elapsedSeconds : 0;
            var utilization = elapsedMs > 0.001
                ? Math.Clamp(stage.DurationSumMs / (elapsedMs * Math.Max(1, stage.Concurrency)) * 100.0, 0, 100)
                : 0;
            var avg = stage.LatenciesMs.Count > 0 ? stage.LatenciesMs.Average() : 0;
            var p95 = 0.0;
            if (stage.LatenciesMs.Count > 0)
            {
                var sorted = stage.LatenciesMs.OrderBy(static v => v).ToArray();
                var index = (int)Math.Ceiling(sorted.Length * 0.95) - 1;
                p95 = sorted[Math.Clamp(index, 0, sorted.Length - 1)];
            }

            result.Add(new DemoStageSnapshot(
                name,
                stage.Started,
                stage.Completed,
                failed,
                retries,
                stage.Active,
                elapsedMs,
                throughput,
                utilization,
                avg,
                p95,
                itemsIn,
                itemsOut,
                stage.Concurrency,
                stage.QueueDepth));
        }

        return result;
    }

    private List<DemoFileSnapshot> BuildFileSnapshotsLocked(long now)
    {
        var result = new List<DemoFileSnapshot>(_fileOrder.Count);
        result.AddRange(from path in _fileOrder
                        let f = _files[path]
                        let elapsed = f is { StartTicks: not 0, EndTicks: not 0 }
                            ? Stopwatch.GetElapsedTime(f.StartTicks, f.EndTicks).TotalMilliseconds
                            : f.StartTicks != 0
                                ? Stopwatch.GetElapsedTime(f.StartTicks, now).TotalMilliseconds
                                : 0
                        select new DemoFileSnapshot(path,
                            f.StartTicks != 0 && f.EndTicks == 0,
                            f.EndTicks != 0,
                            f.Failed,
                            f.Bytes,
                            f.Records,
                            elapsed,
                            f.StartedAt));

        return result;
    }

    private DownloadState GetDownloadLocked(string path)
    {
        if (_downloads.TryGetValue(path, out var state))
            return state;

        state = new DownloadState();
        _downloads[path] = state;

        return state;
    }

    private List<DemoDownloadSnapshot> BuildDownloadSnapshotsLocked() =>
    [
        .. _downloads.Select(static kv => new DemoDownloadSnapshot(
            kv.Key,
            kv.Value.Bytes,
            kv.Value.TotalBytes,
            kv.Value.Resumed,
            kv.Value.ResumeOffset,
            kv.Value.Completed))
    ];

    private sealed class ItemState(long startTicks)
    {
        public long StartTicks { get; set; } = startTicks;
        public int Attempts { get; set; } = 1;
        public bool Retrying { get; set; }
        public bool Finished { get; set; }
    }

    private sealed class StageState
    {
        public int Started;
        public int Completed;
        public int Failed;
        public int Retries;
        public int Active;
        public int Concurrency = 1;
        public int QueueDepth;
        public long FirstStartTicks;
        public long LastActivityTicks;
        public double DurationSumMs;
        public readonly List<double> LatenciesMs = [];
        public readonly Dictionary<int, ItemState> Items = new();
        public long? FinalItemsIn;
        public long? FinalItemsOut;
        public long? FinalFailed;
        public long? FinalRetries;
        public double? FinalElapsedMs;
    }

    private sealed class FileState
    {
        public long StartTicks { get; set; }
        public long EndTicks { get; set; }
        public long Bytes { get; set; }
        public long? Records { get; set; }
        public bool Failed { get; set; }
        public DateTime StartedAt { get; set; }
    }

    private sealed class DownloadState
    {
        public long Bytes;
        public long? TotalBytes;
        public bool Resumed;
        public long ResumeOffset;
        public bool Completed;
    }
}
