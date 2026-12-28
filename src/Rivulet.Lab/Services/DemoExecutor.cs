using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using CsvHelper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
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
using Rivulet.Lab.Models;
using Rivulet.Pipeline;
using Rivulet.Polly;
using Rivulet.Sql;
using Rivulet.Testing;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;
using WireMock.Settings;
using WireMock.Types;
using WireMock.Util;
using Polly;

namespace Rivulet.Lab.Services;

[CsvRecord]
internal sealed partial class LabCsvOrder
{
    // Indexes let the reader map columns when the files have no header.
    [CsvColumn(Index = 0)]
    public int Id { get; private set; }

    [CsvColumn(Index = 1)]
    public string Name { get; private set; } = string.Empty;

    [CsvColumn(Index = 2)]
    public decimal Amount { get; private set; }
}

[CsvRecord]
internal sealed partial class LabCsvEnriched
{
    [CsvColumn(Index = 0)]
    public int Id { get; set; }

    [CsvColumn(Index = 1)]
    public string Name { get; set; } = string.Empty;

    [CsvColumn(Index = 2)]
    public decimal Amount { get; set; }

    // The source files have no segment; multi-type parsing reads them as this type too.
    [CsvColumn(Index = 3, Optional = true)]
    public string Segment { get; set; } = string.Empty;
}

/// <summary>
///     Runs a small built-in workload through the real Rivulet API for each demo screen.
/// </summary>
internal static class DemoExecutor
{
    internal const int HttpRequestTimeoutMs = 2000;

    internal static async Task RunAsync(
        string key,
        CancellationToken cancellationToken,
        CoreRunOptions? coreOptions = null,
        DemoRunMonitor? monitor = null
    )
    {
        monitor ??= new DemoRunMonitor();
        try
        {
            await (key switch
            {
                "Core" => RunCoreAsync(cancellationToken, coreOptions ?? CoreRunOptions.Default, monitor),
                "Pipeline" => RunPipelineAsync(cancellationToken, PipelinePresets.Resilient, monitor),
                "Csv" => RunCsvAsync(cancellationToken, CsvRunOptions.Default, monitor),
                "Http" => RunHttpAsync(cancellationToken, HttpRunOptions.Default, monitor),
                "IO" => RunIoAsync(cancellationToken, IoRunOptions.Default, monitor),
                "Sql" => RunSqlAsync(cancellationToken, SqlRunOptions.Default, monitor),
                "Polly" => RunPollyAsync(cancellationToken, PollyRunOptions.Default, monitor),
                "Diagnostics" => RunDiagnosticsAsync(cancellationToken, DiagnosticsRunOptions.Default, monitor),
                "OpenTelemetry" => RunOpenTelemetryAsync(cancellationToken, OpenTelemetryRunOptions.Default, monitor),
                "Hosting" => RunHostingAsync(cancellationToken, HostingRunOptions.Default, monitor),
                "Testing" => RunTestingAsync(cancellationToken, TestingScenarios.RetryWithVirtualTime.ToOptions(), monitor),
                _ => Task.CompletedTask
            }).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException || cancellationToken.IsCancellationRequested)
        {
            // Stop / navigation canceled the demo run; collecting error modes wrap the cancellation in an AggregateException.
        }
        catch (Exception ex)
        {
            // Provider-less sample workloads must never take down the UI; surfaced failures are part of the visual demo.
            monitor.MarkFailed(ex);
        }
    }

    // ── Core ─────────────────────────────────────────────────────────────────

    internal static async Task RunCoreAsync(CancellationToken ct, CoreRunOptions o, DemoRunMonitor? monitor = null)
    {
        monitor ??= new DemoRunMonitor();
        var options = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = DemoLimits.Clamp(o.MaxDegreeOfParallelism, DemoLimits.MinConcurrency, DemoLimits.CoreMaxConcurrency),
            ErrorMode = o.ErrorMode,
            MaxRetries = DemoLimits.Clamp(o.MaxRetries, 0, DemoLimits.MaxRetries),
            BaseDelay = TimeSpan.FromMilliseconds(DemoLimits.Clamp(o.BaseDelayMs, DemoLimits.BaseDelayMinMs, DemoLimits.BaseDelayMaxMs)),
            BackoffStrategy = o.BackoffStrategy,
            PerItemTimeout = TimeSpan.FromMilliseconds(DemoLimits.Clamp(o.PerItemTimeoutMs, DemoLimits.PerItemTimeoutMinMs, DemoLimits.PerItemTimeoutMaxMs)),
            ChannelCapacity = DemoLimits.Clamp(o.ChannelCapacity, DemoLimits.ChannelCapacityMin, DemoLimits.ChannelCapacityMax),
            OrderedOutput = o.OrderedOutput,
            OnTokenBucketCreated = monitor.AttachTokenBucket,
            IsTransient = IsTransient,
            OnStartItemAsync = index =>
            {
                monitor.ItemStarted(index);
                return ValueTask.CompletedTask;
            },
            OnRetryAsync = (index, attempt, ex) =>
            {
                monitor.ItemRetried(index, attempt, ex);
                return ValueTask.CompletedTask;
            },
            OnErrorAsync = (index, ex) =>
            {
                monitor.ItemFailed(index, ex, IsTransient(ex));
                return ValueTask.FromResult(true);
            },
            OnCompleteItemAsync = index =>
            {
                monitor.ItemCompleted(index);
                return ValueTask.CompletedTask;
            },
            OnThrottleAsync = count =>
            {
                monitor.ItemThrottled(count);
                return ValueTask.CompletedTask;
            },
            OnDrainAsync = count =>
            {
                monitor.ItemDrained(count);
                return ValueTask.CompletedTask;
            },
            OnFallback = !o.IsFallbackEnabled
                ? null
                : o.Operator == "ForEachParallelAsync"
                    ? (index, ex) =>
                    {
                        monitor.ItemFallback(index, ex);
                        return true;
                    }
                    : (index, ex) =>
                    {
                        monitor.ItemFallback(index, ex);
                        return 0;
                    },
            RateLimit = o.RateLimitEnabled
                ? new RateLimitOptions
                {
                    TokensPerSecond = DemoLimits.Clamp(o.TokensPerSecond, DemoLimits.RateLimitMin, DemoLimits.RateLimitMax),
                    BurstCapacity = DemoLimits.Clamp(o.BurstCapacity, DemoLimits.RateLimitMin, DemoLimits.RateLimitMax)
                }
                : null,
            CircuitBreaker = o.CircuitBreakerEnabled
                ? new CircuitBreakerOptions
                {
                    FailureThreshold = DemoLimits.Clamp(o.FailureThreshold, DemoLimits.CircuitFailureThresholdMin, DemoLimits.CircuitFailureThresholdMax),
                    OpenTimeout = TimeSpan.FromSeconds(DemoLimits.Clamp(o.OpenTimeoutSeconds, DemoLimits.CircuitOpenTimeoutMinSeconds, DemoLimits.CircuitOpenTimeoutMaxSeconds)),
                    OnStateChange = (_, newState) =>
                    {
                        monitor.NoteCircuitState(newState.ToString());
                        return ValueTask.CompletedTask;
                    }
                }
                : null,
            AdaptiveConcurrency = o.AdaptiveEnabled
                ? new AdaptiveConcurrencyOptions
                {
                    MinConcurrency = 1,
                    MaxConcurrency = Math.Max(2, DemoLimits.Clamp(o.MaxDegreeOfParallelism, DemoLimits.MinConcurrency, DemoLimits.CoreMaxConcurrency)),
                    TargetLatency = TimeSpan.FromMilliseconds(DemoSpec.CoreAdaptiveTargetLatencyMs),
                    MinSuccessRate = DemoSpec.CoreAdaptiveMinSuccessRate,
                    OnConcurrencyChange = (_, newValue) =>
                    {
                        monitor.NoteConcurrency(newValue);
                        return ValueTask.CompletedTask;
                    }
                }
                : null,
            Progress = new ProgressOptions
            {
                ReportInterval = TimeSpan.FromMilliseconds(DemoSpec.CoreReportIntervalMs),
                OnProgress = snapshot =>
                {
                    monitor.NoteProgress(snapshot);
                    return ValueTask.CompletedTask;
                }
            },
            Metrics = new MetricsOptions
            {
                SampleInterval = TimeSpan.FromMilliseconds(DemoSpec.CoreReportIntervalMs),
                OnMetricsSample = snapshot =>
                {
                    monitor.NoteMetrics(snapshot);
                    return ValueTask.CompletedTask;
                }
            }
        };

        var items = Enumerable.Range(1, DemoSpec.CoreItems).ToList();
        var failedOnce = new ConcurrentDictionary<int, byte>();

        switch (o.Operator)
        {
            case "SelectParallelStreamAsync":
            {
                await foreach (var _ in items.ToAsyncEnumerable().SelectParallelStreamAsync(Work, options, ct).ConfigureAwait(false)) { }

                break;
            }
            case "ForEachParallelAsync":
                await items.ForEachParallelAsync(async (i, token) => { _ = await Work(i, token).ConfigureAwait(false); }, options, ct).ConfigureAwait(false);
            break;
            case "BatchParallelAsync":
                _ = await items.BatchParallelAsync(BatchSizeFor(o.MaxDegreeOfParallelism), BatchSumAsync, options, ct).ConfigureAwait(false);
            break;
            case "BatchParallelStreamAsync":
            {
                await foreach (var _ in items.ToAsyncEnumerable().BatchParallelStreamAsync(BatchSizeFor(o.MaxDegreeOfParallelism), BatchSumAsync, options, cancellationToken: ct).ConfigureAwait(false)) { }

                break;
            }
            default:
                _ = await items.SelectParallelAsync(Work, options, ct).ConfigureAwait(false);
            break;
        }

        return;

        static bool IsTransient(Exception ex) => ex is HttpRequestException { StatusCode: HttpStatusCode.ServiceUnavailable } or IOException;

        async ValueTask<int> Work(int i, CancellationToken token)
        {
            await Task.Delay(DemoSpec.CoreWorkDelayMs, token).ConfigureAwait(false);
            if (i % DemoSpec.CoreFailEveryTransient == 0 && failedOnce.TryAdd(i, 0))
                throw new HttpRequestException("transient 503", null, HttpStatusCode.ServiceUnavailable);
            if (i % DemoSpec.CoreFailEveryPermanent == 0) throw new InvalidOperationException("permanent schema mismatch");

            return i * 2;
        }

        async ValueTask<int> BatchSumAsync(IReadOnlyList<int> batch, CancellationToken token)
        {
            var sum = 0;
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var i in batch)
                sum += await Work(i, token).ConfigureAwait(false);
            return sum;
        }

        static int BatchSizeFor(int workers) => Math.Clamp(workers, 2, 10);
    }

    // ── Pipeline ─────────────────────────────────────────────────────────────

    internal static async Task RunPipelineAsync(CancellationToken ct, PipelineRunOptions o, DemoRunMonitor? monitor = null)
    {
        monitor ??= new DemoRunMonitor();
        var stages = o.Stages.Count > 0 ? o.Stages : PipelinePresets.Resilient.Stages;
        var defaults = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = 4,
            ErrorMode = ErrorMode.CollectAndContinue,
            ChannelCapacity = DemoLimits.Clamp(o.BufferCapacity, DemoLimits.ChannelCapacityMin, DemoLimits.ChannelCapacityMax),
            IsTransient = static ex => ex is IOException or TimeoutException,
            BaseDelay = TimeSpan.FromMilliseconds(DemoSpec.PipelineRetryDelayMs),
            MaxRetries = DemoLimits.Clamp(o.Retries, 0, DemoLimits.PipelineRetriesMax)
        };

        var builder = PipelineBuilder.Create<int>(new PipelineOptions
        {
            Name = string.IsNullOrWhiteSpace(o.Name) ? DemoSpec.DefaultPipelineName : o.Name,
            DefaultStageOptions = defaults,
            OnPipelineCompleteAsync = (_, result) =>
            {
                monitor.PipelineCompleted(result);
                return ValueTask.CompletedTask;
            },
            OnStageQueueDepthChanged = monitor.StageQueueDepth
        });

        var failedOnce = new ConcurrentDictionary<int, byte>();
        var stageIndex = 0;
        foreach (var (name, stageType, concurrency) in stages)
        {
            var stageNo = stageIndex++;
            monitor.RegisterStage(name, concurrency);
            var stageName = name;
            var stageOptions = new StageOptions
            {
                ParallelOptions = new ParallelOptionsRivulet(defaults)
                {
                    MaxDegreeOfParallelism = DemoLimits.Clamp(concurrency, DemoLimits.MinConcurrency, DemoLimits.CoreMaxConcurrency),
                    ChannelCapacity = DemoLimits.Clamp(o.BufferCapacity, DemoLimits.ChannelCapacityMin, DemoLimits.ChannelCapacityMax),
                    Metrics = new MetricsOptions
                    {
                        SampleInterval = TimeSpan.FromMilliseconds(DemoSpec.PipelineQueueSampleMs),
                        OnMetricsSample = snapshot =>
                        {
                            monitor.StageQueueDepth(stageName, snapshot.QueueDepth);
                            return ValueTask.CompletedTask;
                        }
                    },
                    OnStartItemAsync = index =>
                    {
                        monitor.StageItemStarted(stageName, index);
                        return ValueTask.CompletedTask;
                    },
                    OnCompleteItemAsync = index =>
                    {
                        monitor.StageItemCompleted(stageName, index);
                        return ValueTask.CompletedTask;
                    },
                    OnRetryAsync = (index, attempt, _) =>
                    {
                        monitor.StageItemRetried(stageName, index, attempt);
                        return ValueTask.CompletedTask;
                    },
                    OnErrorAsync = (index, ex) =>
                    {
                        monitor.StageItemFailed(stageName, index, ex);
                        return ValueTask.FromResult(true);
                    }
                }
            };
            builder = stageType switch
            {
                "WhereParallel" => builder.WhereParallel(static x => x >= 0, stageOptions, name),
                "Batch" or "BatchSelectParallel" => builder.BatchSelectParallel(
                    Math.Max(1, concurrency),
                    static (batch, _) => ValueTask.FromResult(batch.Sum()),
                    options: stageOptions,
                    name: name),
                "SelectManyParallel" => builder.SelectManyParallel(
                    static (x, _) => ValueTask.FromResult<IEnumerable<int>>([x]),
                    stageOptions,
                    name),
                "Tap" => builder.Tap(static (_, _) => ValueTask.CompletedTask, stageOptions, name),
                "Buffer" => builder.Buffer(Math.Max(1, o.BufferCapacity), name),
                "Throttle" => builder.Throttle(DemoLimits.Clamp(o.RateLimitPerSecond, DemoLimits.MinConcurrency, DemoLimits.PipelineRateLimitMax), null, name),
                _ => builder.SelectParallel(async (x, token) =>
                    {
                        await Task.Delay(DemoSpec.PipelineStageDelayMs, token).ConfigureAwait(false);
                        if (x % DemoSpec.PipelineFailEvery == 0 && failedOnce.TryAdd((x * 100) + stageNo, 0))
                            throw new IOException("transient feed error");

                        return x * 2;
                    },
                    stageOptions,
                    name)
            };
        }

        if (o.Retries > 0) builder = builder.WithRetries(o.Retries, TimeSpan.FromMilliseconds(DemoSpec.PipelineRetryDelayMs));
        if (o.CircuitBreakerThreshold > 0) builder = builder.WithCircuitBreaker(o.CircuitBreakerThreshold, TimeSpan.FromSeconds(DemoSpec.PipelineCircuitOpenSeconds));
        if (o.RateLimitPerSecond > 0) builder = builder.WithRateLimit(o.RateLimitPerSecond, o.RateLimitPerSecond);

        var pipeline = builder.Build();
        var items = Enumerable.Range(1, DemoSpec.PipelineItems).ToList();
        if (string.Equals(o.ExecutionMode, "ExecuteStreamAsync", StringComparison.OrdinalIgnoreCase))
            await foreach (var _ in pipeline.ExecuteStreamAsync(ToAsyncEnumerable(items), ct).ConfigureAwait(false)) { }
        else
            _ = await pipeline.ExecuteAsync(items, ct).ConfigureAwait(false);
    }

    private static async IAsyncEnumerable<T> ToAsyncEnumerable<T>(IEnumerable<T> source)
    {
        foreach (var item in source) yield return item;

        await Task.CompletedTask.ConfigureAwait(false);
    }

    // ── CSV ──────────────────────────────────────────────────────────────────

    internal static async Task RunCsvAsync(CancellationToken ct, CsvRunOptions o, DemoRunMonitor? monitor = null)
    {
        monitor ??= new DemoRunMonitor();
        var temp = TempRoot("csv");
        try
        {
            var enc = DemoSpec.ResolveCsvEncoding(o.EncodingName);
            var culture = DemoSpec.ResolveCsvCulture(o.Culture);
            var amountFormat = o.Culture == "de-DE" ? "N2" : "F2";

            var files = new List<string>();
            for (var i = 0; i < DemoSpec.CsvFileCount; i++)
            {
                var path = Path.Join(temp, DemoSpec.CsvInputFileName(i + 1));
                var sb = new StringBuilder();
                if (o.Header) sb.Append("Id,Name,Amount\n");
                for (var r = 1; r <= DemoSpec.CsvRowsPerFile; r++)
                    // Quoted, because the decimal separator is a comma in some cultures.
                    sb.Append(culture, $"{(i * DemoSpec.CsvRowsPerFile) + r},Customer {i + 1}-{r},\"{r * 10.5m}\"\n");

                if (i == DemoSpec.CsvFileCount - 1)
                {
                    // One genuinely malformed row so the error-handling paths are exercised by real failures.
                    sb.Append("999999,Malformed Row,N/A\n");
                }

                await File.WriteAllTextAsync(path, sb.ToString(), enc, ct).ConfigureAwait(false);
                files.Add(path);
            }

            var parallelOptions = new ParallelOptionsRivulet
            {
                MaxDegreeOfParallelism = DemoLimits.Clamp(o.Concurrency, DemoLimits.MinConcurrency, DemoLimits.ArrayConcurrencyMax),
                MaxRetries = DemoLimits.Clamp(o.Retries, 0, DemoLimits.MaxRetries),
                OrderedOutput = o.Ordered,
                // CollectAndContinue throws after the last file and drops the parsed records, which Parse and Write still
                // need. OnErrorAsync records the same errors either way.
                ErrorMode = o is { ErrorMode: ErrorMode.CollectAndContinue, Mode: "Parse" or "Write" } ? ErrorMode.BestEffort : o.ErrorMode,
                IsTransient = static ex => ex is IOException or TimeoutException,
                OnStartItemAsync = index =>
                {
                    monitor.ItemStarted(index);
                    return ValueTask.CompletedTask;
                },
                OnCompleteItemAsync = index =>
                {
                    monitor.ItemCompleted(index);
                    return ValueTask.CompletedTask;
                },
                OnRetryAsync = (index, attempt, ex) =>
                {
                    monitor.ItemRetried(index, attempt, ex);
                    return ValueTask.CompletedTask;
                },
                OnErrorAsync = (index, ex) =>
                {
                    monitor.ItemFailed(index, ex, ex is IOException or TimeoutException);
                    return ValueTask.FromResult(true);
                }
            };
            var fileConfiguration = new CsvFileConfiguration
            {
                ReaderConfigurationAction = reader => reader with { HasHeader = o.Header, Encoding = enc },
                WriterConfigurationAction = writer => writer with { HasHeader = o.Header }
            };
            var options = new CsvOperationOptions
            {
                Culture = culture,
                Encoding = enc,
                BufferSize = DemoLimits.Clamp(o.BufferSize, DemoLimits.CsvBufferMin, DemoLimits.CsvBufferMax),
                OverwriteExisting = true,
                FileConfiguration = fileConfiguration,
                ParallelOptions = parallelOptions,
                OnFileStartAsync = path =>
                {
                    monitor.FileStarted(path);
                    return ValueTask.CompletedTask;
                },
                OnFileCompleteAsync = (path, result) =>
                {
                    monitor.FileCompleted(path, result);
                    return ValueTask.CompletedTask;
                },
                OnFileErrorAsync = (path, _) =>
                {
                    monitor.FileFailed(path);
                    return ValueTask.CompletedTask;
                }
            };
            var reads = files.Select(static f => new RivuletCsvReadFile<LabCsvOrder>(f, null)).ToList();

            switch (o.Mode)
            {
                case "Parse" when o.MultiType:
                {
                    var reads2 = files.Select(static f => new RivuletCsvReadFile<LabCsvEnriched>(f, null)).ToList();
                    var grouped = await CsvParallelExtensions.ParseCsvParallelGroupedAsync(reads, reads2, options, ct).ConfigureAwait(false);
                    AddCsvPreview(monitor, grouped.Item1.Values.SelectMany(static v => v), static (_, r) => (r.Id, r.Name, r.Amount, "—"), culture, amountFormat);
                    break;
                }
                case "Parse":
                {
                    var records = await reads.ParseCsvParallelAsync<LabCsvOrder>(options, ct).ConfigureAwait(false);
                    AddCsvPreview(monitor, records, static (_, r) => (r.Id, r.Name, r.Amount, "—"), culture, amountFormat);
                }
                break;
                case "Write":
                {
                    var records = await reads.ParseCsvParallelAsync<LabCsvOrder>(options, ct).ConfigureAwait(false);
                    AddCsvPreview(monitor, records, static (_, r) => (r.Id, r.Name, r.Amount, "—"), culture, amountFormat);
                    var chunk = Math.Max(1, records.Count / Math.Max(1, files.Count));
                    var writes = files.Select((_, i) => new RivuletCsvWriteFile<LabCsvOrder>(
                            Path.Join(temp, DemoSpec.CsvOutputFileName("copy", i + 1)),
                            records.Skip(i * chunk).Take(chunk).ToList(),
                            null))
                        .ToList();
                    await writes.WriteCsvParallelAsync(options, ct).ConfigureAwait(false);
                    break;
                }
                default:
                {
                    var pairs = files.Select((f, i) => (
                            Input: new RivuletCsvReadFile<LabCsvOrder>(f, null),
                            Output: new RivuletCsvWriteFile<LabCsvEnriched>(Path.Join(temp, DemoSpec.CsvOutputFileName("enriched", i + 1)), [], null)))
                        .ToList();
                    var previewIndex = 0;
                    await pairs.TransformCsvParallelAsync(
                        (o2, _) =>
                        {
                            var enriched = new LabCsvEnriched
                            {
                                Id = o2.Id,
                                Name = o2.Name.ToUpperInvariant(),
                                Amount = o2.Amount,
                                Segment = o2.Amount >= 100 ? "Enterprise" : "SMB"
                            };
                            if (Interlocked.Increment(ref previewIndex) <= 3)
                                monitor.AddCsvPreview($"#{enriched.Id}", enriched.Name, enriched.Amount.ToString(amountFormat, culture), enriched.Segment);
                            return ValueTask.FromResult(enriched);
                        },
                        options,
                        ct).ConfigureAwait(false);
                    break;
                }
            }
        }
        finally
        {
            TryDeleteDirectory(temp);
        }
    }

    private static void AddCsvPreview(
        DemoRunMonitor monitor,
        IEnumerable<LabCsvOrder> records,
        Func<int, LabCsvOrder, (int Id, string Name, decimal Amount, string Segment)> map,
        IFormatProvider culture,
        string amountFormat
    )
    {
        var index = 0;
        foreach (var record in records.TakeWhile(_ => index++ < 3))
        {
            var (id, name, amount, segment) = map(index, record);
            monitor.AddCsvPreview($"#{id}", name, amount.ToString(amountFormat, culture), segment);
        }
    }

    // ── HTTP ─────────────────────────────────────────────────────────────────

    internal static async Task RunHttpAsync(CancellationToken ct, HttpRunOptions o, DemoRunMonitor? monitor = null)
    {
        monitor ??= new DemoRunMonitor();
        var port = GetFreePort();
        using var server = WireMockServer.Start(new WireMockServerSettings
        {
            Port = port,
            Urls = [$"http://localhost:{port}"],
            ReadStaticMappings = false,
            StartAdminInterface = false,
            Logger = new WireMock.Logging.WireMockNullLogger()
        });

        var baseUrl = $"http://localhost:{port}";
        var paths = ParseEndpointPaths(o.Endpoints);

        foreach (var path in paths)
        {
            if (path.Contains("items/3", StringComparison.Ordinal))
            {
                server.Given(Request.Create().WithPath(path).UsingGet())
                    .InScenario("item-3").WillSetStateTo("Retried")
                    .RespondWith(Response.Create().WithStatusCode(429).WithHeader("Retry-After", DemoSpec.HttpRetryAfterSeconds429.ToString(CultureInfo.InvariantCulture)).WithBody("{\"error\":\"rate limited\"}"));
                server.Given(Request.Create().WithPath(path).UsingGet())
                    .InScenario("item-3").WhenStateIs("Retried")
                    .RespondWith(Response.Create().WithStatusCode(200).WithBody("{\"ok\":true}"));
            }
            else if (path.Contains("items/4", StringComparison.Ordinal))
            {
                server.Given(Request.Create().WithPath(path).UsingGet())
                    .InScenario("item-4").WillSetStateTo("Retried")
                    .RespondWith(Response.Create().WithStatusCode(503).WithHeader("Retry-After", DemoSpec.HttpRetryAfterSeconds503.ToString(CultureInfo.InvariantCulture)).WithBody("{\"error\":\"unavailable\"}"));
                server.Given(Request.Create().WithPath(path).UsingGet())
                    .InScenario("item-4").WhenStateIs("Retried")
                    .RespondWith(Response.Create().WithStatusCode(200).WithBody("{\"ok\":true}"));
            }
            else if (path.Contains("items/5", StringComparison.Ordinal))
            {
                server.Given(Request.Create().WithPath(path).UsingGet())
                    .RespondWith(Response.Create().WithStatusCode(200)
                        .WithDelay(TimeSpan.FromMilliseconds(HttpRequestTimeoutMs + DemoSpec.HttpTimeoutPaddingMs))
                        .WithBody("{\"ok\":true}"));
            }
            else
            {
                server.Given(Request.Create().WithPath(path).UsingGet())
                    .RespondWith(Response.Create().WithStatusCode(200).WithBody("{\"ok\":true}"));
            }
        }

        var downloadPayloads = new Dictionary<string, byte[]>();
        for (var i = 1; i <= DemoSpec.HttpFileCount; i++)
        {
            var path = DemoSpec.HttpDownloadPath(i);
            var payload = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat($"FILE-{i}:0123456789abcdef-rivulet-lab-download-payload\n", DemoSpec.HttpDownloadPayloadRepeats)));
            downloadPayloads[path] = payload;
            server.Given(Request.Create().WithPath(path).UsingAnyMethod())
                .RespondWith(Response.Create().WithCallback(req => BuildRangeResponse(req, payload)));
        }

        var options = new HttpOptions
        {
            ParallelOptions = new ParallelOptionsRivulet
            {
                MaxDegreeOfParallelism = DemoLimits.Clamp(o.Concurrency, DemoLimits.MinConcurrency, DemoLimits.ArrayConcurrencyMax),
                MaxRetries = DemoLimits.Clamp(o.Retries, 0, DemoLimits.MaxRetries),
                BaseDelay = TimeSpan.FromMilliseconds(DemoSpec.HttpRetryBaseDelayMs),
                ErrorMode = ErrorMode.CollectAndContinue,
                RateLimit = new RateLimitOptions
                {
                    TokensPerSecond = DemoLimits.Clamp(o.RateLimit, DemoLimits.RateLimitMin, DemoLimits.RateLimitMax),
                    BurstCapacity = DemoLimits.Clamp(o.RateLimit, DemoLimits.RateLimitMin, DemoLimits.RateLimitMax)
                },
                // Status codes are judged by RetriableStatusCodes; only connection failures are always transient.
                IsTransient = static ex => ex is HttpRequestException { StatusCode: null },
                OnStartItemAsync = index =>
                {
                    monitor.ItemStarted(index);
                    return ValueTask.CompletedTask;
                },
                OnCompleteItemAsync = index =>
                {
                    monitor.ItemCompleted(index);
                    return ValueTask.CompletedTask;
                },
                OnRetryAsync = (index, attempt, ex) =>
                {
                    monitor.ItemRetried(index, attempt, ex);
                    return ValueTask.CompletedTask;
                },
                OnErrorAsync = (index, ex) =>
                {
                    monitor.ItemFailed(index, ex, ex is HttpRequestException or TaskCanceledException);
                    return ValueTask.FromResult(true);
                }
            },
            RequestTimeout = TimeSpan.FromMilliseconds(HttpRequestTimeoutMs),
            RetriableStatusCodes = ParseStatusCodes(o.RetriableStatuses),
            RespectRetryAfterHeader = true
        };

        var services = new ServiceCollection();
        services.AddHttpClient(o.ClientName,
                c =>
                {
                    c.Timeout = TimeSpan.FromSeconds(DemoSpec.HttpClientTimeoutSeconds);
                    c.DefaultRequestHeaders.Add("X-Client-Name", o.ClientName);
                })
            .AddHttpMessageHandler(() => new DemoHttpTelemetryHandler(monitor));
#pragma warning disable CA2007
        await using var provider = services.BuildServiceProvider();
#pragma warning restore CA2007
        var factory = provider.GetRequiredService<IHttpClientFactory>();
        using var client = factory.CreateClient(o.ClientName);

        if (o.DownloadsMode)
        {
            var root = TempRoot("http");
            try
            {
                var folder = SanitizeFolder(o.DestinationFolder);
                var targetDir = Path.Join(root, folder);
                Directory.CreateDirectory(targetDir);
                var downloads = new List<(Uri uri, string destinationPath)>();
                for (var i = 1; i <= DemoSpec.HttpFileCount; i++)
                {
                    var uri = new Uri($"{baseUrl}{DemoSpec.HttpDownloadPath(i)}");
                    var dest = Path.Join(targetDir, DemoSpec.HttpDownloadFileName(i));
                    if (o.EnableResume && i <= 2 && downloadPayloads.TryGetValue(DemoSpec.HttpDownloadPath(i), out var payload))
                    {
                        // Seed a partial file so the Range/resume path is genuinely exercised.
                        await File.WriteAllBytesAsync(dest, [.. payload.AsSpan(0, payload.Length / 4)], ct).ConfigureAwait(false);
                    }

                    downloads.Add((uri, dest));
                }

                var results = await downloads.DownloadParallelAsync(client,
                    new StreamingDownloadOptions
                    {
                        HttpOptions = options,
                        EnableResume = o.EnableResume,
                        ValidateContentLength = o.ValidateContentLength,
                        OverwriteExisting = true,
                        OnProgressAsync = (uri, bytes, total) =>
                        {
                            monitor.DownloadProgress(uri, bytes, total);
                            return ValueTask.CompletedTask;
                        },
                        OnResumeAsync = (uri, offset) =>
                        {
                            monitor.DownloadResumed(uri, offset);
                            return ValueTask.CompletedTask;
                        },
                        OnCompleteAsync = (uri, _, bytes) =>
                        {
                            monitor.DownloadCompleted(uri, bytes);
                            return ValueTask.CompletedTask;
                        }
                    },
                    ct).ConfigureAwait(false);
                foreach (var (uri, _, bytesDownloaded) in results)
                    monitor.DownloadCompleted(uri, bytesDownloaded);
            }
            finally
            {
                TryDeleteDirectory(root);
            }
        }
        else
        {
            var uris = paths.Select(p => new Uri($"{baseUrl}{p}")).ToList();
            var responses = await uris.GetParallelAsync(client, options, ct).ConfigureAwait(false);
            foreach (var response in responses) response.Dispose();
        }
    }

    internal static List<string> ParseEndpointPaths(string? endpoints)
    {
        const string getMethod = "GET ";
        const string http = "http";
        const string twoDots = "..";
        var splitSymbols = new[] { ',', ';', '\n', ' ' };

        while (true)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(endpoints))
                endpoints = DemoSpec.DefaultHttpEndpoints;

            var text = endpoints.Trim();
            if (text.StartsWith(getMethod, StringComparison.OrdinalIgnoreCase))
                text = text[4..];
            foreach (var raw in text.Split(splitSymbols, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var token = raw.StartsWith(http, StringComparison.OrdinalIgnoreCase) ? Uri.TryCreate(raw, UriKind.Absolute, out var u) ? u.AbsolutePath : raw : raw;
                var rangeIdx = token.IndexOf(twoDots, StringComparison.Ordinal);
                if (rangeIdx > 0 && !token.EndsWith(twoDots, StringComparison.Ordinal))
                {
                    var prefix = token[..rangeIdx];
                    var startDigits = prefix.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray();
                    var suffixStart = prefix.Length - startDigits.Length;
                    var rangePart = token[(rangeIdx + 2)..];
                    if (startDigits.Length > 0 && int.TryParse(new string(startDigits), out var from) && int.TryParse(rangePart, out var to) && to >= from)
                    {
                        var head = prefix[..suffixStart];
                        if (!head.StartsWith('/')) head = "/" + head;
                        for (var i = from; i <= to; i++)
                            result.Add($"{head}{i}");
                        continue;
                    }
                }

                if (!token.StartsWith('/'))
                    token = "/" + token;
                result.Add(token);
            }

            if (result.Count != 0)
                return result;

            endpoints = DemoSpec.DefaultHttpEndpoints;
        }
    }

    internal static IEnumerable<string> ParseStatusTokens(string? text) =>
        (text ?? string.Empty)
        .Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(static raw => raw.ToLowerInvariant());

    internal static HashSet<HttpStatusCode> ParseStatusCodes(string? text)
    {
        var set = new HashSet<HttpStatusCode>();
        foreach (var token in ParseStatusTokens(text))
        {
            switch (token)
            {
                case "5xx":
                {
                    for (var c = 500; c <= 599; c++)
                        set.Add((HttpStatusCode)c);
                    break;
                }
                case "4xx":
                {
                    for (var c = 400; c <= 499; c++)
                        set.Add((HttpStatusCode)c);
                    break;
                }
                default:
                {
                    if (int.TryParse(token, out var code) && code is >= 100 and <= 599)
                        set.Add((HttpStatusCode)code);
                    break;
                }
            }
        }

        if (set.Count == 0)
            set.Add(HttpStatusCode.ServiceUnavailable);
        return set;
    }

    private static WireMock.ResponseMessage BuildRangeResponse(WireMock.IRequestMessage request, byte[] payload)
    {
        string? rangeHeader = null;
        if (request.Headers is not null)
        {
            foreach (var kv in request.Headers.Where(static kv => kv.Key.Equals("Range", StringComparison.OrdinalIgnoreCase)))
            {
                foreach (var v in kv.Value)
                {
                    rangeHeader = v;
                    break;
                }

                break;
            }
        }

        var start = 0;
        var end = payload.Length - 1;
        var status = 200;
        if (!string.IsNullOrWhiteSpace(rangeHeader) && rangeHeader.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
        {
            var spec = rangeHeader["bytes=".Length..].Split(',')[0];
            var parts = spec.Split('-');
            if (parts.Length > 0 && int.TryParse(parts[0], out var s)) start = s;
            if (parts.Length > 1 && int.TryParse(parts[1], out var e)) end = Math.Min(e, payload.Length - 1);
            if (start >= payload.Length || end < start)
            {
                status = 416;
                start = 0;
                end = -1;
            }
            else
                status = 206;
        }

        var length = status == 416 ? 0 : Math.Max(0, end - start + 1);
        var message = new WireMock.ResponseMessage { StatusCode = status };
        message.AddHeader("Accept-Ranges", "bytes");
        message.AddHeader("Content-Length", length.ToString(CultureInfo.InvariantCulture));
        if (status == 206)
            message.AddHeader("Content-Range", $"bytes {start}-{end}/{payload.Length}");
        if (length > 0)
        {
            message.BodyData = new BodyData
            {
                BodyAsBytes = [.. payload.AsSpan(start, length)],
                DetectedBodyType = BodyType.Bytes
            };
        }

        return message;
    }

    private static string SanitizeFolder(string? folder)
    {
        var cleaned = (folder ?? DemoSpec.DefaultDownloadFolder).Replace('\\', '/').Trim('/');
        if (string.IsNullOrWhiteSpace(cleaned))
            cleaned = "downloads";
        var invalid = Path.GetInvalidFileNameChars();
        return string.Join('/',
            cleaned.Split('/').Select(seg => new string(seg.Where(c => !invalid.Contains(c) && c != '.').ToArray()))
                .Select(static seg => seg.Trim()).Where(static seg => seg.Length > 0)) is { Length: > 0 } safe
            ? safe
            : "downloads";
    }

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    // ── IO ───────────────────────────────────────────────────────────────────

    internal static async Task RunIoAsync(CancellationToken ct, IoRunOptions o, DemoRunMonitor? monitor = null)
    {
        monitor ??= new DemoRunMonitor();
        var root = TempRoot("io");
        var source = Path.Join(root, "data");
        var destination = Path.Join(root, "processed");
        Directory.CreateDirectory(source);
        try
        {
            var pattern = string.IsNullOrWhiteSpace(o.GlobPattern) ? "*.json" : o.GlobPattern;
            var ext = Path.GetExtension(pattern);
            if (string.IsNullOrWhiteSpace(ext)) ext = ".json";
            var files = new List<string>();
            for (var i = 1; i <= DemoSpec.IoFileCount; i++)
            {
                var path = Path.Join(source, DemoSpec.IoFileName(i, ext));
                await File.WriteAllTextAsync(path, $"{{\"id\":{i},\"name\":\"event-{i:000}\"}}", ct).ConfigureAwait(false);
                files.Add(path);
            }

            // Hooks report positions in the processed list. Directory.GetFiles has no guaranteed order (sorted on NTFS, not on ext4)
            // and the glob can skip files, so translate each position to the file's own index.
            IReadOnlyList<string> inputs = o.Operation switch
            {
                "Read" or "Write" => files,
                "Transform" when o.AtomicWrite => files.Where(f => MatchesPattern(Path.GetFileName(f), pattern)).ToList(),
                _ => Directory.GetFiles(source, pattern)
            };

            var options = new FileOperationOptions
            {
                CreateDirectoriesIfNotExist = o.CreateDirectories,
                OverwriteExisting = o.OverwriteExisting,
                OnFileStartAsync = path =>
                {
                    monitor.FileStarted(path);
                    return ValueTask.CompletedTask;
                },
                OnFileCompleteAsync = (path, result) =>
                {
                    monitor.FileCompleted(path, result);
                    return ValueTask.CompletedTask;
                },
                OnFileErrorAsync = (path, _) =>
                {
                    monitor.FileFailed(path);
                    return ValueTask.CompletedTask;
                },
                ParallelOptions = new ParallelOptionsRivulet
                {
                    MaxDegreeOfParallelism = DemoLimits.Clamp(o.Concurrency, DemoLimits.MinConcurrency, DemoLimits.ArrayConcurrencyMax),
                    MaxRetries = DemoLimits.Clamp(o.Retries, 0, DemoLimits.MaxRetries),
                    ErrorMode = ErrorMode.CollectAndContinue,
                    IsTransient = static ex => ex is IOException or UnauthorizedAccessException,
                    OnStartItemAsync = index =>
                    {
                        monitor.ItemStarted(FileIndex(index));
                        return ValueTask.CompletedTask;
                    },
                    OnCompleteItemAsync = index =>
                    {
                        monitor.ItemCompleted(FileIndex(index));
                        return ValueTask.CompletedTask;
                    },
                    OnRetryAsync = (index, attempt, ex) =>
                    {
                        monitor.ItemRetried(FileIndex(index), attempt, ex);
                        return ValueTask.CompletedTask;
                    },
                    OnErrorAsync = (index, ex) =>
                    {
                        monitor.ItemFailed(FileIndex(index), ex, ex is IOException or UnauthorizedAccessException);
                        return ValueTask.FromResult(true);
                    }
                }
            };

            var failedOnce = new ConcurrentDictionary<string, byte>();
            switch (o.Operation)
            {
                case "Read":
                    _ = await files.ReadAllTextParallelAsync(options, ct).ConfigureAwait(false);
                break;
                case "Write":
                    var writes = files.Select((f, _) => (Path.Join(destination, Path.GetFileName(f)), File.ReadAllText(f) + "\n")).ToList();
                    _ = await writes.WriteAllTextParallelAsync(options, ct).ConfigureAwait(false);
                break;
                case "Copy":
                    _ = await DirectoryParallelExtensions.CopyDirectoryFilesParallelAsync(
                        source,
                        destination,
                        pattern,
                        SearchOption.TopDirectoryOnly,
                        options,
                        ct).ConfigureAwait(false);
                break;
                case "Delete":
                    _ = await DirectoryParallelExtensions.DeleteDirectoryFilesParallelAsync(source, pattern, SearchOption.TopDirectoryOnly, options, ct).ConfigureAwait(false);
                break;
                default:
                    if (o.AtomicWrite)
                    {
                        if (o.CreateDirectories) Directory.CreateDirectory(destination);
                        else if (!Directory.Exists(destination)) throw new DirectoryNotFoundException($"Destination directory not found: {destination}");

                        _ = await inputs.ProcessFilesParallelAsync(
                            async (path, token) =>
                            {
                                if (path.EndsWith(DemoSpec.IoFileName(DemoSpec.IoSharingFaultFile, ext), StringComparison.OrdinalIgnoreCase) && failedOnce.TryAdd(path, 0))
                                    throw new IOException("Simulated sharing violation (transient)");

                                var destPath = Path.Join(destination, Path.GetFileName(path));
                                if (!o.OverwriteExisting && File.Exists(destPath))
                                    throw new IOException($"File already exists: {destPath}");

                                var content = await File.ReadAllTextAsync(path, token).ConfigureAwait(false);
                                var transformed = content.Replace("\"id\"", "\"eventId\"", StringComparison.Ordinal);
                                var tmpPath = destPath + ".tmp";
                                await File.WriteAllTextAsync(tmpPath, transformed, token).ConfigureAwait(false);
                                File.Move(tmpPath, destPath, overwrite: true);
                                return destPath;
                            },
                            options,
                            ct).ConfigureAwait(false);
                    }
                    else
                    {
                        _ = await DirectoryParallelExtensions.TransformDirectoryFilesParallelAsync(
                            source,
                            destination,
                            pattern,
                            (path, content) =>
                            {
                                if (path.EndsWith(DemoSpec.IoFileName(DemoSpec.IoSharingFaultFile, ext), StringComparison.OrdinalIgnoreCase) && failedOnce.TryAdd(path, 0))
                                    throw new IOException("Simulated sharing violation (transient)");

                                return ValueTask.FromResult(content.Replace("\"id\"", "\"eventId\"", StringComparison.Ordinal));
                            },
                            SearchOption.TopDirectoryOnly,
                            options,
                            ct).ConfigureAwait(false);
                    }

                break;
            }

            int FileIndex(int position) => files.IndexOf(inputs[position]);
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    // ── Generic SQL (real SQLite in-memory) ──────────────────────────────────

    // Pooling=False: every run has its own database name, so a pooled connection would only keep a finished run's data alive.
    internal static string InMemoryConnectionString(string dbName) => $"Data Source=file:{dbName}?mode=memory&cache=shared;Pooling=False";

    public static async Task RunSqlAsync(CancellationToken ct, SqlRunOptions o, DemoRunMonitor? monitor = null)
    {
        monitor ??= new DemoRunMonitor();
        var dbName = $"rivulet-lab-sql-{Guid.NewGuid():N}";
        var connectionString = InMemoryConnectionString(dbName);
#pragma warning disable CA2007
        await using var keeper = new SqliteConnection(connectionString);
#pragma warning restore CA2007
        await keeper.OpenAsync(ct).ConfigureAwait(false);

        var table = DemoSpec.SqlTableName(o.Provider);

#pragma warning disable CA2007
        await using (var setup = keeper.CreateCommand())
#pragma warning restore CA2007
        {
            setup.CommandText = $"""
                                 CREATE TABLE {table} (Id INTEGER PRIMARY KEY, CustomerId INTEGER NOT NULL, Total REAL NOT NULL);
                                 INSERT INTO {table} (Id, CustomerId, Total) VALUES
                                     (1, 1, 10.5), (2, 1, 20.0), (3, 2, 15.25), (4, 2, 99.9), (5, 3, 7.0),
                                     (6, 3, 42.0), (7, 4, 18.5), (8, 4, 200.0), (9, 5, 3.5), (10, 5, 64.0);
                                 """;
            await setup.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        var isolation = Enum.TryParse<IsolationLevel>(o.Isolation, true, out var iso) ? iso : IsolationLevel.ReadCommitted;
        var parallelOptions = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = DemoLimits.Clamp(o.Concurrency, DemoLimits.MinConcurrency, DemoLimits.ArrayConcurrencyMax),
            ErrorMode = o.ErrorMode,
            MaxRetries = 1,
            IsTransient = static _ => true,
            OnStartItemAsync = index =>
            {
                monitor.ItemStarted(index);
                return ValueTask.CompletedTask;
            },
            OnCompleteItemAsync = index =>
            {
                monitor.ItemCompleted(index);
                // Every command writes one row; counting here keeps the total when a failed command makes the call throw.
                if (o.Mode == "Commands") monitor.AddRowsMaterialized(1);
                return ValueTask.CompletedTask;
            },
            OnRetryAsync = (index, attempt, ex) =>
            {
                monitor.ItemRetried(index, attempt, ex);
                return ValueTask.CompletedTask;
            },
            OnErrorAsync = (index, ex) =>
            {
                monitor.ItemFailed(index, ex, true);
                return ValueTask.FromResult(true);
            }
        };
        var sqlOptions = new SqlOptions
        {
            CommandTimeout = DemoLimits.Clamp(o.CommandTimeout, DemoLimits.CommandTimeoutMinSeconds, DemoLimits.CommandTimeoutMaxSeconds),
            IsolationLevel = isolation,
            AutoManageConnection = true,
            ParallelOptions = parallelOptions
        };

        switch (o.Mode)
        {
            case "Queries":
            {
                var queries = Enumerable.Range(1, DemoSpec.SqlStatementCount)
                    .Select(i => ($"SELECT COUNT(*) FROM {table} WHERE CustomerId = @id", (Action<IDbCommand>)(cmd =>
                    {
                        var p = cmd.CreateParameter();
                        p.ParameterName = "@id";
                        p.Value = (i % 5) + 1;
                        cmd.Parameters.Add(p);
                    })))
                    .ToList();
                var results = await queries.ExecuteQueriesParallelAsync(
                    Factory,
                    static reader => reader.FieldCount > 0 && reader.Read() ? Convert.ToInt32(reader.GetValue(0), CultureInfo.InvariantCulture) : 0,
                    sqlOptions,
                    ct).ConfigureAwait(false);
                monitor.SetRowsMaterialized(results.Sum());
                break;
            }
            case "Commands":
            {
                var commands = Enumerable.Range(1, DemoSpec.SqlStatementCount).Select(i => o.UseTransaction
                    ? string.Create(CultureInfo.InvariantCulture, $"INSERT INTO {table} (Id, CustomerId, Total) VALUES ({1000 + i}, {(i % 5) + 1}, {i * 1.5}) ON CONFLICT(Id) DO UPDATE SET Total = excluded.Total")
                    : string.Create(CultureInfo.InvariantCulture, $"INSERT INTO {table} (Id, CustomerId, Total) VALUES ({(i == 20 ? 1 : 1000 + i)}, {(i % 5) + 1}, {i * 1.5})")).ToList();
                _ = await commands.ExecuteCommandsParallelAsync(Factory, sqlOptions, ct).ConfigureAwait(false);
                break;
            }
            default:
            {
                var rows = Enumerable.Range(1, DemoSpec.SqlBulkRowCount).Select(static i => new { Id = 5000 + i, CustomerId = (i % 5) + 1, Total = i * 2.25 }).ToList();
                var bulkSqlOptions = new SqlOptions
                {
                    CommandTimeout = sqlOptions.CommandTimeout,
                    IsolationLevel = sqlOptions.IsolationLevel,
                    AutoManageConnection = true,
                    ParallelOptions = new ParallelOptionsRivulet(parallelOptions)
                    {
                        OnStartItemAsync = null,
                        OnCompleteItemAsync = null,
                        OnRetryAsync = null,
                        OnErrorAsync = null
                    }
                };
                var bulkOptions = new BulkOperationOptions
                {
                    BatchSize = DemoSpec.SqlBulkBatchSize,
                    UseTransaction = o.UseTransaction,
                    SqlOptions = bulkSqlOptions,
                    OnBatchStartAsync = (_, batchNumber) =>
                    {
                        monitor.ItemStarted(batchNumber);
                        return ValueTask.CompletedTask;
                    },
                    OnBatchCompleteAsync = (_, batchNumber, affectedRows) =>
                    {
                        monitor.ItemCompleted(batchNumber);
                        monitor.AddRowsMaterialized(affectedRows);
                        return ValueTask.CompletedTask;
                    },
                    OnBatchErrorAsync = (_, batchNumber, ex) =>
                    {
                        monitor.ItemFailed(batchNumber, ex, true);
                        return ValueTask.CompletedTask;
                    }
                };
                _ = await rows.BulkInsertAsync(
                    Factory,
                    (batch, cmd, _) =>
                    {
                        var sb = new StringBuilder();
                        sb.Append($"INSERT INTO {table} (Id, CustomerId, Total) VALUES ");
                        for (var i = 0; i < batch.Count; i++)
                        {
                            if (i > 0) sb.Append(',');
                            sb.Append(CultureInfo.InvariantCulture, $"({batch[i].Id},{batch[i].CustomerId},{batch[i].Total})");
                        }

                        cmd.CommandText = sb.ToString();
                        return ValueTask.CompletedTask;
                    },
                    bulkOptions,
                    ct).ConfigureAwait(false);
                break;
            }
        }

        return;

        SqliteConnection Factory() => new(connectionString);
    }

    // ── Provider simulations (no server required) ────────────────────────────

    internal static Task RunSqlServerSimulatedAsync(CancellationToken ct, ProviderRunOptions o, DemoRunMonitor? monitor = null) =>
        SimulateProviderAsync(ct, o, "SqlServer", monitor);

    internal static Task RunPostgreSqlSimulatedAsync(CancellationToken ct, ProviderRunOptions o, DemoRunMonitor? monitor = null) =>
        SimulateProviderAsync(ct, o, "PostgreSql", monitor);

    internal static Task RunMySqlSimulatedAsync(CancellationToken ct, ProviderRunOptions o, DemoRunMonitor? monitor = null) =>
        SimulateProviderAsync(ct, o, "MySql", monitor);

    private static async Task SimulateProviderAsync(CancellationToken ct, ProviderRunOptions o, string provider, DemoRunMonitor? monitor = null)
    {
        monitor ??= new DemoRunMonitor();
        var batchSize = DemoLimits.Clamp(o.BatchSize, DemoLimits.SqlBatchSizeMin, DemoLimits.SqlBatchSizeMax);
        var total = Math.Max(1, o.TotalRows);
        var batches = (int)Math.Ceiling(total / (double)batchSize);
        var dbName = $"rivulet-lab-{provider.ToLowerInvariant()}-{Guid.NewGuid():N}";
        var connectionString = InMemoryConnectionString(dbName);

#pragma warning disable CA2007
        await using var keeper = new SqliteConnection(connectionString);
#pragma warning restore CA2007
        await keeper.OpenAsync(ct).ConfigureAwait(false);

        var (_, columns) = TableSpec.Parse(o.Table);
        var tableName = TableSpec.LeafName(o.Table);
        var idColumnIndex = columns.FindIndex(static c => c.Equals("id", StringComparison.OrdinalIgnoreCase));
        var omitIdentity = provider == "SqlServer" && !o.KeepIdentity && idColumnIndex >= 0 && columns.Count > 1;
        var insertColumns = columns
            .Where((_, index) => !omitIdentity || index != idColumnIndex)
            .ToList();
        var columnDefinitions = string.Join(", ",
            columns.Select((column, index) =>
                index == idColumnIndex
                    ? $"{QuoteSqlIdentifier(column)} INTEGER PRIMARY KEY{(omitIdentity ? " AUTOINCREMENT" : "")}"
                    : $"{QuoteSqlIdentifier(column)} TEXT{(provider == "SqlServer" && o.CheckConstraints ? " NOT NULL" : "")}"));

#pragma warning disable CA2007
        await using (var setup = keeper.CreateCommand())
#pragma warning restore CA2007
        {
            setup.CommandText = $"CREATE TABLE {QuoteSqlIdentifier(tableName)} ({columnDefinitions})";
            await setup.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        // SQLite allows only one writer at a time; serialize batch transactions instead of racing for the lock.
        using var writeGate = new SemaphoreSlim(1, 1);
        await Enumerable.Range(0, batches).SelectParallelAsync(async (batchIndex, token) =>
            {
                if (provider == "SqlServer" && o.SourceType == "IDataReader" && batchIndex == DemoSpec.ProviderFailingBatchIndex)
                    throw new IOException("Malformed row in IDataReader stream");

                var batchRows = Math.Min(batchSize, total - (batchIndex * batchSize));
                if (batchRows <= 0)
                    return 0;

                // ReSharper disable once AccessToDisposedClosure
                await writeGate.WaitAsync(token).ConfigureAwait(false);
                try
                {
#pragma warning disable CA2007
                    await using var connection = new SqliteConnection(connectionString);
                    await connection.OpenAsync(token).ConfigureAwait(false);
                    await using var transaction = connection.BeginTransaction();
#pragma warning restore CA2007

                    var affected = 0;
                    for (var offset = 0; offset < batchRows; offset += DemoSpec.ProviderSqliteRowsPerStatement)
                    {
                        var count = Math.Min(DemoSpec.ProviderSqliteRowsPerStatement, batchRows - offset);
                        var sql = new StringBuilder();
                        sql.Append("INSERT INTO ").Append(QuoteSqlIdentifier(tableName)).Append(" (")
                            .Append(string.Join(", ", insertColumns.Select(QuoteSqlIdentifier))).Append(") VALUES ");
                        for (var row = 0; row < count; row++)
                        {
                            if (row > 0) sql.Append(',');
                            var rowNumber = ((long)batchIndex * batchSize) + offset + row + 1;
                            sql.Append('(');
                            for (var columnIndex = 0; columnIndex < insertColumns.Count; columnIndex++)
                            {
                                if (columnIndex > 0) sql.Append(',');
                                sql.Append(ProviderSqlValue(insertColumns[columnIndex], rowNumber));
                            }

                            sql.Append(')');
                        }

#pragma warning disable CA2007
                        await using var command = connection.CreateCommand();
#pragma warning restore CA2007
                        command.Transaction = transaction;
                        command.CommandText = sql.ToString();
                        command.CommandTimeout = DemoLimits.Clamp(o.TimeoutSeconds, DemoLimits.CommandTimeoutMinSeconds, DemoLimits.CommandTimeoutMaxSeconds);
                        affected += await command.ExecuteNonQueryAsync(token).ConfigureAwait(false);
                    }

                    transaction.Commit();
                    monitor.AddRowsMaterialized(affected);
                    return affected;
                }
                finally
                {
                    // ReSharper disable once AccessToDisposedClosure
                    writeGate.Release();
                }
            },
            new ParallelOptionsRivulet
            {
                MaxDegreeOfParallelism = DemoLimits.Clamp(o.Concurrency, DemoLimits.MinConcurrency, DemoLimits.ArrayConcurrencyMax),
                ErrorMode = o.ErrorMode,
                IsTransient = static _ => false,
                OnTokenBucketCreated = monitor.AttachTokenBucket,
                OnStartItemAsync = index =>
                {
                    monitor.ItemStarted(index);
                    return ValueTask.CompletedTask;
                },
                OnCompleteItemAsync = index =>
                {
                    monitor.ItemCompleted(index);
                    return ValueTask.CompletedTask;
                },
                OnRetryAsync = (index, attempt, ex) =>
                {
                    monitor.ItemRetried(index, attempt, ex);
                    return ValueTask.CompletedTask;
                },
                OnErrorAsync = (index, ex) =>
                {
                    monitor.ItemFailed(index, ex, false);
                    return ValueTask.FromResult(true);
                }
            },
            ct).ConfigureAwait(false);
    }

    private static string QuoteSqlIdentifier(string identifier) =>
        '"' + identifier.Replace("\"", "\"\"", StringComparison.Ordinal) + '"';

    private static string ProviderSqlValue(string column, long rowNumber)
    {
        if (column.Equals("id", StringComparison.OrdinalIgnoreCase))
            return rowNumber.ToString(CultureInfo.InvariantCulture);

        if (column.Contains("email", StringComparison.OrdinalIgnoreCase))
            return QuoteSqlString($"user{rowNumber.ToString(CultureInfo.InvariantCulture)}@example.com");

        return QuoteSqlString(column.Contains("name", StringComparison.OrdinalIgnoreCase)
            ? $"User {rowNumber.ToString(CultureInfo.InvariantCulture)}"
            : $"{column}-{rowNumber.ToString(CultureInfo.InvariantCulture)}");
    }

    private static string QuoteSqlString(string value) =>
        '\'' + value.Replace("'", "''", StringComparison.Ordinal) + '\'';

    // ── Polly ────────────────────────────────────────────────────────────────

    internal static async Task RunPollyAsync(CancellationToken ct, PollyRunOptions o, DemoRunMonitor? monitor = null)
    {
        monitor ??= new DemoRunMonitor();
        var items = Enumerable.Range(1, DemoSpec.PollyItems).ToList();
        var parallelOptions = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = DemoLimits.Clamp(o.Concurrency, DemoLimits.MinConcurrency, DemoLimits.ArrayConcurrencyMax),
            MaxRetries = DemoLimits.Clamp(o.RetryCount, 0, DemoLimits.PollyRetryCountMax),
            BaseDelay = TimeSpan.FromMilliseconds(DemoSpec.PollyBaseDelayMs),
            ErrorMode = ErrorMode.CollectAndContinue,
            OnStartItemAsync = index =>
            {
                monitor.ItemStarted(index);
                return ValueTask.CompletedTask;
            },
            OnCompleteItemAsync = index =>
            {
                monitor.ItemCompleted(index);
                return ValueTask.CompletedTask;
            },
            OnRetryAsync = (index, attempt, ex) =>
            {
                monitor.ItemRetried(index, attempt, ex);
                return ValueTask.CompletedTask;
            },
            OnErrorAsync = (index, ex) =>
            {
                monitor.ItemFailed(index, ex, true);
                return ValueTask.FromResult(true);
            }
        };
        var timeout = TimeSpan.FromSeconds(DemoLimits.Clamp(o.TimeoutSeconds, DemoLimits.PollyTimeoutMinSeconds, DemoLimits.PollyTimeoutMaxSeconds));
        var hedgeDelay = TimeSpan.FromMilliseconds(DemoLimits.Clamp(o.HedgingDelayMs, DemoLimits.PollyHedgingDelayMinMs, DemoLimits.PollyHedgingDelayMaxMs));
        var attempt = 0;

        switch (o.IntegrationMode)
        {
            case "Hedging":
            {
                // Polly counts hedged attempts in addition to the original one.
                var hedgedAttempts = DemoLimits.Clamp(o.MaxAttempts, DemoLimits.PollyMaxAttemptsMin, DemoLimits.PollyMaxAttemptsMax) - 1;
                _ = hedgedAttempts > 0
                    ? await items.SelectParallelWithHedgingAsync(Track(SlowFetch), hedgedAttempts, hedgeDelay, parallelOptions, ct).ConfigureAwait(false)
                    : await items.SelectParallelAsync(Track(SlowFetch), parallelOptions, ct).ConfigureAwait(false);
                break;
            }
            case "Result retry":
            {
                var n = 0;
                var retryCode = o.ResultRetry switch { "HTTP 503" => 503, "TimeoutException" => 408, _ => 429 };
                var fetch = Track(async (_, token) =>
                {
                    await Task.Delay(DemoSpec.PollyResultWorkDelayMs, token).ConfigureAwait(false);
                    return Interlocked.Increment(ref n) % 4 == 0 ? retryCode : 200;
                });
                _ = parallelOptions.MaxRetries > 0
                    ? await items.SelectParallelWithResultRetryAsync(
                        fetch,
                        r => o.ResultRetry == "Any transient error" ? r != 200 : r == retryCode,
                        parallelOptions.MaxRetries,
                        TimeSpan.FromMilliseconds(DemoSpec.PollyRetryDelayMs),
                        parallelOptions,
                        ct).ConfigureAwait(false)
                    : await items.SelectParallelAsync(fetch, parallelOptions, ct).ConfigureAwait(false);
                break;
            }
            case "Convert to Polly":
            {
                // The converted retry strategy handles only what IsTransient accepts.
                var retryOptions = new ParallelOptionsRivulet(parallelOptions) { IsTransient = static ex => ex is IOException };
                var pipeline = o.ConversionMethod switch
                {
                    "ToPollyTimeoutPipeline" => timeout.ToPollyTimeoutPipeline(),
                    "ToPollyCircuitBreakerPipeline" => new CircuitBreakerOptions { FailureThreshold = 5, OpenTimeout = timeout }.ToPollyCircuitBreakerPipeline(),
                    "ToPollyPipeline" => new ParallelOptionsRivulet(retryOptions) { PerItemTimeout = timeout, CircuitBreaker = new CircuitBreakerOptions { FailureThreshold = 5, OpenTimeout = timeout } }.ToPollyPipeline(),
                    _ => retryOptions.ToPollyRetryPipeline()
                };
                _ = await items.SelectParallelWithPolicyAsync(
                    Track(async (i, token) =>
                    {
                        await Task.Delay(DemoSpec.PollyConvertWorkDelayMs, token).ConfigureAwait(false);
                        if (i % 7 == 0 && Interlocked.Increment(ref attempt) % 2 == 1)
                            throw new IOException("transient");

                        return i * 3;
                    }),
                    pipeline,
                    parallelOptions,
                    ct).ConfigureAwait(false);
                break;
            }
            default:
            {
                var builder = new ResiliencePipelineBuilder();
                if (parallelOptions.MaxRetries > 0)
                {
                    builder.AddRetry(new global::Polly.Retry.RetryStrategyOptions
                    {
                        MaxRetryAttempts = parallelOptions.MaxRetries,
                        Delay = TimeSpan.FromMilliseconds(DemoSpec.PollyRetryDelayMs),
                        ShouldHandle = new PredicateBuilder().Handle<Exception>()
                    });
                }

                var pipeline = builder.AddTimeout(timeout).Build();
                _ = await items.SelectParallelWithPolicyAsync(
                    Track(async (i, token) =>
                    {
                        await Task.Delay(DemoSpec.PollyConvertWorkDelayMs, token).ConfigureAwait(false);
                        if (i % 5 == 0 && Interlocked.Increment(ref attempt) % 2 == 1)
                            throw o.ResultRetry == "TimeoutException" ? new TimeoutException("policy timeout") : new HttpRequestException($"transient {o.ResultRetry}");

                        return i * 3;
                    }),
                    pipeline,
                    parallelOptions,
                    ct).ConfigureAwait(false);
                break;
            }
        }

        return;

        Func<int, CancellationToken, ValueTask<int>> Track(Func<int, CancellationToken, ValueTask<int>> inner) =>
            async (item, token) =>
            {
                var startOffsetMs = monitor.Elapsed.TotalMilliseconds;
                var attemptNumber = monitor.PollyAttemptStarted(item);
                try
                {
                    var result = await inner(item, token).ConfigureAwait(false);
                    monitor.PollyAttemptCompleted(item, attemptNumber, startOffsetMs, "Result", result.ToString(CultureInfo.InvariantCulture));
                    return result;
                }
                catch (Exception ex)
                {
                    monitor.PollyAttemptCompleted(item, attemptNumber, startOffsetMs, ex is OperationCanceledException ? "Canceled" : "Exception", $"{ex.GetType().Name}: {ex.Message}");
                    throw;
                }
            };

        static async ValueTask<int> SlowFetch(int i, CancellationToken token)
        {
            await Task.Delay(i % 3 == 0 ? DemoSpec.PollySlowFetchLongMs : DemoSpec.PollySlowFetchShortMs, token).ConfigureAwait(false);
            return i * 3;
        }
    }

    // ── Diagnostics ──────────────────────────────────────────────────────────

    public static async Task RunDiagnosticsAsync(CancellationToken ct, DiagnosticsRunOptions o, DemoRunMonitor? monitor = null)
    {
        monitor ??= new DemoRunMonitor();
        var baseDir = Path.Join(AppContext.BaseDirectory, "lab-temp", "diagnostics");
        Directory.CreateDirectory(baseDir);
        var filePath = ResolvePath(baseDir, o.FilePath, DemoSpec.DefaultMetricsLogPath);
        var jsonPath = ResolvePath(baseDir, o.JsonPath, DemoSpec.DefaultMetricsJsonPath);
        EnsureParent(filePath);
        EnsureParent(jsonPath);
        TryDeleteFile(filePath);
        TryDeleteFile(jsonPath);

#pragma warning disable CA2007
        await using var builder = new DiagnosticsBuilder();
#pragma warning restore CA2007
        if (o.Console) builder.AddConsoleListener(useColors: false);
        if (o.File) builder.AddFileListener(filePath, Math.Max(1, o.RotateMb) * 1024L * 1024L);
        if (o.Json) builder.AddStructuredLogListener(jsonPath);
        PrometheusExporter? exporter = null;
        if (o.Prometheus) builder.AddPrometheusExporter(out exporter);
        if (o.Aggregator)
        {
            builder.AddMetricsAggregator(
                TimeSpan.FromSeconds(DemoLimits.Clamp(o.AggregationWindowSeconds, DemoLimits.DiagnosticsAggregationWindowMinSeconds, DemoLimits.DiagnosticsAggregationWindowMaxSeconds)),
                static _ => { });
        }

        if (o.Prometheus && exporter is not null)
        {
            builder.AddHealthCheck(exporter,
                new RivuletHealthCheckOptions
                {
                    ErrorRateThreshold = DemoLimits.Clamp(o.MaxErrorRate, DemoLimits.ErrorRateMinPercent, DemoLimits.ErrorRateMaxPercent) / 100.0,
                    FailureCountThreshold = DemoLimits.Clamp(o.MaxFailureCount, DemoLimits.FailureCountMin, DemoLimits.FailureCountMax)
                });
        }

        builder.Build();

        var failEvery = Math.Max(2, (int)Math.Round(100.0 / Math.Max(1, o.FailureRate)));
        await Enumerable.Range(1, DemoLimits.Clamp(o.Items, DemoLimits.DiagnosticsItemsMin, DemoLimits.DiagnosticsItemsMax)).SelectParallelAsync(
            async (i, token) =>
            {
                await Task.Delay(DemoSpec.DiagnosticsWorkDelayMs, token).ConfigureAwait(false);
                if (o.FailureRate > 0 && i % failEvery == 0) throw new IOException("injected fault");

                return i;
            },
            new ParallelOptionsRivulet
            {
                MaxDegreeOfParallelism = DemoLimits.Clamp(o.Concurrency, DemoLimits.MinConcurrency, DemoLimits.DiagnosticsConcurrencyMax),
                MaxRetries = 1,
                ErrorMode = ErrorMode.BestEffort,
                IsTransient = static _ => true,
                OnStartItemAsync = index =>
                {
                    monitor.ItemStarted(index);
                    return ValueTask.CompletedTask;
                },
                OnCompleteItemAsync = index =>
                {
                    monitor.ItemCompleted(index);
                    return ValueTask.CompletedTask;
                },
                OnRetryAsync = (index, attempt, ex) =>
                {
                    monitor.ItemRetried(index, attempt, ex);
                    return ValueTask.CompletedTask;
                },
                OnErrorAsync = (index, ex) =>
                {
                    monitor.ItemFailed(index, ex, true);
                    return ValueTask.FromResult(true);
                },
                Progress = new ProgressOptions
                {
                    ReportInterval = TimeSpan.FromMilliseconds(DemoLimits.Clamp(o.PollIntervalMs, DemoLimits.PollIntervalMinMs, DemoLimits.PollIntervalMaxMs)),
                    OnProgress = snapshot =>
                    {
                        monitor.NoteProgress(snapshot);
                        return ValueTask.CompletedTask;
                    }
                },
                Metrics = new MetricsOptions
                {
                    SampleInterval = TimeSpan.FromMilliseconds(DemoLimits.Clamp(o.PollIntervalMs, DemoLimits.PollIntervalMinMs, DemoLimits.PollIntervalMaxMs)),
                    OnMetricsSample = snapshot =>
                    {
                        monitor.NoteMetrics(snapshot);
                        return ValueTask.CompletedTask;
                    }
                }
            },
            ct).ConfigureAwait(false);

        _ = exporter?.Export();
        // DiagnosticsBuilder owns and disposes the exporter (and all other listeners).
    }

    // ── OpenTelemetry ────────────────────────────────────────────────────────

    public static async Task RunOpenTelemetryAsync(CancellationToken ct, OpenTelemetryRunOptions o, DemoRunMonitor? monitor = null)
    {
        monitor ??= new DemoRunMonitor();
        var operation = string.IsNullOrWhiteSpace(o.Operation) ? "FetchUrls" : o.Operation;
        var concurrency = DemoLimits.Clamp(o.Concurrency, DemoLimits.MinConcurrency, DemoLimits.OtelConcurrencyMax);
        var itemsCount = DemoLimits.Clamp(o.Items, DemoLimits.OtelItemsMin, DemoLimits.OtelItemsMax);

        using var listener = new ActivityListener();
        listener.ShouldListenTo = static source => source.Name == "Rivulet.Core";
        listener.Sample = static (ref _) => ActivitySamplingResult.AllDataAndRecorded;
        listener.SampleUsingParentId = static (ref _) => ActivitySamplingResult.AllDataAndRecorded;
        listener.ActivityStarted = monitor.OtelActivityStarted;
        listener.ActivityStopped = monitor.OtelActivityStopped;
        ActivitySource.AddActivityListener(listener);

        var baseOptions = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = concurrency,
            MaxRetries = o.RetryEvents ? 1 : 0,
            BaseDelay = TimeSpan.FromMilliseconds(DemoSpec.OtelBaseDelayMs),
            ErrorMode = ErrorMode.BestEffort,
            IsTransient = static ex => ex is IOException or HttpRequestException,
            OnStartItemAsync = index =>
            {
                monitor.ItemStarted(index);
                return ValueTask.CompletedTask;
            },
            OnCompleteItemAsync = index =>
            {
                monitor.ItemCompleted(index);
                return ValueTask.CompletedTask;
            },
            OnRetryAsync = (index, attempt, ex) =>
            {
                monitor.ItemRetried(index, attempt, ex);
                return ValueTask.CompletedTask;
            },
            OnErrorAsync = (index, ex) =>
            {
                monitor.ItemFailed(index, ex, ex is IOException or HttpRequestException);
                return ValueTask.FromResult(true);
            },
            CircuitBreaker = o.CircuitEvents
                ? new CircuitBreakerOptions { FailureThreshold = 1, SuccessThreshold = 1, OpenTimeout = TimeSpan.FromMilliseconds(DemoSpec.OtelCircuitOpenMs) }
                : null,
            AdaptiveConcurrency = o.AdaptiveEvents
                ? new AdaptiveConcurrencyOptions
                {
                    MinConcurrency = 1,
                    MaxConcurrency = concurrency,
                    InitialConcurrency = concurrency,
                    TargetLatency = TimeSpan.FromMilliseconds(DemoSpec.OtelAdaptiveTargetLatencyMs),
                    MinSuccessRate = 0.95,
                    SampleInterval = TimeSpan.FromMilliseconds(DemoSpec.OtelAdaptiveSampleIntervalMs)
                }
                : null
        };
        var options = o.Tracing
            ? baseOptions.WithOpenTelemetryTracingAndRetries(operation, o.RetryEvents)
            : baseOptions;

        using var opActivity = o.Tracing ? RivuletActivitySource.StartOperation(operation, itemsCount) : null;
        opActivity?.SetTag("export.target", o.ExportTarget);

        var failedOnce = new ConcurrentDictionary<int, byte>();
        await Enumerable.Range(0, itemsCount).SelectParallelAsync(
            async (i, token) =>
            {
                await Task.Delay(DemoSpec.OtelWorkDelayMs, token).ConfigureAwait(false);
                if (o.RetryEvents && i % DemoSpec.OtelRetryEvery == 0 && failedOnce.TryAdd(i, 0))
                    throw new IOException("transient retryable fault");

                return i % DemoSpec.OtelErrorEvery == 0 ? throw new InvalidOperationException("non-transient schema mismatch") : i;
            },
            options,
            ct).ConfigureAwait(false);

        using var metrics = new RivuletMetricsExporter();
    }

    // ── Hosting ──────────────────────────────────────────────────────────────

    public static async Task RunHostingAsync(CancellationToken ct, HostingRunOptions o, DemoRunMonitor? monitor = null)
    {
        monitor ??= new DemoRunMonitor();
        var high = HostingProfiles.HighThroughput;
        var low = HostingProfiles.LowLatency;
        var profile = HostingProfiles.For(o.Profile).Name;
        var values = new Dictionary<string, string?>
        {
            [$"Rivulet:{high.Name}:MaxDegreeOfParallelism"] = high.MaxDegreeOfParallelism.ToString(CultureInfo.InvariantCulture),
            [$"Rivulet:{high.Name}:ErrorMode"] = high.ErrorMode,
            [$"Rivulet:{high.Name}:RateLimit:TokensPerSecond"] = high.TokensPerSecond.ToString(CultureInfo.InvariantCulture),
            [$"Rivulet:{high.Name}:RateLimit:BurstCapacity"] = high.BurstCapacity.ToString(CultureInfo.InvariantCulture),
            [$"Rivulet:{low.Name}:MaxDegreeOfParallelism"] = low.MaxDegreeOfParallelism.ToString(CultureInfo.InvariantCulture),
            [$"Rivulet:{low.Name}:ErrorMode"] = low.ErrorMode,
            [$"Rivulet:{low.Name}:RateLimit:TokensPerSecond"] = low.TokensPerSecond.ToString(CultureInfo.InvariantCulture),
            [$"Rivulet:{low.Name}:RateLimit:BurstCapacity"] = low.BurstCapacity.ToString(CultureInfo.InvariantCulture),
            ["Rivulet:ConfigurationSource"] = o.ConfigurationSource,
            ["Rivulet:ReloadOnChange"] = o.ReloadOnChange ? "true" : "false"
        };
        var configBuilder = new ConfigurationBuilder();
        if (o.ConfigurationSource == "environment variables")
            configBuilder.AddEnvironmentVariables();
        configBuilder.AddInMemoryCollection(values);
        var configuration = configBuilder.Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRivulet(profile, configuration);
        services.AddSingleton<PrometheusExporter>();
        services.AddSingleton(new RivuletHealthCheckOptions
        {
            ErrorRateThreshold = DemoSpec.HostingErrorRateThresholdPercent / 100.0,
            FailureCountThreshold = DemoSpec.HostingUnhealthyFailureThreshold
        });
        services.AddHealthChecks().AddCheck<RivuletHealthCheck>("rivulet");
#pragma warning disable CA2007
        await using var provider = services.BuildServiceProvider();
#pragma warning restore CA2007

        // The counters are process-wide; without a reset the health check would report failures from earlier demos.
        RivuletEventSource.Log.ResetCounters();

        // Resolve the exporter before the worker starts so EventCounters are enabled while the host runs.
        _ = provider.GetRequiredService<PrometheusExporter>();

        var options = provider.GetRequiredService<IOptionsMonitor<ParallelOptionsRivulet>>().Get(profile);
        if (options.RateLimit is null)
        {
            var profileValues = HostingProfiles.For(o.Profile);
            options = new ParallelOptionsRivulet(options)
            {
                RateLimit = new RateLimitOptions
                {
                    TokensPerSecond = profileValues.TokensPerSecond,
                    BurstCapacity = profileValues.BurstCapacity
                }
            };
        }

        ILogger logger = NullLogger.Instance;

        using BackgroundService worker = o.WorkerService.StartsWith(nameof(ParallelBackgroundService<>), StringComparison.OrdinalIgnoreCase)
            ? new DemoBackgroundService(logger, options, monitor)
            : new DemoWorkerService(logger, options, monitor);

        await worker.StartAsync(ct).ConfigureAwait(false);
        var workerTask = worker.ExecuteTask ?? Task.CompletedTask;
        var healthChecks = provider.GetRequiredService<HealthCheckService>();

        try
        {
            while (!ct.IsCancellationRequested && !workerTask.IsCompleted)
            {
                await Task.Delay(DemoSpec.HostingProbeIntervalMs, ct).ConfigureAwait(false);
                await ProbeAsync().ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Stop was requested; drain the worker below.
        }

        try
        {
            await worker.StopAsync(CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(DemoSpec.HostingDrainTimeoutSeconds), CancellationToken.None)
                .ConfigureAwait(false);
            await workerTask.WaitAsync(TimeSpan.FromSeconds(DemoSpec.HostingDrainTimeoutSeconds), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException
                                   || (ct.IsCancellationRequested && ex is AggregateException aggregate &&
                                       aggregate.Flatten().InnerExceptions.All(static inner => inner is OperationCanceledException)))
        {
            // Drain completed via cancellation or exceeded its timeout.
        }

        await ProbeAsync().ConfigureAwait(false);
        return;

        async Task ProbeAsync()
        {
            var health = await healthChecks.CheckHealthAsync(CancellationToken.None).ConfigureAwait(false);
            var description = string.Join("; ",
                health.Entries.Select(static entry => $"{entry.Key}: {entry.Value.Description ?? entry.Value.Status.ToString()}"));
            monitor.HostingHealth(health.Status.ToString(), description);
        }
    }

    private sealed class DemoWorkerService(ILogger logger, ParallelOptionsRivulet options, DemoRunMonitor monitor)
        : ParallelWorkerService<int, int>(logger, options)
    {
        protected override async IAsyncEnumerable<int> GetSourceItems([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            for (var i = 1;; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                monitor.HostingSourceProduced(i);
                yield return i;

                await Task.Yield();
            }
            // ReSharper disable once IteratorNeverReturns
        }

        protected override async Task<int> ProcessAsync(int item, CancellationToken cancellationToken)
        {
            monitor.HostingItemStarted();
            try
            {
                await Task.Delay(DemoSpec.HostingItemDelayMs, cancellationToken).ConfigureAwait(false);
                return item * 2;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                monitor.HostingItemFailed(ex);
                throw;
            }
            finally
            {
                monitor.HostingItemCompleted();
            }
        }
    }

    private sealed class DemoBackgroundService(ILogger logger, ParallelOptionsRivulet options, DemoRunMonitor monitor)
        : ParallelBackgroundService<int>(logger, options)
    {
        protected override async IAsyncEnumerable<int> GetItemsAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            for (var i = 1;; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                monitor.HostingSourceProduced(i);
                yield return i;

                await Task.Yield();
            }
            // ReSharper disable once IteratorNeverReturns
        }

        protected override async ValueTask ProcessItemAsync(int item, CancellationToken cancellationToken)
        {
            monitor.HostingItemStarted();
            try
            {
                await Task.Delay(DemoSpec.HostingItemDelayMs, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                monitor.HostingItemFailed(ex);
                throw;
            }
            finally
            {
                monitor.HostingItemCompleted();
            }
        }
    }

    // ── Testing ──────────────────────────────────────────────────────────────

    public static async Task RunTestingAsync(CancellationToken ct, TestingRunOptions o, DemoRunMonitor? monitor = null)
    {
        monitor ??= new DemoRunMonitor();
        using var time = new VirtualTimeProvider();
        var virtualDelay = TimeSpan.FromSeconds(DemoLimits.Clamp(o.VirtualDelaySeconds, DemoLimits.VirtualDelayMinSeconds, DemoLimits.VirtualDelayMaxSeconds));
        var delayTask = time.CreateDelay(virtualDelay);
        time.AdvanceTime(virtualDelay);
        monitor.SetTestingVirtualTime(time.CurrentTime);
        monitor.TestingEvent(time.CurrentTime, "VirtualTimeProvider", "delay", $"Advanced {virtualDelay.TotalSeconds:0}s");
        await delayTask.ConfigureAwait(false);
        if (o.Scenario == DemoSpec.DefaultTestingScenario)
        {
            var second = time.CreateDelay(virtualDelay);
            time.AdvanceTime(virtualDelay);
            monitor.SetTestingVirtualTime(time.CurrentTime);
            monitor.TestingEvent(time.CurrentTime, "VirtualTimeProvider", "delay", $"Advanced {virtualDelay.TotalSeconds:0}s");
            await second.ConfigureAwait(false);
        }

        var itemsCount = DemoLimits.Clamp(o.Items, DemoLimits.TestingItemsMin, DemoLimits.TestingItemsMax);
        var maxConcurrency = DemoLimits.Clamp(o.MaxConcurrency, DemoLimits.MinConcurrency, DemoLimits.TestingConcurrencyMax);
        var chaos = new ChaosInjector(Math.Clamp(o.FailureRate, 0, 1),
            TimeSpan.FromMilliseconds(DemoLimits.Clamp(o.ArtificialDelayMs, DemoLimits.ArtificialDelayMinMs, DemoLimits.ArtificialDelayMaxMs)));

        var asserter = new ConcurrencyAsserter();
        var processed = 0;
        await Enumerable.Range(0, itemsCount).SelectParallelAsync(
            async (i, token) =>
            {
                using (asserter.Enter())
                {
                    monitor.TestingConcurrency(asserter.CurrentConcurrency, asserter.MaxConcurrency);
                    try
                    {
                        await chaos.ExecuteAsync(() => Task.FromResult(i), token).ConfigureAwait(false);
                    }
                    catch (ChaosException)
                    {
                        /* expected injected fault */
                        monitor.TestingFaultInjected();
                        monitor.TestingFaultRecovered();
                    }
                }

                monitor.TestingConcurrency(asserter.CurrentConcurrency, asserter.MaxConcurrency);
                monitor.TestingItemsChanged(Interlocked.Increment(ref processed));
                return i;
            },
            new ParallelOptionsRivulet { MaxDegreeOfParallelism = maxConcurrency, ErrorMode = ErrorMode.BestEffort },
            ct).ConfigureAwait(false);

        // Real assertion outcome: the asserter must observe no more than the configured ceiling.
        _ = asserter.MaxConcurrency <= DemoLimits.Clamp(o.AsserterLimit, DemoLimits.AsserterLimitMin, DemoLimits.AsserterLimitMax);

        var capacity = DemoLimits.Clamp(o.FakeChannelCapacity, DemoLimits.FakeChannelCapacityMin, DemoLimits.FakeChannelCapacityMax);
        using var channel = new FakeChannel<int>(capacity);
        var writes = o.Scenario == "Bounded channel backpressure" ? capacity * 3 : Math.Min(itemsCount, capacity * 2);
        monitor.SetTestingPlannedWrites(writes);
        // ReSharper disable AccessToDisposedClosure
        var writer = Task.Run(async () =>
            {
                for (var i = 0; i < writes; i++)
                {
                    await channel.WriteAsync(i, ct).ConfigureAwait(false);
                    monitor.TestingChannelCounts(channel.WriteCount, channel.ReadCount, channel.Reader.Count);
                }

                channel.Complete();
            },
            ct);
        var reader = Task.Run(async () =>
            {
                // Read through the fake channel: its ReadCount does not see reads made on the inner reader.
                while (await channel.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
                {
                    _ = await channel.ReadAsync(ct).ConfigureAwait(false);
                    monitor.TestingChannelCounts(channel.WriteCount, channel.ReadCount, channel.Reader.Count);
                }
            },
            ct);
        // ReSharper restore AccessToDisposedClosure
        await Task.WhenAll(writer, reader).ConfigureAwait(false);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static bool MatchesPattern(string fileName, string pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern) || pattern is "*" or "*.*") return true;

        var regex = "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
        return System.Text.RegularExpressions.Regex.IsMatch(fileName, regex, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    private static string TempRoot(string prefix)
    {
        var root = Path.Join(AppContext.BaseDirectory, "lab-temp", $"{prefix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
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

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    private static string ResolvePath(string baseDir, string? value, string fallback)
    {
        var raw = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        return Path.IsPathRooted(raw) ? raw : Path.Join(baseDir, raw);
    }

    private static void EnsureParent(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
    }
}

/// <summary>Records real HTTP attempts, status codes, Retry-After headers, and timings for the UI.</summary>
internal sealed class DemoHttpTelemetryHandler(DemoRunMonitor monitor) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var start = Stopwatch.GetTimestamp();
        var path = request.RequestUri?.AbsolutePath ?? string.Empty;
        try
        {
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var retryAfter = response.Headers.RetryAfter?.Delta?.TotalSeconds;
            monitor.HttpAttempt(
                path,
                (int)response.StatusCode,
                retryAfter?.ToString("0.###", CultureInfo.InvariantCulture),
                Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            return response;
        }
        catch
        {
            monitor.HttpAttempt(path, 0, null, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            throw;
        }
    }
}
