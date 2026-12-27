# Rivulet.Pipeline

<!-- DESCRIPTION_START -->
Multi-stage pipeline composition for Rivulet with fluent API, per-stage concurrency, backpressure management between stages, and streaming support.
<!-- DESCRIPTION_END -->

**Watch the demo:**

https://github.com/user-attachments/assets/6553185d-c983-40cf-8a04-2163c6964bf2

<!-- KEY_FEATURES_START -->
## Features

- **Fluent Builder API** - Type-safe pipeline construction with IntelliSense support
- **Per-Stage Concurrency** - Different parallelism levels for each processing stage
- **Backpressure Management** - Automatic flow control between stages using channels
- **Streaming & Buffered Modes** - Memory-efficient streaming or materialized results
- **Full Rivulet.Core Integration** - Retries, circuit breakers, rate limiting, metrics
<!-- KEY_FEATURES_END -->

<!-- FEATURES_START -->
## API

- **PipelineBuilder.Create** - Create type-safe pipeline builders with fluent API
- **SelectParallel** - Parallel transform stage with async/sync selectors
- **WhereParallel** - Parallel filter stage with async/sync predicates
- **Batch** - Group items into fixed-size batches with optional timeout
- **BatchSelectParallel** - Batch and transform items in parallel
- **SelectManyParallel** - Flatten/expand collections in parallel
- **Tap** - Execute side effects without transforming items
- **Buffer** - Decouple upstream/downstream with channel-based buffering
- **Throttle** - Rate limit items using token bucket algorithm
- **ExecuteAsync** - Execute pipeline and collect all results
- **ExecuteStreamAsync** - Stream results as IAsyncEnumerable
<!-- FEATURES_END -->

## Quick Start

```csharp
using Rivulet.Pipeline;

var pipeline = PipelineBuilder.Create<string>("MyPipeline")
    .SelectParallel(
        async (url, ct) => await httpClient.GetStringAsync(url, ct),
        new StageOptions { ParallelOptions = new() { MaxDegreeOfParallelism = 32 } })
    .SelectParallel(
        (html, ct) => ValueTask.FromResult(ParseHtml(html)),
        new StageOptions { ParallelOptions = new() { MaxDegreeOfParallelism = 16 } })
    .Batch(100)
    .SelectParallel(
        async (batch, ct) => { await db.BulkInsertAsync(batch, ct); return batch.Count; },
        new StageOptions { ParallelOptions = new() { MaxDegreeOfParallelism = 4 } })
    .Build();

// Execute with streaming (memory efficient)
await foreach (var result in pipeline.ExecuteStreamAsync(urls.ToAsyncEnumerable()))
{
    Console.WriteLine($"Batch saved: {result} records");
}

// Or materialize all results
var results = await pipeline.ExecuteAsync(urls);
```

## Stage Types

| Stage | Description |
|-------|-------------|
| `SelectParallel` | Transform each item in parallel |
| `WhereParallel` | Filter items in parallel |
| `Batch` | Group items into fixed-size batches |
| `BatchSelectParallel` | Batch and transform in one stage |
| `SelectManyParallel` | Flatten collections in parallel |
| `Tap` | Execute side effects without transformation |
| `Buffer` | Decouple stages with explicit buffering |
| `Throttle` | Rate limit items flowing through |

## Pipeline-Wide Configuration

```csharp
var pipeline = PipelineBuilder.Create<string>("ResilientPipeline")
    .SelectParallel(ProcessAsync)
    .WithRetries(3, strategy: BackoffStrategy.ExponentialJitter)
    .WithCircuitBreaker(5, TimeSpan.FromSeconds(30))
    .WithRateLimit(100, burstCapacity: 200)
    .Build();
```

`WithRetries` defaults to `BackoffStrategy.ExponentialJitter` when no strategy is supplied.

## Stage Options and Pipeline Defaults

`StageOptions.ParallelOptions` is merged with `PipelineOptions.DefaultStageOptions` property by property:
only properties explicitly assigned on the stage override the pipeline defaults, and unassigned properties
(including callbacks, retries, circuit breaker, and rate limiting) are inherited. Assigning `null` explicitly
clears a default. If `ParallelOptions` is omitted entirely, the pipeline defaults are used as-is.

## Documentation

See the [full documentation](https://rivulet2.readthedocs.io/) for detailed guides and API reference.

## Framework Support

- .NET 10.0
- .NET 11.0

## Documentation & Source

- **GitHub Repository**: [https://github.com/Jeffeek/Rivulet](https://github.com/Jeffeek/Rivulet)
- **Report Issues**: [https://github.com/Jeffeek/Rivulet/issues](https://github.com/Jeffeek/Rivulet/issues)
- **License**: MIT

## License

MIT License - see LICENSE file for details

---

**Made with ❤️ by Jeffeek** | [NuGet](https://www.nuget.org/packages/Rivulet.Pipeline/) | [GitHub](https://github.com/Jeffeek/Rivulet)
