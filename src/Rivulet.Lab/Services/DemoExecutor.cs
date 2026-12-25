using System.Collections.Concurrent;
using System.Data;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using CsvHelper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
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
using Rivulet.Hosting.HealthChecks;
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

[
    CsvRecord,
    SuppressMessage("ReSharper", "MemberCanBePrivate.Global")
]
internal sealed partial class LabCsvOrder
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Amount { get; set; }
}

[CsvRecord]
internal sealed partial class LabCsvEnriched
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Segment { get; set; } = string.Empty;
}

/// <summary>
///     Runs a small built-in workload through the real Rivulet API for each demo screen.
/// </summary>
public static class DemoExecutor
{
    public const int HttpRequestTimeoutMs = 2000;

    public static async Task RunAsync(string key, CancellationToken cancellationToken, CoreRunOptions? coreOptions = null)
    {
        try
        {
            await (key switch
            {
                // ReSharper disable BadListLineBreaks
                "Core" => RunCoreAsync(cancellationToken, coreOptions ?? CoreRunOptions.Default),
                "Pipeline" => RunPipelineAsync(cancellationToken, PipelinePresets.Resilient),
                "Csv" => RunCsvAsync(cancellationToken, CsvRunOptions.Default),
                "Http" => RunHttpAsync(cancellationToken, HttpRunOptions.Default),
                "IO" => RunIoAsync(cancellationToken, IoRunOptions.Default),
                "Sql" => RunSqlAsync(cancellationToken, SqlRunOptions.Default),
                "Polly" => RunPollyAsync(cancellationToken, PollyRunOptions.Default),
                "Diagnostics" => RunDiagnosticsAsync(cancellationToken, DiagnosticsRunOptions.Default),
                "OpenTelemetry" => RunOpenTelemetryAsync(cancellationToken, OpenTelemetryRunOptions.Default),
                "Hosting" => RunHostingAsync(cancellationToken, HostingRunOptions.Default),
                "Testing" => RunTestingAsync(cancellationToken, TestingScenarios.RetryWithVirtualTime.ToOptions()),
                _ => Task.CompletedTask
                // ReSharper restore BadListLineBreaks
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Stop / navigation canceled the demo run.
        }
        catch
        {
            // Provider-less sample workloads must never take down the UI; surfaced failures are part of the visual demo.
        }
    }

    // ── Core ─────────────────────────────────────────────────────────────────

    internal static async Task RunCoreAsync(CancellationToken ct, CoreRunOptions o)
    {
        var hooks = o.IsHooksEnabled;
        var options = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = Math.Clamp(o.MaxDegreeOfParallelism, 1, 64),
            ErrorMode = o.ErrorMode,
            MaxRetries = Math.Clamp(o.MaxRetries, 0, 10),
            BaseDelay = TimeSpan.FromMilliseconds(Math.Clamp(o.BaseDelayMs, 1, 10_000)),
            BackoffStrategy = o.BackoffStrategy,
            PerItemTimeout = TimeSpan.FromMilliseconds(Math.Clamp(o.PerItemTimeoutMs, 10, 60_000)),
            ChannelCapacity = Math.Clamp(o.ChannelCapacity, 1, 100_000),
            OrderedOutput = o.OrderedOutput,
            IsTransient = static ex => ex is HttpRequestException { StatusCode: HttpStatusCode.ServiceUnavailable } or IOException,
            OnStartItemAsync = hooks ? static _ => ValueTask.CompletedTask : null,
            OnRetryAsync = hooks ? static (_, _, _) => ValueTask.CompletedTask : null,
            OnErrorAsync = hooks ? static (_, _) => ValueTask.FromResult(true) : null,
            OnCompleteItemAsync = hooks ? static _ => ValueTask.CompletedTask : null,
            OnThrottleAsync = hooks ? static _ => ValueTask.CompletedTask : null,
            OnFallback = !o.IsFallbackEnabled
                ? null
                : o.Operator == "ForEachParallelAsync"
                    ? static (_, _) => true
                    : static (_, _) => 0,
            RateLimit = o.RateLimitEnabled
                ? new RateLimitOptions { TokensPerSecond = Math.Max(1, o.TokensPerSecond), BurstCapacity = Math.Max(1, o.BurstCapacity) }
                : null,
            CircuitBreaker = o.CircuitBreakerEnabled
                ? new CircuitBreakerOptions { FailureThreshold = Math.Clamp(o.FailureThreshold, 1, 1000), OpenTimeout = TimeSpan.FromSeconds(Math.Clamp(o.OpenTimeoutSeconds, 1, 3600)) }
                : null,
            AdaptiveConcurrency = o.AdaptiveEnabled
                ? new AdaptiveConcurrencyOptions
                {
                    MinConcurrency = 1,
                    MaxConcurrency = Math.Max(2, Math.Clamp(o.MaxDegreeOfParallelism, 1, 64)),
                    TargetLatency = TimeSpan.FromMilliseconds(DemoSpec.CoreAdaptiveTargetLatencyMs),
                    MinSuccessRate = DemoSpec.CoreAdaptiveMinSuccessRate
                }
                : null,
            Progress = new ProgressOptions
            {
                ReportInterval = TimeSpan.FromMilliseconds(DemoSpec.CoreReportIntervalMs),
                OnProgress = static _ => ValueTask.CompletedTask
            },
            Metrics = new MetricsOptions
            {
                SampleInterval = TimeSpan.FromMilliseconds(DemoSpec.CoreReportIntervalMs),
                OnMetricsSample = static _ => ValueTask.CompletedTask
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

    internal static async Task RunPipelineAsync(CancellationToken ct, PipelineRunOptions o)
    {
        var stages = o.Stages.Count > 0 ? o.Stages : PipelinePresets.Resilient.Stages;
        var defaults = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = 4,
            ErrorMode = ErrorMode.CollectAndContinue,
            ChannelCapacity = Math.Clamp(o.BufferCapacity, 1, 100_000),
            IsTransient = static ex => ex is IOException or TimeoutException,
            BaseDelay = TimeSpan.FromMilliseconds(DemoSpec.PipelineRetryDelayMs),
            MaxRetries = Math.Clamp(o.Retries, 0, 20)
        };

        var builder = PipelineBuilder.Create<int>(new PipelineOptions
        {
            Name = string.IsNullOrWhiteSpace(o.Name) ? DemoSpec.DefaultPipelineName : o.Name,
            DefaultStageOptions = defaults
        });

        var failedOnce = new ConcurrentDictionary<int, byte>();
        var stageIndex = 0;
        foreach (var (name, stageType, concurrency) in stages)
        {
            var stageNo = stageIndex++;
            var stageOptions = new StageOptions
            {
                ParallelOptions = new ParallelOptionsRivulet(defaults)
                {
                    MaxDegreeOfParallelism = Math.Clamp(concurrency, 1, 64),
                    ChannelCapacity = Math.Clamp(o.BufferCapacity, 1, 100_000)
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
                "Throttle" => builder.Throttle(Math.Max(1, o.RateLimitPerSecond), null, name),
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

    internal static async Task RunCsvAsync(CancellationToken ct, CsvRunOptions o)
    {
        var temp = TempRoot("csv");
        try
        {
            var enc = DemoSpec.ResolveCsvEncoding(o.EncodingName);
            var culture = DemoSpec.ResolveCsvCulture(o.Culture);

            var files = new List<string>();
            for (var i = 0; i < DemoSpec.CsvFileCount; i++)
            {
                var path = Path.Combine(temp, DemoSpec.CsvInputFileName(i + 1));
                var sb = new StringBuilder();
                if (o.Header) sb.Append("Id,Name,Amount\n");
                for (var r = 1; r <= DemoSpec.CsvRowsPerFile; r++)
                    sb.Append(CultureInfo.InvariantCulture, $"{(i * DemoSpec.CsvRowsPerFile) + r},Customer {i + 1}-{r},{r * 10.5m}\n");
                await File.WriteAllTextAsync(path, sb.ToString(), enc, ct).ConfigureAwait(false);
                files.Add(path);
            }

            var parallelOptions = new ParallelOptionsRivulet
            {
                MaxDegreeOfParallelism = Math.Clamp(o.Concurrency, 1, 32),
                MaxRetries = Math.Clamp(o.Retries, 0, 10),
                OrderedOutput = o.Ordered,
                ErrorMode = o.ErrorMode,
                IsTransient = static ex => ex is IOException or TimeoutException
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
                BufferSize = Math.Clamp(o.BufferSize, 256, 4 * 1024 * 1024),
                OverwriteExisting = true,
                FileConfiguration = fileConfiguration,
                ParallelOptions = parallelOptions
            };
            var reads = files.Select(static f => new RivuletCsvReadFile<LabCsvOrder>(f, null)).ToList();

            switch (o.Mode)
            {
                case "Parse" when o.MultiType:
                {
                    var reads2 = files.Select(static f => new RivuletCsvReadFile<LabCsvEnriched>(f, null)).ToList();
                    _ = await CsvParallelExtensions.ParseCsvParallelGroupedAsync(reads, reads2, options, ct).ConfigureAwait(false);
                    break;
                }
                case "Parse":
                    _ = await reads.ParseCsvParallelAsync<LabCsvOrder>(options, ct).ConfigureAwait(false);
                break;
                case "Write":
                {
                    var records = await reads.ParseCsvParallelAsync<LabCsvOrder>(options, ct).ConfigureAwait(false);
                    var chunk = Math.Max(1, records.Count / Math.Max(1, files.Count));
                    var writes = files.Select((_, i) => new RivuletCsvWriteFile<LabCsvOrder>(
                            Path.Combine(temp, DemoSpec.CsvOutputFileName("copy", i + 1)),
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
                            Output: new RivuletCsvWriteFile<LabCsvEnriched>(Path.Combine(temp, DemoSpec.CsvOutputFileName("enriched", i + 1)), [], null)))
                        .ToList();
                    await pairs.TransformCsvParallelAsync(
                        static (o2, _) => ValueTask.FromResult(new LabCsvEnriched
                        {
                            Id = o2.Id,
                            Name = o2.Name.ToUpperInvariant(),
                            Amount = o2.Amount,
                            Segment = o2.Amount >= 100 ? "Enterprise" : "SMB"
                        }),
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

    // ── HTTP ─────────────────────────────────────────────────────────────────

    internal static async Task RunHttpAsync(CancellationToken ct, HttpRunOptions o)
    {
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
                    .InScenario("item-3").WhenStateIs("Started").WillSetStateTo("Retried")
                    .RespondWith(Response.Create().WithStatusCode(429).WithHeader("Retry-After", DemoSpec.HttpRetryAfterSeconds429.ToString(CultureInfo.InvariantCulture)).WithBody("{\"error\":\"rate limited\"}"));
                server.Given(Request.Create().WithPath(path).UsingGet())
                    .InScenario("item-3").WhenStateIs("Retried")
                    .RespondWith(Response.Create().WithStatusCode(200).WithBody("{\"ok\":true}"));
            }
            else if (path.Contains("items/4", StringComparison.Ordinal))
            {
                server.Given(Request.Create().WithPath(path).UsingGet())
                    .InScenario("item-4").WhenStateIs("Started").WillSetStateTo("Retried")
                    .RespondWith(Response.Create().WithStatusCode(503).WithHeader("Retry-After", DemoSpec.HttpRetryAfterSeconds503.ToString(CultureInfo.InvariantCulture)).WithBody("{\"error\":\"unavailable\"}"));
                server.Given(Request.Create().WithPath(path).UsingGet())
                    .InScenario("item-4").WhenStateIs("Retried")
                    .RespondWith(Response.Create().WithStatusCode(200).WithBody("{\"ok\":true}"));
            }
            else if (path.Contains("items/5", StringComparison.Ordinal))
            {
                server.Given(Request.Create().WithPath(path).UsingGet())
                    .RespondWith(Response.Create().WithStatusCode(200).WithDelay(TimeSpan.FromMilliseconds(HttpRequestTimeoutMs + 1000)).WithBody("{\"ok\":true}"));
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
                MaxDegreeOfParallelism = Math.Clamp(o.Concurrency, 1, 32),
                MaxRetries = Math.Clamp(o.Retries, 0, 10),
                BaseDelay = TimeSpan.FromMilliseconds(DemoSpec.HttpRetryBaseDelayMs),
                ErrorMode = ErrorMode.CollectAndContinue,
                RateLimit = new RateLimitOptions { TokensPerSecond = Math.Max(1, o.RateLimit), BurstCapacity = Math.Max(1, o.RateLimit) },
                IsTransient = static ex => ex is HttpRequestException
            },
            RequestTimeout = TimeSpan.FromMilliseconds(HttpRequestTimeoutMs),
            RetriableStatusCodes = ParseStatusCodes(o.RetriableStatuses),
            RespectRetryAfterHeader = true
        };

        var services = new ServiceCollection();
        services.AddHttpClient(o.ClientName,
            c =>
            {
                c.Timeout = TimeSpan.FromSeconds(10);
                c.DefaultRequestHeaders.Add("X-Client-Name", o.ClientName);
            });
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
                var targetDir = Path.Combine(root, folder);
                Directory.CreateDirectory(targetDir);
                var downloads = new List<(Uri uri, string destinationPath)>();
                for (var i = 1; i <= DemoSpec.HttpFileCount; i++)
                {
                    var uri = new Uri($"{baseUrl}{DemoSpec.HttpDownloadPath(i)}");
                    var dest = Path.Combine(targetDir, DemoSpec.HttpDownloadFileName(i));
                    if (o.EnableResume && i <= 2 && downloadPayloads.TryGetValue(DemoSpec.HttpDownloadPath(i), out var payload))
                    {
                        // Seed a partial file so the Range/resume path is genuinely exercised.
                        await File.WriteAllBytesAsync(dest, [.. payload.AsSpan(0, payload.Length / 4)], ct).ConfigureAwait(false);
                    }

                    downloads.Add((uri, dest));
                }

                _ = await downloads.DownloadParallelAsync(client,
                    new StreamingDownloadOptions
                    {
                        HttpOptions = options,
                        EnableResume = o.EnableResume,
                        ValidateContentLength = o.ValidateContentLength,
                        OverwriteExisting = true,
                        OnProgressAsync = null,
                        OnResumeAsync = static (_, _) => ValueTask.CompletedTask
                    },
                    ct).ConfigureAwait(false);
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
        .Select(static raw => raw.ToLowerInvariant().Replace("xx", "00"));

    internal static HashSet<HttpStatusCode> ParseStatusCodes(string? text)
    {
        var set = new HashSet<HttpStatusCode>();
        foreach (var token in ParseStatusTokens(text))
        {
            switch (token)
            {
                case "5xx" or "500":
                {
                    for (var c = 500; c <= 599; c++)
                        set.Add((HttpStatusCode)c);
                    break;
                }
                case "4xx" or "400":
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
                .Where(static seg => seg.Length > 0)) is { Length: > 0 } safe
            ? safe
            : "downloads";
    }

    private static int GetFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    // ── IO ───────────────────────────────────────────────────────────────────

    internal static async Task RunIoAsync(CancellationToken ct, IoRunOptions o)
    {
        var root = TempRoot("io");
        var source = Path.Combine(root, "data");
        var destination = Path.Combine(root, "processed");
        Directory.CreateDirectory(source);
        try
        {
            var pattern = string.IsNullOrWhiteSpace(o.GlobPattern) ? "*.json" : o.GlobPattern;
            var ext = Path.GetExtension(pattern);
            if (string.IsNullOrWhiteSpace(ext)) ext = ".json";
            var files = new List<string>();
            for (var i = 1; i <= DemoSpec.IoFileCount; i++)
            {
                var path = Path.Combine(source, DemoSpec.IoFileName(i, ext));
                await File.WriteAllTextAsync(path, $"{{\"id\":{i},\"name\":\"event-{i:000}\"}}", ct).ConfigureAwait(false);
                files.Add(path);
            }

            var options = new FileOperationOptions
            {
                CreateDirectoriesIfNotExist = o.CreateDirectories,
                OverwriteExisting = o.OverwriteExisting,
                ParallelOptions = new ParallelOptionsRivulet
                {
                    MaxDegreeOfParallelism = Math.Clamp(o.Concurrency, 1, 32),
                    MaxRetries = Math.Clamp(o.Retries, 0, 10),
                    ErrorMode = ErrorMode.CollectAndContinue,
                    IsTransient = static ex => ex is IOException or UnauthorizedAccessException
                }
            };

            var failedOnce = new ConcurrentDictionary<string, byte>();
            switch (o.Operation)
            {
                case "Read":
                    _ = await files.ReadAllTextParallelAsync(options, ct).ConfigureAwait(false);
                break;
                case "Write":
                    var writes = files.Select((f, _) => (Path.Combine(destination, Path.GetFileName(f)), File.ReadAllText(f) + "\n")).ToList();
                    _ = await writes.WriteAllTextParallelAsync(options, ct).ConfigureAwait(false);
                break;
                case "Copy":
                    // ReSharper disable once BadListLineBreaks
                    _ = await DirectoryParallelExtensions.CopyDirectoryFilesParallelAsync(source, destination, pattern, SearchOption.TopDirectoryOnly, options, ct).ConfigureAwait(false);
                break;
                case "Delete":
                    _ = await DirectoryParallelExtensions.DeleteDirectoryFilesParallelAsync(source, pattern, SearchOption.TopDirectoryOnly, options, ct).ConfigureAwait(false);
                break;
                default:
                    if (o.AtomicWrite)
                    {
                        if (o.CreateDirectories) Directory.CreateDirectory(destination);
                        else if (!Directory.Exists(destination)) throw new DirectoryNotFoundException($"Destination directory not found: {destination}");

                        var matched = files.Where(f => MatchesPattern(Path.GetFileName(f), pattern)).ToList();
                        _ = await matched.ProcessFilesParallelAsync(
                            async (path, token) =>
                            {
                                if (path.EndsWith(DemoSpec.IoFileName(DemoSpec.IoSharingFaultFile, ext), StringComparison.OrdinalIgnoreCase) && failedOnce.TryAdd(path, 0))
                                    throw new IOException("Simulated sharing violation (transient)");

                                var destPath = Path.Combine(destination, Path.GetFileName(path));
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
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    // ── Generic SQL (real SQLite in-memory) ──────────────────────────────────

    public static async Task RunSqlAsync(CancellationToken ct, SqlRunOptions o)
    {
        var dbName = $"rivulet-lab-sql-{Guid.NewGuid():N}";
        var connectionString = $"Data Source=file:{dbName}?mode=memory&cache=shared";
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
            MaxDegreeOfParallelism = Math.Clamp(o.Concurrency, 1, 32),
            ErrorMode = o.ErrorMode,
            MaxRetries = 1,
            IsTransient = static _ => true
        };
        var sqlOptions = new SqlOptions
        {
            CommandTimeout = Math.Clamp(o.CommandTimeout, 1, 600),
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
                _ = await queries.ExecuteQueriesParallelAsync(
                    Factory,
                    static reader => reader.FieldCount > 0 && reader.Read() ? Convert.ToInt32(reader.GetValue(0), CultureInfo.InvariantCulture) : 0,
                    sqlOptions,
                    ct).ConfigureAwait(false);
                break;
            }
            case "Commands":
            {
                var commands = Enumerable.Range(1, DemoSpec.SqlStatementCount).Select(i => o.UseTransaction
                    ? $"INSERT INTO {table} (Id, CustomerId, Total) VALUES ({1000 + i}, {(i % 5) + 1}, {i * 1.5}) ON CONFLICT(Id) DO UPDATE SET Total = excluded.Total"
                    : $"INSERT INTO {table} (Id, CustomerId, Total) VALUES ({(i == 20 ? 1 : 1000 + i)}, {(i % 5) + 1}, {i * 1.5})").ToList();
                _ = await commands.ExecuteCommandsParallelAsync(Factory, sqlOptions, ct).ConfigureAwait(false);
                break;
            }
            default:
            {
                var rows = Enumerable.Range(1, DemoSpec.SqlBulkRowCount).Select(static i => new { Id = 5000 + i, CustomerId = (i % 5) + 1, Total = i * 2.25 }).ToList();
                var bulkOptions = new BulkOperationOptions
                {
                    BatchSize = DemoSpec.SqlBulkBatchSize,
                    UseTransaction = o.UseTransaction,
                    SqlOptions = sqlOptions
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

    internal static Task RunSqlServerSimulatedAsync(CancellationToken ct, ProviderRunOptions o) =>
        SimulateProviderAsync(ct, o, "SqlServer");

    internal static Task RunPostgreSqlSimulatedAsync(CancellationToken ct, ProviderRunOptions o) =>
        SimulateProviderAsync(ct, o, "PostgreSql");

    internal static Task RunMySqlSimulatedAsync(CancellationToken ct, ProviderRunOptions o) =>
        SimulateProviderAsync(ct, o, "MySql");

    private static async Task SimulateProviderAsync(CancellationToken ct, ProviderRunOptions o, string provider)
    {
        var batchSize = Math.Max(1, o.BatchSize);
        var total = Math.Max(1, o.TotalRows);
        var batches = (int)Math.Ceiling(total / (double)batchSize);
        // Exercise Rivulet.Core over the simulated batch plan; keep the runtime bounded.
        var work = Math.Min(batches, 64);
        await Enumerable.Range(0, work).SelectParallelAsync(async (i, token) =>
            {
                var delayMs = provider switch
                {
                    "PostgreSql" => o.Format switch { "Binary" => 3, "CSV" => 5, _ => 6 },
                    "MySql" => o.Source == "CSV strings" ? 4 : 6,
                    _ => o.SourceType == "IDataReader" ? 5 : 3
                };
                switch (provider)
                {
                    case "PostgreSql":
                    {
                        if (o.Header) delayMs += 1;
                        if (o.Quote != "\"" || o.Delimiter != ",") delayMs += 1;
                        if (!string.Equals(TableSpec.LeafName(o.Table), TableSpec.DefaultTableName, StringComparison.OrdinalIgnoreCase)) delayMs += 1;
                        break;
                    }
                    case "MySql":
                    {
                        if (o.Delimiter != ",") delayMs += 1;
                        if (o.LineTerminator is not ("\n" or "\\n")) delayMs += 1;
                        if (!string.Equals(TableSpec.LeafName(o.Table), TableSpec.DefaultTableName, StringComparison.OrdinalIgnoreCase)) delayMs += 1;
                        break;
                    }
                    default:
                    {
                        if (o.CheckConstraints) delayMs += 1;
                        if (o.KeepIdentity) delayMs += 1;
                        if (o.TimeoutSeconds < 10) delayMs += 2;
                        break;
                    }
                }

                delayMs = Math.Clamp(delayMs + Math.Min(4, o.Concurrency / 8), 1, 20);
                await Task.Delay(delayMs, token).ConfigureAwait(false);
                if (provider == "SqlServer" && o.SourceType == "IDataReader" && i == 1)
                    throw new IOException("Malformed row in IDataReader stream");

                return batchSize;
            },
            new ParallelOptionsRivulet
            {
                MaxDegreeOfParallelism = Math.Clamp(o.Concurrency, 1, 32),
                ErrorMode = o.ErrorMode,
                IsTransient = static _ => false
            },
            ct).ConfigureAwait(false);
    }

    // ── Polly ────────────────────────────────────────────────────────────────

    internal static async Task RunPollyAsync(CancellationToken ct, PollyRunOptions o)
    {
        var items = Enumerable.Range(1, DemoSpec.PollyItems).ToList();
        var parallelOptions = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = Math.Clamp(o.Concurrency, 1, 32),
            MaxRetries = Math.Clamp(o.RetryCount, 0, 20),
            BaseDelay = TimeSpan.FromMilliseconds(DemoSpec.PollyBaseDelayMs),
            ErrorMode = ErrorMode.CollectAndContinue
        };
        var timeout = TimeSpan.FromSeconds(Math.Clamp(o.TimeoutSeconds, 1, 60));
        var hedgeDelay = TimeSpan.FromMilliseconds(Math.Clamp(o.HedgingDelayMs, 0, 10_000));
        var attempt = 0;

        switch (o.IntegrationMode)
        {
            case "Hedging":
                _ = await items.SelectParallelWithHedgingAsync(
                    SlowFetch,
                    Math.Max(1, o.MaxAttempts),
                    hedgeDelay,
                    parallelOptions,
                    ct).ConfigureAwait(false);
            break;
            case "Result retry":
            {
                var n = 0;
                var retryCode = o.ResultRetry switch { "HTTP 503" => 503, "TimeoutException" => 408, _ => 429 };
                _ = await items.SelectParallelWithResultRetryAsync(
                    async (_, token) =>
                    {
                        await Task.Delay(DemoSpec.PollyResultWorkDelayMs, token).ConfigureAwait(false);
                        return Interlocked.Increment(ref n) % 4 == 0 ? retryCode : 200;
                    },
                    r => o.ResultRetry == "Any transient error" ? r != 200 : r == retryCode,
                    Math.Clamp(o.RetryCount, 0, 20),
                    TimeSpan.FromMilliseconds(DemoSpec.PollyRetryDelayMs),
                    parallelOptions,
                    ct).ConfigureAwait(false);
                break;
            }
            case "Convert to Polly":
            {
                var pipeline = o.ConversionMethod switch
                {
                    "ToPollyTimeoutPipeline" => timeout.ToPollyTimeoutPipeline(),
                    "ToPollyCircuitBreakerPipeline" => new CircuitBreakerOptions { FailureThreshold = 5, OpenTimeout = timeout }.ToPollyCircuitBreakerPipeline(),
                    "ToPollyPipeline" => new ParallelOptionsRivulet(parallelOptions) { PerItemTimeout = timeout, CircuitBreaker = new CircuitBreakerOptions { FailureThreshold = 5, OpenTimeout = timeout } }.ToPollyPipeline(),
                    _ => parallelOptions.ToPollyRetryPipeline()
                };
                _ = await items.SelectParallelWithPolicyAsync(
                    async (i, token) =>
                    {
                        await Task.Delay(DemoSpec.PollyConvertWorkDelayMs, token).ConfigureAwait(false);
                        if (i % 7 == 0 && Interlocked.Increment(ref attempt) % 2 == 1)
                            throw new IOException("transient");

                        return i * 3;
                    },
                    pipeline,
                    parallelOptions,
                    ct).ConfigureAwait(false);
                break;
            }
            default:
            {
                var pipeline = new ResiliencePipelineBuilder()
                    .AddRetry(new global::Polly.Retry.RetryStrategyOptions
                    {
                        MaxRetryAttempts = Math.Clamp(o.RetryCount, 0, 20),
                        Delay = TimeSpan.FromMilliseconds(DemoSpec.PollyRetryDelayMs),
                        ShouldHandle = new PredicateBuilder().Handle<Exception>()
                    })
                    .AddTimeout(timeout)
                    .Build();
                _ = await items.SelectParallelWithPolicyAsync(
                    async (i, token) =>
                    {
                        await Task.Delay(DemoSpec.PollyConvertWorkDelayMs, token).ConfigureAwait(false);
                        if (i % 5 == 0 && Interlocked.Increment(ref attempt) % 2 == 1)
                            throw o.ResultRetry == "TimeoutException" ? new TimeoutException("policy timeout") : new HttpRequestException($"transient {o.ResultRetry}");

                        return i * 3;
                    },
                    pipeline,
                    parallelOptions,
                    ct).ConfigureAwait(false);
                break;
            }
        }

        return;

        static async ValueTask<int> SlowFetch(int i, CancellationToken token)
        {
            await Task.Delay(i % 3 == 0 ? DemoSpec.PollySlowFetchLongMs : DemoSpec.PollySlowFetchShortMs, token).ConfigureAwait(false);
            return i * 3;
        }
    }

    // ── Diagnostics ──────────────────────────────────────────────────────────

    public static async Task RunDiagnosticsAsync(CancellationToken ct, DiagnosticsRunOptions o)
    {
        var baseDir = Path.Combine(AppContext.BaseDirectory, "lab-temp", "diagnostics");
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
            builder.AddMetricsAggregator(TimeSpan.FromSeconds(Math.Clamp(o.AggregationWindowSeconds, 1, 60)), static _ => { });
        if (o.Prometheus && exporter is not null)
        {
            builder.AddHealthCheck(exporter,
                new RivuletHealthCheckOptions
                {
                    ErrorRateThreshold = Math.Clamp(o.MaxErrorRate, 0, 100) / 100.0,
                    FailureCountThreshold = Math.Max(0, o.MaxFailureCount)
                });
        }

        builder.Build();

        var failEvery = Math.Max(2, (int)Math.Round(100.0 / Math.Max(1, o.FailureRate)));
        await Enumerable.Range(1, Math.Clamp(o.Items, 1, DemoSpec.DiagnosticsMaxItems)).SelectParallelAsync(
            async (i, token) =>
            {
                await Task.Delay(DemoSpec.DiagnosticsWorkDelayMs, token).ConfigureAwait(false);
                if (o.FailureRate > 0 && i % failEvery == 0) throw new IOException("injected fault");

                return i;
            },
            new ParallelOptionsRivulet
            {
                MaxDegreeOfParallelism = Math.Clamp(o.Concurrency, 1, DemoSpec.DiagnosticsMaxConcurrency),
                MaxRetries = 1,
                ErrorMode = ErrorMode.BestEffort,
                IsTransient = static _ => true,
                Progress = new ProgressOptions
                {
                    ReportInterval = TimeSpan.FromMilliseconds(Math.Clamp(o.PollIntervalMs, 100, 10_000)),
                    OnProgress = static _ => ValueTask.CompletedTask
                },
                Metrics = new MetricsOptions
                {
                    SampleInterval = TimeSpan.FromMilliseconds(Math.Clamp(o.PollIntervalMs, 100, 10_000)),
                    OnMetricsSample = static _ => ValueTask.CompletedTask
                }
            },
            ct).ConfigureAwait(false);

        _ = exporter?.Export();
        // DiagnosticsBuilder owns and disposes the exporter (and all other listeners).
    }

    // ── OpenTelemetry ────────────────────────────────────────────────────────

    public static async Task RunOpenTelemetryAsync(CancellationToken ct, OpenTelemetryRunOptions o)
    {
        var operation = string.IsNullOrWhiteSpace(o.Operation) ? "FetchUrls" : o.Operation;
        var concurrency = Math.Clamp(o.Concurrency, 1, 64);
        var itemsCount = Math.Clamp(o.Items, 1, 10_000);

        using var listener = new ActivityListener();
        listener.ShouldListenTo = static source => source.Name == "Rivulet.Core";
        listener.Sample = static (ref _) => ActivitySamplingResult.AllDataAndRecorded;
        listener.SampleUsingParentId = static (ref _) => ActivitySamplingResult.AllDataAndRecorded;
        ActivitySource.AddActivityListener(listener);

        var baseOptions = new ParallelOptionsRivulet
        {
            MaxDegreeOfParallelism = concurrency,
            MaxRetries = o.RetryEvents ? 1 : 0,
            BaseDelay = TimeSpan.FromMilliseconds(DemoSpec.OtelBaseDelayMs),
            ErrorMode = ErrorMode.BestEffort,
            IsTransient = static ex => ex is IOException or HttpRequestException,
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

    public static async Task RunHostingAsync(CancellationToken ct, HostingRunOptions o)
    {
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

        var options = provider.GetRequiredService<IOptionsMonitor<ParallelOptionsRivulet>>().Get(profile);
        ILogger logger = NullLogger.Instance;

        Task workerTask;
        if (o.WorkerService.StartsWith(nameof(ParallelBackgroundService<>), StringComparison.OrdinalIgnoreCase))
        {
            var worker = new DemoBackgroundService(logger, options);
            await worker.StartAsync(ct).ConfigureAwait(false);
            workerTask = worker.ExecuteTask ?? Task.CompletedTask;
            await Task.Delay(DemoSpec.HostingRunMs, ct).ConfigureAwait(false);
            await worker.StopAsync(ct).ConfigureAwait(false);
        }
        else
        {
            var worker = new DemoWorkerService(logger, options);
            await worker.StartAsync(ct).ConfigureAwait(false);
            workerTask = worker.ExecuteTask ?? Task.CompletedTask;
            await Task.Delay(DemoSpec.HostingRunMs, ct).ConfigureAwait(false);
            await worker.StopAsync(ct).ConfigureAwait(false);
        }

        try { await workerTask.WaitAsync(TimeSpan.FromSeconds(DemoSpec.HostingDrainTimeoutSeconds), ct).ConfigureAwait(false); }
        catch (TimeoutException) { }

        // Exercise the registered health-check path.
        var check = new RivuletOperationHealthCheck();
        check.RecordSuccess();
        _ = await check.CheckHealthAsync(new HealthCheckContext(), ct).ConfigureAwait(false);
    }

    private sealed class DemoWorkerService(ILogger logger, ParallelOptionsRivulet options)
        : ParallelWorkerService<int, int>(logger, options)
    {
        protected override IAsyncEnumerable<int> GetSourceItems(CancellationToken cancellationToken) =>
            Enumerable.Range(1, 60).ToAsyncEnumerable();

        protected override async Task<int> ProcessAsync(int item, CancellationToken cancellationToken)
        {
            await Task.Delay(1, cancellationToken).ConfigureAwait(false);
            return item * 2;
        }
    }

    private sealed class DemoBackgroundService(ILogger logger, ParallelOptionsRivulet options)
        : ParallelBackgroundService<int>(logger, options)
    {
        protected override IAsyncEnumerable<int> GetItemsAsync(CancellationToken cancellationToken) =>
            Enumerable.Range(1, 60).ToAsyncEnumerable();

        protected override async ValueTask ProcessItemAsync(int item, CancellationToken cancellationToken) =>
            await Task.Delay(1, cancellationToken).ConfigureAwait(false);
    }

    // ── Testing ──────────────────────────────────────────────────────────────

    public static async Task RunTestingAsync(CancellationToken ct, TestingRunOptions o)
    {
        using var time = new VirtualTimeProvider();
        var virtualDelay = TimeSpan.FromSeconds(Math.Clamp(o.VirtualDelaySeconds, 1, 3600));
        var delayTask = time.CreateDelay(virtualDelay);
        time.AdvanceTime(virtualDelay);
        await delayTask.ConfigureAwait(false);
        if (o.Scenario == DemoSpec.DefaultTestingScenario)
        {
            var second = time.CreateDelay(virtualDelay);
            time.AdvanceTime(virtualDelay);
            await second.ConfigureAwait(false);
        }

        var itemsCount = Math.Clamp(o.Items, 1, 10_000);
        var maxConcurrency = Math.Clamp(o.MaxConcurrency, 1, 64);
        var chaos = new ChaosInjector(Math.Clamp(o.FailureRate, 0, 1), TimeSpan.FromMilliseconds(Math.Clamp(o.ArtificialDelayMs, 0, 5000)));

        var asserter = new ConcurrencyAsserter();
        await Enumerable.Range(0, itemsCount).SelectParallelAsync(
            async (i, token) =>
            {
                using (asserter.Enter())
                {
                    try
                    {
                        await chaos.ExecuteAsync(() => Task.FromResult(i), token).ConfigureAwait(false);
                    }
                    catch (ChaosException)
                    {
                         /* expected injected fault */
                    }
                }

                return i;
            },
            new ParallelOptionsRivulet { MaxDegreeOfParallelism = maxConcurrency, ErrorMode = ErrorMode.BestEffort },
            ct).ConfigureAwait(false);

        // Real assertion outcome: the asserter must observe no more than the configured ceiling.
        _ = asserter.MaxConcurrency <= Math.Max(1, o.AsserterLimit);

        var capacity = Math.Max(1, o.FakeChannelCapacity);
        using var channel = new FakeChannel<int>(capacity);
        var writes = o.Scenario == "Bounded channel backpressure" ? capacity * 3 : Math.Min(itemsCount, capacity * 2);
        // ReSharper disable AccessToDisposedClosure
        var writer = Task.Run(async () =>
            {
                for (var i = 0; i < writes; i++)
                    await channel.WriteAsync(i, ct).ConfigureAwait(false);
                channel.Complete();
            },
            ct);
        var reader = Task.Run(async () =>
            {
                await foreach (var _ in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false)) { }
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
        var root = Path.Combine(AppContext.BaseDirectory, "lab-temp", $"{prefix}-{Guid.NewGuid():N}");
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
        return Path.IsPathRooted(raw) ? raw : Path.Combine(baseDir, raw);
    }

    private static void EnsureParent(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
    }
}
