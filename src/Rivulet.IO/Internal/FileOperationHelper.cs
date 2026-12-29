using Rivulet.Core.Internal;
using Rivulet.IO.Base;

namespace Rivulet.IO.Internal;

/// <summary>
///     Internal helper to reduce code duplication in file operations.
/// </summary>
internal static class FileOperationHelper
{
    /// <summary>
    ///     Executes a file operation with standard lifecycle callbacks and error handling.
    /// </summary>
    /// <typeparam name="TResult">The result type returned by the operation.</typeparam>
    /// <typeparam name="TOptions">The options type derived from BaseFileOperationOptions.</typeparam>
    /// <param name="filePath">The path to the file being processed.</param>
    /// <param name="operation">The async operation to execute.</param>
    /// <param name="options">Configuration options including lifecycle callbacks.</param>
    /// <param name="getOperationResult">Optional function to extract FileOperationResult metrics from the operation result. If null and OnFileCompleteAsync is set, BytesProcessed will be 0.</param>
    /// <returns>The result of the operation.</returns>
    internal static async ValueTask<TResult> ExecuteFileOperationAsync<TResult, TOptions>(
        string filePath,
        Func<ValueTask<TResult>> operation,
        TOptions options,
        Func<TResult, FileOperationResult>? getOperationResult = null
    )
        where TOptions : BaseFileOperationOptions
    {
        try
        {
            if (options.OnFileStartAsync != null)
                await options.OnFileStartAsync(filePath).ConfigureAwait(false);

            var result = await operation().ConfigureAwait(false);

            if (options.OnFileCompleteAsync == null)
                return result;

            var operationResult = getOperationResult?.Invoke(result) ?? new FileOperationResult { BytesProcessed = 0 };
            await CompletionCallbackHelper.InvokeAsync(() => options.OnFileCompleteAsync(filePath, operationResult)).ConfigureAwait(false);

            return result;
        }
        catch (Exception ex)
        {
            if (options.OnFileErrorAsync != null)
                await options.OnFileErrorAsync(filePath, ex).ConfigureAwait(false);

            throw;
        }
    }

    /// <summary>
    ///     Ensures directory exists if CreateDirectoriesIfNotExist is enabled.
    /// </summary>
    /// <typeparam name="TOptions">The options type derived from BaseFileOperationOptions.</typeparam>
    /// <param name="filePath">The file path whose parent directory should be validated/created.</param>
    /// <param name="options">Configuration options containing CreateDirectoriesIfNotExist setting.</param>
    public static void EnsureDirectoryExists<TOptions>(string filePath, TOptions options)
        where TOptions : BaseFileOperationOptions
    {
        if (!options.CreateDirectoriesIfNotExist) return;

        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
    }

    /// <summary>
    ///     Validates that file doesn't exist if OverwriteExisting is false.
    /// </summary>
    /// <typeparam name="TOptions">The options type derived from BaseFileOperationOptions.</typeparam>
    /// <param name="filePath">The file path to check for existence.</param>
    /// <param name="options">Configuration options containing OverwriteExisting setting.</param>
    /// <exception cref="IOException">Thrown when the file exists and OverwriteExisting is false.</exception>
    public static void ValidateOverwrite<TOptions>(string filePath, TOptions options)
        where TOptions : BaseFileOperationOptions
    {
        if (!options.OverwriteExisting && File.Exists(filePath))
            throw new IOException($"File already exists: {filePath}");
    }

    /// <summary>
    ///     Creates a FileStream for reading with standard options.
    /// </summary>
    /// <param name="filePath">The path to the file to read.</param>
    /// <param name="options">Configuration options containing buffer size and file share settings.</param>
    /// <returns>A FileStream configured for async sequential reading.</returns>
    public static FileStream CreateReadStream(string filePath, FileOperationOptions options) =>
        new(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            options.ReadFileShare,
            options.BufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

    /// <summary>
    ///     Gets the mode to open a file for writing: with <see cref="BaseFileOperationOptions.OverwriteExisting" /> false the
    ///     file must be new, so a caller that fails afterwards knows the file it finds is its own partial one.
    /// </summary>
    internal static FileMode GetWriteMode(BaseFileOperationOptions options) =>
        options.OverwriteExisting ? FileMode.Create : FileMode.CreateNew;

    /// <summary>
    ///     Creates a FileStream for writing with standard options.
    /// </summary>
    /// <param name="filePath">The path to the file to write.</param>
    /// <param name="options">Configuration options containing buffer size and file share settings.</param>
    /// <returns>A FileStream configured for async sequential writing.</returns>
    private static FileStream CreateWriteStream(string filePath, FileOperationOptions options) =>
        new(
            filePath,
            GetWriteMode(options),
            FileAccess.Write,
            options.WriteFileShare,
            options.BufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

    /// <summary>
    ///     Runs <paramref name="write" /> on a stream for the target file, or, when
    ///     <see cref="FileOperationOptions.AtomicWrites" /> is set, on a temporary file that then replaces the target.
    ///     A failed write removes the file this call created, so a retry does not find its partial output.
    /// </summary>
    /// <returns>The number of bytes returned by <paramref name="write" />.</returns>
    internal static async ValueTask<long> WriteToFileAsync(
        string filePath,
        FileOperationOptions options,
        Func<FileStream, ValueTask<long>> write
    )
    {
        // Same directory as the target, because a move is only atomic within one volume.
        var writePath = options.AtomicWrites ? $"{filePath}.{Guid.NewGuid():N}.tmp" : filePath;
        // Set once the stream exists: a CreateNew that failed because the file exists must not delete it.
        var created = false;
        try
        {
            long bytesWritten;
#pragma warning disable CA2007
            await using (var stream = CreateWriteStream(writePath, options))
#pragma warning restore CA2007
            {
                created = true;
                bytesWritten = await write(stream).ConfigureAwait(false);
            }

            if (options.AtomicWrites)
                File.Move(writePath, filePath, options.OverwriteExisting);

            return bytesWritten;
        }
        catch when (options.AtomicWrites || (created && !options.OverwriteExisting))
        {
            TryDelete(writePath);
            throw;
        }
    }

    internal static void TryDelete(string filePath)
    {
        try
        {
            File.Delete(filePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Keep the exception that made the write fail.
        }
    }

    /// <summary>
    ///     Reads a file as text with lifecycle callbacks.
    /// </summary>
    internal static ValueTask<string> ReadFileTextAsync(
        string filePath,
        FileOperationOptions options,
        CancellationToken cancellationToken
    )
    {
        long bytesRead = 0;
        return ExecuteFileOperationAsync(
            filePath,
            async () =>
            {
#pragma warning disable CA2007
                await using var stream = CreateReadStream(filePath, options);
#pragma warning restore CA2007

                using var reader = new StreamReader(stream, options.Encoding);
                var content = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
                bytesRead = stream.Position;
                return content;
            },
            options,
            _ => new FileOperationResult { BytesProcessed = bytesRead });
    }

    /// <summary>
    ///     Reads a file as bytes with lifecycle callbacks.
    /// </summary>
    internal static ValueTask<byte[]> ReadFileBytesAsync(
        string filePath,
        FileOperationOptions options,
        CancellationToken cancellationToken
    ) =>
        ExecuteFileOperationAsync(
            filePath,
            async () =>
            {
#pragma warning disable CA2007
                await using var stream = CreateReadStream(filePath, options);
#pragma warning restore CA2007

                var buffer = new byte[stream.Length];
                await stream.ReadExactlyAsync(buffer, cancellationToken).ConfigureAwait(false);
                return buffer;
            },
            options,
            static bytes => new FileOperationResult { BytesProcessed = bytes.Length });

    /// <summary>
    ///     Writes text to a file with lifecycle callbacks.
    /// </summary>
    /// <returns>The size of the written file in bytes.</returns>
    internal static ValueTask<long> WriteFileTextAsync(
        string filePath,
        string content,
        FileOperationOptions options,
        CancellationToken cancellationToken
    ) =>
        ExecuteFileOperationAsync(
            filePath,
            () =>
            {
                EnsureDirectoryExists(filePath, options);
                ValidateOverwrite(filePath, options);

                return WriteToFileAsync(filePath,
                    options,
                    async stream =>
                    {
#pragma warning disable CA2007
                        await using var writer = new StreamWriter(stream, options.Encoding);
#pragma warning restore CA2007
                        await writer.WriteAsync(content.AsMemory(), cancellationToken).ConfigureAwait(false);
                        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);

                        return stream.Position;
                    });
            },
            options,
            static length => new FileOperationResult { BytesProcessed = length });

    /// <summary>
    ///     Writes bytes to a file with lifecycle callbacks.
    /// </summary>
    internal static async ValueTask WriteFileBytesAsync(
        string filePath,
        byte[] content,
        FileOperationOptions options,
        CancellationToken cancellationToken
    ) =>
        await ExecuteFileOperationAsync(
            filePath,
            () =>
            {
                EnsureDirectoryExists(filePath, options);
                ValidateOverwrite(filePath, options);

                return WriteToFileAsync(filePath,
                    options,
                    async stream =>
                    {
                        await stream.WriteAsync(content, cancellationToken).ConfigureAwait(false);
                        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);

                        return content.Length;
                    });
            },
            options,
            static length => new FileOperationResult { BytesProcessed = length }).ConfigureAwait(false);

    /// <summary>
    ///     Copies a file with lifecycle callbacks.
    /// </summary>
    internal static async ValueTask CopyFileAsync(
        string sourcePath,
        string destinationPath,
        FileOperationOptions options,
        CancellationToken cancellationToken
    ) =>
        await ExecuteFileOperationAsync(
            sourcePath,
            async () =>
            {
                EnsureDirectoryExists(destinationPath, options);
                ValidateOverwrite(destinationPath, options);

#pragma warning disable CA2007
                await using var sourceStream = CreateReadStream(sourcePath, options);
#pragma warning restore CA2007

                return await WriteToFileAsync(destinationPath,
                    options,
                    async destStream =>
                    {
                        // ReSharper disable AccessToDisposedClosure
                        await sourceStream.CopyToAsync(destStream, options.BufferSize, cancellationToken).ConfigureAwait(false);
                        await destStream.FlushAsync(cancellationToken).ConfigureAwait(false);

                        return sourceStream.Length;
                        // ReSharper restore AccessToDisposedClosure
                    }).ConfigureAwait(false);
            },
            options,
            static length => new FileOperationResult { BytesProcessed = length }).ConfigureAwait(false);

    /// <summary>
    ///     Deletes a file with lifecycle callbacks.
    /// </summary>
    internal static async ValueTask DeleteFileAsync(
        string filePath,
        FileOperationOptions options,
        CancellationToken cancellationToken
    ) =>
        await ExecuteFileOperationAsync(
            filePath,
            async () =>
            {
                await Task.Run(() => File.Delete(filePath), cancellationToken).ConfigureAwait(false);
                return 0;
            },
            options).ConfigureAwait(false);

    /// <summary>
    ///     Computes destination path from source path and destination directory, preserving relative structure.
    /// </summary>
    /// <param name="sourcePath">The full path to the source file.</param>
    /// <param name="sourceBaseDirectory">The base directory of the source file (used to compute relative path).</param>
    /// <param name="destinationDirectory">The target directory where the file should be copied.</param>
    /// <returns>The computed destination file path preserving the relative directory structure.</returns>
    private static string ComputeDestinationPath(
        string sourcePath,
        string sourceBaseDirectory,
        string destinationDirectory
    )
    {
        var relativePath = Path.GetRelativePath(sourceBaseDirectory, sourcePath);
        return Path.Join(destinationDirectory, relativePath);
    }

    /// <summary>
    ///     Validates source/destination directories and computes file pairs preserving relative structure.
    /// </summary>
    public static IEnumerable<(string sourcePath, string destPath)> ComputeFilePairs(
        string sourceDirectory,
        string destinationDirectory,
        string searchPattern,
        SearchOption searchOption
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationDirectory);

        return !Directory.Exists(sourceDirectory)
            ? throw new DirectoryNotFoundException($"Source directory not found: {sourceDirectory}")
            : Directory.GetFiles(sourceDirectory, searchPattern, searchOption)
                .Select(sourcePath => (sourcePath, ComputeDestinationPath(sourcePath, sourceDirectory, destinationDirectory)))
                .ToArray();
    }

    /// <summary>
    ///     Validates a single directory exists and returns its files matching the search pattern.
    /// </summary>
    public static IEnumerable<string> ValidateAndGetFiles(
        string directoryPath,
        string searchPattern,
        SearchOption searchOption
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);

        return !Directory.Exists(directoryPath)
            ? throw new DirectoryNotFoundException($"Directory not found: {directoryPath}")
            : Directory.GetFiles(directoryPath, searchPattern, searchOption);
    }
}
