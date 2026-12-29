# Rivulet.Core

<!-- DESCRIPTION_START -->
**Safe, async-first parallel operators with bounded concurrency, retries, and backpressure for I/O-heavy workloads.**
<!-- DESCRIPTION_END -->

**Watch the demo:**

https://github.com/user-attachments/assets/36eb5506-7e15-44b4-9735-af8cd31571ef

Transform collections in parallel while maintaining control over concurrency, errors, and resource usage.

## Installation

```bash
dotnet add package Rivulet.Core
```

## Quick Start

### Parallel Transformation

```csharp
using Rivulet.Core;

var urls = new[] { "https://api.example.com/1", "https://api.example.com/2", /* ... */ };

var results = await urls.SelectParallelAsync(
    async (url, ct) =>
    {
        using var response = await httpClient.GetAsync(url, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    },
    new ParallelOptionsRivulet
    {
        MaxDegreeOfParallelism = 32,
        MaxRetries = 3,
        IsTransient = ex => ex is HttpRequestException or TaskCanceledException,
        ErrorMode = ErrorMode.CollectAndContinue
    });
```

### Streaming Results

Process results as they complete instead of waiting for all:

```csharp
await foreach (var result in source.SelectParallelStreamAsync(
    async (item, ct) => await ProcessAsync(item, ct),
    new ParallelOptionsRivulet { MaxDegreeOfParallelism = 16 }))
{
    // Handle result immediately as it completes
    Console.WriteLine(result);
}
```

### Parallel Side Effects

Execute actions in parallel without collecting results:

```csharp
await items.ForEachParallelAsync(
    async (item, ct) => await SaveToDbAsync(item, ct),
    new ParallelOptionsRivulet
    {
        MaxDegreeOfParallelism = 10,
        ErrorMode = ErrorMode.FailFast
    });
```

### Batch Processing

Process items in batches for efficient bulk operations:

```csharp
// Materialize results - process 100 items at a time
var results = await items.BatchParallelAsync(
    batchSize: 100,
    async (batch, ct) =>
    {
        // Process entire batch together (e.g., bulk database insert)
        await BulkInsertAsync(batch, ct);
        return batch.Count();
    },
    new ParallelOptionsRivulet
    {
        MaxDegreeOfParallelism = 5
    });

// Streaming results - process batches as they're ready (itemStream is an IAsyncEnumerable<T>)
await foreach (var batchResult in itemStream.BatchParallelStreamAsync(
    batchSize: 50,
    async (batch, ct) =>
    {
        await ProcessBatchAsync(batch, ct);
        return batch.Count();
    },
    new ParallelOptionsRivulet { MaxDegreeOfParallelism = 10 },
    batchTimeout: TimeSpan.FromSeconds(5))) // Flush partial batch after timeout
{
    Console.WriteLine($"Processed batch: {batchResult} items");
}
```

### Ordered Output

Maintain input order for sequence-sensitive operations:

```csharp
// ETL pipeline where order matters for downstream processing
var orderedResults = await records.SelectParallelAsync(
    async (record, ct) => await TransformAsync(record, ct),
    new ParallelOptionsRivulet
    {
        MaxDegreeOfParallelism = 32,
        OrderedOutput = true  // Results match input order despite parallel processing
    });

// Streaming with ordered output
await foreach (var result in source.SelectParallelStreamAsync(
    async (x, ct) => await ProcessAsync(x, ct),
    new ParallelOptionsRivulet { OrderedOutput = true }))
{
    // Results arrive in input sequence order
}
```

When streaming, a slow item holds back every later result. Those results wait in memory, and `ChannelCapacity` does not limit them. If an item can stall, set `PerItemTimeout` and pass the cancellation token on to your I/O calls: the timeout only cancels that token, so an item that ignores it still stalls the stream. The timeout applies to each attempt, so retries add to the wait. For very long streams, prefer unordered output.

<!-- KEY_FEATURES_START -->
## Key Features

- **Bounded Concurrency** - Control max parallel operations with backpressure
- **Adaptive Concurrency** - Auto-scale workers based on latency and success rate (AIMD algorithm)
- **Retry Policies** - Automatic retries with exponential backoff for transient errors
- **Circuit Breaker** - Prevent cascading failures with automatic service protection
- **Rate Limiting** - Token bucket algorithm for controlling operation rates
- **Error Handling Modes** - FailFast, CollectAndContinue, or BestEffort
- **Streaming Support** - Process results incrementally via `IAsyncEnumerable<T>`
- **Ordered Output** - Maintain input sequence order when needed
- **Runtime Metrics** - Built-in monitoring via EventCounters and custom callbacks
- **Progress Reporting** - Periodic snapshots with throughput, ETA, and percent-complete
- **Cancellation** - Full `CancellationToken` support throughout
- **Lifecycle Hooks** - OnStart, OnComplete, OnRetry, OnError, OnThrottle, OnDrain callbacks
- **Fallback Values** - Supply default results for failed items instead of throwing
- **Per-Item Timeouts** - Enforce timeouts for individual operations
- **Works with both** `IEnumerable<T>` and `IAsyncEnumerable<T>`
<!-- KEY_FEATURES_END -->

<!-- FEATURES_START -->
## API

- **SelectParallelAsync** - Process items and collect results
- **SelectParallelStreamAsync** - Stream results as they complete
- **ForEachParallelAsync** - Run side effects in parallel; completes when all items are processed
- **BatchParallelAsync** - Process items in configurable batches
- **BatchParallelStreamAsync** - Stream processed items in configurable batches
<!-- FEATURES_END -->

## Configuration Options

```csharp
new ParallelOptionsRivulet
{
    // Concurrency control
    MaxDegreeOfParallelism = 32,        // Max concurrent operations (default: CPU cores)
    ChannelCapacity = 1024,              // Input buffer size (default: 1024)
    OrderedOutput = false,               // Return results in input order (default: false)

    // Adaptive concurrency (auto-scale workers based on performance)
    AdaptiveConcurrency = new AdaptiveConcurrencyOptions
    {
        MinConcurrency = 1,
        MaxConcurrency = 32,
        TargetLatency = TimeSpan.FromMilliseconds(100),
        MinSuccessRate = 0.95
    },

    // Error handling
    ErrorMode = ErrorMode.CollectAndContinue,  // How to handle failures
    OnErrorAsync = async (index, ex) => { /* ... */ return true; },

    // Retry policy
    MaxRetries = 3,                      // Number of retry attempts
    IsTransient = ex => ex is HttpRequestException,  // Which errors to retry
    BaseDelay = TimeSpan.FromMilliseconds(100),     // Exponential backoff base
    BackoffStrategy = BackoffStrategy.ExponentialJitter,

    // Circuit breaker (fail-fast when service is unhealthy)
    // Throws CircuitBreakerOpenException when circuit is open
    CircuitBreaker = new CircuitBreakerOptions
    {
        FailureThreshold = 5,
        SuccessThreshold = 2,
        OpenTimeout = TimeSpan.FromSeconds(30)
    },

    // Rate limiting (token bucket algorithm)
    RateLimit = new RateLimitOptions
    {
        TokensPerSecond = 100,
        BurstCapacity = 200
    },

    // Timeouts
    PerItemTimeout = TimeSpan.FromSeconds(30),  // Timeout per attempt; cancels the token passed to your delegate

    // Lifecycle hooks
    OnStartItemAsync = async (index) => { /* ... */ },
    OnCompleteItemAsync = async (index) => { /* ... */ },
    OnRetryAsync = async (index, attempt, ex) => { /* called before backoff delay */ },
    OnThrottleAsync = async (count) => { /* called when producer waits for channel space */ },
    OnDrainAsync = async (count) => { /* called once when input completes; count is remaining queued items */ },

    // Fallback value when all retries are exhausted (keeps result count == input count)
    OnFallback = (index, ex) => ex is TimeoutException ? (object?)"timeout" : null,

    // Progress reporting (ETL jobs, bulk imports)
    Progress = new ProgressOptions
    {
        ReportInterval = TimeSpan.FromSeconds(5),
        OnProgress = async snapshot =>
        {
            Console.WriteLine($"{snapshot.PercentComplete:F1}% — {snapshot.ItemsPerSecond:F0} items/s");
        }
    },

    // Runtime metrics (export to Prometheus, App Insights, DataDog, etc.)
    Metrics = new MetricsOptions
    {
        SampleInterval = TimeSpan.FromSeconds(10),
        OnMetricsSample = async snapshot => { /* export snapshot, including snapshot.QueueDepth */ }
    }
}
```

## Error Modes

- **FailFast** - Stop immediately on first error and throw
- **CollectAndContinue** - Continue processing, collect all errors, throw `AggregateException` at end
- **BestEffort** - Continue processing, return successful results only, suppress errors

When the `CancellationToken` is cancelled, workers stop taking queued items. Items that never ran are not counted as started or failed in metrics and progress, and do not trigger `OnErrorAsync`. With `CollectAndContinue`, items cancelled while running are part of the `AggregateException`. If no item was running and none had failed, `SelectParallelAsync` and `SelectParallelStreamAsync` throw `OperationCanceledException`.

## Framework Support

- .NET 10.0
- .NET 11.0

## Documentation & Source

- **GitHub Repository**: [https://github.com/Jeffeek/Rivulet](https://github.com/Jeffeek/Rivulet)
- **Report Issues**: [https://github.com/Jeffeek/Rivulet/issues](https://github.com/Jeffeek/Rivulet/issues)
- **License**: MIT

## Performance Tips

1. **Choose appropriate parallelism** - Start with `MaxDegreeOfParallelism = 32` for I/O-bound work
2. **Use streaming** for large datasets - `SelectParallelStreamAsync` reduces memory usage
3. **Set per-item timeouts** - Prevent hung operations from blocking the pipeline
4. **Configure backpressure** - Adjust `ChannelCapacity` based on memory constraints
5. **Handle transient errors** - Use `IsTransient` and `MaxRetries` for flaky APIs

## License

MIT License - see LICENSE file for details

---

**Made with ❤️ by Jeffeek** | [NuGet](https://www.nuget.org/packages/Rivulet.Core/) | [GitHub](https://github.com/Jeffeek/Rivulet)
