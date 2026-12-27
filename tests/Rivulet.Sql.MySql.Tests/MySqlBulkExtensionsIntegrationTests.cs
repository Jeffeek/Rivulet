using MySqlConnector;
using Testcontainers.MySql;

namespace Rivulet.Sql.MySql.Tests;

/// <summary>
///     Shared MySQL container for the integration test class. Started once per class (not per test method)
///     and reused across <c>dotnet test</c> runs when Testcontainers reuse is enabled locally
///     (<c>testcontainers.reuse.enable=true</c> in <c>~/.testcontainers.properties</c>).
///     Requires Docker Desktop to be running.
/// </summary>
public sealed class MySqlFixture : IAsyncLifetime
{
    private readonly MySqlContainer _container = new MySqlBuilder("mysql:9.7.4")
        .WithCommand("--local-infile=1") // Enable LOAD DATA LOCAL INFILE
        // Target frameworks run in parallel processes; the label gives each its own container so they do not share TestTable.
        .WithLabel("rivulet-tests-runtime", $"net{Environment.Version.Major}")
        .WithReuse(true)
        .Build();

    public string ConnectionString { get; private set; } = string.Empty;

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();

        // Add AllowLoadLocalInfile to connection string to enable client-side file loading
        ConnectionString = $"{_container.GetConnectionString()};AllowLoadLocalInfile=true";

        // IF NOT EXISTS so a reused container (table already created in a prior run) does not fail
        await using var connection = new MySqlConnection(ConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = """
                              CREATE TABLE IF NOT EXISTS TestTable (
                                  Id INT NOT NULL,
                                  Name VARCHAR(100) NOT NULL,
                                  Email VARCHAR(100) NOT NULL
                              )
                              """;
        await command.ExecuteNonQueryAsync();
    }

    // Do not dispose the container: with reuse enabled it is kept alive for the next run.
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>
///     Integration tests for MySqlBulkExtensions using a shared Testcontainers MySQL container.
///     Each test truncates TestTable first for isolation.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MySqlBulkExtensionsIntegrationTests(MySqlFixture fixture)
    : IClassFixture<MySqlFixture>, IAsyncLifetime
{
    private readonly string _connectionString = fixture.ConnectionString;

    // Runs per test method: reset shared table so tests are isolated despite sharing one container.
    public async ValueTask InitializeAsync()
    {
        await using var connection = new MySqlConnection(_connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "TRUNCATE TABLE TestTable";
        await command.ExecuteNonQueryAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private MySqlConnection CreateConnection() => new(_connectionString);

    [Fact]
    public async Task BulkInsertUsingMySqlBulkLoaderAsync_WithValidData_ShouldInsertRecords()
    {
        // Arrange
        var csvLines = new[] { "1,Alice,alice@example.com", "2,Bob,bob@example.com", "3,Charlie,charlie@example.com" };
        var columnNames = new[] { "Id", "Name", "Email" };

        // Act
        await csvLines.BulkInsertUsingMySqlBulkLoaderAsync(
            CreateConnection,
            "TestTable",
            columnNames,
            batchSize: 2,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        await using var connection = new MySqlConnection(_connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM TestTable";
        var count = Convert.ToInt64(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));

        count.ShouldBe(3);
    }

    [Fact]
    public async Task BulkInsertUsingMySqlBulkLoaderAsync_WithLargeBatch_ShouldInsertAllRecords()
    {
        // Arrange
        var csvLines = Enumerable.Range(1, 10)
            .Select(static i => $"{i},User{i},user{i}@example.com")
            .ToArray();
        var columnNames = new[] { "Id", "Name", "Email" };

        // Act
        await csvLines.BulkInsertUsingMySqlBulkLoaderAsync(
            CreateConnection,
            "TestTable",
            columnNames,
            batchSize: 3,
            cancellationToken: TestContext.Current.CancellationToken); // Will create 4 batches (3+3+3+1)

        // Assert
        await using var connection = new MySqlConnection(_connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM TestTable";
        var count = Convert.ToInt64(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));

        count.ShouldBe(10);
    }

    [Fact]
    public async Task BulkInsertUsingMySqlBulkLoaderAsync_WithCustomSeparators_ShouldWork()
    {
        // Arrange
        var csvLines = new[] { "100|Dave|dave@example.com", "101|Eve|eve@example.com" };
        var columnNames = new[] { "Id", "Name", "Email" };

        // Act
        await csvLines.BulkInsertUsingMySqlBulkLoaderAsync(
            CreateConnection,
            "TestTable",
            columnNames,
            fieldSeparator: "|",
            batchSize: 1000,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        await using var connection = new MySqlConnection(_connectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM TestTable WHERE Id >= 100";
        var count = Convert.ToInt64(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));

        count.ShouldBe(2);
    }

    [Fact]
    public async Task BulkInsertUsingMySqlBulkLoaderAsync_WithNullConnectionFactoryResult_ShouldThrow()
    {
        var csvLines = new[] { "1,Test,test@example.com" };
        var columnNames = new[] { "Id", "Name", "Email" };

        var act = () => csvLines.BulkInsertUsingMySqlBulkLoaderAsync(static () => null!,
            "TestTable",
            columnNames);

        // Should throw the actual exception (null reference or InvalidOperationException)
        await act.ShouldThrowAsync<Exception>();
    }

    [Fact]
    public async Task BulkInsertUsingMySqlBulkLoaderAsync_WithInvalidTableName_ShouldThrow()
    {
        var csvLines = new[] { "1,Test,test@example.com" };
        var columnNames = new[] { "Id", "Name", "Email" };

        var act = () => csvLines.BulkInsertUsingMySqlBulkLoaderAsync(
            CreateConnection,
            "NonExistentTable",
            columnNames);

        // Should throw MySqlException for invalid table name
        await act.ShouldThrowAsync<Exception>();
    }

    [Fact]
    public async Task BulkInsertFromFilesUsingMySqlBulkLoaderAsync_WithValidFiles_ShouldInsertRecords()
    {
        // Arrange
        var tempFile1 = Path.GetTempFileName();
        var tempFile2 = Path.GetTempFileName();
        try
        {
            await File.WriteAllLinesAsync(tempFile1,
                [
                    "200,Frank,frank@example.com",
                    "201,Grace,grace@example.com"
                ],
                TestContext.Current.CancellationToken);
            await File.WriteAllLinesAsync(tempFile2,
                [
                    "202,Hank,hank@example.com"
                ],
                TestContext.Current.CancellationToken);

            var filePaths = new[] { tempFile1, tempFile2 };
            var columnNames = new[] { "Id", "Name", "Email" };

            // Act
            await filePaths.BulkInsertFromFilesUsingMySqlBulkLoaderAsync(
                CreateConnection,
                "TestTable",
                columnNames,
                cancellationToken: TestContext.Current.CancellationToken);

            // Assert
            await using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync(TestContext.Current.CancellationToken);

            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM TestTable WHERE Id >= 200";
            var count = Convert.ToInt64(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));

            count.ShouldBe(3);
        }
        finally
        {
            if (File.Exists(tempFile1)) File.Delete(tempFile1);

            if (File.Exists(tempFile2)) File.Delete(tempFile2);
        }
    }

    [Fact]
    public async Task BulkInsertFromFilesUsingMySqlBulkLoaderAsync_WithNullConnectionFactoryResult_ShouldThrow()
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            await File.WriteAllLinesAsync(tempFile, ["1,Test,test@example.com"], TestContext.Current.CancellationToken);
            var filePaths = new[] { tempFile };
            var columnNames = new[] { "Id", "Name", "Email" };

            var act = () => filePaths.BulkInsertFromFilesUsingMySqlBulkLoaderAsync(static () => null!,
                "TestTable",
                columnNames);

            // Should throw the actual exception (null reference or InvalidOperationException)
            await act.ShouldThrowAsync<Exception>();
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public async Task BulkInsertFromFilesUsingMySqlBulkLoaderAsync_WithNonExistentFile_ShouldThrow()
    {
        var filePaths = new[] { @"C:\NonExistent\File.csv" };
        var columnNames = new[] { "Id", "Name", "Email" };

        var act = () => filePaths.BulkInsertFromFilesUsingMySqlBulkLoaderAsync(
            CreateConnection,
            "TestTable",
            columnNames);

        // ForEachParallelAsync cancels the operation when an exception occurs
        await act.ShouldThrowAsync<Exception>();
    }

    [Fact]
    public async Task BulkInsertUsingMySqlBulkLoaderAsync_CancelledMidInsert_ShouldThrowOperationCanceledException()
    {
        // The table lock blocks the insert, so the cancellation always arrives while it is in flight.
        await using var blocker = CreateConnection();
        await blocker.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = blocker.CreateCommand();
        command.CommandText = "LOCK TABLES TestTable WRITE";
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(2));
        var marker = Guid.NewGuid().ToString("N");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new[] { $"1,A,{marker}" }.BulkInsertUsingMySqlBulkLoaderAsync(
            CreateConnection,
            "TestTable",
            ["Id", "Name", "Email"],
            cancellationToken: cts.Token));

        // The rows are written to a temp file, which must not outlive the cancelled load.
        new DirectoryInfo(Path.GetTempPath()).EnumerateFiles("tmp*.tmp")
            .Where(static f => f.LastWriteTimeUtc > DateTime.UtcNow.AddMinutes(-1))
            .Where(f => ContainsMarker(f.FullName))
            .ShouldBeEmpty();
        return;

        bool ContainsMarker(string path)
        {
            try
            {
                return File.ReadAllText(path).Contains(marker);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false; // Belongs to another process or was just deleted.
            }
        }
    }

    [Fact]
    public async Task BulkInsertFromFilesUsingMySqlBulkLoaderAsync_CancelledMidInsert_ShouldThrowOperationCanceledException()
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(tempFile, "1,A,a@test.com\n", TestContext.Current.CancellationToken);

            // The table lock blocks the insert, so the cancellation always arrives while it is in flight.
            await using var blocker = CreateConnection();
            await blocker.OpenAsync(TestContext.Current.CancellationToken);
            await using var command = blocker.CreateCommand();
            command.CommandText = "LOCK TABLES TestTable WRITE";
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(2));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new[] { tempFile }.BulkInsertFromFilesUsingMySqlBulkLoaderAsync(
                CreateConnection,
                "TestTable",
                ["Id", "Name", "Email"],
                cancellationToken: cts.Token));
        }
        finally
        {
            // Throws on Windows if the cancelled load left the file open.
            File.Delete(tempFile);
        }
    }

    [Theory, InlineData("\n"), InlineData("\r\n"), InlineData("|")]
    public async Task BulkInsertUsingMySqlBulkLoaderAsync_ShouldLoadCsvFieldsExactly(string lineTerminator)
    {
        var csvLines = new[]
        {
            "1,Alice,a@test.com",
            "2,\"Smith, \"\"Bob\"\"\",b@test.com",
            "3,\"Line1\nLine2\",c@test.com"
        };

        await csvLines.BulkInsertUsingMySqlBulkLoaderAsync(
            CreateConnection,
            "TestTable",
            ["Id", "Name", "Email"],
            lineTerminator: lineTerminator,
            cancellationToken: TestContext.Current.CancellationToken);

        (await ReadRowsAsync()).ShouldBe([
            (1, "Alice", "a@test.com"),
            (2, "Smith, \"Bob\"", "b@test.com"),
            (3, "Line1\nLine2", "c@test.com")
        ]);
    }

    [Fact]
    public async Task BulkInsertFromFilesUsingMySqlBulkLoaderAsync_WithQuotedFields_ShouldUnquoteThem()
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(tempFile, "1,\"Smith, Bob\",b@test.com\n", TestContext.Current.CancellationToken);

            await new[] { tempFile }.BulkInsertFromFilesUsingMySqlBulkLoaderAsync(
                CreateConnection,
                "TestTable",
                ["Id", "Name", "Email"],
                cancellationToken: TestContext.Current.CancellationToken);

            (await ReadRowsAsync()).ShouldBe([(1, "Smith, Bob", "b@test.com")]);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    private async Task<List<(int, string, string)>> ReadRowsAsync()
    {
        await using var connection = CreateConnection();
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Name, Email FROM TestTable ORDER BY Id";
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);

        var rows = new List<(int, string, string)>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
            rows.Add((reader.GetInt32(0), reader.GetString(1), reader.GetString(2)));

        return rows;
    }

    [Theory, InlineData(1), InlineData(2), InlineData(1000)]
    public async Task BulkInsertUsingMySqlBulkLoaderAsync_WithHeader_ShouldSkipOnlyTheHeader(int batchSize)
    {
        var csvLines = new[] { "Id,Name,Email", "1,Alice,a@test.com", "2,Bob,b@test.com", "3,Eve,e@test.com" };

        await csvLines.BulkInsertUsingMySqlBulkLoaderAsync(
            CreateConnection,
            "TestTable",
            ["Id", "Name", "Email"],
            hasHeader: true,
            batchSize: batchSize,
            cancellationToken: TestContext.Current.CancellationToken);

        (await ReadRowsAsync()).ShouldBe([(1, "Alice", "a@test.com"), (2, "Bob", "b@test.com"), (3, "Eve", "e@test.com")]);
    }
}
