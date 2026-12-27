using MySqlConnector;
using Rivulet.Core;
using Rivulet.Sql.Internal;

namespace Rivulet.Sql.MySql;

/// <summary>
///     Extension methods for MySQL-specific bulk operations using MySqlBulkLoader (LOAD DATA LOCAL INFILE).
///     Avoids the per-statement overhead of standard batched inserts.
/// </summary>
public static class MySqlBulkExtensions
{
    /// <param name="source">Source collection of CSV lines</param>
    extension(IEnumerable<string> source)
    {
        /// <summary>
        ///     Performs parallel bulk insert operations using MySqlBulkLoader (LOAD DATA LOCAL INFILE) from CSV data.
        /// </summary>
        /// <param name="connectionFactory">Factory to create MySQL connections</param>
        /// <param name="tableName">Target table name</param>
        /// <param name="columnNames">Column names to insert</param>
        /// <param name="options">Parallel execution options</param>
        /// <param name="batchSize">Number of rows per batch (defaults to 5000)</param>
        /// <param name="fieldSeparator">Field separator (defaults to comma)</param>
        /// <param name="lineTerminator">Line terminator (defaults to \n)</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>Task representing the async operation</returns>
        /// <remarks>
        ///     Each element must hold one complete CSV record. Fields may be enclosed in double quotes.
        ///     Header rows are loaded as data: use the overload with <c>hasHeader</c> to skip them.
        ///     SECURITY WARNING: This method writes data to temporary files in the system temp directory.
        ///     These files may contain sensitive data and could be accessible to other processes or users
        ///     with access to the temp directory. Files are deleted after use, but data may persist on disk
        ///     until overwritten. Consider encryption or memory-based alternatives for sensitive data.
        /// </remarks>
        public Task BulkInsertUsingMySqlBulkLoaderAsync(
            Func<MySqlConnection> connectionFactory,
            string tableName,
            string[] columnNames,
            ParallelOptionsRivulet? options = null,
            int batchSize = 5000,
            string fieldSeparator = ",",
            string lineTerminator = "\n",
            CancellationToken cancellationToken = default
        ) =>
            source.BulkInsertUsingMySqlBulkLoaderAsync(
                connectionFactory,
                tableName,
                columnNames,
                false,
                options,
                batchSize,
                fieldSeparator,
                lineTerminator,
                cancellationToken);

        /// <summary>
        ///     Performs parallel bulk insert operations using MySqlBulkLoader (LOAD DATA LOCAL INFILE) from CSV data.
        /// </summary>
        /// <param name="connectionFactory">Factory to create MySQL connections</param>
        /// <param name="tableName">Target table name</param>
        /// <param name="columnNames">Column names to insert</param>
        /// <param name="hasHeader">Whether the first element is a header row, which is skipped</param>
        /// <param name="options">Parallel execution options</param>
        /// <param name="batchSize">Number of rows per batch (defaults to 5000)</param>
        /// <param name="fieldSeparator">Field separator (defaults to comma)</param>
        /// <param name="lineTerminator">Line terminator (defaults to \n)</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>Task representing the async operation</returns>
        /// <remarks>
        ///     Each element must hold one complete CSV record. Fields may be enclosed in double quotes.
        ///     SECURITY WARNING: This method writes data to temporary files in the system temp directory.
        ///     These files may contain sensitive data and could be accessible to other processes or users
        ///     with access to the temp directory. Files are deleted after use, but data may persist on disk
        ///     until overwritten. Consider encryption or memory-based alternatives for sensitive data.
        /// </remarks>
        // ReSharper disable once MemberCanBeInternal
        public Task BulkInsertUsingMySqlBulkLoaderAsync(
            Func<MySqlConnection> connectionFactory,
            string tableName,
            string[] columnNames,
            bool hasHeader,
            ParallelOptionsRivulet? options = null,
            int batchSize = 5000,
            string fieldSeparator = ",",
            string lineTerminator = "\n",
            CancellationToken cancellationToken = default
        )
        {
            SqlValidationHelper.ValidateCommonBulkParameters(source, connectionFactory, tableName, batchSize);
            SqlValidationHelper.ValidateArrayNotEmpty(columnNames, nameof(columnNames));
            ArgumentNullException.ThrowIfNull(fieldSeparator);
            ArgumentNullException.ThrowIfNull(lineTerminator);
            SqlValidationHelper.ValidateStringNotEmpty(fieldSeparator, nameof(fieldSeparator));
            SqlValidationHelper.ValidateStringNotEmpty(lineTerminator, nameof(lineTerminator));

            options ??= new();

            return (hasHeader ? source.Skip(1) : source)
                .Chunk(batchSize)
                .ForEachParallelAsync(async (batch, ct) =>
                    {
                        // Write batch to temporary file
                        var tempFile = Path.GetTempFileName();
                        try
                        {
                            await WriteBatchAsync(tempFile, batch, lineTerminator, ct).ConfigureAwait(false);

                            var connection = SqlConnectionHelper.CreateAndValidate(connectionFactory);

                            await using (connection)
                            {
                                await SqlConnectionHelper.OpenConnectionAsync(connection, ct).ConfigureAwait(false);

                                try
                                {
#pragma warning disable CA2007 // ConfigureAwait not applicable to await using declarations
                                    await using var file = File.OpenRead(tempFile);
#pragma warning restore CA2007
                                    var bulkLoader = CreateAndConfigureBulkLoader(
                                        connection,
                                        tableName,
                                        file,
                                        columnNames,
                                        fieldSeparator,
                                        lineTerminator);

                                    await bulkLoader.LoadAsync(ct).ConfigureAwait(false);
                                }
#pragma warning disable CA1031 // Do not catch general exception types - wrapping all MySQL exceptions with operation context
                                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
#pragma warning restore CA1031
                                {
                                    throw SqlErrorHelper.WrapBulkOperationException(
                                        ex,
                                        "bulk load",
                                        batch.Length,
                                        tableName);
                                }
                            }
                        }
                        finally
                        {
                            CleanupTempFile(tempFile);
                        }
                    },
                    options,
                    cancellationToken);
        }

        /// <summary>
        ///     Performs parallel bulk insert operations using MySqlBulkLoader from file paths.
        /// </summary>
        /// <param name="connectionFactory">Factory to create MySQL connections</param>
        /// <param name="tableName">Target table name</param>
        /// <param name="columnNames">Column names to insert</param>
        /// <param name="options">Parallel execution options</param>
        /// <param name="fieldSeparator">Field separator (defaults to comma)</param>
        /// <param name="lineTerminator">Line terminator used in the files (defaults to \n; pass \r\n for Windows files)</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>Task representing the async operation</returns>
        /// <remarks>
        ///     Fields may be enclosed in double quotes. Header rows are not skipped: they are loaded as data.
        /// </remarks>
        public Task BulkInsertFromFilesUsingMySqlBulkLoaderAsync(
            Func<MySqlConnection> connectionFactory,
            string tableName,
            string[] columnNames,
            ParallelOptionsRivulet? options = null,
            string fieldSeparator = ",",
            string lineTerminator = "\n",
            CancellationToken cancellationToken = default
        )
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(connectionFactory);
            ArgumentException.ThrowIfNullOrWhiteSpace(tableName);
            SqlValidationHelper.ValidateArrayNotEmpty(columnNames, nameof(columnNames));
            ArgumentNullException.ThrowIfNull(fieldSeparator);
            ArgumentNullException.ThrowIfNull(lineTerminator);
            SqlValidationHelper.ValidateStringNotEmpty(fieldSeparator, nameof(fieldSeparator));
            SqlValidationHelper.ValidateStringNotEmpty(lineTerminator, nameof(lineTerminator));

            options ??= new();

            return source
                .ForEachParallelAsync(async (filePath, ct) =>
                    {
                        var connection = SqlConnectionHelper.CreateAndValidate(connectionFactory);

                        await using (connection)
                        {
                            await SqlConnectionHelper.OpenConnectionAsync(connection, ct).ConfigureAwait(false);

                            try
                            {
#pragma warning disable CA2007 // ConfigureAwait not applicable to await using declarations
                                await using var file = File.OpenRead(filePath);
#pragma warning restore CA2007
                                var bulkLoader = CreateAndConfigureBulkLoader(
                                    connection,
                                    tableName,
                                    file,
                                    columnNames,
                                    fieldSeparator,
                                    lineTerminator);

                                await bulkLoader.LoadAsync(ct).ConfigureAwait(false);
                            }
#pragma warning disable CA1031 // Do not catch general exception types - wrapping all MySQL exceptions with operation context
                            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
#pragma warning restore CA1031
                            {
                                throw new InvalidOperationException(
                                    $"Failed to bulk load file '{filePath}' to table '{tableName}'",
                                    ex);
                            }
                        }
                    },
                    options,
                    cancellationToken);
        }
    }

    /// <summary>
    ///     Writes the batch to a file, ending each record with the terminator that MySQL is told to expect.
    /// </summary>
    private static async Task WriteBatchAsync(
        string path,
        IEnumerable<string> batch,
        string lineTerminator,
        CancellationToken cancellationToken
    )
    {
#pragma warning disable CA2007 // ConfigureAwait not applicable to await using declarations
        await using var writer = new StreamWriter(path);
#pragma warning restore CA2007
        writer.NewLine = lineTerminator;
        foreach (var line in batch)
            await writer.WriteLineAsync(line.AsMemory(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Creates and configures a MySqlBulkLoader instance.
    /// </summary>
    private static MySqlBulkLoader CreateAndConfigureBulkLoader(
        MySqlConnection connection,
        string tableName,
        Stream file,
        IEnumerable<string> columnNames,
        string fieldSeparator,
        string lineTerminator
    )
    {
        var bulkLoader = new MySqlBulkLoader(connection)
        {
            TableName = tableName,
            SourceStream = file, // Not FileName: MySqlConnector leaves that file open when the load fails.
            FieldTerminator = fieldSeparator,
            LineTerminator = lineTerminator,
            FieldQuotationCharacter = '"',
            FieldQuotationOptional = true,
            Local = true
        };

        foreach (var columnName in columnNames)
            bulkLoader.Columns.Add(columnName);

        return bulkLoader;
    }

    /// <summary>
    ///     Cleans up temporary file with suppressed exceptions.
    /// </summary>
    private static void CleanupTempFile(string tempFile)
    {
        try
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
#pragma warning disable CA1031 // Do not catch general exception types - suppressing cleanup exceptions to avoid masking original errors
        catch (Exception)
#pragma warning restore CA1031
        {
            // Suppress cleanup exceptions to avoid masking the original exception
            // File will be cleaned up eventually by OS temp file cleanup
        }
    }
}
