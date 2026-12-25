using System.Globalization;
using System.Reflection;
using Rivulet.Core;

namespace Rivulet.Lab.Models;

public sealed record PackageInfo(
    string Key,
    string NavLabel,
    string Title,
    string PackageName,
    string Description,
    string Group
);

public sealed record PackageGroup(string Name, IReadOnlyList<PackageInfo> Packages);

internal static class PackageCatalog
{
    public static readonly PackageInfo Core = new(
        "Core",
        "Core",
        "Core",
        "Rivulet.Core",
        "Channel-bounded parallel operators with jittered retries, token-bucket rate limits, circuit breakers, and AIMD adaptive concurrency.",
        "Core"
    );

    public static readonly IReadOnlyList<PackageInfo> All =
    [
        Core,
        new("Csv",
            "CSV",
            "CSV",
            "Rivulet.Csv",
            "Parallel CSV parsing, schema validation, and streaming writes via CsvHelper.",
            "Data & I/O"
        ),
        new("Http",
            "HTTP",
            "HTTP",
            "Rivulet.Http",
            "Bounded HttpClient dispatch, Retry-After respect, and resumable range downloads.",
            "Data & I/O"
        ),
        new("IO",
            "File I/O",
            "File I/O",
            "Rivulet.IO",
            "Concurrent file transforms, directory scans, and atomic temp-file swaps.",
            "Data & I/O"
        ),
        new("Sql",
            "SQL (ADO.NET)",
            "SQL (ADO.NET)",
            "Rivulet.Sql",
            "Pool-aware queries & batched commands",
            "Databases"
        ),
        new("SqlServer",
            "SQL Server",
            "SQL Server",
            "Rivulet.Sql.SqlServer",
            "Parallel SqlBulkCopy & deadlock retries",
            "Databases"
        ),
        new("PostgreSql",
            "PostgreSQL",
            "PostgreSQL",
            "Rivulet.Sql.PostgreSql",
            "Npgsql binary COPY & 40001 retries",
            "Databases"
        ),
        new("MySql",
            "MySQL",
            "MySQL",
            "Rivulet.Sql.MySql",
            "MySqlBulkCopy & transient error handling",
            "Databases"
        ),
        new("Pipeline",
            "Pipeline",
            "Pipeline",
            "Rivulet.Pipeline",
            "Multi-stage fluent pipelines with stage-level backpressure.",
            "Composition"
        ),
        new("Polly",
            "Polly",
            "Polly",
            "Rivulet.Polly",
            "Attach Polly v8 ResiliencePipeline policies per worker item.",
            "Composition"
        ),
        new("Diagnostics",
            "Diagnostics",
            "Diagnostics",
            "Rivulet.Diagnostics",
            "EventCounters, Prometheus /metrics export, and health probes.",
            "Observability"
        ),
        new("OpenTelemetry",
            "OpenTelemetry",
            "OpenTelemetry",
            "Rivulet.Diagnostics.OpenTelemetry",
            "Distributed Activity spans and Meter histograms per operator.",
            "Observability"
        ),
        new("Hosting",
            "Hosting",
            "Hosting",
            "Rivulet.Hosting",
            "BackgroundService workers with graceful drain on SIGTERM.",
            "Runtime"
        ),
        new("Testing",
            "Testing",
            "Testing",
            "Rivulet.Testing",
            "VirtualTimeProvider, ChaosInjector, and deterministic assertions.",
            "Runtime"
        )
    ];

    /// <summary>Non-featured packages grouped in catalog order (Core is presented separately).</summary>
    public static readonly IReadOnlyList<PackageGroup> Groups =
        All.Where(static p => !string.Equals(p.Key, Core.Key, StringComparison.Ordinal))
            .GroupBy(static p => p.Group)
            .Select(static g => new PackageGroup(g.Key, g.ToList()))
            .ToList();

    private static readonly IReadOnlyList<string> SupportedFrameworks = ["net10.0", "net11.0"];

    public static string SupportedFrameworksText => string.Join(" / ", SupportedFrameworks);

    /// <summary>Scenario names exercised by the featured Core workbench.</summary>
    public static readonly IReadOnlyList<string> CoreScenarios =
    [
        "Retry storm",
        "Basic parallel map",
        "Rate limit (token bucket)",
        "Circuit breaker",
        "Adaptive concurrency (AIMD)",
        "Streaming backpressure",
        "Ordered output",
        "Error modes & fallback"
    ];

    private static string Version { get; } = ReadVersion();

    public static string VersionLabel => "v" + Version;

    public static PackageInfo? Find(string key) =>
        All.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));

    internal static string TrimVersion(string? informational)
    {
        if (string.IsNullOrWhiteSpace(informational))
            return string.Empty;

        var metadata = informational.IndexOf('+');
        return metadata >= 0 ? informational[..metadata] : informational;
    }

    private static string ReadVersion()
    {
        var assembly = typeof(ParallelOptionsRivulet).Assembly;
        var informational = TrimVersion(assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
        if (!string.IsNullOrWhiteSpace(informational))
            return informational;

        var version = assembly.GetName().Version;
        return version is null
            ? "0.0.0"
            : string.Create(CultureInfo.InvariantCulture, $"{version.Major}.{version.Minor}.{version.Build}");
    }
}
