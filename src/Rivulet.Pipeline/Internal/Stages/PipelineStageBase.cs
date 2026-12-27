using System.Runtime.CompilerServices;
using Rivulet.Core;

namespace Rivulet.Pipeline.Internal.Stages;

/// <summary>
/// Base class for pipeline stages that share common property and untyped execution patterns.
/// </summary>
/// <typeparam name="TIn">The input type for this stage.</typeparam>
/// <typeparam name="TOut">The output type for this stage.</typeparam>
internal abstract class PipelineStageBase<TIn, TOut>(string name, StageOptions options) : IInternalPipelineStage, IPipelineStage<TIn, TOut>
{
    public string Name { get; } = name ?? throw new ArgumentNullException(nameof(name));
    private StageOptions Options { get; } = options ?? throw new ArgumentNullException(nameof(options));

    public virtual async IAsyncEnumerable<TOut> ExecuteAsync(
        IAsyncEnumerable<TIn> input,
        PipelineContext context,
        [EnumeratorCancellation]
        CancellationToken cancellationToken
    )
    {
        var metrics = context.GetStageMetrics(Name);
        var parallelOptions = CountFailuresAndRetries(Options.GetMergedOptions(context.DefaultStageOptions), metrics);

        metrics.Start();

        try
        {
            await foreach (var result in ExecuteCoreAsync(CountInput(input, metrics), parallelOptions, context, cancellationToken).ConfigureAwait(false))
            {
                metrics.IncrementItemsOut();
                yield return result;
            }
        }
        finally
        {
            metrics.Stop();
        }
    }

    /// <summary>
    /// Counts each item as it is read from <paramref name="input"/>.
    /// </summary>
    protected static IAsyncEnumerable<TIn> CountInput(IAsyncEnumerable<TIn> input, StageMetrics metrics) =>
        input.Select(item =>
        {
            metrics.IncrementItemsIn();
            return item;
        });

    /// <summary>
    /// Wraps the error and retry callbacks of <paramref name="options"/> to count them, keeping the original callbacks.
    /// </summary>
    private static ParallelOptionsRivulet CountFailuresAndRetries(ParallelOptionsRivulet options, StageMetrics metrics) =>
        new(options)
        {
            OnErrorAsync = (index, exception) =>
            {
                metrics.IncrementItemsFailed();
                return options.OnErrorAsync?.Invoke(index, exception) ?? ValueTask.FromResult(true);
            },
            OnRetryAsync = (index, attempt, exception) =>
            {
                metrics.IncrementRetries();
                return options.OnRetryAsync?.Invoke(index, attempt, exception) ?? ValueTask.CompletedTask;
            }
        };

    /// <summary>
    /// Core transformation logic for stages that use <see cref="ExecuteAsync"/> as-is.
    /// Override this instead of <see cref="ExecuteAsync"/> to avoid repeating metrics/options boilerplate.
    /// </summary>
    protected abstract IAsyncEnumerable<TOut> ExecuteCoreAsync(
        IAsyncEnumerable<TIn> input,
        ParallelOptionsRivulet parallelOptions,
        PipelineContext context,
        CancellationToken cancellationToken
    );

    public IAsyncEnumerable<object> ExecuteUntypedAsync(
        IAsyncEnumerable<object> input,
        PipelineContext context,
        CancellationToken cancellationToken
    ) => StageExecutionHelper.ExecuteUntypedAsync<TIn, TOut>(
        input,
        typedInput => ExecuteAsync(typedInput, context, cancellationToken),
        cancellationToken);
}
