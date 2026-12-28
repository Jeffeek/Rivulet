using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Rivulet.Core;

namespace Rivulet.Pipeline.Internal.Stages;

internal sealed class BufferStage<T>(int capacity, string name)
    : PipelineStageBase<T, T>(name, new StageOptions())
{
    public override async IAsyncEnumerable<T> ExecuteAsync(
        IAsyncEnumerable<T> input,
        PipelineContext context,
        [EnumeratorCancellation]
        CancellationToken cancellationToken
    )
    {
        var metrics = context.GetStageMetrics(Name);
        metrics.Start();

        var channel = Channel.CreateBounded<T>(new BoundedChannelOptions(capacity)
        {
            SingleReader = true,
            SingleWriter = true,
            FullMode = BoundedChannelFullMode.Wait
        });

        // Cancelled when the consumer stops early so the producer cannot block forever on a full channel.
        var producerCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var producerToken = producerCts.Token;

        var producerTask = Task.Run(async () =>
            {
                try
                {
                    await foreach (var item in input.WithCancellation(producerToken).ConfigureAwait(false))
                    {
                        metrics.IncrementItemsIn();
                        await channel.Writer.WriteAsync(item, producerToken).ConfigureAwait(false);
                        context.ReportStageQueueDepth(Name, channel.Reader.Count);
                    }
                }
                finally
                {
                    channel.Writer.TryComplete();
                }
            },
            producerToken);

        try
        {
            await foreach (var item in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                metrics.IncrementItemsOut();
                context.ReportStageQueueDepth(Name, channel.Reader.Count);
                yield return item;
            }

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
            metrics.Stop();
        }
    }

    protected override IAsyncEnumerable<T> ExecuteCoreAsync(
        IAsyncEnumerable<T> _,
        ParallelOptionsRivulet __,
        PipelineContext ___,
        CancellationToken ____
    ) => throw new NotSupportedException();
}
