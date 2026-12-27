using Rivulet.Core;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.Tests.Services;

public sealed class DemoExecutorProviderTests
{
    private static readonly ProviderRunOptions Options =
        new(100,
            4,
            ErrorMode.CollectAndContinue,
            "CSV",
            "List",
            "dbo.users (id, name, email)",
            ",",
            "\"",
            true,
            "memory",
            1000);

    private static Task Run(
        string provider,
        ProviderRunOptions o,
        DemoRunMonitor monitor,
        CancellationToken ct
    ) => provider switch
    {
        "SqlServer" => DemoExecutor.RunSqlServerSimulatedAsync(ct, o, monitor),
        "PostgreSql" => DemoExecutor.RunPostgreSqlSimulatedAsync(ct, o, monitor),
        _ => DemoExecutor.RunMySqlSimulatedAsync(ct, o, monitor)
    };

    private static async Task<DemoRunMonitor> Run(string provider, ProviderRunOptions o)
    {
        var monitor = new DemoRunMonitor();
        await Run(provider, o, monitor, TestContext.Current.CancellationToken);
        return monitor;
    }

    [
        Theory,
        InlineData("SqlServer"),
        InlineData("PostgreSql"),
        InlineData("MySql")
    ]
    public async Task Run_InsertsAllRowsInBatches(string provider)
    {
        var monitor = await Run(provider, Options);

        monitor.RowsMaterialized.ShouldBe(1000);
        monitor.Completed.ShouldBe(10);
        monitor.ErrorCount.ShouldBe(0);
    }

    [
        Theory,
        InlineData(1, 250, 3, 250),
        InlineData(1_000_000, 250, 1, 250),
        InlineData(300, 1000, 4, 1000),
        InlineData(1200, 1200, 1, 1200),
        InlineData(100, 0, 1, 1)
    ]
    public async Task Run_BatchSizeAndTotal_AreClampedAndSplit(
        int batchSize,
        int totalRows,
        int batches,
        int rows
    )
    {
        var monitor = await Run("PostgreSql", Options with { BatchSize = batchSize, TotalRows = totalRows });

        monitor.Completed.ShouldBe(batches);
        monitor.RowsMaterialized.ShouldBe(rows);
    }

    // The rows only land if the generated DDL and INSERT text are valid SQL with unique keys.
    [
        Theory,
        InlineData("SqlServer", "public.accounts (user_id, email, full_name, note)", false, false),
        InlineData("SqlServer", "users (id, name, email)", true, true),
        InlineData("SqlServer", "users (ID, name)", false, true),
        InlineData("SqlServer", "ids (id)", false, false),
        InlineData("MySql", "we\"ird (id, o'brien)", false, false),
        InlineData("MySql", "users", false, false),
        InlineData("PostgreSql", "", false, false)
    ]
    public async Task Run_TableShapesAndIdentityOptions_InsertsAllRows(
        string provider,
        string table,
        bool keepIdentity,
        bool checkConstraints
    )
    {
        var monitor = await Run(provider, Options with { Table = table, KeepIdentity = keepIdentity, CheckConstraints = checkConstraints });

        monitor.RowsMaterialized.ShouldBe(1000);
        monitor.ErrorCount.ShouldBe(0);
    }

    [
        Theory,
        InlineData(0, 1),
        InlineData(1000, 32)
    ]
    public async Task Run_Concurrency_IsClamped(int requested, int ceiling)
    {
        var monitor = await Run("MySql", Options with { Concurrency = requested, TotalRows = 5000 });

        monitor.MaxActive.ShouldBeInRange(1, ceiling);
        monitor.RowsMaterialized.ShouldBe(5000);
    }

    [Fact]
    public async Task SqlServerDataReader_BestEffort_SkipsMalformedBatch()
    {
        var monitor = await Run("SqlServer", Options with { SourceType = "IDataReader", ErrorMode = ErrorMode.BestEffort });

        monitor.RowsMaterialized.ShouldBe(900);
        monitor.Completed.ShouldBe(9);
        var error = monitor.Errors.ShouldHaveSingleItem();
        error.ItemIndex.ShouldBe(DemoSpec.ProviderFailingBatchIndex);
        error.ExceptionType.ShouldBe(nameof(IOException));
        error.IsTransient.ShouldBeFalse();
    }

    [Fact]
    public async Task SqlServerDataReader_CollectAndContinue_InsertsOtherBatchesThenThrows()
    {
        var monitor = new DemoRunMonitor();

        var exception = await Should.ThrowAsync<AggregateException>(() =>
            Run("SqlServer", Options with { SourceType = "IDataReader" }, monitor, TestContext.Current.CancellationToken));

        exception.InnerExceptions.ShouldHaveSingleItem().ShouldBeOfType<IOException>();
        monitor.RowsMaterialized.ShouldBe(900);
    }

    [Fact]
    public Task SqlServerDataReader_FailFast_ThrowsIoException() =>
        Should.ThrowAsync<IOException>(static () => Run("SqlServer", Options with { SourceType = "IDataReader", ErrorMode = ErrorMode.FailFast }));

    [
        Theory,
        InlineData("PostgreSql"),
        InlineData("MySql")
    ]
    public async Task DataReader_OtherProviders_HaveNoInjectedFault(string provider)
    {
        var monitor = await Run(provider, Options with { SourceType = "IDataReader" });

        monitor.RowsMaterialized.ShouldBe(1000);
        monitor.ErrorCount.ShouldBe(0);
    }

    [
        Theory,
        InlineData("SqlServer"),
        InlineData("PostgreSql"),
        InlineData("MySql")
    ]
    public Task Run_CanceledToken_Throws(string provider) =>
        Should.ThrowAsync<OperationCanceledException>(() => Run(provider, Options, new DemoRunMonitor(), new CancellationToken(true)));
}
