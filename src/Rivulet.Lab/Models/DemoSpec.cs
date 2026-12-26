using System.Globalization;
using System.Text;

namespace Rivulet.Lab.Models;

/// <summary>
///     Workload parameters shared by the UI simulation and <c>DemoExecutor</c> so the displayed
///     configuration and the real library call cannot drift apart.
/// </summary>
internal static class DemoSpec
{
    // Core
    public const int CoreItems = 120;
    public const int CoreFailEveryTransient = 6;
    public const int CoreFailEveryPermanent = 41;
    public const int CoreWorkDelayMs = 8;
    public const int CoreAdaptiveTargetLatencyMs = 100;
    public const double CoreAdaptiveMinSuccessRate = 0.95;
    public const int CoreReportIntervalMs = 100;

    // Pipeline
    public const int PipelineItems = 240;
    public const int PipelineStageDelayMs = 2;
    public const int PipelineFailEvery = 41;
    public const int PipelineRetryDelayMs = 10;
    public const int PipelineCircuitOpenSeconds = 5;
    public const string DefaultPipelineName = "ResilientPipeline";

    // CSV
    public const int CsvFileCount = 4;
    public const int CsvRowsPerFile = 3000;
    public const int CsvTotalRows = CsvFileCount * CsvRowsPerFile;
    public const string DefaultCsvCulture = "Invariant";
    public const string DefaultCsvEncoding = "UTF-8";

    // HTTP
    public const int HttpFileCount = 6;
    public const int HttpDownloadPayloadRepeats = 1024;
    public const int HttpRetryBaseDelayMs = 10;
    public const int HttpClientTimeoutSeconds = 10;
    public const int HttpTimeoutPaddingMs = 1000;
    public const int HttpRetryAfterSeconds429 = 1;
    public const int HttpRetryAfterSeconds503 = 0;
    public const string DefaultHttpClientName = "api";
    public const string DefaultHttpEndpoints = "/items/1..6";
    public const string DefaultHttpRetriableStatuses = "408, 429, 5xx";
    public const string DefaultDownloadFolder = "downloads/";

    // IO
    public const int IoFileCount = 24;
    public const int IoSharingFaultFile = 9;

    // SQL
    public const int SqlStatementCount = 40;
    public const int SqlBulkBatchSize = 25;
    public const int SqlBulkRowCount = 100;
    // Synthetic CSV row size used only to render the simulated MySqlBulkLoader file sizes.
    public const int MySqlCsvBytesPerRow = 168;
    public const int SqlServerTotalRows = 100_000;
    public const int PostgreSqlTotalRows = 100_000;
    public const int MySqlTotalRows = 50_000;
    public const int SqlProviderBatchSize = 5000;
    public const int ProviderBaseDelayMs = 4;
    public const int ProviderOptionPenaltyMs = 1;
    public const int ProviderMaxConcurrencyPenaltyMs = 4;
    public const int ProviderMaxDelayMs = 20;
    public const int ProviderFailingBatchIndex = 1;
    public const int MySqlFileCount = 8;

    // Diagnostics
    public const int DiagnosticsItems = 120;
    public const int DiagnosticsConcurrency = 8;
    public const double DiagnosticsFailureRate = 5;
    public const int DiagnosticsAggregationWindowSeconds = 10;
    public const double DiagnosticsMaxErrorRate = 10;
    public const int DiagnosticsMaxFailureCount = 1000;
    public const string DefaultMetricsLogPath = "metrics.log";
    public const int DiagnosticsRotateMb = 10;
    public const string DefaultMetricsJsonPath = "metrics.json";
    public const int DiagnosticsPollIntervalMs = 1000;
    public const int DiagnosticsWorkDelayMs = 2;
    public const int DiagnosticsMaxItems = 10_000;
    public const int DiagnosticsMaxConcurrency = 64;

    // OpenTelemetry
    public const int OtelItems = 120;
    public const int OtelConcurrency = 8;
    public const int OtelRetryEvery = 10;
    public const int OtelErrorEvery = 47;
    public const string DefaultOtelOperation = "FetchUrls";
    public const string DefaultOtelExportTarget = "OTLP · localhost:4317";
    public const int OtelWorkDelayMs = 2;
    public const int OtelBaseDelayMs = 10;
    public const int OtelAdaptiveTargetLatencyMs = 2;
    public const int OtelAdaptiveSampleIntervalMs = 10;
    public const int OtelCircuitOpenMs = 40;

    // Hosting
    public const int HostingShutdownTimeoutSeconds = 30;
    public const double HostingErrorRateThresholdPercent = 10;
    public const int HostingUnhealthyFailureThreshold = 10;
    public const int HostingRunMs = 60;
    public const int HostingDrainTimeoutSeconds = 2;
    public const int HostingItemCount = 60;
    public const int HostingItemDelayMs = 1;
    public const string DefaultHostingProfile = "HighThroughput";
    public const string DefaultHostingWorkerService = "ParallelWorkerService<DataItem, ProcessedItem>";
    public const string DefaultHostingConfigurationSource = "appsettings.json";

    // Testing
    public const string DefaultTestingScenario = "Retry with virtual time";

    // Polly
    public const int PollyItems = 16;
    public const int PollyBaseDelayMs = 10;
    public const int PollyRetryDelayMs = 15;
    public const int PollyResultWorkDelayMs = 3;
    public const int PollyConvertWorkDelayMs = 4;
    public const int PollySlowFetchLongMs = 15;
    public const int PollySlowFetchShortMs = 4;

    public static string CsvInputFileName(int index) => $"orders-2025-q{index}.csv";
    public static string CsvOutputFileName(string prefix, int index) => $"{prefix}-q{index}.csv";
    public static string HttpDownloadPath(int index) => $"/downloads/file-{index}.bin";
    public static string HttpDownloadFileName(int index) => $"file-{index}.bin";
    public static string IoFileName(int index, string extension) => $"event-{index:000}{extension}";

    public static string SqlTableName(string? provider) => provider switch
    {
        "SQL Server" => "SqlServerOrders",
        "PostgreSQL" => "PostgresOrders",
        "MySQL" => "MySqlOrders",
        _ => "Orders"
    };

    public static Encoding ResolveCsvEncoding(string? name) => name switch
    {
        "UTF-8 BOM" => new UTF8Encoding(true),
        "ASCII" => Encoding.ASCII,
        "Latin1" => Encoding.Latin1,
        _ => new UTF8Encoding(false)
    };

    public static string CsvEncodingExpression(string? name) => name switch
    {
        "UTF-8 BOM" => "new UTF8Encoding(true)",
        "ASCII" => "Encoding.ASCII",
        "Latin1" => "Encoding.Latin1",
        _ => "new UTF8Encoding(false)"
    };

    public static CultureInfo ResolveCsvCulture(string? name) => name switch
    {
        "en-US" => CultureInfo.GetCultureInfo("en-US"),
        "de-DE" => CultureInfo.GetCultureInfo("de-DE"),
        "fr-FR" => CultureInfo.GetCultureInfo("fr-FR"),
        _ => CultureInfo.InvariantCulture
    };

    public static string CsvCultureExpression(string? name) =>
        string.IsNullOrWhiteSpace(name) || name == DefaultCsvCulture
            ? "CultureInfo.InvariantCulture"
            : $"CultureInfo.GetCultureInfo(\"{name}\")";
}
