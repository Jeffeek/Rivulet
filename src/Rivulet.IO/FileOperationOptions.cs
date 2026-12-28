using System.Diagnostics.CodeAnalysis;
using Rivulet.IO.Base;

namespace Rivulet.IO;

/// <summary>
///     Configuration options for file operations with Rivulet.IO.
/// </summary>
[SuppressMessage("ReSharper", "MemberCanBeInternal")]
public sealed class FileOperationOptions : BaseFileOperationOptions
{
    /// <summary>
    ///     Gets or sets the file share mode for reading operations.
    ///     Default is FileShare.Read (allows other processes to read concurrently).
    /// </summary>
    public FileShare ReadFileShare { get; init; } = FileShare.Read;

    /// <summary>
    ///     Gets or sets the file share mode for writing operations.
    ///     Default is FileShare.None (exclusive access).
    /// </summary>
    public FileShare WriteFileShare { get; init; } = FileShare.None;

    /// <summary>
    ///     Gets or sets whether write, transform and copy operations are atomic. Default is false.
    ///     When true, the content goes to a temporary file in the target directory, which then replaces the target. A failed or
    ///     cancelled operation leaves an existing target unchanged, and other processes never see a partly written file.
    ///     When false, a failed or cancelled write can leave a partly written target if <see cref="BaseFileOperationOptions.OverwriteExisting" />
    ///     is true; if it is false, the new file is deleted again.
    /// </summary>
    /// <remarks>
    ///     The target becomes a new file, so permissions and attributes set on the old one are not kept, and a symbolic link is
    ///     replaced by a regular file. On Windows the operation fails if another process has the target open without
    ///     <see cref="FileShare.Delete" />.
    /// </remarks>
    public bool AtomicWrites { get; init; }
}
