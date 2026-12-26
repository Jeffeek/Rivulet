using Rivulet.Core;

namespace Rivulet.Pipeline;

/// <summary>
/// Configuration options for a single pipeline stage.
/// </summary>
public sealed class StageOptions
{
    /// <summary>
    /// Gets the parallel processing options for this stage.
    /// If null, inherits all values from pipeline defaults. When set, only properties explicitly
    /// assigned on this instance override the pipeline defaults; unset properties are inherited.
    /// </summary>
    public ParallelOptionsRivulet? ParallelOptions { get; init; }

    /// <summary>
    /// Initializes a new instance of the <see cref="StageOptions"/> class with default values.
    /// </summary>
    public StageOptions() { }

    /// <summary>
    /// Merges this stage's options with pipeline defaults.
    /// Properties explicitly set on this stage take precedence; unset properties inherit pipeline defaults.
    /// </summary>
    /// <param name="pipelineDefaults">The pipeline's default parallel options.</param>
    /// <returns>The merged parallel options to use for this stage.</returns>
    internal ParallelOptionsRivulet GetMergedOptions(ParallelOptionsRivulet pipelineDefaults) =>
        ParallelOptions is null ? pipelineDefaults : pipelineDefaults.MergeWith(ParallelOptions);
}
