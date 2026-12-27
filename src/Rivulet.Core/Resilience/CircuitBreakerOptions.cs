namespace Rivulet.Core.Resilience;

/// <summary>
///     Configuration options for circuit breaker pattern.
///     Prevents cascading failures by failing fast when a service is experiencing issues.
/// </summary>
public sealed class CircuitBreakerOptions
{
    /// <summary>
    ///     Number of failures required to open the circuit.
    ///     Without <see cref="SamplingDuration" />, this is the number of consecutive failures.
    ///     With <see cref="SamplingDuration" />, this is the number of failures within the sliding time window.
    ///     Default: 5
    /// </summary>
    public int FailureThreshold { get; init; } = 5;

    /// <summary>
    ///     Number of consecutive successes in HalfOpen state required to close the circuit.
    ///     Default: 2
    /// </summary>
    public int SuccessThreshold { get; init; } = 2;

    /// <summary>
    ///     Duration to wait in Open state before transitioning to HalfOpen to test recovery.
    ///     Default: 30 seconds
    /// </summary>
    public TimeSpan OpenTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    ///     Optional sliding time window for tracking failures. When set, failures outside this window are ignored
    ///     and the circuit opens when the number of failures within the window reaches <see cref="FailureThreshold" />.
    ///     Default: null (disabled, uses consecutive failures)
    /// </summary>
    public TimeSpan? SamplingDuration { get; init; }

    /// <summary>
    ///     Optional callback invoked when the circuit breaker state changes.
    ///     Useful for monitoring and alerting.
    /// </summary>
    public Func<CircuitBreakerState, CircuitBreakerState, ValueTask>? OnStateChange { get; init; }

    /// <summary>
    ///     Initializes a new instance of the <see cref="CircuitBreakerOptions"/> class with default values.
    /// </summary>
    public CircuitBreakerOptions() { }

    /// <summary>
    ///     Initializes a new instance of the <see cref="CircuitBreakerOptions"/> class by copying values from another instance.
    /// </summary>
    /// <param name="original">The original instance to copy from. If null, default values are used.</param>
    // ReSharper disable once MemberCanBeInternal
    public CircuitBreakerOptions(CircuitBreakerOptions? original)
    {
        if (original is null)
            return;

        Validate(original);

        FailureThreshold = original.FailureThreshold;
        SuccessThreshold = original.SuccessThreshold;
        OpenTimeout = original.OpenTimeout;
        SamplingDuration = original.SamplingDuration;
        OnStateChange = original.OnStateChange;
    }

    /// <summary>
    ///     Validates the circuit breaker options.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown when options are invalid.</exception>
    // ReSharper disable once MemberCanBeInternal
    public void Validate() => Validate(this);

    /// <summary>
    ///     Validates the circuit breaker options.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown when options are invalid.</exception>
    // ReSharper disable once MemberCanBeInternal
    private static void Validate(CircuitBreakerOptions options)
    {
        if (options.FailureThreshold <= 0)
            throw new ArgumentException("FailureThreshold must be greater than 0.", nameof(FailureThreshold));

        if (options.SuccessThreshold <= 0)
            throw new ArgumentException("SuccessThreshold must be greater than 0.", nameof(SuccessThreshold));

        if (options.OpenTimeout <= TimeSpan.Zero)
            throw new ArgumentException("OpenTimeout must be greater than zero.", nameof(OpenTimeout));

        if (options.SamplingDuration.HasValue && options.SamplingDuration.Value <= TimeSpan.Zero)
            throw new ArgumentException("SamplingDuration must be greater than zero when specified.", nameof(SamplingDuration));
    }
}
