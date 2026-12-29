using System.Runtime.CompilerServices;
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

    private IAsyncEnumerable<IReadOnlyList<T>> ExecuteWithTimeoutAsync(IAsyncEnumerable<T> input, CancellationToken cancellationToken)
    {
        var timeout = flushTimeout!.Value;

        // Same range Task.Delay accepts; Timeout.InfiniteTimeSpan (-1 ms) means never flush by time.
        return timeout.TotalMilliseconds is < -1 or > 4294967294
            ? throw new ArgumentOutOfRangeException(nameof(flushTimeout), timeout, "Flush timeout must be Timeout.InfiniteTimeSpan or a non-negative duration within the supported range.")
            : AsyncParallelLinq.CreateBatchesAsync(input, batchSize, timeout, cancellationToken);
    }
}
