using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Data;
using System.Net;
using System.Globalization;
using CsvHelper;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Rivulet.Core;
using Rivulet.Core.Observability;
using Rivulet.Core.Resilience;
using Rivulet.Csv;
using Rivulet.Diagnostics;
using Rivulet.Diagnostics.OpenTelemetry;
using Rivulet.Hosting;
using Rivulet.Http;
using Rivulet.IO;
using Rivulet.Pipeline;
using Rivulet.Polly;
using Rivulet.Sql;
using Rivulet.Testing;

namespace Rivulet.Lab.Services;

[CsvRecord]
internal sealed partial class LabCsvRow
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

/// <summary>
///     Runs a small built-in workload through the real Rivulet API for each demo screen.
///     The visual meters are deterministic; this exercise keeps the demo honest against the library.
/// </summary>
public static class DemoExecutor
{
    public static async Task RunAsync(string key, CancellationToken cancellationToken, CoreRunOptions? coreOptions = null)
    {
        try
        {
            await (key switch
            {
                "Core" => RunCoreAsync(cancellationToken, coreOptions ?? CoreRunOptions.Default),
                "Pipeline" => RunPipelineAsync(cancellationToken),
                "Csv" => RunCsvAsync(cancellationToken),
                "Http" => RunHttpAsync(cancellationToken),
                "IO" => RunIoAsync(cancellationToken),
                "Sql" => RunSqlAsync(cancellationToken),
                "Polly" => RunPollyAsync(cancellationToken),
                "Diagnostics" => RunDiagnosticsAsync(cancellationToken),
                "OpenTelemetry" => RunOpenTelemetryAsync(cancellationToken),
                "Hosting" => RunHostingAsync(cancellationToken),
                "Testing" => RunTestingAsync(cancellationToken),
                _ => Task.CompletedTask
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Stop / navigation cancelled the demo run.
        }
        catch
        {
            // Provider-less sample workloads must never take down the UI; surfaced failures are part of the visual demo.
        }
    }

    public static async Task RunCoreAsync(CancellationToken ct, CoreRunOptions o)
    {
        var options = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = Math.Clamp(o.MaxDegreeOfParallelism, 1, 64),
            ErrorMode = Enum.TryParse<ErrorMode>(o.ErrorMode, true, out var em) ? em : ErrorMode.BestEffort,
            MaxRetries = Math.Clamp(o.MaxRetries, 0, 20),
            BaseDelay = TimeSpan.FromMilliseconds(Math.Clamp(o.BaseDelayMs, 1, 10_000)),
            BackoffStrategy = Enum.TryParse<BackoffStrategy>(o.BackoffStrategy, true, out var bs) ? bs : BackoffStrategy.ExponentialJitter,
            PerItemTimeout = TimeSpan.FromSeconds(5),
            ChannelCapacity = Math.Clamp(o.ChannelCapacity, 1, 100_000),
            OrderedOutput = o.OrderedOutput,
            IsTransient = static ex => ex is IOException or HttpRequestException,
            OnStartItemAsync = static _ => ValueTask.CompletedTask,
            OnRetryAsync = static (_, _, _) => ValueTask.CompletedTask,
            OnErrorAsync = static (_, _) => ValueTask.FromResult(true),
            OnCompleteItemAsync = static _ => ValueTask.CompletedTask,
            OnThrottleAsync = static _ => ValueTask.CompletedTask,
            RateLimit = o.RateLimitEnabled
                ? new RateLimitOptions { TokensPerSecond = Math.Max(1, o.TokensPerSecond), BurstCapacity = Math.Max(1, o.BurstCapacity) }
                : null,
            CircuitBreaker = o.CircuitBreakerEnabled
                ? new CircuitBreakerOptions { FailureThreshold = Math.Clamp(o.FailureThreshold, 1, 1000), OpenTimeout = TimeSpan.FromSeconds(Math.Clamp(o.OpenTimeoutSeconds, 1, 3600)) }
                : null,
            AdaptiveConcurrency = o.AdaptiveEnabled
                ? new AdaptiveConcurrencyOptions { MinConcurrency = 1, MaxConcurrency = Math.Max(2, o.MaxDegreeOfParallelism), TargetLatency = TimeSpan.FromMilliseconds(100), MinSuccessRate = 0.95 }
                : null,
            Progress = new ProgressOptions
            {
                ReportInterval = TimeSpan.FromMilliseconds(100),
                OnProgress = static _ => ValueTask.CompletedTask
            },
            Metrics = new MetricsOptions
            {
                SampleInterval = TimeSpan.FromMilliseconds(100),
                OnMetricsSample = static _ => ValueTask.CompletedTask
            }
        };

        var items = Enumerable.Range(1, 48);
        async ValueTask<int> Work(int i, CancellationToken token)
        {
            await Task.Delay(8, token).ConfigureAwait(false);
            if (i % 19 == 0) throw new IOException("transient");
            if (i % 41 == 0) throw new InvalidOperationException("permanent");
            return i * 2;
        }

        if (o.Operator.StartsWith("ForEach", StringComparison.OrdinalIgnoreCase))
            await items.ForEachParallelAsync(async (i, token) => await Work(i, token).ConfigureAwait(false), options, ct).ConfigureAwait(false);
        else if (o.Operator.StartsWith("Batch", StringComparison.OrdinalIgnoreCase))
            _ = await items.BatchParallelAsync(
                Math.Max(2, Math.Min(10, o.MaxDegreeOfParallelism)),
                async (batch, token) =>
                {
                    var sum = 0;
                    foreach (var i in batch) sum += await Work(i, token).ConfigureAwait(false);
                    return sum;
                },
                options, ct).ConfigureAwait(false);
        else
            _ = await items.SelectParallelAsync(Work, options, ct).ConfigureAwait(false);
    }

    private static Task RunPipelineAsync(CancellationToken ct) => RunPipelineAsync(ct, "ResilientPipeline", 2);

    public static async Task RunPipelineAsync(CancellationToken ct, string name, int retries)
    {
        var pipeline = PipelineBuilder.Create<int>(string.IsNullOrWhiteSpace(name) ? "ResilientPipeline" : name)
            .SelectParallel(static (x, _) => ValueTask.FromResult(x * 2),
                new StageOptions { ParallelOptions = new ParallelOptionsRivulet { MaxDegreeOfParallelism = 4 } }, "FetchUrls")
            .SelectParallel(static (x, _) => ValueTask.FromResult(x + 1),
                new StageOptions { ParallelOptions = new ParallelOptionsRivulet { MaxDegreeOfParallelism = 2 } }, "ParseContent")
            .Batch(5)
            .SelectParallel(static (batch, _) => ValueTask.FromResult(batch.Sum()),
                new StageOptions { ParallelOptions = new ParallelOptionsRivulet { MaxDegreeOfParallelism = 2 } }, "SaveBatch");
        if (retries > 0) pipeline = pipeline.WithRetries(retries);
        await pipeline.Build().ExecuteAsync(Enumerable.Range(1, 24), ct).ConfigureAwait(false);
    }

    private static Task RunCsvAsync(CancellationToken ct) => RunCsvAsync(ct, 2, 1, true, true, true, "Invariant", 81920);

    public static async Task RunCsvAsync(CancellationToken ct, int concurrency, int retries, bool ordered, bool multiType, bool header, string culture, int bufferSize)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"rivulet-lab-csv-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        try
        {
            var files = new List<string>();
            for (var i = 0; i < 3; i++)
            {
                var path = Path.Combine(temp, $"orders-{i}.csv");
                await File.WriteAllTextAsync(path, "Id,Name\n1,Alpha\n2,Beta\n3,Gamma\n", ct).ConfigureAwait(false);
                files.Add(path);
            }

            var options = new CsvOperationOptions
            {
                Culture = culture switch { "en-US" => CultureInfo.GetCultureInfo("en-US"), "de-DE" => CultureInfo.GetCultureInfo("de-DE"), "fr-FR" => CultureInfo.GetCultureInfo("fr-FR"), _ => CultureInfo.InvariantCulture },
                ParallelOptions = new ParallelOptionsRivulet
                {
                    MaxDegreeOfParallelism = Math.Clamp(concurrency, 1, 16),
                    MaxRetries = Math.Clamp(retries, 0, 10),
                    OrderedOutput = ordered
                }
            };
            var reads = files.Select(static f => new RivuletCsvReadFile<LabCsvRow>(f, null)).ToList();
            if (multiType)
            {
                var grouped = await reads.ParseCsvParallelGroupedAsync(options, ct).ConfigureAwait(false);
                _ = grouped.Count;
            }
            else
            {
                _ = await reads.ParseCsvParallelAsync<LabCsvRow>(options, ct).ConfigureAwait(false);
            }
            _ = header; _ = bufferSize;
        }
        finally
        {
            TryDeleteDirectory(temp);
        }
    }

    private static Task RunHttpAsync(CancellationToken ct) => RunHttpAsync(ct, 4, 1, 50, false, true, true);

    public static async Task RunHttpAsync(CancellationToken ct, int concurrency, int retries, int rateLimit, bool downloadsMode, bool enableResume, bool validateContentLength)
    {
        using var handler = new LocalHttpHandler();
        using var client = new HttpClient(handler);
        var uris = Enumerable.Range(1, 6)
            .Select(static i => new Uri($"https://api.example.invalid/items/{i}"))
            .ToList();

        var options = new HttpOptions
        {
            ParallelOptions = new ParallelOptionsRivulet
            {
                MaxDegreeOfParallelism = Math.Clamp(concurrency, 1, 32),
                MaxRetries = Math.Clamp(retries, 0, 10),
                BaseDelay = TimeSpan.FromMilliseconds(10),
                IsTransient = static ex => ex is HttpRequestException,
                RateLimit = new RateLimitOptions { TokensPerSecond = Math.Max(1, rateLimit), BurstCapacity = Math.Max(1, rateLimit) }
            },
            RequestTimeout = TimeSpan.FromSeconds(5),
            RespectRetryAfterHeader = true
        };

        if (downloadsMode)
        {
            var root = Path.Combine(Path.GetTempPath(), $"rivulet-lab-http-{Guid.NewGuid():N}");
            Directory.CreateDirectory(root);
            try
            {
                var downloads = uris.Select((u, i) => (u, Path.Combine(root, $"item-{i + 1}.bin"))).ToList();
                _ = await downloads.DownloadParallelAsync(client, new StreamingDownloadOptions
                {
                    HttpOptions = options,
                    EnableResume = enableResume,
                    ValidateContentLength = validateContentLength,
                    OverwriteExisting = true
                }, ct).ConfigureAwait(false);
            }
            finally
            {
                TryDeleteDirectory(root);
            }
        }
        else
        {
            var responses = await uris.GetParallelAsync(client, options, ct).ConfigureAwait(false);
            foreach (var response in responses) response.Dispose();
        }
    }

    private static Task RunIoAsync(CancellationToken ct) => RunIoAsync(ct, 4, 2, true, true, "*.json");

    public static async Task RunIoAsync(CancellationToken ct, int concurrency, int retries, bool createDirectories, bool overwriteExisting, string pattern)
    {
        var root = Path.Combine(Path.GetTempPath(), $"rivulet-lab-io-{Guid.NewGuid():N}");
        var source = Path.Combine(root, "data");
        var destination = Path.Combine(root, "processed");
        Directory.CreateDirectory(source);
        try
        {
            for (var i = 0; i < 4; i++)
                await File.WriteAllTextAsync(Path.Combine(source, $"event-{i:000}.json"), $"{{\"id\":{i}}}", ct).ConfigureAwait(false);

            var options = new FileOperationOptions
            {
                OverwriteExisting = overwriteExisting,
                CreateDirectoriesIfNotExist = createDirectories,
                ParallelOptions = new ParallelOptionsRivulet
                {
                    MaxDegreeOfParallelism = Math.Clamp(concurrency, 1, 32),
                    MaxRetries = Math.Clamp(retries, 0, 10)
                }
            };

            _ = await DirectoryParallelExtensions.TransformDirectoryFilesParallelAsync(
                source, destination, string.IsNullOrWhiteSpace(pattern) ? "*.json" : pattern,
                static (_, content) => ValueTask.FromResult(content.Replace("\"id\"", "\"eventId\"")),
                SearchOption.TopDirectoryOnly, options, ct).ConfigureAwait(false);
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    private static Task RunSqlAsync(CancellationToken ct) => RunSqlAsync(ct, 5, 4, "BestEffort");

    public static async Task RunSqlAsync(CancellationToken ct, int commandTimeout, int concurrency, string errorMode)
    {
        var queries = new[]
        {
            "SELECT 14 AS Rows",
            "SELECT 27 AS Rows",
            "SELECT 42 AS Rows"
        };
        var options = new SqlOptions
        {
            CommandTimeout = Math.Clamp(commandTimeout, 1, 600),
            IsolationLevel = IsolationLevel.ReadCommitted,
            AutoManageConnection = true,
            ParallelOptions = new ParallelOptionsRivulet
            {
                MaxDegreeOfParallelism = Math.Clamp(concurrency, 1, 32),
                MaxRetries = 1,
                ErrorMode = Enum.TryParse<ErrorMode>(errorMode, true, out var em) ? em : ErrorMode.CollectAndContinue,
                IsTransient = static _ => true
            }
        };

        _ = await queries.ExecuteQueriesParallelAsync(
            static () => new FakeDbConnection(),
            static reader => reader.FieldCount > 0 ? Convert.ToInt32(reader.GetValue(0)) : 0,
            options, ct).ConfigureAwait(false);
    }

    public static Task RunSqlServerSimulatedAsync(CancellationToken ct, int batchSize, int concurrency) =>
        SimulatedProviderWorkloadAsync(ct, concurrency);
    public static Task RunPostgreSqlSimulatedAsync(CancellationToken ct, string format, int batchSize, int concurrency) =>
        SimulatedProviderWorkloadAsync(ct, concurrency);
    public static Task RunMySqlSimulatedAsync(CancellationToken ct, string source, int batchSize, int concurrency) =>
        SimulatedProviderWorkloadAsync(ct, concurrency);

    private static async Task SimulatedProviderWorkloadAsync(CancellationToken ct, int concurrency)
    {
        await Enumerable.Range(1, 16).SelectParallelAsync(static async (i, token) =>
        {
            await Task.Delay(5, token).ConfigureAwait(false);
            return i;
        }, new ParallelOptionsRivulet { MaxDegreeOfParallelism = Math.Clamp(concurrency, 1, 32), ErrorMode = ErrorMode.CollectAndContinue }, ct).ConfigureAwait(false);
    }

    private static Task RunPollyAsync(CancellationToken ct) => RunPollyAsync(ct, 4, 2);

    public static async Task RunPollyAsync(CancellationToken ct, int concurrency, int retries)
    {
        var baseOptions = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = Math.Clamp(concurrency, 1, 32),
            MaxRetries = Math.Clamp(retries, 0, 20),
            BaseDelay = TimeSpan.FromMilliseconds(10)
        };
        var pipeline = baseOptions.ToPollyRetryPipeline();
        _ = await Enumerable.Range(1, 12).SelectParallelWithPolicyAsync(
            static async (i, token) =>
            {
                await Task.Delay(4, token).ConfigureAwait(false);
                return i * 3;
            },
            pipeline, baseOptions, ct).ConfigureAwait(false);
    }

    private static Task RunDiagnosticsAsync(CancellationToken ct) =>
        RunDiagnosticsAsync(ct, 120, 8, 5, true, true, true, true, true, 10, 10, 1000);

    public static async Task RunDiagnosticsAsync(CancellationToken ct, int items, int concurrency, double failureRate, bool console, bool file, bool json, bool prometheus, bool aggregator, int aggregationWindowSeconds, double maxErrorRate, int maxFailureCount)
    {
        using var builder = new DiagnosticsBuilder();
        PrometheusExporter? exporter = null;
        if (console) builder.AddConsoleListener(useColors: false);
        if (file) builder.AddFileListener(Path.Combine(Path.GetTempPath(), $"rivulet-lab-{Guid.NewGuid():N}.log"), 1024 * 1024);
        if (json) builder.AddStructuredLogListener(static _ => { });
        if (prometheus) builder.AddPrometheusExporter(out exporter);
        if (aggregator) builder.AddMetricsAggregator(TimeSpan.FromSeconds(Math.Clamp(aggregationWindowSeconds, 1, 60)), static _ => { });
        if (prometheus && exporter is not null)
            builder.AddHealthCheck(exporter, new RivuletHealthCheckOptions { ErrorRateThreshold = Math.Max(0.01, maxErrorRate / 100.0), FailureCountThreshold = Math.Max(1, maxFailureCount) });
        builder.Build();

        var failEvery = Math.Max(2, (int)Math.Round(100.0 / Math.Max(1, failureRate)));
        await Enumerable.Range(1, Math.Clamp(items, 1, 500)).SelectParallelAsync(
            async (i, token) =>
            {
                await Task.Delay(2, token).ConfigureAwait(false);
                if (failureRate > 0 && i % failEvery == 0) throw new IOException("injected fault");
                return i;
            },
            new ParallelOptionsRivulet
            {
                MaxDegreeOfParallelism = Math.Clamp(concurrency, 1, 32),
                MaxRetries = 1,
                ErrorMode = ErrorMode.BestEffort,
                IsTransient = static _ => true
            },
            ct).ConfigureAwait(false);

        _ = exporter?.Export();
    }

    private static Task RunOpenTelemetryAsync(CancellationToken ct) =>
        RunOpenTelemetryAsync(ct, "FetchUrls", 120, 8, true, true, true, true);

    public static async Task RunOpenTelemetryAsync(CancellationToken ct, string operation, int items, int concurrency, bool tracing, bool retryEvents, bool circuitEvents, bool adaptiveEvents)
    {
        var baseOptions = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = Math.Clamp(concurrency, 1, 32),
            MaxRetries = retryEvents ? 1 : 0,
            BaseDelay = TimeSpan.FromMilliseconds(10),
            IsTransient = static _ => true
        };
        var options = tracing
            ? baseOptions.WithOpenTelemetryTracingAndRetries(string.IsNullOrWhiteSpace(operation) ? "FetchUrls" : operation, retryEvents)
            : baseOptions;

        await Enumerable.Range(0, Math.Clamp(items, 1, 500)).SelectParallelAsync(
            static async (i, token) =>
            {
                await Task.Delay(2, token).ConfigureAwait(false);
                return i;
            },
            options, ct).ConfigureAwait(false);

        using var metrics = new RivuletMetricsExporter();
        _ = circuitEvents; _ = adaptiveEvents;
    }

    private static Task RunHostingAsync(CancellationToken ct) => RunHostingAsync(ct, "HighThroughput");

    public static Task RunHostingAsync(CancellationToken ct, string profile)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Rivulet:HighThroughput:MaxDegreeOfParallelism"] = "50",
                ["Rivulet:HighThroughput:ErrorMode"] = "CollectAndContinue",
                ["Rivulet:HighThroughput:RateLimit:TokensPerSecond"] = "500",
                ["Rivulet:HighThroughput:RateLimit:BurstCapacity"] = "1000",
                ["Rivulet:LowLatency:MaxDegreeOfParallelism"] = "12",
                ["Rivulet:LowLatency:ErrorMode"] = "FailFast",
                ["Rivulet:LowLatency:RateLimit:TokensPerSecond"] = "100",
                ["Rivulet:LowLatency:RateLimit:BurstCapacity"] = "100"
            })
            .Build();

        var name = profile == "LowLatency" ? "LowLatency" : "HighThroughput";
        var services = new ServiceCollection();
        services.AddRivulet(name, configuration);
        services.AddSingleton<PrometheusExporter>();
        services.AddHealthChecks().AddCheck<RivuletHealthCheck>("rivulet");
        using var provider = services.BuildServiceProvider();
        _ = provider.GetRequiredService<IOptionsMonitor<ParallelOptionsRivulet>>().Get(name);
        return Task.CompletedTask;
    }

    private static Task RunTestingAsync(CancellationToken ct) =>
        RunTestingAsync(ct, 100, 5, 0.3, 50, 10, 10, 5);

    public static async Task RunTestingAsync(CancellationToken ct, int items, int maxConcurrency, double failureRate, int artificialDelayMs, int virtualDelaySeconds, int fakeChannelCapacity, int asserterLimit)
    {
        using var time = new VirtualTimeProvider();
        var virtualDelay = TimeSpan.FromSeconds(Math.Clamp(virtualDelaySeconds, 1, 3600));
        var delay = time.CreateDelay(virtualDelay);
        time.AdvanceTime(virtualDelay);
        await delay.ConfigureAwait(false);

        var chaos = new ChaosInjector(Math.Clamp(failureRate, 0, 1), TimeSpan.FromMilliseconds(Math.Clamp(artificialDelayMs, 0, 5000)));
        for (var i = 0; i < Math.Min(5, Math.Max(1, items)); i++)
        {
            try
            {
                await chaos.ExecuteAsync(() => Task.FromResult(i), ct).ConfigureAwait(false);
            }
            catch (ChaosException)
            {
                // Expected injected fault.
            }
        }

        var asserter = new ConcurrencyAsserter();
        using (asserter.Enter())
        {
            _ = maxConcurrency;
        }
        _ = asserter.MaxConcurrency <= Math.Max(1, asserterLimit);

        using var channel = new FakeChannel<int>(Math.Max(1, fakeChannelCapacity));
        await channel.WriteAsync(1, ct).ConfigureAwait(false);
        await channel.ReadAsync(ct).ConfigureAwait(false);
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, true);
        }
        catch
        {
            // Best-effort temp cleanup.
        }
    }

    private sealed class LocalHttpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"ok\":true}"),
                RequestMessage = request
            });
    }

    // Minimal in-memory ADO.NET provider so the generic SQL demo exercises Rivulet.Sql without a database.
    private sealed class FakeDbConnection : IDbConnection
    {
        [AllowNull]
        public string ConnectionString { get => _connectionString; set => _connectionString = value ?? string.Empty; }
        private string _connectionString = string.Empty;
        public int ConnectionTimeout => 30;
        public string Database => "RivuletLab";
        public ConnectionState State { get; private set; } = ConnectionState.Closed;
        public IDbTransaction BeginTransaction() => throw new NotSupportedException();
        public IDbTransaction BeginTransaction(IsolationLevel il) => throw new NotSupportedException();
        public void ChangeDatabase(string databaseName) { }
        public void Close() => State = ConnectionState.Closed;
        public IDbCommand CreateCommand() => new FakeDbCommand { Connection = this };
        public void Open() => State = ConnectionState.Open;
        public void Dispose() => Close();
    }

    private sealed class FakeDbCommand : IDbCommand
    {
        [AllowNull]
        public string CommandText { get => _commandText; set => _commandText = value ?? string.Empty; }
        private string _commandText = string.Empty;
        public int CommandTimeout { get; set; }
        public CommandType CommandType { get; set; }
        public IDbConnection? Connection { get; set; }
        public IDataParameterCollection Parameters { get; } = new FakeParameterCollection();
        public IDbTransaction? Transaction { get; set; }
        public UpdateRowSource UpdatedRowSource { get; set; }
        public bool DesignTimeVisible { get; set; }
        public void Cancel() { }
        public IDbDataParameter CreateParameter() => new FakeDbParameter();
        public void Dispose() { }
        public int ExecuteNonQuery() => 1;
        public IDataReader ExecuteReader() => new FakeDbReader();
        public IDataReader ExecuteReader(CommandBehavior behavior) => new FakeDbReader();
        public object? ExecuteScalar() => 14;
        public void Prepare() { }
    }

    private sealed class FakeDbParameter : IDbDataParameter
    {
        public DbType DbType { get; set; }
        public ParameterDirection Direction { get; set; } = ParameterDirection.Input;
        public bool IsNullable => true;
        [AllowNull]
        public string ParameterName { get => _parameterName; set => _parameterName = value ?? string.Empty; }
        private string _parameterName = string.Empty;
        [AllowNull]
        public string SourceColumn { get => _sourceColumn; set => _sourceColumn = value ?? string.Empty; }
        private string _sourceColumn = string.Empty;
        public DataRowVersion SourceVersion { get; set; }
        public object? Value { get; set; }
        public byte Precision { get; set; }
        public byte Scale { get; set; }
        public int Size { get; set; }
    }

    private sealed class FakeParameterCollection : ArrayList, IDataParameterCollection
    {
        public object this[string parameterName]
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        public bool Contains(string parameterName) => false;
        public int IndexOf(string parameterName) => -1;
        public void RemoveAt(string parameterName) { }
    }

    private sealed class FakeDbReader : IDataReader
    {
        private bool _read;
        public int Depth => 0;
        public bool IsClosed => false;
        public int RecordsAffected => 0;
        public int FieldCount => 1;
        public object this[int i] => 14;
        public object this[string name] => 14;
        public void Close() { }
        public void Dispose() { }
        public DataTable? GetSchemaTable() => null;
        public bool NextResult() => false;
        public bool Read() => _read ? false : (_read = true);
        public bool GetBoolean(int i) => true;
        public byte GetByte(int i) => 14;
        public long GetBytes(int i, long fieldOffset, byte[]? buffer, int bufferoffset, int length) => 0;
        public char GetChar(int i) => '1';
        public long GetChars(int i, long fieldoffset, char[]? buffer, int bufferoffset, int length) => 0;
        public IDataReader GetData(int i) => this;
        public string GetDataTypeName(int i) => "Int32";
        public DateTime GetDateTime(int i) => DateTime.UnixEpoch;
        public decimal GetDecimal(int i) => 14;
        public double GetDouble(int i) => 14;
        public Type GetFieldType(int i) => typeof(int);
        public float GetFloat(int i) => 14;
        public Guid GetGuid(int i) => Guid.Empty;
        public short GetInt16(int i) => 14;
        public int GetInt32(int i) => 14;
        public long GetInt64(int i) => 14;
        public string GetName(int i) => "Rows";
        public int GetOrdinal(string name) => 0;
        public string GetString(int i) => "14";
        public object GetValue(int i) => 14;
        public int GetValues(object[] values) { if (values.Length > 0) values[0] = 14; return 1; }
        public bool IsDBNull(int i) => false;
    }
}

public sealed record CoreRunOptions(
    int MaxDegreeOfParallelism, int MaxRetries, int BaseDelayMs, string BackoffStrategy, string ErrorMode,
    bool RateLimitEnabled, double TokensPerSecond, int BurstCapacity,
    bool CircuitBreakerEnabled, int FailureThreshold, int OpenTimeoutSeconds,
    bool OrderedOutput, int ChannelCapacity, bool AdaptiveEnabled, string Operator)
{
    public static CoreRunOptions Default { get; } = new(8, 2, 25, "ExponentialJitter", "BestEffort", true, 500, 100, true, 10, 1, false, 1024, false, "SelectParallelAsync");
}
