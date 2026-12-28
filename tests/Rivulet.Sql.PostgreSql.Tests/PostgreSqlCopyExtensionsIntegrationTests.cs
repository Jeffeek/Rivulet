using Npgsql;
using Testcontainers.PostgreSql;

namespace Rivulet.Sql.PostgreSql.Tests;

/// <summary>
///     Shared PostgreSQL container for the integration test class. Started once per class (not per test method)
///     and reused across <c>dotnet test</c> runs when Testcontainers reuse is enabled locally
///     (<c>testcontainers.reuse.enable=true</c> in <c>~/.testcontainers.properties</c>).
///     Requires Docker Desktop to be running.
/// </summary>
public sealed class PostgreSqlFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:15.20")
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
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = """
                              CREATE TABLE IF NOT EXISTS "TestTable" (
                                  "Id" INT NOT NULL,
                                  "Name" VARCHAR(100) NOT NULL,
                                  "Email" VARCHAR(100) NOT NULL
                              )
                              """;
        await command.ExecuteNonQueryAsync();
    }

    // Do not dispose the container: with reuse enabled it is kept alive for the next run.
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>
///     Integration tests for PostgreSqlCopyExtensions using a shared Testcontainers PostgreSQL container.
///     Each test truncates TestTable first for isolation.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PostgreSqlCopyExtensionsIntegrationTests(PostgreSqlFixture fixture)
    : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private readonly string _connectionString = fixture.ConnectionString;

    // Runs per test method: reset shared table so tests are isolated despite sharing one container.
    public async ValueTask InitializeAsync()
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "TRUNCATE TABLE \"TestTable\"";
        await command.ExecuteNonQueryAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private NpgsqlConnection CreateConnection() => new(_connectionString);

    private static object?[] MapToRow(TestRecord record) =>
        [record.Id, record.Name, record.Email];

    [Fact]
    public async Task BulkInsertUsingCopyAsync_WithValidData_ShouldInsertRecords()
    {
        // Arrange
        var records = new[]
        {
            new TestRecord(1, "Alice", "alice@example.com"),
            new TestRecord(2, "Bob", "bob@example.com"),
            new TestRecord(3, "Charlie", "charlie@example.com")
        };
        var columns = new[] { "Id", "Name", "Email" };

        // Act
        await records.BulkInsertUsingCopyAsync(
            CreateConnection,
            "TestTable",
            columns,
            MapToRow,
            new() { MaxDegreeOfParallelism = 1 },
            2,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM \"TestTable\"";
        var count = Convert.ToInt64(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));

        count.ShouldBe(3);
    }

    [Fact]
    public async Task BulkInsertUsingCopyAsync_WithLargeBatch_ShouldInsertAllRecords()
    {
        // Arrange
        var records = Enumerable.Range(1, 10)
            .Select(static i => new TestRecord(i, $"User{i}", $"user{i}@example.com"))
            .ToArray();
        var columns = new[] { "Id", "Name", "Email" };

        // Act
        await records.BulkInsertUsingCopyAsync(
            CreateConnection,
            "TestTable",
            columns,
            MapToRow,
            batchSize: 3,
            cancellationToken: TestContext.Current.CancellationToken); // Will create 4 batches (3+3+3+1)

        // Assert
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM \"TestTable\"";
        var count = Convert.ToInt64(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));

        count.ShouldBe(10);
    }

    [Fact]
    public async Task BulkInsertUsingCopyAsync_WithNullConnectionFactoryResult_ShouldThrow()
    {
        var records = new[] { new TestRecord(1, "Test", "test@example.com") };
        var columns = new[] { "Id", "Name", "Email" };

        var act = () => records.BulkInsertUsingCopyAsync(static () => null!,
            "TestTable",
            columns,
            MapToRow,
            cancellationToken: TestContext.Current.CancellationToken);

        // Should throw the actual exception (null reference or InvalidOperationException)
        await act.ShouldThrowAsync<Exception>();
    }

    [Fact]
    public async Task BulkInsertUsingCopyAsync_WithInvalidTableName_ShouldThrow()
    {
        var records = new[] { new TestRecord(1, "Test", "test@example.com") };
        var columns = new[] { "Id", "Name", "Email" };

        var act = () => records.BulkInsertUsingCopyAsync(
            CreateConnection,
            "NonExistentTable",
            columns,
            MapToRow,
            cancellationToken: TestContext.Current.CancellationToken);

        // Should throw PostgresException for invalid table name
        await act.ShouldThrowAsync<Exception>();
    }

    [Fact]
    public async Task BulkInsertUsingCopyCsvAsync_WithValidData_ShouldInsertRecords()
    {
        // Arrange
        var csvLines = new[] { "100,Dave,dave@example.com", "101,Eve,eve@example.com" };
        var columns = new[] { "Id", "Name", "Email" };

        // Act
        await csvLines.BulkInsertUsingCopyCsvAsync(
            CreateConnection,
            "TestTable",
            columns,
            batchSize: 1000,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM \"TestTable\" WHERE \"Id\" >=100";
        var count = Convert.ToInt64(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));

        count.ShouldBe(2);
    }

    [Fact]
    public async Task BulkInsertUsingCopyCsvAsync_WithLargeBatch_ShouldInsertAllRecords()
    {
        // Arrange
        var csvLines = Enumerable.Range(200, 10)
            .Select(static i => $"{i},User{i},user{i}@example.com")
            .ToArray();
        var columns = new[] { "Id", "Name", "Email" };

        // Act
        await csvLines.BulkInsertUsingCopyCsvAsync(
            CreateConnection,
            "TestTable",
            columns,
            batchSize: 3,
            cancellationToken: TestContext.Current.CancellationToken); // Will create 4 batches (3+3+3+1)

        // Assert
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM \"TestTable\" WHERE \"Id\" >=200";
        var count = Convert.ToInt64(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));

        count.ShouldBe(10);
    }

    [Fact]
    public async Task BulkInsertUsingCopyCsvAsync_WithCustomDelimiter_ShouldWork()
    {
        // Arrange
        var csvLines = new[] { "300|Frank|frank@example.com", "301|Grace|grace@example.com" };
        var columns = new[] { "Id", "Name", "Email" };

        // Act
        await csvLines.BulkInsertUsingCopyCsvAsync(
            CreateConnection,
            "TestTable",
            columns,
            delimiter: '|',
            batchSize: 1000,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM \"TestTable\" WHERE \"Id\" >=300";
        var count = Convert.ToInt64(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));

        count.ShouldBe(2);
    }

    [Fact]
    public async Task BulkInsertUsingCopyCsvAsync_WithNullConnectionFactoryResult_ShouldThrow()
    {
        var csvLines = new[] { "1,Test,test@example.com" };
        var columns = new[] { "Id", "Name", "Email" };

        var act = () => csvLines.BulkInsertUsingCopyCsvAsync(static () => null!,
            "TestTable",
            columns,
            cancellationToken: TestContext.Current.CancellationToken);

        // Should throw the actual exception (null reference or InvalidOperationException)
        await act.ShouldThrowAsync<Exception>();
    }

    [Fact]
    public async Task BulkInsertUsingCopyTextAsync_WithValidData_ShouldInsertRecords()
    {
        // Arrange - PostgreSQL text format is tab-delimited by default
        var textLines = new[] { "400\tHank\thank@example.com", "401\tIvy\tivy@example.com" };
        var columns = new[] { "Id", "Name", "Email" };

        // Act
        await textLines.BulkInsertUsingCopyTextAsync(
            CreateConnection,
            "TestTable",
            columns,
            batchSize: 1000,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM \"TestTable\" WHERE \"Id\" >=400";
        var count = Convert.ToInt64(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));

        count.ShouldBe(2);
    }

    [Fact]
    public async Task BulkInsertUsingCopyTextAsync_WithLargeBatch_ShouldInsertAllRecords()
    {
        // Arrange
        var textLines = Enumerable.Range(500, 10)
            .Select(static i => $"{i}\tUser{i}\tuser{i}@example.com")
            .ToArray();
        var columns = new[] { "Id", "Name", "Email" };

        // Act
        await textLines.BulkInsertUsingCopyTextAsync(
            CreateConnection,
            "TestTable",
            columns,
            batchSize: 3,
            cancellationToken: TestContext.Current.CancellationToken); // Will create 4 batches (3+3+3+1)

        // Assert
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM \"TestTable\" WHERE \"Id\" >=500";
        var count = Convert.ToInt64(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));

        count.ShouldBe(10);
    }

    [Fact]
    public async Task BulkInsertUsingCopyTextAsync_WithNullConnectionFactoryResult_ShouldThrow()
    {
        var textLines = new[] { "1\tTest\ttest@example.com" };
        var columns = new[] { "Id", "Name", "Email" };

        var act = () => textLines.BulkInsertUsingCopyTextAsync(static () => null!,
            "TestTable",
            columns,
            cancellationToken: TestContext.Current.CancellationToken);

        // Should throw the actual exception (null reference or InvalidOperationException)
        await act.ShouldThrowAsync<Exception>();
    }

    [Fact]
    public async Task BulkInsertUsingCopyAsync_CancelledMidInsert_ShouldThrowOperationCanceledException()
    {
        // The table lock blocks the insert, so the cancellation always arrives while it is in flight.
        await using var blocker = CreateConnection();
        await blocker.OpenAsync(TestContext.Current.CancellationToken);
        await using var transaction = await blocker.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using var command = blocker.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "LOCK TABLE \"TestTable\" IN ACCESS EXCLUSIVE MODE";
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(2));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new[] { new TestRecord(1, "A", "a@test.com") }.BulkInsertUsingCopyAsync(
            CreateConnection,
            "TestTable",
            ["Id", "Name", "Email"],
            MapToRow,
            cancellationToken: cts.Token));
    }

    [Fact]
    public async Task BulkInsertUsingCopyTextAsync_CancelledMidInsert_ShouldThrowOperationCanceledException()
    {
        // The table lock blocks the insert, so the cancellation always arrives while it is in flight.
        await using var blocker = CreateConnection();
        await blocker.OpenAsync(TestContext.Current.CancellationToken);
        await using var transaction = await blocker.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using var command = blocker.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "LOCK TABLE \"TestTable\" IN ACCESS EXCLUSIVE MODE";
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(2));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new[] { "1\tA\ta@test.com" }.BulkInsertUsingCopyTextAsync(
            CreateConnection,
            "TestTable",
            ["Id", "Name", "Email"],
            cancellationToken: cts.Token));
    }

    [
        Theory,
        InlineData(1),
        InlineData(3),
        InlineData(5),
        InlineData(1000)
    ]
    public async Task BulkInsertUsingCopyCsvAsync_WithHeader_ShouldSkipOnlyTheHeader(int batchSize)
    {
        var csvLines = Enumerable.Range(1, 10)
            .Select(static i => $"{i},User{i},user{i}@example.com")
            .Prepend("Id,Name,Email");

        await csvLines.BulkInsertUsingCopyCsvAsync(
            CreateConnection,
            "TestTable",
            ["Id", "Name", "Email"],
            new() { MaxDegreeOfParallelism = 4 },
            batchSize,
            hasHeader: true,
            cancellationToken: TestContext.Current.CancellationToken);

        (await ReadIdsAsync()).ShouldBe(Enumerable.Range(1, 10));
    }

    [Fact]
    public async Task BulkInsertUsingCopyCsvAsync_WithNewlineInsideQuotedField_ShouldKeepRecordTogether()
    {
        var csvLines = new[] { "1,\"Line1\nLine2\",a@test.com", "2,Bob,b@test.com" };

        await csvLines.BulkInsertUsingCopyCsvAsync(
            CreateConnection,
            "TestTable",
            ["Id", "Name", "Email"],
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        (await ReadIdsAsync()).ShouldBe([1, 2]);
    }

    [Fact]
    public async Task BulkInsert_WithSchemaQualifiedTableName_ShouldInsertRecords()
    {
        string[] columns = ["Id", "Name", "Email"];
        var ct = TestContext.Current.CancellationToken;

        await new[] { new TestRecord(1, "A", "a@test.com") }
            .BulkInsertUsingCopyAsync(CreateConnection, "public.TestTable", columns, MapToRow, cancellationToken: ct);
        await new[] { "2,B,b@test.com" }
            .BulkInsertUsingCopyCsvAsync(CreateConnection, "public.TestTable", columns, cancellationToken: ct);
        await new[] { "3\tC\tc@test.com" }
            .BulkInsertUsingCopyTextAsync(CreateConnection, "public.TestTable", columns, cancellationToken: ct);

        (await ReadIdsAsync()).ShouldBe([1, 2, 3]);
    }

    [Theory, InlineData("TestTable\" FROM STDIN; DROP TABLE \"TestTable"), InlineData("public\".\"TestTable")]
    public async Task BulkInsert_WithQuotesInTableName_ShouldTreatThemAsPartOfTheName(string tableName)
    {
        var act = () => new[] { "1,A,a@test.com" }.BulkInsertUsingCopyCsvAsync(
            CreateConnection,
            tableName,
            ["Id", "Name", "Email"],
            cancellationToken: TestContext.Current.CancellationToken);

        var exception = await act.ShouldThrowAsync<InvalidOperationException>();
        exception.InnerException.ShouldBeOfType<PostgresException>()
            .SqlState.ShouldBeOneOf(PostgresErrorCodes.UndefinedTable, PostgresErrorCodes.InvalidSchemaName);
        (await ReadIdsAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task BulkInsertUsingCopyTextAsync_WhenCancelledBetweenLines_ShouldNotCommitPartialBatch()
    {
        var ct = TestContext.Current.CancellationToken;
        var timeout = TimeSpan.FromSeconds(60);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        // The trigger makes the server stall on the first row until the test releases the lock, so the client is still
        // writing lines when it gets cancelled. The payload is far bigger than the socket buffers.
        await using var blocker = CreateConnection();
        await blocker.OpenAsync(ct);
        await using var command = blocker.CreateCommand();
        command.CommandText = """
                              DROP TABLE IF EXISTS "CopyCancelTable";
                              CREATE TABLE "CopyCancelTable" ("Payload" TEXT NOT NULL);
                              CREATE OR REPLACE FUNCTION copy_cancel_wait() RETURNS trigger AS
                                  'BEGIN PERFORM pg_advisory_xact_lock(42); RETURN NEW; END' LANGUAGE plpgsql;
                              CREATE TRIGGER copy_cancel_wait BEFORE INSERT ON "CopyCancelTable"
                                  FOR EACH ROW EXECUTE FUNCTION copy_cancel_wait();
                              SELECT pg_advisory_lock(42);
                              """;
        await command.ExecuteNonQueryAsync(ct);

        var copy = Enumerable.Repeat(new string('x', 1_000_000), 64)
            .BulkInsertUsingCopyTextAsync(CreateConnection, "CopyCancelTable", ["Payload"], cancellationToken: cts.Token);

        command.CommandText = "SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND NOT granted";
        using var waitLimit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        waitLimit.CancelAfter(timeout);
        while ((long)(await command.ExecuteScalarAsync(waitLimit.Token))! == 0)
            await Task.Delay(50, waitLimit.Token);

        await cts.CancelAsync();
        command.CommandText = "SELECT pg_advisory_unlock(42)";
        await command.ExecuteNonQueryAsync(ct);

        await Should.ThrowAsync<OperationCanceledException>(() => copy.WaitAsync(timeout, ct));

        command.CommandText = "SELECT count(*) FROM \"CopyCancelTable\"";
        ((long)(await command.ExecuteScalarAsync(ct))!).ShouldBe(0);
    }

    private async Task<List<int>> ReadIdsAsync()
    {
        await using var connection = CreateConnection();
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT \"Id\" FROM \"TestTable\" ORDER BY \"Id\"";
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);

        var ids = new List<int>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
            ids.Add(reader.GetInt32(0));

        return ids;
    }

    private sealed record TestRecord(int Id, string Name, string Email);
}
