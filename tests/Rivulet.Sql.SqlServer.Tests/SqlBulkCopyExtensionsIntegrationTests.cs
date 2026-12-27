using System.Data;
using Microsoft.Data.SqlClient;
using Rivulet.Base.Tests;
using Rivulet.Core;
using Testcontainers.MsSql;

namespace Rivulet.Sql.SqlServer.Tests;

/// <summary>
///     Shared SQL Server container for the integration test class. Started once per class (not per test method)
///     and reused across <c>dotnet test</c> runs when Testcontainers reuse is enabled locally
///     (<c>testcontainers.reuse.enable=true</c> in <c>~/.testcontainers.properties</c>).
///     Reuse matters most here: the SQL Server image is large and slow to boot on Windows/Docker.
/// </summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    private readonly MsSqlContainer _container =
        new MsSqlBuilder("mcr.microsoft.com/mssql/server:2025-latest")
            // Target frameworks run in parallel processes; the label gives each its own container so they do not share TestTable.
            .WithLabel("rivulet-tests-runtime", $"net{Environment.Version.Major}")
            .WithReuse(true)
            .Build();

    public string ConnectionString { get; private set; } = string.Empty;

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        ConnectionString = _container.GetConnectionString();

        // IF NOT EXISTS so a reused container (table already created in a prior run) does not fail
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = """
                              IF OBJECT_ID('TestTable', 'U') IS NULL
                              CREATE TABLE TestTable (
                                  Id INT NOT NULL,
                                  Name NVARCHAR(100) NOT NULL,
                                  Email NVARCHAR(100) NOT NULL
                              )
                              """;
        await command.ExecuteNonQueryAsync();
    }

    // Do not dispose the container: with reuse enabled it is kept alive for the next run.
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>
///     Integration tests for SqlBulkCopyExtensions using a shared Testcontainers SQL Server container.
///     Each test truncates TestTable first for isolation.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SqlBulkCopyExtensionsIntegrationTests(SqlServerFixture fixture)
    : IClassFixture<SqlServerFixture>, IAsyncLifetime
{
    private readonly string _connectionString = fixture.ConnectionString;

    // Runs per test method: reset shared table so tests are isolated despite sharing one container.
    public async ValueTask InitializeAsync()
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "TRUNCATE TABLE TestTable";
        await command.ExecuteNonQueryAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private SqlConnection CreateConnection() => new(_connectionString);

    private static DataTable MapToDataTable(IEnumerable<TestRecord> records)
    {
        var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Email", typeof(string));

        foreach (var record in records) table.Rows.Add(record.Id, record.Name, record.Email);

        return table;
    }

    [Fact]
    public async Task BulkInsertUsingSqlBulkCopyAsync_WithValidData_ShouldInsertRecords()
    {
        // Arrange
        var records = new[]
        {
            new TestRecord(1, "Alice", "alice@example.com"),
            new TestRecord(2, "Bob", "bob@example.com"),
            new TestRecord(3, "Charlie", "charlie@example.com")
        };

        // Act
        await records.BulkInsertUsingSqlBulkCopyAsync(
            CreateConnection,
            "TestTable",
            MapToDataTable,
            batchSize: 2,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM TestTable";
        var count = (int)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;

        count.ShouldBe(3, "all 3 records (Alice, Bob, Charlie) should be inserted successfully");
    }

    [Fact]
    public async Task BulkInsertUsingSqlBulkCopyAsync_WithLargeBatch_ShouldInsertAllRecords()
    {
        // Arrange
        var records = Enumerable.Range(1, 10)
            .Select(static i => new TestRecord(i, $"User{i}", $"user{i}@example.com"))
            .ToArray();

        // Act
        await records.BulkInsertUsingSqlBulkCopyAsync(
            CreateConnection,
            "TestTable",
            MapToDataTable,
            batchSize: 3,
            cancellationToken: TestContext.Current.CancellationToken); // Will create 4 batches (3+3+3+1)

        // Assert
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM TestTable";
        var count = (int)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;

        count.ShouldBe(10, "all 10 User records should be inserted in 4 batches (3+3+3+1)");
    }

    [Fact]
    public async Task BulkInsertUsingSqlBulkCopyAsync_WithColumnMappings_ShouldInsertRecords()
    {
        // Arrange
        var records = new[]
            { new TestRecord(100, "Dave", "dave@example.com"), new TestRecord(101, "Eve", "eve@example.com") };

        var columnMappings = new Dictionary<string, string> { ["Id"] = "Id", ["Name"] = "Name", ["Email"] = "Email" };

        // Act
        await records.BulkInsertUsingSqlBulkCopyAsync(
            CreateConnection,
            "TestTable",
            MapToDataTable,
            columnMappings,
            batchSize: 10,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM TestTable WHERE Id >= 100";
        var count = (int)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;

        count.ShouldBe(2, "Dave and Eve records (IDs 100-101) should be inserted with explicit column mappings");
    }

    [Fact]
    public async Task BulkInsertUsingSqlBulkCopyAsync_WithNullConnectionFactoryResult_ShouldThrow()
    {
        var records = new[] { new TestRecord(1, "Test", "test@example.com") };

        // Should throw InvalidOperationException for null connection
        // Use CollectAndContinue to ensure the exception is properly collected and re-thrown
        var exception = await Should.ThrowAsync<AggregateException>(((Func<Task>?)Act)!);

        // Verify the exception contains InvalidOperationException
        exception.InnerExceptions.ShouldContain(static e => e is InvalidOperationException);
        return;

        Task Act() =>
            records.BulkInsertUsingSqlBulkCopyAsync(static () => null!,
                "TestTable",
                MapToDataTable,
                new ParallelOptionsRivulet
                {
                    ErrorMode = ErrorMode.CollectAndContinue,
                    MaxRetries = 0
                },
                cancellationToken: TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task BulkInsertUsingSqlBulkCopyAsync_WithInvalidTableName_ShouldThrow()
    {
        var records = new[] { new TestRecord(1, "Test", "test@example.com") };

        // Should throw SqlException for invalid table name (wrapped or unwrapped depending on error handling)
        await Should.ThrowAsync<Exception>(((Func<Task>?)Act)!);
        return;

        Task Act() =>
            records.BulkInsertUsingSqlBulkCopyAsync(CreateConnection,
                "NonExistentTable",
                MapToDataTable,
                cancellationToken: TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task BulkInsertUsingSqlBulkCopyAsync_WithColumnMappings_WithNullConnectionFactoryResult_ShouldThrow()
    {
        var records = new[] { new TestRecord(1, "Test", "test@example.com") };
        var mappings = new Dictionary<string, string> { ["Id"] = "Id" };

        // Should throw InvalidOperationException for null connection
        // Use CollectAndContinue to ensure the exception is properly collected and re-thrown
        var exception = await Should.ThrowAsync<AggregateException>(((Func<Task>?)Act)!);

        // Verify the exception contains InvalidOperationException
        exception.InnerExceptions.ShouldContain(static e => e is InvalidOperationException);
        return;

        Task Act() =>
            records.BulkInsertUsingSqlBulkCopyAsync(static () => null!,
                "TestTable",
                MapToDataTable,
                mappings,
                new ParallelOptionsRivulet
                {
                    ErrorMode = ErrorMode.CollectAndContinue,
                    MaxRetries = 0
                },
                cancellationToken: TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task BulkInsertUsingSqlBulkCopyAsync_WithCustomBulkCopyOptions_ShouldWork()
    {
        // Arrange
        var records = new[] { new TestRecord(200, "Frank", "frank@example.com") };

        // Act
        await records.BulkInsertUsingSqlBulkCopyAsync(
            CreateConnection,
            "TestTable",
            MapToDataTable,
            bulkCopyOptions: SqlBulkCopyOptions.Default,
            batchSize: 1000,
            bulkCopyTimeout: 60,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Name FROM TestTable WHERE Id = 200";
        var name = (string)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;

        name.ShouldBe("Frank", "Frank record (ID 200) should be inserted with custom bulk copy options and timeout");
    }

    [Fact]
    public async Task BulkInsertUsingSqlBulkCopyAsync_DataReader_WithValidData_ShouldInsertRecords()
    {
        // Arrange
        var rows = new List<Dictionary<string, object>>
        {
            new() { ["Id"] = 300, ["Name"] = "Grace", ["Email"] = "grace@example.com" },
            new() { ["Id"] = 301, ["Name"] = "Hank", ["Email"] = "hank@example.com" }
        };
        var readers = new[] { new TestDataReader(rows) };

        // Act
        await readers.BulkInsertUsingSqlBulkCopyAsync(
            CreateConnection,
            "TestTable",
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM TestTable WHERE Id >= 300";
        var count = (int)(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;

        count.ShouldBe(2, "Grace and Hank records (IDs 300-301) should be inserted from IDataReader");
    }

    [Fact]
    public async Task BulkInsertUsingSqlBulkCopyAsync_DataReader_WithNullConnectionFactoryResult_ShouldThrow()
    {
        var rows = new List<Dictionary<string, object>> { new() { ["Id"] = 1, ["Name"] = "Test" } };
        var readers = new[] { new TestDataReader(rows) };

        // Should throw InvalidOperationException for null connection
        // Use CollectAndContinue to ensure the exception is properly collected and re-thrown
        var exception = await Should.ThrowAsync<AggregateException>((Func<Task>)Act);

        // Verify the exception contains InvalidOperationException
        exception.InnerExceptions.ShouldContain(static e => e is InvalidOperationException);
        return;

        Task Act() =>
            readers.BulkInsertUsingSqlBulkCopyAsync(static () => null!,
                "TestTable",
                new ParallelOptionsRivulet
                {
                    ErrorMode = ErrorMode.CollectAndContinue,
                    MaxRetries = 0
                },
                cancellationToken: TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task BulkInsertUsingSqlBulkCopyAsync_DataReader_WithNullReader_ShouldThrow()
    {
        // Use non-nullable IDataReader collection with OfType to filter nulls at runtime
        var readers = new IDataReader[] { new TestDataReader([]) }
            .Select(static _ => (IDataReader?)null!)
            .Where(static r => r == null!); // This will fail when enumerated

        await Should.ThrowAsync<Exception>(((Func<Task>?)Act)!);
        return;

        Task Act() =>
            readers.BulkInsertUsingSqlBulkCopyAsync(CreateConnection,
                "TestTable",
                cancellationToken: TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task BulkInsertUsingSqlBulkCopyAsync_CancelledAfterOpen_ShouldThrowOperationCanceledException()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new[] { new TestRecord(1, "A", "a@test.com") }.BulkInsertUsingSqlBulkCopyAsync(
            CreateConnectionThatCancelsOnOpen,
            "TestTable",
            MapToDataTable,
            cancellationToken: cts.Token));
        return;

        SqlConnection CreateConnectionThatCancelsOnOpen()
        {
            var connection = CreateConnection();
            connection.StateChange += (_, e) =>
            {
                // ReSharper disable once AccessToDisposedClosure
                if (e.CurrentState == ConnectionState.Open) cts.Cancel();
            };
            return connection;
        }
    }

    [Fact]
    public async Task BulkInsertUsingSqlBulkCopyAsync_DataReader_CancelledMidInsert_ShouldThrowOperationCanceledException()
    {
        // The source query is effectively endless, so the cancellation always arrives while rows are streaming.
        await using var sourceConnection = CreateConnection();
        await sourceConnection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = sourceConnection.CreateCommand();
        command.CommandText = """
                              SELECT 1 AS Id, N'A' AS Name, N'a@test.com' AS Email
                              FROM sys.all_columns a CROSS JOIN sys.all_columns b CROSS JOIN sys.all_columns c
                              """;
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(1));

        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new IDataReader[] { reader }.BulkInsertUsingSqlBulkCopyAsync(
                CreateConnection,
                "TestTable",
                cancellationToken: cts.Token));
        }
        finally
        {
            // Otherwise disposing the reader would read the rest of the endless result.
            command.Cancel();
        }
    }

    private sealed record TestRecord(int Id, string Name, string Email);
}
