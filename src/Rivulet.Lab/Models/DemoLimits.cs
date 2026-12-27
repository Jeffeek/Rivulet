namespace Rivulet.Lab.Models;

/// <summary>Input bounds shared by the XAML editors and the executor clamps.</summary>
public static class DemoLimits
{
    public const decimal MinConcurrency = 1m;
    public const decimal MaxRetries = 10m;
    public const decimal BaseDelayMinMs = 1m;
    public const decimal BaseDelayMaxMs = 10_000m;
    public const decimal PerItemTimeoutMinMs = 10m;
    public const decimal PerItemTimeoutMaxMs = 60_000m;
    public const decimal ChannelCapacityMin = 1m;
    public const decimal ChannelCapacityMax = 100_000m;
    public const decimal RateLimitMin = 1m;
    public const decimal RateLimitMax = 10_000m;
    public const decimal CircuitFailureThresholdMin = 1m;
    public const decimal CircuitFailureThresholdMax = 1000m;
    public const decimal CircuitOpenTimeoutMinSeconds = 1m;
    public const decimal CircuitOpenTimeoutMaxSeconds = 3600m;
    public const decimal CoreMaxConcurrency = 64m;
    public const decimal ArrayConcurrencyMax = 32m;
    public const decimal CsvBufferMin = 1024m;
    public const decimal CsvBufferMax = 1024m * 1024m;
    public const decimal DiagnosticsAggregationWindowMinSeconds = 1m;
    public const decimal DiagnosticsAggregationWindowMaxSeconds = 60m;
    public const decimal DiagnosticsItemsMin = 1m;
    public const decimal DiagnosticsItemsMax = 10_000m;
    public const decimal DiagnosticsConcurrencyMax = 64m;
    public const decimal ErrorRateMinPercent = 0m;
    public const decimal ErrorRateMaxPercent = 100m;
    public const decimal FailureCountMin = 1m;
    public const decimal FailureCountMax = 1_000_000m;
    public const decimal PollIntervalMinMs = 100m;
    public const decimal PollIntervalMaxMs = 10_000m;
    public const decimal PipelineRetriesMax = 20m;
    public const decimal PipelineRateLimitMax = 100_000m;
    public const decimal PollyHedgingDelayMinMs = 0m;
    public const decimal PollyHedgingDelayMaxMs = 10_000m;
    public const decimal PollyMaxAttemptsMin = 1m;
    public const decimal PollyMaxAttemptsMax = 8m;
    public const decimal PollyRetryCountMax = 10m;
    public const decimal PollyTimeoutMinSeconds = 1m;
    public const decimal PollyTimeoutMaxSeconds = 60m;
    public const decimal SqlBatchSizeMin = 100m;
    public const decimal SqlBatchSizeMax = 100_000m;
    public const decimal CommandTimeoutMinSeconds = 1m;
    public const decimal CommandTimeoutMaxSeconds = 600m;
    public const decimal TestingItemsMin = 1m;
    public const decimal TestingItemsMax = 10_000m;
    public const decimal TestingConcurrencyMax = 64m;
    public const decimal VirtualDelayMinSeconds = 1m;
    public const decimal VirtualDelayMaxSeconds = 3600m;
    public const decimal ArtificialDelayMinMs = 0m;
    public const decimal ArtificialDelayMaxMs = 5000m;
    public const decimal FakeChannelCapacityMin = 1m;
    public const decimal FakeChannelCapacityMax = 1000m;
    public const decimal AsserterLimitMin = 1m;
    public const decimal AsserterLimitMax = 64m;
    public const decimal OtelItemsMin = 1m;
    public const decimal OtelItemsMax = 10_000m;
    public const decimal OtelConcurrencyMax = 64m;

    public static int Clamp(int value, decimal min, decimal max) =>
        Math.Clamp(value, (int)min, (int)max);

    public static double Clamp(double value, decimal min, decimal max) =>
        Math.Clamp(value, (double)min, (double)max);
}
