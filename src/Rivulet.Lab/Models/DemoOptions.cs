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
        3,
        200,
        BackoffStrategy.ExponentialJitter,
        ErrorMode.CollectAndContinue,
        true,
        100,
        200,
        true,
        5,
        30,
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

internal static class PipelinePresets
{
    public static readonly PipelineRunOptions Resilient = new(
        DemoSpec.DefaultPipelineName,
        [
            new("FetchUrls", "SelectParallel", 8),
            new("ParseContent", "SelectParallel", 4),
            new("Batch", "Batch", 5),
            new("SaveBatch", "SelectParallel", 2)
        ],
        "ExecuteAsync",
        2,
        5,
        100,
        100
    );

    public static readonly PipelineRunOptions Streaming = new(
        "StreamingPipeline",
        [
            new("FetchUrls", "SelectParallel", 8),
            new("ParseContent", "SelectParallel", 4),
            new("BatchSelect", "BatchSelectParallel", 5),
            new("SaveBatch", "SelectParallel", 2)
        ],
        "ExecuteStreamAsync",
        1,
        5,
        50,
        64
    );

    public static readonly PipelineRunOptions BatchIngest = new(
        "BatchIngest",
        [
            new("FetchUrls", "SelectParallel", 8),
            new("Batch", "Batch", 20),
            new("SaveBatch", "SelectParallel", 4)
        ],
        "ExecuteAsync",
        0,
        10,
        200,
        256
    );

    public static readonly IReadOnlyList<PipelineRunOptions> All = [Resilient, Streaming, BatchIngest];

    public static PipelineRunOptions For(string? name) =>
        All.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.Ordinal)) ?? Resilient;
}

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
)
{
    internal static CsvRunOptions Default { get; } = new(
        4,
        3,
        true,
        true,
        true,
        DemoSpec.DefaultCsvCulture,
        DemoSpec.DefaultCsvEncoding,
        81920,
        ErrorMode.CollectAndContinue,
        "Transform"
    );
}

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
)
{
    internal static HttpRunOptions Default { get; } = new(
        6,
        3,
        50,
        false,
        true,
        true,
        DemoSpec.DefaultHttpClientName,
        DemoSpec.DefaultHttpEndpoints,
        DemoSpec.DefaultHttpRetriableStatuses,
        DemoSpec.DefaultDownloadFolder
    );
}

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
)
{
    internal static IoRunOptions Default { get; } = new(
        "Transform",
        4,
        2,
        true,
        true,
        "*.json",
        "data/",
        "processed/",
        true
    );
}

public sealed record SqlRunOptions(
    string Provider,
    string Mode,
    int CommandTimeout,
    int Concurrency,
    string Isolation,
    bool UseTransaction,
    ErrorMode ErrorMode
)
{
    internal static SqlRunOptions Default { get; } = new(
        "SQLite",
        "Queries",
        30,
        8,
        "ReadCommitted",
        true,
        ErrorMode.CollectAndContinue
    );
}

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
)
{
    internal static DiagnosticsRunOptions Default { get; } = new(
        DemoSpec.DiagnosticsItems,
        DemoSpec.DiagnosticsConcurrency,
        DemoSpec.DiagnosticsFailureRate,
        true,
        true,
        true,
        true,
        true,
        DemoSpec.DiagnosticsAggregationWindowSeconds,
        DemoSpec.DiagnosticsMaxErrorRate,
        DemoSpec.DiagnosticsMaxFailureCount,
        DemoSpec.DefaultMetricsLogPath,
        DemoSpec.DiagnosticsRotateMb,
        DemoSpec.DefaultMetricsJsonPath,
        DemoSpec.DiagnosticsPollIntervalMs
    );
}

public sealed record OpenTelemetryRunOptions(
    string Operation,
    string ExportTarget,
    bool Tracing,
    bool RetryEvents,
    bool CircuitEvents,
    bool AdaptiveEvents,
    int Items,
    int Concurrency
)
{
    internal static OpenTelemetryRunOptions Default { get; } = new(
        DemoSpec.DefaultOtelOperation,
        DemoSpec.DefaultOtelExportTarget,
        true,
        true,
        true,
        true,
        DemoSpec.OtelItems,
        DemoSpec.OtelConcurrency
    );
}

public sealed record HostingRunOptions(
    string Profile,
    string WorkerService,
    string ConfigurationSource,
    bool ReloadOnChange
)
{
    internal static HostingRunOptions Default { get; } = new(
        DemoSpec.DefaultHostingProfile,
        DemoSpec.DefaultHostingWorkerService,
        DemoSpec.DefaultHostingConfigurationSource,
        true
    );
}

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

internal sealed record TestingScenarioPreset(
    string Scenario,
    int Items,
    int MaxConcurrency,
    double FailureRate,
    int ArtificialDelayMs,
    int VirtualDelaySeconds,
    int FakeChannelCapacity,
    int AsserterLimit
)
{
    public TestingRunOptions ToOptions() => new(
        Scenario,
        Items,
        MaxConcurrency,
        FailureRate,
        ArtificialDelayMs,
        VirtualDelaySeconds,
        FakeChannelCapacity,
        AsserterLimit
    );
}

internal static class TestingScenarios
{
    public static readonly TestingScenarioPreset RetryWithVirtualTime = new(
        DemoSpec.DefaultTestingScenario,
        100,
        5,
        0.3,
        50,
        10,
        10,
        5
    );

    public static readonly TestingScenarioPreset ChaosFailureStorm = new(
        "Chaos failure storm",
        100,
        8,
        0.7,
        100,
        10,
        10,
        8
    );

    public static readonly TestingScenarioPreset BoundedChannelBackpressure = new(
        "Bounded channel backpressure",
        100,
        8,
        0.1,
        10,
        10,
        3,
        8
    );

    public static readonly IReadOnlyList<TestingScenarioPreset> All =
        [RetryWithVirtualTime, ChaosFailureStorm, BoundedChannelBackpressure];

    public static TestingScenarioPreset For(string? name) =>
        All.FirstOrDefault(s => string.Equals(s.Scenario, name, StringComparison.Ordinal)) ?? RetryWithVirtualTime;
}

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
)
{
    internal static PollyRunOptions Default { get; } = new(
        "Hedging",
        8,
        3,
        100,
        2,
        "HTTP 429",
        "ToPollyRetryPipeline",
        2
    );
}

public sealed record HostingProfile(
    string Name,
    int MaxDegreeOfParallelism,
    string ErrorMode,
    int TokensPerSecond,
    int BurstCapacity
);

internal static class HostingProfiles
{
    public static readonly HostingProfile HighThroughput = new(
        DemoSpec.DefaultHostingProfile,
        50,
        nameof(ErrorMode.CollectAndContinue),
        500,
        1000
    );

    public static readonly HostingProfile LowLatency = new(
        "LowLatency",
        12,
        nameof(ErrorMode.FailFast),
        100,
        100
    );

    public static HostingProfile For(string? name) =>
        string.Equals(name, LowLatency.Name, StringComparison.Ordinal) ? LowLatency : HighThroughput;
}
