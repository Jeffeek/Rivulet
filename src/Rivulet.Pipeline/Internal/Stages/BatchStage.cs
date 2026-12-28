using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Rivulet.Core;

namespace Rivulet.Pipeline.Internal.Stages;

internal sealed class BatchStage<T>(int batchSize, TimeSpan? flushTimeout, string name)
    : PipelineStageBase<T, IReadOnlyList<T>>(name, new StageOptions())
{
    public override async IAsyncEnumerable<IReadOnlyList<T>> ExecuteAsync(
        IAsyncEnumerable<T> input,
        PipelineContext context,
        [EnumeratorCancellation]
        CancellationToken cancellationToken
    )
    {
        var metrics = context.TryGetStageMetrics(Name);
        metrics?.Start();

        if (metrics is not null)
            input = CountInput(input, metrics);

        try
        {
            if (flushTimeout.HasValue)
            {
                await foreach (var batch in ExecuteWithTimeoutAsync(input, cancellationToken).ConfigureAwait(false))
                {
                    metrics?.IncrementItemsOut();
                    yield return batch;
                }
            }
            else
            {
                await foreach (var batch in ExecuteSimpleAsync(input, cancellationToken).ConfigureAwait(false))
                {
                    metrics?.IncrementItemsOut();
                    yield return batch;
                }
            }
        }
        finally
        {
            metrics?.Stop();
        }
    }

    protected override IAsyncEnumerable<IReadOnlyList<T>> ExecuteCoreAsync(
        IAsyncEnumerable<T> _,
        ParallelOptionsRivulet __,
        PipelineContext ___,
        CancellationToken ____
    ) => throw new NotSupportedException();

    private async IAsyncEnumerable<IReadOnlyList<T>> ExecuteSimpleAsync(
        IAsyncEnumerable<T> input,
        [EnumeratorCancellation]
        CancellationToken cancellationToken
    )
    {
        var batch = new List<T>(batchSize);

        await foreach (var item in input.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            batch.Add(item);

            if (batch.Count < batchSize)
                continue;

            yield return batch;

            batch = new List<T>(batchSize);
        }

        if (batch.Count > 0)
            yield return batch;
    }

    private async IAsyncEnumerable<IReadOnlyList<T>> ExecuteWithTimeoutAsync(
        IAsyncEnumerable<T> input,
        [EnumeratorCancellation]
        CancellationToken cancellationToken
    )
    {
        var timeout = flushTimeout!.Value;

        // Same range Task.Delay accepted; Timeout.InfiniteTimeSpan (-1 ms) means never flush by time.
        if (timeout.TotalMilliseconds is < -1 or > 4294967294)
            throw new ArgumentOutOfRangeException(nameof(flushTimeout), timeout, "Flush timeout must be Timeout.InfiniteTimeSpan or a non-negative duration within the supported range.");

        var channel = Channel.CreateBounded<IReadOnlyList<T>>(new BoundedChannelOptions(16)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait
        });

        // Cancelled when the consumer stops early so the producer cannot block forever on a full channel.
        var producerCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var producerTask = ProduceBatchesAsync(input, channel.Writer, timeout, producerCts.Token);

        try
        {
            await foreach (var batch in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                yield return batch;

            await producerTask.ConfigureAwait(false);
        }
        finally
        {
            await producerCts.CancelAsync().ConfigureAwait(false);

            try
            {
                await producerTask.ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Do not catch general exception types - the producer outcome is already surfaced on the normal path
            catch
#pragma warning restore CA1031
            {
                // Producer error or cancellation caused by stopping early; nothing left to report
            }

            producerCts.Dispose();
        }
    }

    private async Task ProduceBatchesAsync(
        IAsyncEnumerable<T> input,
        ChannelWriter<IReadOnlyList<T>> writer,
        TimeSpan timeout,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var batch = new List<T>(batchSize);
            var flushStart = Stopwatch.GetTimestamp();

            await foreach (var item in input.WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                batch.Add(item);

                var batchFull = batch.Count >= batchSize;
                var timeoutExpired = batch.Count > 0 && timeout != Timeout.InfiniteTimeSpan && Stopwatch.GetElapsedTime(flushStart) >= timeout;

                if (!batchFull && !timeoutExpired)
                    continue;

                await writer.WriteAsync(batch, cancellationToken).ConfigureAwait(false);
                batch = new List<T>(batchSize);
                flushStart = Stopwatch.GetTimestamp();
            }

            if (batch.Count > 0)
                await writer.WriteAsync(batch, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            writer.TryComplete();
        }
    }
}
