using Rivulet.Core;
using Rivulet.Core.Resilience;

namespace Rivulet.Lab.Models;

public sealed record CoreRunOptions(
    int MaxDegreeOfParallelism,
    int MaxRetries,
    int BaseDelayMs,
    BackoffStrategy BackoffStrategy,
    ErrorMode ErrorMode,
    bool RateLimitEnabled,
    double TokensPerSecond,
    int BurstCapacity,
    bool CircuitBreakerEnabled,
    int FailureThreshold,
    int OpenTimeoutSeconds,
    bool OrderedOutput,
    int ChannelCapacity,
    bool AdaptiveEnabled,
    string Operator,
    int PerItemTimeoutMs,
    bool IsFallbackEnabled,
    bool IsHooksEnabled
)
{
    internal static CoreRunOptions Default { get; } = new(
        8,
        2,
        25,
        BackoffStrategy.ExponentialJitter,
        ErrorMode.CollectAndContinue,
        true,
        500,
        100,
        true,
        10,
        1,
        false,
        1024,
        false,
        "SelectParallelAsync",
        5000,
        true,
        true
    );
}

public sealed record PipelineStageSpec(string Name, string StageType, int Concurrency);

public sealed record PipelineRunOptions(
    string Name,
    IReadOnlyList<PipelineStageSpec> Stages,
    string ExecutionMode,
    int Retries,
    int CircuitBreakerThreshold,
    int RateLimitPerSecond,
    int BufferCapacity
);

public sealed record CsvRunOptions(
    int Concurrency,
    int Retries,
    bool Ordered,
    bool MultiType,
    bool Header,
    string Culture,
    string EncodingName,
    int BufferSize,
    ErrorMode ErrorMode,
    string Mode
);

public sealed record HttpRunOptions(
    int Concurrency,
    int Retries,
    int RateLimit,
    bool DownloadsMode,
    bool EnableResume,
    bool ValidateContentLength,
    string ClientName,
    string Endpoints,
    string RetriableStatuses,
    string DestinationFolder
);

public sealed record IoRunOptions(
    string Operation,
    int Concurrency,
    int Retries,
    bool CreateDirectories,
    bool OverwriteExisting,
    string GlobPattern,
    string SourceDir,
    string TargetDir,
    bool AtomicWrite
);

public sealed record SqlRunOptions(
    string Provider,
    string Mode,
    int CommandTimeout,
    int Concurrency,
    string Isolation,
    bool UseTransaction,
    ErrorMode ErrorMode
);

public sealed record DiagnosticsRunOptions(
    int Items,
    int Concurrency,
    double FailureRate,
    bool Console,
    bool File,
    bool Json,
    bool Prometheus,
    bool Aggregator,
    int AggregationWindowSeconds,
    double MaxErrorRate,
    int MaxFailureCount,
    string FilePath,
    int RotateMb,
    string JsonPath,
    int PollIntervalMs
);

public sealed record OpenTelemetryRunOptions(
    string Operation,
    string ExportTarget,
    bool Tracing,
    bool RetryEvents,
    bool CircuitEvents,
    bool AdaptiveEvents,
    int Items,
    int Concurrency
);

public sealed record HostingRunOptions(
    string Profile,
    string WorkerService,
    string ConfigurationSource,
    bool ReloadOnChange
);

public sealed record TestingRunOptions(
    string Scenario,
    int Items,
    int MaxConcurrency,
    double FailureRate,
    int ArtificialDelayMs,
    int VirtualDelaySeconds,
    int FakeChannelCapacity,
    int AsserterLimit
);

public sealed record ProviderRunOptions(
    int BatchSize,
    int Concurrency,
    ErrorMode ErrorMode,
    string Format,
    string SourceType,
    string Table,
    string Delimiter,
    string Quote,
    bool Header,
    string Source,
    int TotalRows,
    int TimeoutSeconds = 30,
    bool KeepIdentity = false,
    bool CheckConstraints = false,
    string LineTerminator = "\\n"
);

public sealed record PollyRunOptions(
    string IntegrationMode,
    int Concurrency,
    int RetryCount,
    int HedgingDelayMs,
    int MaxAttempts,
    string ResultRetry,
    string ConversionMethod,
    int TimeoutSeconds
);
