using Npgsql;
using Rivulet.Core;
using Rivulet.Sql.Internal;

namespace Rivulet.Sql.PostgreSql;

/// <summary>
///     Extension methods for PostgreSQL-specific bulk operations using COPY command.
///     Avoids the per-statement overhead of standard batched inserts.
/// </summary>
public static class PostgreSqlCopyExtensions
{
    /// <summary>
    ///     Performs parallel bulk insert operations using PostgreSQL COPY command for maximum performance.
    /// </summary>
    /// <typeparam name="T">The type of items to insert</typeparam>
    /// <param name="source">Source collection of items</param>
    /// <param name="connectionFactory">Factory to create PostgreSQL connections</param>
    /// <param name="tableName">Target table name, optionally schema-qualified (e.g. <c>public.users</c>)</param>
    /// <param name="columns">Column names to insert</param>
    /// <param name="mapToRow">Function to map item to row data</param>
    /// <param name="options">Parallel execution options</param>
    /// <param name="batchSize">Number of rows per COPY batch (defaults to 5000)</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Task representing the async operation</returns>
    public static Task BulkInsertUsingCopyAsync<T>(
        this IEnumerable<T> source,
        Func<NpgsqlConnection> connectionFactory,
        string tableName,
        string[] columns,
        Func<T, object?[]> mapToRow,
        ParallelOptionsRivulet? options = null,
        int batchSize = 5000,
        CancellationToken cancellationToken = default
    )
    {
        SqlValidationHelper.ValidateCommonBulkParameters(source, connectionFactory, tableName, batchSize);
        SqlValidationHelper.ValidateArrayNotEmpty(columns, nameof(columns));
        ArgumentNullException.ThrowIfNull(mapToRow);

        options ??= new();

        // Escape table name and columns to prevent SQL injection
        var (escapedTableName, columnList) = EscapeTableAndColumns(tableName, columns);
        var copyCommand = $"COPY {escapedTableName} ({columnList}) FROM STDIN (FORMAT BINARY)";

        return source
            .Chunk(batchSize)
            .ForEachParallelAsync(async (batch, ct) =>
                {
                    try
                    {
                        // Validate all rows before starting write operation
                        var validatedRows = new List<(T item, object?[] rowData)>(batch.Length);
                        foreach (var item in batch)
                        {
                            var rowData = mapToRow(item);
                            if (rowData.Length != columns.Length)
                            {
                                throw new InvalidOperationException(
                                    $"Row data length ({rowData.Length}) does not match columns length ({columns.Length})");
                            }

                            validatedRows.Add((item, rowData));
                        }

                        var connection = SqlConnectionHelper.CreateAndValidate(connectionFactory);

                        await using (connection)
                        {
                            await SqlConnectionHelper.OpenConnectionAsync(connection, ct).ConfigureAwait(false);

#pragma warning disable CA2007 // ConfigureAwait not applicable to await using declarations
                            await using var writer = await connection.BeginBinaryImportAsync(copyCommand, ct);
#pragma warning restore CA2007

                            foreach (var (_, rowData) in validatedRows)
                            {
                                await writer.StartRowAsync(ct).ConfigureAwait(false);
                                foreach (var value in rowData) await writer.WriteAsync(value, ct).ConfigureAwait(false);
                            }

                            await writer.CompleteAsync(ct).ConfigureAwait(false);
                        }
                    }
#pragma warning disable CA1031 // Do not catch general exception types - wrapping all PostgreSQL exceptions with operation context
                    catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
#pragma warning restore CA1031
                    {
                        throw SqlErrorHelper.WrapBulkOperationExceptionWithDetails(
                            ex,
                            "PostgreSQL COPY",
                            batch.Length,
                            tableName,
                            copyCommand);
                    }
                },
                options,
                cancellationToken);
    }

    /// <param name="source">Source collection of CSV or text records, one complete record per element</param>
    extension(IEnumerable<string> source)
    {
        /// <summary>
        ///     Performs parallel bulk insert operations using PostgreSQL COPY command with CSV format.
        /// </summary>
        /// <remarks>
        ///     Batches are split between elements, so each element must hold one complete CSV record. A quoted field may
        ///     contain newlines only if the whole record is a single element: reading such a file line by line
        ///     (e.g. <c>File.ReadLines</c>) can split the record across batches.
        /// </remarks>
        /// <param name="connectionFactory">Factory to create PostgreSQL connections</param>
        /// <param name="tableName">Target table name, optionally schema-qualified (e.g. <c>public.users</c>)</param>
        /// <param name="columns">Column names to insert</param>
        /// <param name="options">Parallel execution options</param>
        /// <param name="batchSize">Number of rows per COPY batch (defaults to 5000)</param>
        /// <param name="hasHeader">Whether the first element is a header row, which is skipped (defaults to false)</param>
        /// <param name="delimiter">CSV delimiter (defaults to comma)</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>Task representing the async operation</returns>
        public Task BulkInsertUsingCopyCsvAsync(
            Func<NpgsqlConnection> connectionFactory,
            string tableName,
            string[] columns,
            ParallelOptionsRivulet? options = null,
            int batchSize = 5000,
            bool hasHeader = false,
            char delimiter = ',',
            CancellationToken cancellationToken = default
        )
        {
            SqlValidationHelper.ValidateCommonBulkParameters(source, connectionFactory, tableName, batchSize);
            SqlValidationHelper.ValidateArrayNotEmpty(columns, nameof(columns));

            options ??= new();

            // Escape table name and columns to prevent SQL injection
            var (escapedTableName, columnList) = EscapeTableAndColumns(tableName, columns);

            // Escape delimiter (handle single quotes)
            var escapedDelimiter = delimiter.ToString().Replace("'", "''");
            var copyCommand =
                $"COPY {escapedTableName} ({columnList}) FROM STDIN (FORMAT CSV, DELIMITER '{escapedDelimiter}')";

            return ExecuteTextCopyAsync(
                // Not COPY's HEADER option: every batch is its own COPY, so it would drop the first row of each batch.
                hasHeader ? source.Skip(1) : source,
                connectionFactory,
                tableName,
                batchSize,
                copyCommand,
                "bulk insert CSV",
                options,
                cancellationToken);
        }

        /// <summary>
        ///     Performs parallel bulk insert operations using PostgreSQL COPY command with raw text format.
        /// </summary>
        /// <param name="connectionFactory">Factory to create PostgreSQL connections</param>
        /// <param name="tableName">Target table name, optionally schema-qualified (e.g. <c>public.users</c>)</param>
        /// <param name="columns">Column names to insert</param>
        /// <param name="options">Parallel execution options</param>
        /// <param name="batchSize">Number of rows per COPY batch (defaults to 5000)</param>
        /// <param name="cancellationToken">Cancellation token</param>
        /// <returns>Task representing the async operation</returns>
        public Task BulkInsertUsingCopyTextAsync(
            Func<NpgsqlConnection> connectionFactory,
            string tableName,
            string[] columns,
            ParallelOptionsRivulet? options = null,
            int batchSize = 5000,
            CancellationToken cancellationToken = default
        )
        {
            SqlValidationHelper.ValidateCommonBulkParameters(source, connectionFactory, tableName, batchSize);
            SqlValidationHelper.ValidateArrayNotEmpty(columns, nameof(columns));

            options ??= new();

            // Escape table name and columns to prevent SQL injection
            var (escapedTableName, columnList) = EscapeTableAndColumns(tableName, columns);
            var copyCommand = $"COPY {escapedTableName} ({columnList}) FROM STDIN";

            return ExecuteTextCopyAsync(
                source,
                connectionFactory,
                tableName,
                batchSize,
                copyCommand,
                "bulk insert text",
                options,
                cancellationToken);
        }
    }

    private static Task ExecuteTextCopyAsync(
        IEnumerable<string> source,
        Func<NpgsqlConnection> connectionFactory,
        string tableName,
        int batchSize,
        string copyCommand,
        string operationName,
        ParallelOptionsRivulet options,
        CancellationToken cancellationToken
    )
    {
        return source
            .Chunk(batchSize)
            .ForEachParallelAsync(async (batch, ct) =>
                {
                    var connection = SqlConnectionHelper.CreateAndValidate(connectionFactory);

                    await using (connection)
                    {
                        await SqlConnectionHelper.OpenConnectionAsync(connection, ct).ConfigureAwait(false);

                        try
                        {
                            // Not "await using": disposing a text COPY writer commits what was written so far.
                            var writer = await connection.BeginTextImportAsync(copyCommand, ct).ConfigureAwait(false);
                            try
                            {
                                foreach (var line in batch)
                                {
                                    ct.ThrowIfCancellationRequested();
                                    await writer.WriteLineAsync(line).ConfigureAwait(false);
                                }
                            }
                            catch
                            {
                                try
                                {
                                    await writer.CancelAsync().ConfigureAwait(false);
                                    // Throws, as the COPY has ended and the writer still holds buffered text.
                                    await writer.DisposeAsync().ConfigureAwait(false);
                                }
#pragma warning disable CA1031 // The cleanup must not hide the original error
                                catch
#pragma warning restore CA1031
                                {
                                    // Nothing left to do: the server discards an unfinished COPY when the connection closes.
                                }

                                throw;
                            }

                            await writer.DisposeAsync().ConfigureAwait(false);
                        }
#pragma warning disable CA1031 // Do not catch general exception types
                        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
#pragma warning restore CA1031
                        {
                            throw SqlErrorHelper.WrapBulkOperationException(
                                ex,
                                operationName,
                                batch.Length,
                                tableName);
                        }
                    }
                },
                options,
                cancellationToken);
    }

    /// <summary>
    ///     Escapes PostgreSQL identifier (table or column name) to prevent SQL injection.
    /// </summary>
    private static string EscapeIdentifier(string identifier) =>
        $"\"{identifier.Replace("\"", "\"\"")}\"";

    /// <summary>
    ///     Builds escaped column list for COPY command.
    /// </summary>
    private static string BuildColumnList(IEnumerable<string> columns) =>
        string.Join(", ", columns.Select(EscapeIdentifier));

    /// <summary>
    ///     Builds COPY command with escaped table and column names.
    /// </summary>
    private static (string escapedTableName, string columnList) EscapeTableAndColumns(
        string tableName,
        IEnumerable<string> columns
    )
    {
        // Escape each part on its own, so "schema.table" stays schema-qualified.
        var escapedTableName = string.Join('.', tableName.Split('.').Select(EscapeIdentifier));
        var columnList = BuildColumnList(columns);
        return (escapedTableName, columnList);
    }
}
