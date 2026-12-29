using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading.Channels;
using Rivulet.Core.Internal;
using Rivulet.Core.Observability;
using Rivulet.Core.Resilience;

namespace Rivulet.Core;

/// <summary>
///     Provides async-first parallel LINQ operators with bounded concurrency, retries, and backpressure for I/O-heavy
///     workloads.
/// </summary>
public static class AsyncParallelLinq
{
    /// <summary>
    /// Processes the source sequence in parallel using the provided asynchronous selector, applying the supplied parallel options for concurrency, ordering, and error-handling policy.
    /// </summary>
    /// <param name="source">The sequence of items to process.</param>
    /// <param name="taskSelector">An asynchronous selector that produces a result for each source item. The selector receives the item and a <see cref="CancellationToken"/>.</param>
    /// <param name="options">Parallelization and behavior options; controls max degree of parallelism, ordered vs unordered output, error mode, throttling hooks, and related settings. If null, defaults are used.</param>
    /// <param name="cancellationToken">Token to observe for cancellation.</param>
    /// <returns>
    /// A list of results produced by applying <paramref name="taskSelector"/> to each item. If <see cref="ParallelOptionsRivulet.OrderedOutput"/> is true, results are returned in the original source order; otherwise the order is unspecified.
    /// </returns>
    /// <exception cref="AggregateException">Thrown when <c>ErrorMode.CollectAndContinue</c> is used and one or more item processors failed or were cancelled while running; the aggregate contains all collected exceptions.</exception>
    /// <exception cref="Exception">When <c>ErrorMode.FailFast</c> is used, the first non-<see cref="OperationCanceledException"/> error encountered is propagated after worker cleanup.</exception>
    /// <exception cref="OperationCanceledException">Thrown when the operation is cancelled via the cancellation token.</exception>
    public static async Task<List<TResult>> SelectParallelAsync<TSource, TResult>(
        this IEnumerable<TSource> source,
        Func<TSource, CancellationToken, ValueTask<TResult>> taskSelector,
        ParallelOptionsRivulet? options = null,
        CancellationToken cancellationToken = default
    )
    {
        (options, var cts, var token) = InitializeOptionsAndCancellation(options, cancellationToken);
        using (cts)
        {
            var results = options.OrderedOutput
                ? null
                : new ConcurrentBag<TResult>();
            var orderedResults = options.OrderedOutput
                ? new ConcurrentDictionary<int, TResult>()
                : null;
            var errors = new ConcurrentBag<Exception>();
            var sharedFirstRealError = new StrongBox<Exception?>(null);

            var sourceList = source as ICollection<TSource> ?? [.. source];
            var totalItems = sourceList.Count;

#pragma warning disable CA2007
            await using var infrastructure = InitializeInfrastructure(options, totalItems, token);
#pragma warning restore CA2007

            var effectiveMaxWorkers = infrastructure.EffectiveMaxWorkers;
            var metricsTracker = infrastructure.MetricsTracker;

            var channel = CreateBoundedInputChannel<(int idx, TSource item)>(options.ChannelCapacity);

            var writerTask = Task.Run(async () =>
                {
                    var i = 0;
                    var completed = false;
                    try
                    {
                        foreach (var item in sourceList)
                        {
                            token.ThrowIfCancellationRequested();
                            var itemCount = i + 1;
                            if (!await TryWriteWithBackpressureTrackingAsync(
                                        channel.Writer,
                                        (i, item),
                                        itemCount,
                                        options,
                                        metricsTracker,
                                        token)
                                    .ConfigureAwait(false))
                                break;

                            i++;
                            if (options.Metrics is not null)
                                metricsTracker.SetQueueDepth(channel.Reader.Count);
                        }

                        completed = true;
                    }
                    finally
                    {
                        var remaining = channel.Reader.Count;
                        channel.Writer.TryComplete();

                        if (completed)
                            await ReportDrainAsync(options, metricsTracker, remaining).ConfigureAwait(false);
                    }
                },
                token);

            var operationId = new object();
            var workers = Enumerable.Range(0, effectiveMaxWorkers)
                .Select(_ => Task.Run(async () =>
                    {
                        OperationIdContext.Current.Value = operationId;

                        await foreach (var (idx, item) in channel.Reader.ReadAllAsync(token).ConfigureAwait(false))
                        {
                            if (options.Metrics is not null)
                                metricsTracker.SetQueueDepth(channel.Reader.Count);

                            await ExecuteWorkerLoopBodyAsync(
                                item,
                                idx,
                                taskSelector,
                                options,
                                // ReSharper disable once AccessToDisposedClosure
                                infrastructure,
                                cts,
                                errors,
                                sharedFirstRealError,
                                token,
                                (result, ct) =>
                                {
                                    ct.ThrowIfCancellationRequested();

                                    if (options.OrderedOutput && orderedResults != null)
                                        orderedResults[idx] = result;
                                    else
                                        results?.Add(result);

                                    return ValueTask.CompletedTask;
                                }).ConfigureAwait(false);
                        }
                    },
                    token))
                .ToArray();

            try
            {
                await Task.WhenAll(workers.Prepend(writerTask)).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (options.ErrorMode == ErrorMode.CollectAndContinue && errors.IsEmpty)
            {
                // Cancelled while no item was running: report it instead of returning partial results.
                throw;
            }
#pragma warning disable CA1031 // Do not catch general exception types - errors collected via error mode policy
            catch when (options.ErrorMode != ErrorMode.FailFast)
#pragma warning restore CA1031
            {
                // Errors are collected in the errors list and handled after cleanup
            }
            catch when (options.ErrorMode == ErrorMode.FailFast)
            {
                // FailFast: throw the first real exception, not cancellation exceptions from cancelled workers.
                // sharedFirstRealError is set atomically via Interlocked.CompareExchange in HandleProcessingErrorAsync,
                // ensuring deterministic selection regardless of ConcurrentBag ordering.
                if (sharedFirstRealError.Value is { } captured)
                    ExceptionDispatchInfo.Capture(captured).Throw();

                throw;
            }

            if (options.ErrorMode == ErrorMode.CollectAndContinue && !errors.IsEmpty)
                throw new AggregateException(errors);

            // If not ordered, results is guaranteed non-null (initialized at declaration)
            if (!options.OrderedOutput) return [.. results!];

            // If ordered, orderedResults is guaranteed non-null (initialized at declaration)
            var result = new List<TResult>(totalItems);

            for (var i = 0; i < totalItems; i++)
            {
                if (orderedResults!.TryGetValue(i, out var value))
                    result.Add(value);
            }

            return result;
        }
    }

    /// <summary>
    ///     Applies a transformation function to each element in an async stream in parallel with bounded concurrency,
    ///     returning results as a streaming async enumerable with built-in backpressure control.
    ///     Results may be yielded out-of-order relative to the input sequence unless
    ///     <see cref="ParallelOptionsRivulet.OrderedOutput" /> is true.
    /// </summary>
    /// <typeparam name="TSource">The type of elements in the source collection.</typeparam>
    /// <typeparam name="TResult">The type of elements in the result stream.</typeparam>
    /// <param name="source">The async source enumerable to process.</param>
    /// <param name="taskSelector">The async transformation function to apply to each element.</param>
    /// <param name="options">
    ///     Configuration options for parallel execution, including concurrency limits, retry policies, and
    ///     lifecycle hooks. If null, defaults are used.
    /// </param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>An async enumerable that yields transformed results as they complete.</returns>
    /// <exception cref="AggregateException">Thrown when <c>ErrorMode.CollectAndContinue</c> is used and one or more items or the source failed.</exception>
    /// <exception cref="OperationCanceledException">Thrown when the operation is cancelled via the cancellation token.</exception>
    [SuppressMessage("ReSharper", "AccessToDisposedClosure")]
    public static async IAsyncEnumerable<TResult> SelectParallelStreamAsync<TSource, TResult>(
        this IAsyncEnumerable<TSource> source,
        Func<TSource, CancellationToken, ValueTask<TResult>> taskSelector,
        ParallelOptionsRivulet? options = null,
        [EnumeratorCancellation]
        CancellationToken cancellationToken = default
    )
    {
        (options, var cts, var token) = InitializeOptionsAndCancellation(options, cancellationToken);
        using (cts)
        {
#pragma warning disable CA2007
            await using var infrastructure = InitializeInfrastructure(options, null, token);
#pragma warning restore CA2007

            var effectiveMaxWorkers = infrastructure.EffectiveMaxWorkers;
            var errors = new ConcurrentBag<Exception>();
            var sharedFirstRealError = new StrongBox<Exception?>(null);

            var input = CreateBoundedInputChannel<(int idx, TSource item)>(options.ChannelCapacity);
            var output = Channel.CreateBounded<(int idx, TResult result, bool failed)>(
                new BoundedChannelOptions(options.ChannelCapacity)
                {
                    SingleReader = true,
                    SingleWriter = false,
                    FullMode = BoundedChannelFullMode.Wait
                });

            var writer = Task.Run(async () =>
                {
                    var i = 0;
                    var completed = false;
                    try
                    {
                        await foreach (var item in source.WithCancellation(token).ConfigureAwait(false))
                        {
                            token.ThrowIfCancellationRequested();
                            var itemCount = i + 1;
                            if (!await TryWriteWithBackpressureTrackingAsync(
                                        input.Writer,
                                        (i, item),
                                        itemCount,
                                        options,
                                        infrastructure.MetricsTracker,
                                        token)
                                    .ConfigureAwait(false))
                                break;

                            i++;
                            if (options.Metrics is not null)
                                infrastructure.MetricsTracker.SetQueueDepth(input.Reader.Count);
                        }

                        completed = true;
                    }
                    finally
                    {
                        var remaining = input.Reader.Count;
                        input.Writer.TryComplete();

                        if (completed)
                            await ReportDrainAsync(options, infrastructure.MetricsTracker, remaining).ConfigureAwait(false);
                    }
                },
                token);

            var operationId = new object();
            var workers = Enumerable.Range(0, effectiveMaxWorkers)
                .Select(_ => Task.Run(async () =>
                    {
                        OperationIdContext.Current.Value = operationId;

                        await foreach (var (idx, item) in input.Reader.ReadAllAsync(token).ConfigureAwait(false))
                        {
                            if (options.Metrics is not null)
                                infrastructure.MetricsTracker.SetQueueDepth(input.Reader.Count);

                            var succeeded = await ExecuteWorkerLoopBodyAsync(
                                    item,
                                    idx,
                                    taskSelector,
                                    options,
                                    infrastructure,
                                    cts,
                                    errors,
                                    sharedFirstRealError,
                                    token,
                                    (result, ct) => output.Writer.WriteAsync((idx, result, false), ct))
                                .ConfigureAwait(false);

                            // A failed item must still advance the reorder cursor, or every later result stays buffered.
                            // Skipped once cancelled, so that the marker write cannot add an error of its own.
                            if (!succeeded && options.OrderedOutput && !token.IsCancellationRequested)
                                await output.Writer.WriteAsync((idx, default!, true), token).ConfigureAwait(false);
                        }
                    },
                    token))
                .ToArray();

            var reader = Task.Run(async () =>
                {
                    try
                    {
                        await Task.WhenAll(workers).ConfigureAwait(false);
                    }
                    finally
                    {
                        output.Writer.TryComplete();
                    }
                },
                CancellationToken.None);

            // True only while suspended at a yield: if the finally runs then, the consumer stopped early (break, throw, dispose).
            var abandoned = false;
            try
            {
                if (options.OrderedOutput)
                {
                    var buffer = new Dictionary<int, (TResult result, bool failed)>(options.ChannelCapacity);
                    var nextIndex = 0;

                    await foreach (var (idx, result, failed) in output.Reader.ReadAllAsync(token).ConfigureAwait(false))
                    {
                        token.ThrowIfCancellationRequested();

                        buffer[idx] = (result, failed);

                        while (buffer.Remove(nextIndex, out var next))
                        {
                            nextIndex++;
                            if (next.failed) continue;

                            abandoned = true;
                            yield return next.result;

                            abandoned = false;
                        }
                    }

                    foreach (var idx in buffer.Keys.OrderBy(static k => k).Where(idx => !buffer[idx].failed))
                    {
                        abandoned = true;
                        yield return buffer[idx].result;

                        abandoned = false;
                    }
                }
                else
                {
                    await foreach (var (_, result, _) in output.Reader.ReadAllAsync(token).ConfigureAwait(false))
                    {
                        token.ThrowIfCancellationRequested();
                        abandoned = true;
                        yield return result;

                        abandoned = false;
                    }
                }
            }
            finally
            {
                // Consumer is gone: cancel the work it abandoned, otherwise workers block forever on the full output channel.
                if (abandoned)
                    await cts.CancelAsync().ConfigureAwait(false);

                // Wait for all tasks to complete and handle errors
                Exception? taskException = null;
                try
                {
                    await Task.WhenAll(writer, reader).ConfigureAwait(false);
                }
#pragma warning disable CA1031 // Do not catch general exception types - capturing all task exceptions for error aggregation
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    taskException = ex;
                }

                // Nobody is left to observe errors from abandoned work (mostly the cancellations above).
                if (abandoned)
                {
                    taskException = null;
                    errors.Clear();
                    sharedFirstRealError.Value = null;
                }

                switch (options.ErrorMode)
                {
                    // Determine how to handle errors based on error mode
                    case ErrorMode.CollectAndContinue:
                    {
                        // Cancelled with no item errors: report the cancellation itself, as SelectParallelAsync does.
                        if (errors.IsEmpty && taskException is OperationCanceledException && token.IsCancellationRequested)
                            ExceptionDispatchInfo.Capture(taskException).Throw();

                        // Collect all errors (worker + source) and throw AggregateException
                        if (taskException != null || !errors.IsEmpty)
                        {
                            var allErrors = new List<Exception>(errors);
                            switch (taskException)
                            {
                                case null:
                                break;
                                // Add source exception or flatten AggregateException from Task.WhenAll
                                case AggregateException ae:
                                    allErrors.AddRange(ae.InnerExceptions);
                                break;
                                default:
                                    allErrors.Add(taskException);
                                break;
                            }

                            throw new AggregateException(allErrors);
                        }

                        break;
                    }
                    case ErrorMode.FailFast:
                    {
                        // FailFast: Throw the first real exception, not cancellation exceptions.
                        // sharedFirstRealError is set atomically via Interlocked.CompareExchange in HandleProcessingErrorAsync,
                        // ensuring deterministic selection regardless of ConcurrentBag ordering.
                        if (sharedFirstRealError.Value is { } captured)
                            ExceptionDispatchInfo.Capture(captured).Throw();

                        // If no real errors but task failed, propagate that (e.g., source error)
                        if (taskException != null)
                            throw taskException;

                        break;
                    }
                    // BestEffort
                    case ErrorMode.BestEffort:
                    default:
                    {
                        // BestEffort: Swallow worker errors but propagate source errors
                        // Check if this is a writer (source) exception by examining the faulted task
                        if (taskException != null && writer is { IsFaulted: true, Exception: not null })
                        {
                            // Source exception should propagate
                            throw writer.Exception.InnerException ?? writer.Exception;
                        }

                        break;
                    }
                }
            }
        }
    }

    /// <summary>
    ///     Executes an async action on each element in a stream in parallel with bounded concurrency.
    ///     No results are returned; this is suitable for side effect operations like logging or updates.
    /// </summary>
    /// <typeparam name="TSource">The type of elements in the source collection.</typeparam>
    /// <param name="source">The async source enumerable to process.</param>
    /// <param name="action">The async action to execute for each element.</param>
    /// <param name="options">
    ///     Configuration options for parallel execution, including concurrency limits, retry policies, and
    ///     lifecycle hooks. If null, defaults are used.
    /// </param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A task that completes when all items have been processed.</returns>
    /// <exception cref="OperationCanceledException">Thrown when the operation is cancelled via the cancellation token.</exception>
    public static Task ForEachParallelAsync<TSource>(
        this IAsyncEnumerable<TSource> source,
        Func<TSource, CancellationToken, ValueTask> action,
        ParallelOptionsRivulet? options = null,
        CancellationToken cancellationToken = default
    ) => SelectParallelStreamAsync(
            source,
            async (item, ct) =>
            {
                await action(item, ct).ConfigureAwait(false);
                return true;
            },
            options,
            cancellationToken
        )
        .CollectAsync(cancellationToken);

    /// <summary>
    ///     Executes an async action on each element in an enumerable in parallel with bounded concurrency.
    ///     No results are returned; this is suitable for side effect operations like logging or updates.
    /// </summary>
    /// <typeparam name="TSource">The type of elements in the source collection.</typeparam>
    /// <param name="source">The source enumerable to process.</param>
    /// <param name="action">The async action to execute for each element.</param>
    /// <param name="options">
    ///     Configuration options for parallel execution, including concurrency limits, retry policies, and
    ///     lifecycle hooks. If null, defaults are used.
    /// </param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A task that completes when all items have been processed.</returns>
    /// <exception cref="OperationCanceledException">Thrown when the operation is cancelled via the cancellation token.</exception>
    public static Task ForEachParallelAsync<TSource>(
        this IEnumerable<TSource> source,
        Func<TSource, CancellationToken, ValueTask> action,
        ParallelOptionsRivulet? options = null,
        CancellationToken cancellationToken = default
    ) => source.ToAsyncEnumerable().ForEachParallelAsync(action, options, cancellationToken);

    private static async Task CollectAsync<T>(this IAsyncEnumerable<T> source, CancellationToken ct)
    {
        await foreach (var _ in source.WithCancellation(ct).ConfigureAwait(false)) { }
    }

    /// <summary>
    ///     Groups items into batches and processes each batch in parallel with bounded concurrency.
    ///     Returns a materialized list of all batch results.
    /// </summary>
    /// <typeparam name="TSource">The type of elements in the source collection.</typeparam>
    /// <typeparam name="TResult">The type of result returned by processing each batch.</typeparam>
    /// <param name="source">The source enumerable to process.</param>
    /// <param name="batchSize">The maximum number of items in each batch.</param>
    /// <param name="batchSelector">The async function to apply to each batch.</param>
    /// <param name="options">Configuration options for parallel execution. If null, defaults are used.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>A task representing the asynchronous operation, containing a list of all batch results.</returns>
    /// <exception cref="ArgumentException">Thrown when batchSize is less than 1.</exception>
    /// <exception cref="AggregateException">
    ///     Thrown when <see cref="ErrorMode.CollectAndContinue" /> is enabled and one or more
    ///     errors occurred during processing.
    /// </exception>
    /// <exception cref="OperationCanceledException">Thrown when the operation is cancelled via the cancellation token.</exception>
    public static Task<List<TResult>> BatchParallelAsync<TSource, TResult>(
        this IEnumerable<TSource> source,
        int batchSize,
        Func<IReadOnlyList<TSource>, CancellationToken, ValueTask<TResult>> batchSelector,
        ParallelOptionsRivulet? options = null,
        CancellationToken cancellationToken = default
    )
    {
        if (batchSize < 1) throw new ArgumentException("Batch size must be at least 1.", nameof(batchSize));

        var batches = CreateBatches(source, batchSize);
        return batches.SelectParallelAsync(batchSelector, options, cancellationToken);
    }

    /// <summary>
    ///     Groups items from an async stream into batches and processes each batch in parallel with bounded concurrency.
    ///     Returns results as a streaming async enumerable with built-in backpressure control.
    /// </summary>
    /// <typeparam name="TSource">The type of elements in the source collection.</typeparam>
    /// <typeparam name="TResult">The type of result returned by processing each batch.</typeparam>
    /// <param name="source">The async source enumerable to process.</param>
    /// <param name="batchSize">The maximum number of items in each batch.</param>
    /// <param name="batchSelector">The async function to apply to each batch.</param>
    /// <param name="options">Configuration options for parallel execution. If null, defaults are used.</param>
    /// <param name="batchTimeout">Optional timeout to flush incomplete batches. If null, only size triggers batching.</param>
    /// <param name="cancellationToken">A cancellation token to cancel the operation.</param>
    /// <returns>An async enumerable that yields batch results as they complete.</returns>
    /// <exception cref="ArgumentException">Thrown when batchSize is less than 1.</exception>
    /// <exception cref="OperationCanceledException">Thrown when the operation is cancelled via the cancellation token.</exception>
    public static async IAsyncEnumerable<TResult> BatchParallelStreamAsync<TSource, TResult>(
        this IAsyncEnumerable<TSource> source,
        int batchSize,
        Func<IReadOnlyList<TSource>, CancellationToken, ValueTask<TResult>> batchSelector,
        ParallelOptionsRivulet? options = null,
        TimeSpan? batchTimeout = null,
        [EnumeratorCancellation]
        CancellationToken cancellationToken = default
    )
    {
        if (batchSize < 1) throw new ArgumentException("Batch size must be at least 1.", nameof(batchSize));

        var batches = CreateBatchesAsync(source, batchSize, batchTimeout, cancellationToken);
        await foreach (var result in batches.SelectParallelStreamAsync(batchSelector, options, cancellationToken)
                           .ConfigureAwait(false))
            yield return result;
    }

    private static IEnumerable<IReadOnlyList<TSource>> CreateBatches<TSource>(
        IEnumerable<TSource> source,
        int batchSize
    )
    {
        var batch = new List<TSource>(batchSize);
        foreach (var item in source)
        {
            batch.Add(item);
            if (batch.Count < batchSize) continue;

            yield return batch;

            batch = new(batchSize);
        }

        if (batch.Count > 0) yield return batch;
    }

    internal static async IAsyncEnumerable<IReadOnlyList<TSource>> CreateBatchesAsync<TSource>(
        IAsyncEnumerable<TSource> source,
        int batchSize,
        TimeSpan? batchTimeout,
        [EnumeratorCancellation]
        CancellationToken cancellationToken
    )
    {
        var batch = new List<TSource>(batchSize);

        if (batchTimeout.HasValue)
        {
            var (_, cts, token) = InitializeOptionsAndCancellation(null, cancellationToken);
            using (cts)
            {
                var timeout = batchTimeout.Value;

                var channel = Channel.CreateBounded<IReadOnlyList<TSource>>(new BoundedChannelOptions(16)
                {
                    SingleReader = true,
                    SingleWriter = false,
                    FullMode = BoundedChannelFullMode.Wait
                });

                var producer = Task.Run(async () =>
                    {
                        // Manual enumeration keeps one pending MoveNextAsync across timer wake-ups, so a stalled source
                        // still gets its partial batch flushed, without losing or re-reading an item.
                        IAsyncEnumerator<TSource>? enumerator = null;
                        Task<bool>? moveNext = null;
                        try
                        {
                            enumerator = source.GetAsyncEnumerator(token);
                            var flushTimer = Task.Delay(timeout, token);

                            while (true)
                            {
                                moveNext ??= enumerator.MoveNextAsync().AsTask();

                                var timedOut = batch.Count > 0 && !moveNext.IsCompleted &&
                                               await Task.WhenAny(moveNext, flushTimer).ConfigureAwait(false) == flushTimer;

                                if (!timedOut)
                                {
                                    var hasItem = await moveNext.ConfigureAwait(false);
                                    moveNext = null;
                                    if (!hasItem)
                                        break;

                                    batch.Add(enumerator.Current);
                                    if (batch.Count < batchSize && !flushTimer.IsCompleted)
                                        continue;
                                }

                                await channel.Writer.WriteAsync(batch, token).ConfigureAwait(false);
                                batch = new(batchSize);
                                flushTimer = Task.Delay(timeout, token);
                            }

                            if (batch.Count > 0) await channel.Writer.WriteAsync(batch, token).ConfigureAwait(false);
                        }
                        finally
                        {
                            channel.Writer.TryComplete();

                            // A read is only still pending here if a flush was cancelled; async iterators can't be disposed mid-MoveNext.
                            // ponytail: a source that ignores cancellation while stalled blocks here; such sources hang elsewhere too.
                            if (moveNext is not null)
                            {
                                try
                                {
                                    await moveNext.ConfigureAwait(false);
                                }
#pragma warning disable CA1031 // Do not catch general exception types - the exception that ended the loop is already propagating
                                catch (Exception)
                                {
                                    // ignored
                                }
#pragma warning restore CA1031
                            }

                            if (enumerator is not null)
                                await enumerator.DisposeAsync().ConfigureAwait(false);
                        }
                    },
                    token);

                try
                {
                    await foreach (var batchResult in channel.Reader.ReadAllAsync(token).ConfigureAwait(false))
                        yield return batchResult;

                    // Source errors surface here.
                    await producer.ConfigureAwait(false);
                }
                finally
                {
                    // The consumer may leave early: stop the producer, which would otherwise block on the full channel forever.
                    await cts.CancelAsync().ConfigureAwait(false);
                    try
                    {
                        await producer.ConfigureAwait(false);
                    }
#pragma warning disable CA1031 // Do not catch general exception types - already propagated above, or nobody is left to observe it
                    catch (Exception)
                    {
                        // ignored
                    }
#pragma warning restore CA1031
                }
            }
        }
        else
        {
            await foreach (var item in source.WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                batch.Add(item);
                if (batch.Count < batchSize) continue;

                yield return batch;

                batch = new(batchSize);
            }

            if (batch.Count > 0) yield return batch;
        }
    }

    /// <summary>
    ///     Writes an item to the bounded input channel, recording a throttle event and invoking
    ///     <see cref="ParallelOptionsRivulet.OnThrottleAsync" /> when the producer has to wait for space.
    /// </summary>
    private static async ValueTask<bool> TryWriteWithBackpressureTrackingAsync<T>(
        ChannelWriter<T> writer,
        T item,
        int itemCount,
        ParallelOptionsRivulet options,
        MetricsTrackerBase metricsTracker,
        CancellationToken token
    )
    {
        var waitToWrite = writer.WaitToWriteAsync(token);
        var throttled = !waitToWrite.IsCompletedSuccessfully;

        if (!await waitToWrite.ConfigureAwait(false))
            return false;

        await writer.WriteAsync(item, token).ConfigureAwait(false);

        if (!throttled)
            return true;

        metricsTracker.IncrementThrottleEvents();

        if (options.OnThrottleAsync is not null)
            await options.OnThrottleAsync(itemCount).ConfigureAwait(false);

        return true;
    }

    /// <summary>
    ///     Records a drain event and invokes <see cref="ParallelOptionsRivulet.OnDrainAsync" /> when the producer
    ///     has finished writing and workers are draining the remaining queued items.
    /// </summary>
    private static ValueTask ReportDrainAsync(
        ParallelOptionsRivulet options,
        MetricsTrackerBase metricsTracker,
        int remainingItems
    )
    {
        metricsTracker.IncrementDrainEvents();

        return options.OnDrainAsync?.Invoke(remainingItems) ?? ValueTask.CompletedTask;
    }

    /// <summary>
    ///     Executes a single item through the worker loop: acquire controller, process, handle result, handle errors, release.
    ///     Returns false if the item failed.
    /// </summary>
    private static async Task<bool> ExecuteWorkerLoopBodyAsync<TSource, TResult>(
        TSource item,
        int idx,
        Func<TSource, CancellationToken, ValueTask<TResult>> taskSelector,
        ParallelOptionsRivulet options,
        ParallelInfrastructure infrastructure,
        CancellationTokenSource cts,
        ConcurrentBag<Exception> errors,
        StrongBox<Exception?> sharedFirstRealError,
        CancellationToken token,
        Func<TResult, CancellationToken, ValueTask> resultHandler
    )
    {
        var startTime = 0L;
        var success = false;
        var acquiredAdaptive = false;
        var started = false;

        try
        {
            if (infrastructure.AdaptiveController is not null)
            {
                await infrastructure.AdaptiveController.AcquireAsync(token).ConfigureAwait(false);
                acquiredAdaptive = true;
                // Start timing after the slot is granted: queue wait is not latency and would pin concurrency at the minimum.
                startTime = Stopwatch.GetTimestamp();
            }

            // Acquire token bucket for the first attempt (retries acquire their own tokens in RetryPolicy)
            if (infrastructure.TokenBucket is not null)
                await infrastructure.TokenBucket.AcquireAsync(token).ConfigureAwait(false);

            token.ThrowIfCancellationRequested();
            started = true;

            var result = await ProcessItemCoreAsync(
                    item,
                    idx,
                    taskSelector,
                    options,
                    infrastructure,
                    token)
                .ConfigureAwait(false);

            await resultHandler(result, token).ConfigureAwait(false);
            success = true;
        }
        catch (OperationCanceledException) when (!started && token.IsCancellationRequested)
        {
            // The item never ran, so it is neither started nor failed. Rethrowing stops this worker.
            throw;
        }
#pragma warning disable CA1031 // Do not catch general exception types - user selector can throw any exception type
        catch (Exception ex)
#pragma warning restore CA1031
        {
            await HandleProcessingErrorAsync(
                    ex,
                    idx,
                    options,
                    infrastructure,
                    cts,
                    errors,
                    sharedFirstRealError)
                .ConfigureAwait(false);
        }
        finally
        {
            ReleaseAdaptiveController(infrastructure.AdaptiveController, acquiredAdaptive, startTime, success);
        }

        return success;
    }

    /// <summary>
    ///     Initializes all infrastructure components needed for parallel processing.
    /// </summary>
    private static ParallelInfrastructure InitializeInfrastructure(
        ParallelOptionsRivulet options,
        int? totalItems,
        CancellationToken token
    )
    {
        // The trackers start background loops, so validate them first and create them last: nothing may throw afterwards.
        options.Progress?.Validate();
        if (options.Metrics?.OnMetricsSample is not null)
            options.Metrics.Validate();

        var tokenBucket = options.RateLimit is not null
            ? new TokenBucket(options.RateLimit)
            : null;

        if (tokenBucket is not null)
            options.OnTokenBucketCreated?.Invoke(tokenBucket);

        var circuitBreaker = options.CircuitBreaker is not null
            ? new CircuitBreaker(options.CircuitBreaker)
            : null;

        var adaptiveController = options.AdaptiveConcurrency is not null
            ? new AdaptiveConcurrencyController(options.AdaptiveConcurrency)
            : null;

        var progressTracker = options.Progress is not null
            ? new ProgressTracker(totalItems, options.Progress, token)
            : null;

        var metricsTracker = MetricsTrackerBase.Create(options.Metrics, token);

        var effectiveMaxWorkers = options.AdaptiveConcurrency?.MaxConcurrency ?? options.MaxDegreeOfParallelism;
        metricsTracker.SetActiveWorkers(effectiveMaxWorkers);

        return new ParallelInfrastructure(
            progressTracker,
            metricsTracker,
            tokenBucket,
            circuitBreaker,
            adaptiveController,
            effectiveMaxWorkers);
    }

    /// <summary>
    ///     Handles errors that occur during item processing.
    /// </summary>
    private static async ValueTask HandleProcessingErrorAsync(
        Exception ex,
        int idx,
        ParallelOptionsRivulet options,
        ParallelInfrastructure infrastructure,
        CancellationTokenSource cts,
        ConcurrentBag<Exception>? errors,
        StrongBox<Exception?>? sharedFirstRealError = null
    )
    {
        // Only CollectAndContinue reads the list; collecting in other modes grows without bound on long streams.
        if (options.ErrorMode == ErrorMode.CollectAndContinue)
            errors?.Add(ex);

        if (sharedFirstRealError is not null && ex is not OperationCanceledException)
            Interlocked.CompareExchange(ref sharedFirstRealError.Value, ex, null);

        infrastructure.ProgressTracker?.IncrementErrors();
        infrastructure.MetricsTracker.IncrementFailures();

        if (options.OnErrorAsync is not null)
        {
            var cont = true;
            try
            {
                cont = await options.OnErrorAsync(idx, ex).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Do not catch general exception types - a failing callback must not kill the worker
            catch (Exception callbackException)
#pragma warning restore CA1031
            {
                RivuletEventSource.Log.CallbackFailed(nameof(ParallelOptionsRivulet.OnErrorAsync), callbackException.GetType().Name, callbackException.Message);
            }

            if (!cont) await cts.CancelAsync().ConfigureAwait(false);
        }

        if (options.ErrorMode == ErrorMode.FailFast)
        {
            await cts.CancelAsync().ConfigureAwait(false);
            ExceptionDispatchInfo.Capture(ex).Throw();
        }
    }

    /// <summary>
    ///     Releases adaptive concurrency controller after item processing.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ReleaseAdaptiveController(
        AdaptiveConcurrencyController? controller,
        bool acquired,
        long startTime,
        bool success
    )
    {
        if (controller is null || !acquired)
            return;

        var elapsed = Stopwatch.GetElapsedTime(startTime);
        controller.Release(elapsed, success);
    }

    /// <summary>
    ///     Executes a task with retry policy and circuit breaker.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ValueTask<TResult> ExecuteWithRetryAndCircuitBreakerAsync<TSource, TResult>(
        TSource item,
        Func<TSource, CancellationToken, ValueTask<TResult>> taskSelector,
        ParallelOptionsRivulet options,
        ParallelInfrastructure infrastructure,
        int idx,
        CancellationToken token
    )
    {
        return infrastructure.CircuitBreaker?.ExecuteAsync(Execute, token) ?? Execute();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        ValueTask<TResult> Execute() =>
            RetryPolicy.ExecuteWithRetry(
                item,
                taskSelector,
                options,
                infrastructure.MetricsTracker,
                idx,
                token,
                infrastructure.TokenBucket);
    }

    /// <summary>
    ///     Processes a single item through the pipeline (without adaptive controller - handled by caller).
    /// </summary>
    private static async ValueTask<TResult> ProcessItemCoreAsync<TSource, TResult>(
        TSource item,
        int idx,
        Func<TSource, CancellationToken, ValueTask<TResult>> taskSelector,
        ParallelOptionsRivulet options,
        ParallelInfrastructure infrastructure,
        CancellationToken token
    )
    {
        // Track start
        infrastructure.ProgressTracker?.IncrementStarted();
        infrastructure.MetricsTracker.IncrementItemsStarted();

        if (options.OnStartItemAsync is not null)
            await options.OnStartItemAsync(idx).ConfigureAwait(false);

        // Execute with retry and circuit breaker
        var result = await ExecuteWithRetryAndCircuitBreakerAsync(
                item,
                taskSelector,
                options,
                infrastructure,
                idx,
                token)
            .ConfigureAwait(false);

        // Track completion
        infrastructure.ProgressTracker?.IncrementCompleted();
        infrastructure.MetricsTracker.IncrementItemsCompleted();

        if (options.OnCompleteItemAsync is not null)
            await options.OnCompleteItemAsync(idx).ConfigureAwait(false);

        return result;
    }

    /// <summary>
    ///     Creates a bounded channel for input items with standard configuration.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Channel<T> CreateBoundedInputChannel<T>(int capacity) =>
        Channel.CreateBounded<T>(new BoundedChannelOptions(capacity)
        {
            SingleReader = false,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait
        });

    /// <summary>
    ///     Initializes options and creates linked cancellation token source.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (ParallelOptionsRivulet options, CancellationTokenSource cts, CancellationToken token)
        InitializeOptionsAndCancellation(ParallelOptionsRivulet? options, CancellationToken cancellationToken)
    {
        options ??= new ParallelOptionsRivulet();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        return (options, cts, cts.Token);
    }

    /// <summary>
    ///     Infrastructure components for parallel processing operations.
    /// </summary>
    private readonly record struct ParallelInfrastructure(
        ProgressTracker? ProgressTracker,
        MetricsTrackerBase MetricsTracker,
        TokenBucket? TokenBucket,
        CircuitBreaker? CircuitBreaker,
        AdaptiveConcurrencyController? AdaptiveController,
        int EffectiveMaxWorkers
    ) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            if (ProgressTracker is not null)
                await ProgressTracker.DisposeAsync().ConfigureAwait(false);

            await MetricsTracker.DisposeAsync().ConfigureAwait(false);

            if (AdaptiveController is not null)
                await AdaptiveController.DisposeAsync().ConfigureAwait(false);
        }
    }
}
