using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Rivulet.Core;
using Rivulet.Core.Internal;
using Rivulet.Core.Resilience;

namespace Rivulet.Diagnostics.OpenTelemetry;

/// <summary>
///     Extension methods for integrating OpenTelemetry with Rivulet parallel operations.
/// </summary>
[SuppressMessage("ReSharper", "MemberCanBeInternal")]
public static class ParallelOptionsRivuletExtensions
{
    extension(ParallelOptionsRivulet options)
    {
        /// <summary>
        ///     Adds OpenTelemetry distributed tracing to Rivulet parallel operations.
        /// </summary>
        public ParallelOptionsRivulet WithOpenTelemetryTracing(
            string operationName
        ) => CreateTracingOptions(options, operationName, false);

        /// <summary>
        ///     Adds OpenTelemetry distributed tracing with retry tracking to Rivulet parallel operations.
        /// </summary>
        public ParallelOptionsRivulet WithOpenTelemetryTracingAndRetries(
            string operationName,
            bool trackRetries = true
        ) =>
            CreateTracingOptions(options, operationName, trackRetries && options.MaxRetries > 0);
    }

    private static ParallelOptionsRivulet CreateTracingOptions(
        ParallelOptionsRivulet options,
        string operationName,
        bool trackRetries
    )
    {
        // Keyed by operation and index: concurrent and nested operations may share one traced options instance.
        var itemActivities = new ConcurrentDictionary<(object? Operation, int Index), Activity>();
        var asyncLocalActivity = new AsyncLocal<Activity?>();

        // MaxRetries is copied by the constructor, which keeps track of whether it was set explicitly.
        return new(options)
        {
            MaxDegreeOfParallelism = options.MaxDegreeOfParallelism,
            PerItemTimeout = options.PerItemTimeout,
            ErrorMode = options.ErrorMode,
            IsTransient = options.IsTransient,
            BaseDelay = options.BaseDelay,
            BackoffStrategy = options.BackoffStrategy,
            ChannelCapacity = options.ChannelCapacity,
            OrderedOutput = options.OrderedOutput,
            Progress = options.Progress,
            Metrics = options.Metrics,
            RateLimit = options.RateLimit,
            OnFallback = options.OnFallback,
            OnThrottleAsync = options.OnThrottleAsync,
            OnDrainAsync = options.OnDrainAsync,
            OnStartItemAsync = index =>
            {
                var key = ItemKey(index);
                if (!itemActivities.ContainsKey(key))
                {
                    var activity = RivuletActivitySource.StartItemActivity(operationName, index);
                    if (activity is null)
                        return options.OnStartItemAsync?.Invoke(index) ?? ValueTask.CompletedTask;

                    itemActivities[key] = activity;
                    asyncLocalActivity.Value = activity;
                }
                else
                    asyncLocalActivity.Value = itemActivities.GetValueOrDefault(key);

                return options.OnStartItemAsync?.Invoke(index) ?? ValueTask.CompletedTask;
            },
            OnCompleteItemAsync = index =>
            {
                if (!itemActivities.TryRemove(ItemKey(index), out var activity))
                    return options.OnCompleteItemAsync?.Invoke(index) ?? ValueTask.CompletedTask;

                RivuletActivitySource.RecordSuccess(activity, 1);
                activity.Stop();
                activity.Dispose();
                asyncLocalActivity.Value = null;

                return options.OnCompleteItemAsync?.Invoke(index) ?? ValueTask.CompletedTask;
            },
            OnRetryAsync = trackRetries
                ? (index, attemptNumber, exception) =>
                {
                    var activity = itemActivities.GetValueOrDefault(ItemKey(index));
                    if (activity is not null)
                        RivuletActivitySource.RecordRetry(activity, attemptNumber, exception);

                    return options.OnRetryAsync?.Invoke(index, attemptNumber, exception) ?? ValueTask.CompletedTask;
                }
                : options.OnRetryAsync,
            OnErrorAsync = async (index, exception) =>
            {
                // Core calls OnErrorAsync only after the last attempt, so the span always ends here.
                if (!itemActivities.TryRemove(ItemKey(index), out var activity))
                    return options.OnErrorAsync is null || await options.OnErrorAsync(index, exception).ConfigureAwait(false);

                var previousActivity = Activity.Current;
                try
                {
                    Activity.Current = activity;

                    var isTransient = false;
                    try
                    {
                        isTransient = options.IsTransient?.Invoke(exception) ?? false;
                    }
#pragma warning disable CA1031 // Do not catch general exception types - Core also treats a throwing predicate as non-transient
                    catch (Exception)
                    {
                        // ignored
                    }
#pragma warning restore CA1031

                    RivuletActivitySource.RecordError(activity, exception, isTransient);

                    try
                    {
                        activity.Stop();
                    }
                    finally
                    {
                        asyncLocalActivity.Value = null;
                    }

                    return options.OnErrorAsync is null ||
                           await options.OnErrorAsync(index, exception).ConfigureAwait(false);
                }
                finally
                {
                    Activity.Current = previousActivity;
                }
            },
            CircuitBreaker = CreateCircuitBreakerOptions(options.CircuitBreaker, itemActivities, asyncLocalActivity),
            AdaptiveConcurrency =
                CreateAdaptiveConcurrencyOptions(options.AdaptiveConcurrency, itemActivities, asyncLocalActivity)
        };
    }

    private static CircuitBreakerOptions? CreateCircuitBreakerOptions(
        CircuitBreakerOptions? sourceOptions,
        ConcurrentDictionary<(object? Operation, int Index), Activity> itemActivities,
        AsyncLocal<Activity?> asyncLocalActivity
    )
    {
        if (sourceOptions is null) return null;

        return new()
        {
            FailureThreshold = sourceOptions.FailureThreshold,
            SuccessThreshold = sourceOptions.SuccessThreshold,
            OpenTimeout = sourceOptions.OpenTimeout,
            SamplingDuration = sourceOptions.SamplingDuration,
            OnStateChange = (oldState, newState) =>
            {
                var currentActivity = GetCurrentActivityForStateChange(asyncLocalActivity, itemActivities);
                RivuletActivitySource.RecordCircuitBreakerStateChange(currentActivity, newState.ToString());

                return sourceOptions.OnStateChange?.Invoke(oldState, newState) ?? ValueTask.CompletedTask;
            }
        };
    }

    private static AdaptiveConcurrencyOptions? CreateAdaptiveConcurrencyOptions(
        AdaptiveConcurrencyOptions? sourceOptions,
        ConcurrentDictionary<(object? Operation, int Index), Activity> itemActivities,
        AsyncLocal<Activity?> asyncLocalActivity
    )
    {
        if (sourceOptions is null)
            return null;

        return new()
        {
            MinConcurrency = sourceOptions.MinConcurrency,
            MaxConcurrency = sourceOptions.MaxConcurrency,
            InitialConcurrency = sourceOptions.InitialConcurrency,
            SampleInterval = sourceOptions.SampleInterval,
            TargetLatency = sourceOptions.TargetLatency,
            MinSuccessRate = sourceOptions.MinSuccessRate,
            IncreaseStrategy = sourceOptions.IncreaseStrategy,
            DecreaseStrategy = sourceOptions.DecreaseStrategy,
            OnConcurrencyChange = (oldValue, newValue) =>
            {
                var currentActivity = GetCurrentActivityForStateChange(asyncLocalActivity, itemActivities);
                RivuletActivitySource.RecordConcurrencyChange(currentActivity, oldValue, newValue);

                return sourceOptions.OnConcurrencyChange?.Invoke(oldValue, newValue) ?? ValueTask.CompletedTask;
            }
        };
    }

    private static (object? Operation, int Index) ItemKey(int index) => (OperationIdContext.Current.Value, index);

    /// <summary>
    ///     Retrieves the current activity for state changes, checking AsyncLocal first,
    ///     then Activity.Current, then any activity from the dictionary.
    /// </summary>
    private static Activity? GetCurrentActivityForStateChange(
        AsyncLocal<Activity?> asyncLocalActivity,
        ConcurrentDictionary<(object? Operation, int Index), Activity> itemActivities
    ) =>
        asyncLocalActivity.Value ?? Activity.Current ?? itemActivities.Values.FirstOrDefault();
}
