namespace Rivulet.Core.Internal;

/// <summary>
///     Identifies the parallel operation the current item callback belongs to, so that state keyed by item index
///     (such as tracing activities) does not collide between operations sharing one options instance.
/// </summary>
internal static class OperationIdContext
{
    /// <summary>
    ///     Set by each worker to an object unique to its operation. Null outside a worker.
    /// </summary>
    internal static readonly AsyncLocal<object?> Current = new();
}
