using System.Runtime.CompilerServices;

namespace Rivulet.Pipeline.Tests;

/// <summary>
/// Shutdown behaviour of the stages that run their own producer task: Buffer and Batch with a flush timeout.
/// </summary>
public sealed class StageShutdownTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    [
        Theory,
        InlineData(false),
        InlineData(true)
    ]
    public async Task EarlyBreak_DisposesSource(bool batch)
    {
        var disposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await Consume().WaitAsync(Bound, TestContext.Current.CancellationToken);

        await disposed.Task.WaitAsync(Bound, TestContext.Current.CancellationToken);
        return;

        async Task Consume()
        {
            await foreach (var _ in Run(batch, Endless(disposed), TestContext.Current.CancellationToken))
                break;
        }
    }

    [
        Theory,
        InlineData(false),
        InlineData(true)
    ]
    public async Task ConsumerThrows_DisposesSource(bool batch)
    {
        var disposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await Should.ThrowAsync<InvalidOperationException>(() => Consume().WaitAsync(Bound, TestContext.Current.CancellationToken));

        await disposed.Task.WaitAsync(Bound, TestContext.Current.CancellationToken);
        return;

        async Task Consume()
        {
            await foreach (var _ in Run(batch, Endless(disposed), TestContext.Current.CancellationToken))
                throw new InvalidOperationException("consumer");
        }
    }

    [
        Theory,
        InlineData(false),
        InlineData(true)
    ]
    public async Task Cancellation_ThrowsOperationCanceledException_AndDisposesSource(bool batch)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var disposed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var exception = await Record.ExceptionAsync(() => Consume().WaitAsync(Bound, TestContext.Current.CancellationToken));

        exception.ShouldBeAssignableTo<OperationCanceledException>();
        await disposed.Task.WaitAsync(Bound, TestContext.Current.CancellationToken);
        return;

        async Task Consume()
        {
            // ReSharper disable once AccessToDisposedClosure
            await foreach (var _ in Run(batch, Endless(disposed, CancellationToken.None), cts.Token))
                // ReSharper disable once AccessToDisposedClosure
                await cts.CancelAsync();
        }
    }

    [
        Theory,
        InlineData(false),
        InlineData(true)
    ]
    public async Task SourceThrows_PropagatesException(bool batch)
    {
        var exception = await Should.ThrowAsync<InvalidOperationException>(() => Consume().WaitAsync(Bound, TestContext.Current.CancellationToken));

        exception.Message.ShouldBe("source");
        return;

        async Task Consume()
        {
            await foreach (var _ in Run(batch, Failing(), TestContext.Current.CancellationToken))
            {
                // Consume until the source fails
            }
        }

        static async IAsyncEnumerable<int> Failing()
        {
            await Task.Yield();
            yield return 1;

            throw new InvalidOperationException("source");
        }
    }

    private static IAsyncEnumerable<object> Run(bool batch, IAsyncEnumerable<int> source, CancellationToken cancellationToken) =>
        batch
            ? PipelineBuilder.Create<int>()
                .Batch(2, flushTimeout: TimeSpan.FromMinutes(1))
                .Build()
                .ExecuteStreamAsync(source, cancellationToken)
                .Select(static object (x) => x)
            : PipelineBuilder.Create<int>()
                .Buffer(2)
                .Build()
                .ExecuteStreamAsync(source, cancellationToken)
                .Select(static object (x) => x);

    private static async IAsyncEnumerable<int> Endless(
        TaskCompletionSource disposed,
        [EnumeratorCancellation]
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            await Task.Yield();

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return 1;
            }
        }
        finally
        {
            disposed.TrySetResult();
        }
    }
}
