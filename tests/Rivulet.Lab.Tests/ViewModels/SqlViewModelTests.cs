using Rivulet.Core;
using Rivulet.Lab.Models;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Tests.ViewModels;

public sealed class SqlViewModelTests
{
    [Fact]
    public Task Constructor_ShowsIdleState() => Ui.Run(static () =>
    {
        var vm = new SqlViewModel();

        PackageCatalog.Find(vm.PackageKey).ShouldNotBeNull().PackageName.ShouldBe(vm.PackageLabel);
        vm.StatementsText.ShouldBe("0 / 40");
        vm.PoolMax.ShouldBe(8);
        vm.PoolSlots.Count.ShouldBe(8);
        vm.PoolSlots.ShouldAllBe(static s => s.IsIdle);
        vm.Waiting.ShouldBe(40);
        vm.WaitingText.ShouldBe("Waiting: 40");
        vm.PoolCaption.ShouldBe("8 max · 40 waiting");
        vm.PoolCaption.ShouldBe("8 max · 40 waiting");
        vm.PoolTabSummary.ShouldBe("Active 0 · Idle 8 · Waiting 40 · Max pool size 8");
        vm.TimeoutCaption.ShouldBe("30 s timeout");
        vm.LatencyText.ShouldBe("—");
        vm.RowsMaterializedText.ShouldBe("0");
        vm.ThroughputText.ShouldBe("0 rows/s");
        vm.HasNoErrors.ShouldBeTrue();
        vm.HasNoErrors.ShouldBeTrue();
    });

    [
        Theory,
        InlineData(0, 1),
        InlineData(12, 12),
        InlineData(100, 32)
    ]
    public Task Concurrency_ResizesPoolWithinBounds(int concurrency, int expected) => Ui.Run(() =>
    {
        var vm = new SqlViewModel { Concurrency = concurrency };

        vm.PoolMax.ShouldBe(expected);
        vm.PoolSlots.Count.ShouldBe(expected);
        vm.CodeSnippet.ShouldContain($"MaxDegreeOfParallelism = {concurrency},");
    });

    [Fact]
    public Task PoolConnections_MarksActiveSlots() => Ui.Run(static () =>
    {
        var vm = new SqlViewModel { PoolConnections = 3 };

        vm.PoolSlots.Count(static s => s.IsActive).ShouldBe(3);
        vm.PoolLarge.ShouldBe("Active 3 /\nPool 8");
        vm.PoolTabSummary.ShouldStartWith("Active 3 · Idle 5 ·");
    });

    [
        Theory,
        InlineData("Queries", 40, "ExecuteQueriesParallelAsync", "SELECT COUNT(*) FROM Orders WHERE CustomerId = @id"),
        InlineData("Commands", 40, "ExecuteCommandsParallelAsync", "INSERT INTO Orders ... ON CONFLICT DO UPDATE (transactional)"),
        InlineData("Bulk", 4, "BulkInsertAsync", "BulkInsert Orders · batches of 25 · UseTransaction=true")
    ]
    public Task SetMode_UpdatesFlowAndSnippet(
        string mode,
        int total,
        string call,
        string flow
    ) => Ui.Run(() =>
    {
        var vm = new SqlViewModel();

        vm.SetModeCommand.Execute(mode);

        new[] { vm.IsQueries, vm.IsCommands, vm.IsBulk }.ShouldBe([mode == "Queries", mode == "Commands", mode == "Bulk"]);
        vm.TotalStatements.ShouldBe(total);
        vm.StatementsText.ShouldBe($"0 / {total}");
        vm.FlowQueryText.ShouldBe(flow);
        vm.CodeSnippet.ShouldContain(call);
    });

    [Fact]
    public Task Options_AreReflectedInSnippet() => Ui.Run(static () =>
    {
        var vm = new SqlViewModel
        {
            Mode = "Commands",
            UseTransaction = false,
            CommandTimeout = 45,
            Isolation = "Serializable",
            ErrorMode = ErrorMode.FailFast
        };

        vm.FlowQueryText.ShouldBe("INSERT INTO Orders ...");
        vm.CodeSnippet.ShouldNotContain("ON CONFLICT");
        vm.CodeSnippet.ShouldContain("CommandTimeout = 45,");
        vm.CodeSnippet.ShouldContain("IsolationLevel = IsolationLevel.Serializable,");
        vm.CodeSnippet.ShouldContain("ErrorMode = ErrorMode.FailFast,");
        vm.TimeoutCaption.ShouldBe("45 s timeout");
    });

    [
        Theory,
        InlineData("SQLite", "Orders", "Microsoft.Data.Sqlite · in-memory"),
        InlineData("SQL Server", "SqlServerOrders", "SQL Server table mapping → SQLite in-memory"),
        InlineData("PostgreSQL", "PostgresOrders", "PostgreSQL table mapping → SQLite in-memory"),
        InlineData("MySQL", "MySqlOrders", "MySQL table mapping → SQLite in-memory")
    ]
    public Task Provider_SelectsTableAndBadge(string provider, string table, string badge) => Ui.Run(() =>
    {
        var vm = new SqlViewModel { Provider = provider };

        vm.TableName.ShouldBe(table);
        vm.ProviderBadge.ShouldBe(badge);
        vm.CodeSnippet.ShouldContain($"FROM {table} ");
    });

    [
        Theory,
        InlineData("Queries", "80", "SELECT Orders", "completed"),
        InlineData("Commands", "40", "INSERT Orders", "completed"),
        InlineData("Bulk", "100", "BULK Orders", "batch committed")
    ]
    public Task Run_CompletesEveryStatement(
        string mode,
        string rows,
        string command,
        string outcome
    ) => Ui.Run(async () =>
    {
        var vm = new SqlViewModel { Mode = mode };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.StatementsText.ShouldBe($"{vm.TotalStatements} / {vm.TotalStatements}");
        vm.RowsMaterializedText.ShouldBe(rows);
        vm.Errors.ShouldBe(0);
        vm.ErrorRows.ShouldBeEmpty();
        vm.PoolConnections.ShouldBe(0);
        vm.Waiting.ShouldBe(0);
        vm.LatencyText.ShouldEndWith(" ms");
        vm.StatementsList.Count.ShouldBe(vm.TotalStatements);
        vm.StatementsList.ShouldAllBe(r => r.IsOk && r.Command == command && r.Outcome == outcome);
        vm.LaneRows.ShouldBe(vm.StatementsList.Take(5));
    });

    [Fact]
    public Task Run_DuplicateKeyWithoutTransaction_ReportsFailedStatement() => Ui.Run(static async () =>
    {
        var vm = new SqlViewModel { Mode = "Commands", UseTransaction = false };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.Errors.ShouldBe(1);
        vm.HasNoErrors.ShouldBeFalse();
        var error = vm.ErrorRows.ShouldHaveSingleItem();
        error.Key.ShouldBe("@id = 20");
        error.Exception.ShouldBe("SqliteException");
        error.Detail.ShouldContain("UNIQUE");
        var failed = vm.StatementsList.Where(static r => r.IsFail).ShouldHaveSingleItem();
        failed.Outcome.ShouldBe("Failed");
        failed.Key.ShouldBe("@id = 20");
    });

    [Fact]
    public Task Reset_AfterRun_ClearsResults() => Ui.Run(static async () =>
    {
        var vm = new SqlViewModel { Mode = "Bulk" };
        await DemoViewModelBaseTests.RunToCompletion(vm);
        vm.SelectedTab = 1;

        vm.ResetCommand.Execute(null);

        vm.Statements.ShouldBe(0);
        vm.SelectedTab.ShouldBe(0);
        vm.RowsMaterializedText.ShouldBe("0");
        vm.StatementsList.ShouldBeEmpty();
        vm.LaneRows.ShouldBeEmpty();
    });

    [Fact]
    public Task ErrorModes_ContainTheSelectedMode() => Ui.Run(static () =>
    {
        var vm = new SqlViewModel();

        SqlViewModel.ErrorModes.ShouldContain(vm.ErrorMode);
    });

    [Fact]
    public Task Reset_AfterRun_ClearsMonitorValues() => Ui.Run(static async () =>
    {
        var vm = new SqlViewModel();
        var waiting = vm.Waiting;
        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.ResetCommand.Execute(null);

        vm.Waiting.ShouldBe(waiting);
        vm.LatencyText.ShouldBe("—");
    });
}
