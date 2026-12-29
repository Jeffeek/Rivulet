using Rivulet.Core.Observability;
using Rivulet.Core.Resilience;

namespace Rivulet.Core;

/// <summary>
///     Configuration options for controlling parallel async operations, including concurrency limits,
///     error handling modes, retry policies, timeouts, and lifecycle hooks.
/// </summary>
public sealed class ParallelOptionsRivulet
{
    [Flags]
    private enum SpecifiedProperty : uint
    {
        MaxDegreeOfParallelism = 1 << 0,
        PerItemTimeout = 1 << 1,
        ErrorMode = 1 << 2,
        OnErrorAsync = 1 << 3,
        OnStartItemAsync = 1 << 4,
        OnCompleteItemAsync = 1 << 5,
        OnRetryAsync = 1 << 6,
        OnThrottleAsync = 1 << 7,
        OnDrainAsync = 1 << 8,
        IsTransient = 1 << 9,
        MaxRetries = 1 << 10,
        BaseDelay = 1 << 11,
        BackoffStrategy = 1 << 12,
        OnFallback = 1 << 13,
        ChannelCapacity = 1 << 14,
        OrderedOutput = 1 << 15,
        Progress = 1 << 16,
        Metrics = 1 << 17,
        RateLimit = 1 << 18,
        CircuitBreaker = 1 << 19,
        AdaptiveConcurrency = 1 << 20,
        OnTokenBucketCreated = 1 << 21,
        RetryDelayProvider = 1 << 22,
        All = (1 << 23) - 1
    }

    private AdaptiveConcurrencyOptions? _adaptiveConcurrency;
    private BackoffStrategy _backoffStrategy = BackoffStrategy.Exponential;
    private TimeSpan _baseDelay = TimeSpan.FromMilliseconds(100);
    private CircuitBreakerOptions? _circuitBreaker;
    private int _channelCapacity = 1024;
    private ErrorMode _errorMode = ErrorMode.FailFast;
    private Func<Exception, bool>? _isTransient;
    private int _maxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount);
    private int _maxRetries;
    private MetricsOptions? _metrics;
    private Action<TokenBucket>? _onTokenBucketCreated;
    private Func<int, ValueTask>? _onCompleteItemAsync;
    private Func<int, ValueTask>? _onDrainAsync;
    private Func<int, Exception, ValueTask<bool>>? _onErrorAsync;
    private Func<int, Exception, object?>? _onFallback;
    private Func<int, int, Exception, ValueTask>? _onRetryAsync;
    private Func<int, ValueTask>? _onStartItemAsync;
    private Func<int, ValueTask>? _onThrottleAsync;
    private bool _orderedOutput;
    private TimeSpan? _perItemTimeout;
    private ProgressOptions? _progress;
    private RateLimitOptions? _rateLimit;
    private Func<Exception, TimeSpan?>? _retryDelayProvider;
    private SpecifiedProperty _specifiedFields;

    /// <summary>
    ///     Gets the maximum number of concurrent tasks to execute in parallel.
    ///     Defaults to the number of processor cores.
    /// </summary>
    public int MaxDegreeOfParallelism
    {
        get => _maxDegreeOfParallelism;
        init
        {
            _maxDegreeOfParallelism = value;
            _specifiedFields |= SpecifiedProperty.MaxDegreeOfParallelism;
        }
    }

    /// <summary>
    ///     Gets the timeout duration for processing each individual item. It applies to each attempt, not to all retries together.
    ///     When it expires, the token passed to the item's delegate is canceled; a delegate that ignores the token keeps running.
    ///     If null, no per-item timeout is enforced. Defaults to null.
    /// </summary>
    public TimeSpan? PerItemTimeout
    {
        get => _perItemTimeout;
        init
        {
            _perItemTimeout = value;
            _specifiedFields |= SpecifiedProperty.PerItemTimeout;
        }
    }

    /// <summary>
    ///     Gets the error handling mode that determines how failures are managed during parallel processing.
    ///     Defaults to <see cref="ErrorMode.FailFast" />.
    /// </summary>
    public ErrorMode ErrorMode
    {
        get => _errorMode;
        init
        {
            _errorMode = value;
            _specifiedFields |= SpecifiedProperty.ErrorMode;
        }
    }

    /// <summary>
    ///     Gets a callback invoked when an error occurs during processing.
    ///     The callback receives the item index and the exception.
    ///     Return true to continue processing, false to cancel remaining work.
    ///     In <see cref="ErrorMode.CollectAndContinue" /> and <see cref="ErrorMode.BestEffort" /> modes,
    ///     this only affects flow control and does not prevent error collection.
    /// </summary>
    public Func<int, Exception, ValueTask<bool>>? OnErrorAsync
    {
        get => _onErrorAsync;
        init
        {
            _onErrorAsync = value;
            _specifiedFields |= SpecifiedProperty.OnErrorAsync;
        }
    }

    /// <summary>
    ///     Gets a callback invoked when processing of an item starts.
    ///     Receives the item index.
    /// </summary>
    public Func<int, ValueTask>? OnStartItemAsync
    {
        get => _onStartItemAsync;
        init
        {
            _onStartItemAsync = value;
            _specifiedFields |= SpecifiedProperty.OnStartItemAsync;
        }
    }

    /// <summary>
    ///     Gets a callback invoked when processing of an item completes successfully.
    ///     Receives the item index.
    /// </summary>
    public Func<int, ValueTask>? OnCompleteItemAsync
    {
        get => _onCompleteItemAsync;
        init
        {
            _onCompleteItemAsync = value;
            _specifiedFields |= SpecifiedProperty.OnCompleteItemAsync;
        }
    }

    /// <summary>
    ///     Gets a callback invoked when a retry attempt is made for a transient error.
    ///     Receives the item index, the attempt number (1-based), and the exception that triggered the retry.
    ///     This is called before the backoff delay.
    /// </summary>
    public Func<int, int, Exception, ValueTask>? OnRetryAsync
    {
        get => _onRetryAsync;
        init
        {
            _onRetryAsync = value;
            _specifiedFields |= SpecifiedProperty.OnRetryAsync;
        }
    }

    /// <summary>
    ///     Gets a callback invoked when the producer has to wait for space in the bounded input channel
    ///     (backpressure). Receives the number of items submitted so far.
    /// </summary>
    public Func<int, ValueTask>? OnThrottleAsync
    {
        get => _onThrottleAsync;
        init
        {
            _onThrottleAsync = value;
            _specifiedFields |= SpecifiedProperty.OnThrottleAsync;
        }
    }

    /// <summary>
    ///     Gets a callback invoked when the producer has finished writing input and the pipeline starts
    ///     draining remaining queued items. Receives the number of items still queued at that moment.
    /// </summary>
    public Func<int, ValueTask>? OnDrainAsync
    {
        get => _onDrainAsync;
        init
        {
            _onDrainAsync = value;
            _specifiedFields |= SpecifiedProperty.OnDrainAsync;
        }
    }

    /// <summary>
    ///     Gets a predicate to determine if an exception is transient and should be retried.
    ///     Return true for transient errors, false for permanent failures.
    ///     If null, no retries are performed. Defaults to null.
    /// </summary>
    public Func<Exception, bool>? IsTransient
    {
        get => _isTransient;
        init
        {
            _isTransient = value;
            _specifiedFields |= SpecifiedProperty.IsTransient;
        }
    }

    /// <summary>
    ///     Gets the maximum number of retry attempts for transient failures.
    ///     Defaults to 0 (no retries).
    /// </summary>
    public int MaxRetries
    {
        get => _maxRetries;
        init
        {
            _maxRetries = value;
            _specifiedFields |= SpecifiedProperty.MaxRetries;
        }
    }

    /// <summary>
    ///     Gets whether <see cref="MaxRetries" /> was set explicitly, so packages with their own default can honor an explicit 0.
    /// </summary>
    internal bool IsMaxRetriesSpecified => (_specifiedFields & SpecifiedProperty.MaxRetries) != 0;

    /// <summary>
    ///     Gets the base delay for backoff between retry attempts.
    ///     The actual delay calculation depends on the <see cref="BackoffStrategy" />.
    ///     Defaults to 100 milliseconds.
    /// </summary>
    public TimeSpan BaseDelay
    {
        get => _baseDelay;
        init
        {
            _baseDelay = value;
            _specifiedFields |= SpecifiedProperty.BaseDelay;
        }
    }

    /// <summary>
    ///     Gets the backoff strategy to use when calculating retry delays.
    ///     Defaults to <see cref="Resilience.BackoffStrategy.Exponential" /> for backward compatibility.
    /// </summary>
    /// <remarks>
    ///     Different strategies provide different trade-offs:
    ///     - <see cref="Resilience.BackoffStrategy.Exponential" />: Predictable exponential growth without jitter (default).
    ///     - <see cref="Resilience.BackoffStrategy.ExponentialJitter" />: Recommended for rate-limited APIs to reduce
    ///     thundering herd.
    ///     - <see cref="BackoffStrategy.DecorrelatedJitter" />: Best for preventing synchronization across multiple clients.
    ///     - <see cref="BackoffStrategy.Linear" />: Gentler, predictable linear growth.
    ///     - <see cref="BackoffStrategy.LinearJitter" />: Linear growth with randomization.
    /// </remarks>
    public BackoffStrategy BackoffStrategy
    {
        get => _backoffStrategy;
        init
        {
            _backoffStrategy = value;
            _specifiedFields |= SpecifiedProperty.BackoffStrategy;
        }
    }

    /// <summary>
    ///     Gets a callback to provide a fallback value when an operation fails after all retries are exhausted.
    ///     Receives the item index and the exception that caused the failure.
    ///     The returned value will be used as the result instead of throwing the exception.
    ///     If null, exceptions will propagate normally based on the configured <see cref="ErrorMode" />.
    /// </summary>
    /// <remarks>
    ///     Fallback enables graceful degradation by providing default values for failed operations.
    ///     This differs from <see cref="ErrorMode.BestEffort" /> which skips failed items entirely.
    ///     With fallback, you maintain the same number of results as inputs, with fallback values replacing failures.
    ///     Useful for scenarios where partial results are acceptable (e.g., returning cached data, default values, or sentinel
    ///     values).
    /// </remarks>
    /// <example>
    ///     <code>
    /// // Return -1 for any failed items
    /// OnFallback = (index, ex) => -1
    ///
    /// // Return null for reference types
    /// OnFallback = (index, ex) => null
    ///
    /// // Return different fallback based on exception type
    /// OnFallback = (index, ex) => ex is TimeoutException ? 0 : -1
    /// </code>
    /// </example>
    public Func<int, Exception, object?>? OnFallback
    {
        get => _onFallback;
        init
        {
            _onFallback = value;
            _specifiedFields |= SpecifiedProperty.OnFallback;
        }
    }

    /// <summary>
    ///     Gets the channel capacity for buffering items, in both materialized and streaming operations.
    ///     Controls backpressure by limiting how many items can be queued.
    ///     Defaults to 1024.
    /// </summary>
    public int ChannelCapacity
    {
        get => _channelCapacity;
        init
        {
            _channelCapacity = value;
            _specifiedFields |= SpecifiedProperty.ChannelCapacity;
        }
    }

    /// <summary>
    ///     Gets a value indicating whether results should be returned in the same order as the input sequence.
    ///     When true, results are buffered and emitted in input order, which may increase memory usage.
    ///     In streaming operations a slow item holds back every later result, and that buffer is not limited by
    ///     <see cref="ChannelCapacity" />. Set <see cref="PerItemTimeout" /> to bound how long one attempt can do this,
    ///     provided the delegate observes its cancellation token.
    ///     When false (default), results are returned as they complete for maximum throughput.
    ///     Defaults to false.
    /// </summary>
    public bool OrderedOutput
    {
        get => _orderedOutput;
        init
        {
            _orderedOutput = value;
            _specifiedFields |= SpecifiedProperty.OrderedOutput;
        }
    }

    /// <summary>
    ///     Gets the progress reporting options for tracking operation progress.
    ///     When null, no progress reporting is performed. Defaults to null.
    /// </summary>
    /// <remarks>
    ///     Progress reporting provides real-time visibility into long-running operations with metrics including:
    ///     items processed, processing rate, estimated time remaining, and error counts.
    ///     Useful for ETL jobs, bulk imports, data migrations, and other long-running batch operations.
    /// </remarks>
    public ProgressOptions? Progress
    {
        get => _progress;
        init
        {
            _progress = value;
            _specifiedFields |= SpecifiedProperty.Progress;
        }
    }

    /// <summary>
    ///     Gets the runtime metrics collection options for monitoring parallel operations.
    ///     When null, metrics are still exposed via EventCounters but no callback is invoked. Defaults to null.
    /// </summary>
    /// <remarks>
    ///     Runtime metrics provide visibility into operational characteristics including:
    ///     active workers, queue depth, throughput, error rates, retries, and backpressure events.
    ///     Metrics are always available via .NET EventCounters with low overhead.
    ///     The optional callback enables custom metric export to monitoring systems like Prometheus, Application Insights, or
    ///     DataDog.
    ///     Useful for production monitoring, performance tuning, alerting, and capacity planning.
    /// </remarks>
    public MetricsOptions? Metrics
    {
        get => _metrics;
        init
        {
            _metrics = value;
            _specifiedFields |= SpecifiedProperty.Metrics;
        }
    }

    /// <summary>
    ///     Gets the rate limiting options using the token bucket algorithm.
    ///     When null, no rate limiting is applied. Defaults to null.
    /// </summary>
    /// <remarks>
    ///     Rate limiting controls the maximum rate at which operations can be executed,
    ///     useful for respecting API rate limits, preventing resource exhaustion, and smoothing traffic bursts.
    ///     The token bucket algorithm allows for controlled bursts while maintaining an average rate limit.
    /// </remarks>
    /// <example>
    ///     <code>
    /// // Limit to 100 requests per second with burst capacity of 200
    /// RateLimit = new RateLimitOptions
    /// {
    ///     TokensPerSecond = 100,
    ///     BurstCapacity = 200
    /// }
    /// </code>
    /// </example>
    public RateLimitOptions? RateLimit
    {
        get => _rateLimit;
        init
        {
            _rateLimit = value;
            _specifiedFields |= SpecifiedProperty.RateLimit;
        }
    }

    /// <summary>
    ///     Gets the circuit breaker options for preventing cascading failures.
    ///     When null, no circuit breaker is used. Defaults to null.
    /// </summary>
    /// <remarks>
    ///     Circuit breaker prevents cascading failures by failing fast when a service is experiencing issues.
    ///     It has three states: Closed (normal operation), Open (failing fast), and HalfOpen (testing recovery).
    ///     Useful for protecting downstream services, preventing resource exhaustion, and improving system resilience.
    /// </remarks>
    /// <example>
    ///     <code>
    /// // Open circuit after 5 consecutive failures, test recovery after 30 seconds
    /// CircuitBreaker = new CircuitBreakerOptions
    /// {
    ///     FailureThreshold = 5,
    ///     SuccessThreshold = 2,
    ///     OpenTimeout = TimeSpan.FromSeconds(30)
    /// }
    /// </code>
    /// </example>
    public CircuitBreakerOptions? CircuitBreaker
    {
        get => _circuitBreaker;
        init
        {
            _circuitBreaker = value;
            _specifiedFields |= SpecifiedProperty.CircuitBreaker;
        }
    }

    /// <summary>
    ///     Gets the adaptive concurrency options for dynamically adjusting parallelism based on performance.
    ///     When null, static concurrency (MaxDegreeOfParallelism) is used. Defaults to null.
    /// </summary>
    /// <remarks>
    ///     Adaptive concurrency automatically adjusts the degree of parallelism based on system performance metrics
    ///     such as latency and success rate. Uses AIMD (Additive Increase Multiplicative Decrease) algorithm similar to TCP
    ///     congestion control.
    ///     When enabled, takes precedence over MaxDegreeOfParallelism for controlling active workers.
    ///     Useful for auto-scaling to optimal throughput, handling variable load, and preventing overload.
    /// </remarks>
    /// <example>
    ///     <code>
    /// // Auto-adjust between 1-32 workers based on latency and success rate
    /// AdaptiveConcurrency = new AdaptiveConcurrencyOptions
    /// {
    ///     MinConcurrency = 1,
    ///     MaxConcurrency = 32,
    ///     TargetLatency = TimeSpan.FromMilliseconds(100),
    ///     MinSuccessRate = 0.95
    /// }
    /// </code>
    /// </example>
    public AdaptiveConcurrencyOptions? AdaptiveConcurrency
    {
        get => _adaptiveConcurrency;
        init
        {
            _adaptiveConcurrency = value;
            _specifiedFields |= SpecifiedProperty.AdaptiveConcurrency;
        }
    }

    /// <summary>
    ///     Internal observer invoked when the token bucket for this options instance is created.
    /// </summary>
    internal Action<TokenBucket>? OnTokenBucketCreated
    {
        get => _onTokenBucketCreated;
        init
        {
            _onTokenBucketCreated = value;
            _specifiedFields |= SpecifiedProperty.OnTokenBucketCreated;
        }
    }

    /// <summary>
    ///     Gets a function that can replace the backoff delay before a retry, based on the exception that caused it.
    ///     Returning null keeps the configured backoff.
    /// </summary>
    internal Func<Exception, TimeSpan?>? RetryDelayProvider
    {
        get => _retryDelayProvider;
        init
        {
            _retryDelayProvider = value;
            _specifiedFields |= SpecifiedProperty.RetryDelayProvider;
        }
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="ParallelOptionsRivulet"/> class with default values.
    /// </summary>
    public ParallelOptionsRivulet() { }

    /// <summary>
    ///     Initializes a new instance of the <see cref="ParallelOptionsRivulet"/> class by copying values from another instance.
    /// </summary>
    /// <param name="original">The original instance to copy from. If null, default values are used.</param>
    /// <remarks>
    /// Simple value and delegate properties are copied directly. Nested option properties (Progress, Metrics, RateLimit, CircuitBreaker, AdaptiveConcurrency)
    /// are cloned into new instances when the corresponding original property is non-null; otherwise the cloned property remains null.
    /// </remarks>
    public ParallelOptionsRivulet(ParallelOptionsRivulet? original)
    {
        if (original is null)
            return;

        _maxDegreeOfParallelism = original._maxDegreeOfParallelism;
        _perItemTimeout = original._perItemTimeout;
        _errorMode = original._errorMode;
        _onErrorAsync = original._onErrorAsync;
        _onStartItemAsync = original._onStartItemAsync;
        _onCompleteItemAsync = original._onCompleteItemAsync;
        _onRetryAsync = original._onRetryAsync;
        _onThrottleAsync = original._onThrottleAsync;
        _onDrainAsync = original._onDrainAsync;
        _isTransient = original._isTransient;
        _maxRetries = original._maxRetries;
        _baseDelay = original._baseDelay;
        _backoffStrategy = original._backoffStrategy;
        _onFallback = original._onFallback;
        _channelCapacity = original._channelCapacity;
        _orderedOutput = original._orderedOutput;
        _progress = original._progress is not null ? new ProgressOptions(original._progress) : null;
        _metrics = original._metrics is not null ? new MetricsOptions(original._metrics) : null;
        _rateLimit = original._rateLimit is not null ? new RateLimitOptions(original._rateLimit) : null;
        _circuitBreaker = original._circuitBreaker is not null
            ? new CircuitBreakerOptions(original._circuitBreaker)
            : null;
        _adaptiveConcurrency = original._adaptiveConcurrency is not null
            ? new AdaptiveConcurrencyOptions(original._adaptiveConcurrency)
            : null;
        _onTokenBucketCreated = original._onTokenBucketCreated;
        _retryDelayProvider = original._retryDelayProvider;
        _specifiedFields = original._specifiedFields;
    }

    /// <summary>
    ///     Creates a copy of these defaults with values explicitly set on <paramref name="overrides"/> applied.
    ///     Properties not explicitly set on <paramref name="overrides"/> are inherited from this instance.
    /// </summary>
    internal ParallelOptionsRivulet MergeWith(ParallelOptionsRivulet overrides)
    {
        var merged = new ParallelOptionsRivulet(this);
        merged.Apply(overrides);
        merged._specifiedFields = SpecifiedProperty.All;
        return merged;
    }

    /// <summary>
    ///     Copies the properties that were explicitly set on <paramref name="overrides" /> onto this instance.
    /// </summary>
    internal void Apply(ParallelOptionsRivulet overrides)
    {
        var specified = overrides._specifiedFields;

        if ((specified & SpecifiedProperty.MaxDegreeOfParallelism) != 0)
            _maxDegreeOfParallelism = overrides._maxDegreeOfParallelism;

        if ((specified & SpecifiedProperty.PerItemTimeout) != 0)
            _perItemTimeout = overrides._perItemTimeout;

        if ((specified & SpecifiedProperty.ErrorMode) != 0)
            _errorMode = overrides._errorMode;

        if ((specified & SpecifiedProperty.OnErrorAsync) != 0)
            _onErrorAsync = overrides._onErrorAsync;

        if ((specified & SpecifiedProperty.OnStartItemAsync) != 0)
            _onStartItemAsync = overrides._onStartItemAsync;

        if ((specified & SpecifiedProperty.OnCompleteItemAsync) != 0)
            _onCompleteItemAsync = overrides._onCompleteItemAsync;

        if ((specified & SpecifiedProperty.OnRetryAsync) != 0)
            _onRetryAsync = overrides._onRetryAsync;

        if ((specified & SpecifiedProperty.OnThrottleAsync) != 0)
            _onThrottleAsync = overrides._onThrottleAsync;

        if ((specified & SpecifiedProperty.OnDrainAsync) != 0)
            _onDrainAsync = overrides._onDrainAsync;

        if ((specified & SpecifiedProperty.IsTransient) != 0)
            _isTransient = overrides._isTransient;

        if ((specified & SpecifiedProperty.MaxRetries) != 0)
            _maxRetries = overrides._maxRetries;

        if ((specified & SpecifiedProperty.BaseDelay) != 0)
            _baseDelay = overrides._baseDelay;

        if ((specified & SpecifiedProperty.BackoffStrategy) != 0)
            _backoffStrategy = overrides._backoffStrategy;

        if ((specified & SpecifiedProperty.OnFallback) != 0)
            _onFallback = overrides._onFallback;

        if ((specified & SpecifiedProperty.ChannelCapacity) != 0)
            _channelCapacity = overrides._channelCapacity;

        if ((specified & SpecifiedProperty.OrderedOutput) != 0)
            _orderedOutput = overrides._orderedOutput;

        if ((specified & SpecifiedProperty.Progress) != 0)
            _progress = overrides._progress is not null ? new ProgressOptions(overrides._progress) : null;

        if ((specified & SpecifiedProperty.Metrics) != 0)
            _metrics = overrides._metrics is not null ? new MetricsOptions(overrides._metrics) : null;

        if ((specified & SpecifiedProperty.RateLimit) != 0)
            _rateLimit = overrides._rateLimit is not null ? new RateLimitOptions(overrides._rateLimit) : null;

        if ((specified & SpecifiedProperty.CircuitBreaker) != 0)
        {
            _circuitBreaker = overrides._circuitBreaker is not null
                ? new CircuitBreakerOptions(overrides._circuitBreaker)
                : null;
        }

        if ((specified & SpecifiedProperty.AdaptiveConcurrency) != 0)
        {
            _adaptiveConcurrency = overrides._adaptiveConcurrency is not null
                ? new AdaptiveConcurrencyOptions(overrides._adaptiveConcurrency)
                : null;
        }

        if ((specified & SpecifiedProperty.OnTokenBucketCreated) != 0)
            _onTokenBucketCreated = overrides._onTokenBucketCreated;

        if ((specified & SpecifiedProperty.RetryDelayProvider) != 0)
            _retryDelayProvider = overrides._retryDelayProvider;

        _specifiedFields |= specified;
    }

    /// <summary>
    ///     Sets a configuration value obtained by the hosting configuration binder and records it as explicitly specified.
    /// </summary>
    internal void SetConfiguredValue(string propertyName, object? value)
    {
        switch (propertyName)
        {
            case nameof(MaxDegreeOfParallelism) when value is int maxDegreeOfParallelism:
                _maxDegreeOfParallelism = maxDegreeOfParallelism;
                _specifiedFields |= SpecifiedProperty.MaxDegreeOfParallelism;
            break;
            case nameof(ChannelCapacity) when value is int channelCapacity:
                _channelCapacity = channelCapacity;
                _specifiedFields |= SpecifiedProperty.ChannelCapacity;
            break;
            case nameof(MaxRetries) when value is int maxRetries:
                _maxRetries = maxRetries;
                _specifiedFields |= SpecifiedProperty.MaxRetries;
            break;
            case nameof(OrderedOutput) when value is bool orderedOutput:
                _orderedOutput = orderedOutput;
                _specifiedFields |= SpecifiedProperty.OrderedOutput;
            break;
            case nameof(PerItemTimeout) when value is TimeSpan perItemTimeout:
                _perItemTimeout = perItemTimeout;
                _specifiedFields |= SpecifiedProperty.PerItemTimeout;
            break;
            case nameof(BaseDelay) when value is TimeSpan baseDelay:
                _baseDelay = baseDelay;
                _specifiedFields |= SpecifiedProperty.BaseDelay;
            break;
            case nameof(ErrorMode) when value is ErrorMode errorMode:
                _errorMode = errorMode;
                _specifiedFields |= SpecifiedProperty.ErrorMode;
            break;
            case nameof(BackoffStrategy) when value is BackoffStrategy backoffStrategy:
                _backoffStrategy = backoffStrategy;
                _specifiedFields |= SpecifiedProperty.BackoffStrategy;
            break;
        }
    }
}
