using System.Globalization;
using Microsoft.Data.Sqlite;
using Rivulet.Core;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.Tests.Services;

public sealed class DemoExecutorSqlTests
{
    // Ten seeded rows, two per customer; 40 COUNT queries spread evenly over the five customers.
    private const long ExpectedQueryRows = 80;

    private static async Task<DemoRunMonitor> Run(SqlRunOptions options)
    {
        var monitor = new DemoRunMonitor();
        await DemoExecutor.RunSqlAsync(TestContext.Current.CancellationToken, options, monitor);
        return monitor;
    }

    [Fact]
    public async Task InMemoryConnectionString_LastConnectionClosed_DropsTheDatabase()
    {
        var ct = TestContext.Current.CancellationToken;
        var connectionString = DemoExecutor.InMemoryConnectionString($"rivulet-lab-test-{Guid.NewGuid():N}");

        await using (var keeper = new SqliteConnection(connectionString))
        {
            await keeper.OpenAsync(ct);
            await using var create = keeper.CreateCommand();
            create.CommandText = "CREATE TABLE Kept (Id INTEGER)";
            await create.ExecuteNonQueryAsync(ct);

            // Workers come and go while the keeper holds the database open.
            for (var i = 0; i < 2; i++)
            {
                await using var worker = new SqliteConnection(connectionString);
                await worker.OpenAsync(ct);
                (await TableCount(worker)).ShouldBe(1);
            }
        }

        await using var later = new SqliteConnection(connectionString);
        await later.OpenAsync(ct);
        (await TableCount(later)).ShouldBe(0);
        return;

        async Task<long> TableCount(SqliteConnection connection)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE name = 'Kept'";
            return (long)(await command.ExecuteScalarAsync(ct))!;
        }
    }

    [
        Theory,
        InlineData("SQLite", "ReadCommitted", 30),
        InlineData("SQL Server", "Serializable", 30),
        InlineData("PostgreSQL", "not-a-level", -1),
        InlineData("MySQL", "", 100_000)
    ]
    public async Task Queries_AnyProviderAndSettings_CountsSeededRows(string provider, string isolation, int timeout)
    {
        var monitor = await Run(SqlRunOptions.Default with { Provider = provider, Isolation = isolation, CommandTimeout = timeout });

        monitor.RowsMaterialized.ShouldBe(ExpectedQueryRows);
        monitor.Completed.ShouldBe(DemoSpec.SqlStatementCount);
        monitor.ErrorCount.ShouldBe(0);
    }

    [
        Theory,
        InlineData(0, 1),
        InlineData(1, 1),
        InlineData(1000, 32)
    ]
    public async Task Queries_Concurrency_IsClamped(int requested, int ceiling)
    {
        var monitor = await Run(SqlRunOptions.Default with { Concurrency = requested });

        monitor.MaxActive.ShouldBeInRange(1, ceiling);
        monitor.RowsMaterialized.ShouldBe(ExpectedQueryRows);
    }

    [Fact]
    public async Task Commands_WithTransaction_UpsertsEveryStatement()
    {
        var monitor = await Run(SqlRunOptions.Default with { Mode = "Commands", UseTransaction = true });

        monitor.RowsMaterialized.ShouldBe(DemoSpec.SqlStatementCount);
        monitor.Completed.ShouldBe(DemoSpec.SqlStatementCount);
        monitor.ErrorCount.ShouldBe(0);
    }

    [Fact]
    public async Task Commands_DuplicateKeyBestEffort_RetriesThenSkipsFailedStatement()
    {
        var monitor = await Run(SqlRunOptions.Default with { Mode = "Commands", UseTransaction = false, ErrorMode = ErrorMode.BestEffort });

        monitor.RowsMaterialized.ShouldBe(DemoSpec.SqlStatementCount - 1);
        monitor.Retries.ShouldBe(1);
        var error = monitor.Errors.ShouldHaveSingleItem();
        error.ExceptionType.ShouldBe(nameof(SqliteException));
        error.Message.ShouldContain("UNIQUE");
    }

    [Fact]
    public async Task Commands_DuplicateKeyCollectAndContinue_RunsTheRestAndThrowsAggregate()
    {
        var monitor = new DemoRunMonitor();

        var exception = await Should.ThrowAsync<AggregateException>(() => DemoExecutor.RunSqlAsync(TestContext.Current.CancellationToken,
            SqlRunOptions.Default with { Mode = "Commands", UseTransaction = false },
            monitor));

        exception.InnerExceptions.ShouldHaveSingleItem().ShouldBeOfType<SqliteException>();
        monitor.Completed.ShouldBe(DemoSpec.SqlStatementCount - 1);
        monitor.RowsMaterialized.ShouldBe(DemoSpec.SqlStatementCount - 1);
        monitor.ErrorCount.ShouldBe(1);
    }

    [Fact]
    public Task Commands_DuplicateKeyFailFast_ThrowsSqliteException() =>
        Should.ThrowAsync<SqliteException>(static () =>
            Run(SqlRunOptions.Default with { Mode = "Commands", UseTransaction = false, ErrorMode = ErrorMode.FailFast }));

    [
        Theory,
        InlineData("Bulk", true, "ReadCommitted"),
        InlineData("Bulk", false, "ReadUncommitted"),
        InlineData("Bulk", true, "RepeatableRead"),
        InlineData("Bulk", true, "Serializable"),
        InlineData("unknown mode", true, "ReadCommitted")
    ]
    public async Task Bulk_InsertsAllRowsInBatches(string mode, bool useTransaction, string isolation)
    {
        var monitor = await Run(SqlRunOptions.Default with { Mode = mode, UseTransaction = useTransaction, Isolation = isolation });

        monitor.RowsMaterialized.ShouldBe(DemoSpec.SqlBulkRowCount);
        monitor.Completed.ShouldBe(DemoSpec.SqlBulkRowCount / DemoSpec.SqlBulkBatchSize);
        monitor.ErrorCount.ShouldBe(0);
    }

    [Fact]
    public Task Run_CanceledToken_Throws() =>
        Should.ThrowAsync<OperationCanceledException>(static () => DemoExecutor.RunSqlAsync(new CancellationToken(true), SqlRunOptions.Default));

    [Fact]
    public async Task Commands_CommaDecimalCulture_WritesEveryRow()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var monitor = await Run(SqlRunOptions.Default with { Mode = "Commands", UseTransaction = true });

            monitor.RowsMaterialized.ShouldBe(DemoSpec.SqlStatementCount);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
