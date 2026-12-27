using System.Diagnostics;
using System.Globalization;
using Rivulet.Core.Observability;
using Rivulet.Pipeline.Results;

namespace Rivulet.Lab.Models;

public sealed partial class DemoRunMonitor
{
    internal void ItemStarted(int index)
    {
        var now = Stopwatch.GetTimestamp();
        lock (_gate)
        {
            if (!_items.TryGetValue(index, out var state))
            {
                state = new ItemState(now);
                _items[index] = state;
            }
            else
            {
                state.StartTicks = now;
                state.Attempts = 1;
                state.Retrying = false;
                state.Finished = false;
            }

            _started++;
            _active++;
            if (_active > _maxActive)
                _maxActive = _active;
            AddEventLocked("OnStartItemAsync", index, state.Attempts, "Started processing");
        }
    }

    internal void ItemCompleted(int index)
    {
        var now = Stopwatch.GetTimestamp();
        lock (_gate)
        {
            _items.TryGetValue(index, out var state);
            var durationMs = state is { StartTicks: not 0 }
                ? Stopwatch.GetElapsedTime(state.StartTicks, now).TotalMilliseconds
                : 0;
            var attempts = state?.Attempts ?? 1;
            if (state is not null)
            {
                if (!state.Finished)
                {
                    state.Finished = true;
                    _active = Math.Max(0, _active - 1);
                }

                state.Retrying = false;
            }

            _completed++;
            _latenciesMs.Add(durationMs);
            _completions.Add(new DemoCompletionSnapshot(index, durationMs, false, attempts));
            AddEventLocked(
                "OnCompleteItemAsync",
                index,
                attempts,
                string.Create(CultureInfo.InvariantCulture, $"{durationMs:0.0} ms"));
        }
    }

    internal void ItemRetried(int index, int attempt, Exception exception)
    {
        lock (_gate)
        {
            if (_items.TryGetValue(index, out var state))
            {
                state.Attempts = attempt + 1;
                state.Retrying = true;
            }

            _retries++;
            AddEventLocked("OnRetryAsync", index, attempt + 1, $"{exception.GetType().Name}: {exception.Message}");
        }
    }

    public void ItemFailed(int index, Exception exception, bool isTransient)
    {
        var now = Stopwatch.GetTimestamp();
        lock (_gate)
        {
            _items.TryGetValue(index, out var state);
            var durationMs = state is { StartTicks: not 0 }
                ? Stopwatch.GetElapsedTime(state.StartTicks, now).TotalMilliseconds
                : 0;
            var attempts = state?.Attempts ?? 1;
            if (state is not null)
            {
                if (!state.Finished)
                {
                    state.Finished = true;
                    _active = Math.Max(0, _active - 1);
                }

                state.Retrying = false;
            }

            _errorsCount++;
            _completions.Add(new DemoCompletionSnapshot(index, durationMs, true, attempts));
            _errors.Add(new DemoErrorSnapshot(
                index,
                attempts,
                exception.GetType().Name,
                exception.Message,
                isTransient,
                false,
                DateTime.Now));
            AddEventLocked("OnErrorAsync", index, attempts, $"{exception.GetType().Name}: {exception.Message} (transient={isTransient.ToString().ToLowerInvariant()})");
        }
    }

    internal void ItemFallback(int index, Exception exception)
    {
        lock (_gate)
        {
            _items.TryGetValue(index, out var state);
            var attempts = state?.Attempts ?? 1;
            _fallbacks++;
            _errors.Add(new DemoErrorSnapshot(
                index,
                attempts,
                exception.GetType().Name,
                exception.Message,
                false,
                true,
                DateTime.Now));
            AddEventLocked("OnFallback", index, attempts, $"{exception.GetType().Name}: {exception.Message}");
        }
    }

    internal void ItemThrottled(int count)
    {
        lock (_gate)
        {
            _throttles++;
            AddEventLocked("OnThrottleAsync", null, 0, $"Backpressure after {count} queued items");
        }
    }

    internal void ItemDrained(int count)
    {
        lock (_gate)
        {
            _drains++;
            AddEventLocked("OnDrainAsync", null, 0, $"Draining {count} items");
        }
    }

    internal void NoteCircuitState(string state)
    {
        lock (_gate)
        {
            _circuitState = state;
            AddEventLocked("CircuitBreaker", null, 0, $"State → {state}");
        }
    }

    internal void NoteConcurrency(int concurrency)
    {
        lock (_gate)
        {
            _adaptiveConcurrency = concurrency;
            AddEventLocked("AdaptiveConcurrency", null, 0, $"Concurrency → {concurrency}");
        }
    }

    internal void NoteProgress(ProgressSnapshot snapshot)
    {
        lock (_gate)
        {
            _reportedStarted = Math.Max(_reportedStarted, snapshot.ItemsStarted);
            _reportedCompleted = Math.Max(_reportedCompleted, snapshot.ItemsCompleted);
        }
    }

    internal void NoteMetrics(MetricsSnapshot snapshot)
    {
        lock (_gate)
        {
            _reportedRetries = Math.Max(_reportedRetries, (int)Math.Min(int.MaxValue, snapshot.TotalRetries));
            _reportedErrors = Math.Max(_reportedErrors, (int)Math.Min(int.MaxValue, snapshot.TotalFailures));
            _reportedThrottles = Math.Max(_reportedThrottles, (int)Math.Min(int.MaxValue, snapshot.ThrottleEvents));
            _reportedDrains = Math.Max(_reportedDrains, (int)Math.Min(int.MaxValue, snapshot.DrainEvents));
            _inputQueueDepth = Math.Max(0, snapshot.QueueDepth);
        }
    }

    internal void StageQueueDepth(string name, int depth)
    {
        lock (_gate)
        {
            var stage = GetStageLocked(name);
            stage.QueueDepth = Math.Max(0, depth);
        }
    }

    internal void RegisterStage(string name, int concurrency)
    {
        lock (_gate)
        {
            var stage = GetStageLocked(name);
            stage.Concurrency = Math.Max(1, concurrency);
        }
    }

    internal void StageItemStarted(string name, int index)
    {
        var now = Stopwatch.GetTimestamp();
        lock (_gate)
        {
            var stage = GetStageLocked(name);
            stage.Started++;
            stage.Active++;
            if (stage.FirstStartTicks == 0) stage.FirstStartTicks = now;
            stage.LastActivityTicks = now;
            if (!stage.Items.TryGetValue(index, out var item))
            {
                item = new ItemState(now);
                stage.Items[index] = item;
            }
            else
            {
                item.StartTicks = now;
                item.Attempts = 1;
                item.Retrying = false;
                item.Finished = false;
            }
        }
    }

    internal void StageItemCompleted(string name, int index)
    {
        var now = Stopwatch.GetTimestamp();
        lock (_gate)
        {
            var stage = GetStageLocked(name);
            stage.Completed++;
            stage.Active = Math.Max(0, stage.Active - 1);
            stage.LastActivityTicks = now;
            if (!stage.Items.TryGetValue(index, out var item) || item.StartTicks == 0)
                return;

            var duration = Stopwatch.GetElapsedTime(item.StartTicks, now).TotalMilliseconds;
            item.Finished = true;
            stage.DurationSumMs += duration;
            stage.LatenciesMs.Add(duration);
        }
    }

    internal void StageItemRetried(string name, int index, int attempt)
    {
        lock (_gate)
        {
            var stage = GetStageLocked(name);
            stage.Retries++;
            if (stage.Items.TryGetValue(index, out var item))
            {
                item.Attempts = attempt + 1;
                item.Retrying = true;
            }

            _retries++;
        }
    }

    internal void StageItemFailed(string name, int index, Exception exception)
    {
        var now = Stopwatch.GetTimestamp();
        lock (_gate)
        {
            var stage = GetStageLocked(name);
            stage.Failed++;
            stage.Active = Math.Max(0, stage.Active - 1);
            stage.LastActivityTicks = now;
            var attempts = 1;
            if (stage.Items.TryGetValue(index, out var item))
            {
                attempts = item.Attempts;
                if (!item.Finished && item.StartTicks != 0)
                {
                    item.Finished = true;
                    var duration = Stopwatch.GetElapsedTime(item.StartTicks, now).TotalMilliseconds;
                    stage.DurationSumMs += duration;
                    stage.LatenciesMs.Add(duration);
                }
            }

            _errorsCount++;
            _stageErrors.Add(new DemoStageErrorSnapshot(
                name,
                index,
                attempts,
                exception.GetType().Name,
                exception.Message,
                DateTime.Now));
        }
    }

    internal void PipelineCompleted(PipelineResult result)
    {
        lock (_gate)
        {
            _pipelineResult = result;
            foreach (var stageResult in result.StageResults)
            {
                var stage = GetStageLocked(stageResult.StageName);
                stage.FinalItemsIn = stageResult.ItemsIn;
                stage.FinalItemsOut = stageResult.ItemsOut;
                stage.FinalFailed = stageResult.ItemsFailed;
                stage.FinalRetries = stageResult.TotalRetries;
                stage.FinalElapsedMs = stageResult.Elapsed.TotalMilliseconds;
            }
        }
    }
}
