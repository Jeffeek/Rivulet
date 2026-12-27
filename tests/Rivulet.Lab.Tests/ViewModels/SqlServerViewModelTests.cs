using Rivulet.Core;
using Rivulet.Lab.Models;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Tests.ViewModels;

public sealed class SqlServerViewModelTests
{
    [Fact]
    public Task Constructor_QueuesFirstBatches() => Ui.Run(static () =>
    {
        var vm = new SqlServerViewModel();

        PackageCatalog.Find(vm.PackageKey).ShouldNotBeNull().PackageName.ShouldBe(vm.PackageLabel);
        vm.TotalBatches.ShouldBe(20);
        vm.BatchRows.Select(static r => r.Label).ShouldBe(["Batch #01", "Batch #02", "Batch #03", "Batch #04"]);
        vm.BatchRows.ShouldAllBe(static r => r.IsQueued && r.RowsText == "5,000" && r.ElapsedText == "—");
        vm.SourceBatchRows.Count.ShouldBe(4);
        vm.RowsText.ShouldBe("0 / 100,000");
        SqlServerViewModel.TotalRowsText.ShouldBe("100,000");
        vm.BatchesText.ShouldBe("0");
        vm.ThroughputText.ShouldBe("0 rows/s");
        vm.ErrorsCaption.ShouldBe("no errors");
        SqlServerViewModel.MappingSummary.ShouldBe("UserId → Id · FullName → Name · EmailAddress → Email");
        vm.EmptyStateText.ShouldBe("No bulk-copy errors across 0 batches (0 rows committed).");
        SqlServerViewModel.ErrorModes.ShouldBe(Enum.GetValues<ErrorMode>());
    });

    [Fact]
    public Task RowsLoaded_UpdatesProgressTexts() => Ui.Run(static () =>
    {
        var vm = new SqlServerViewModel { RowsLoaded = 25_000 };

        vm.RowsText.ShouldBe("25,000 / 100,000");
        vm.PercentText.ShouldBe("25%");
        vm.Percent.ShouldBe(25);
        vm.CommittedRows.ShouldBe("25,000");
        vm.ErrorsCaption.ShouldBe("clean run");
    });

    [
        Theory,
        InlineData(1, "1 failed batch", "1"), InlineData(3, "3 failed batches", "3")
    ]
    public Task Errors_DescribesFailedBatches(int errors, string caption, string text) => Ui.Run(() =>
    {
        var vm = new SqlServerViewModel { Errors = errors };

        vm.ErrorsCaption.ShouldBe(caption);
        vm.ErrorsText.ShouldBe(text);
        vm.HasErrors.ShouldBeTrue();
        vm.HasNoErrors.ShouldBeFalse();
    });

    [Fact]
    public Task Options_AreReflectedInSnippetAndSummary() => Ui.Run(static () =>
    {
        var vm = new SqlServerViewModel();
        vm.CodeSnippet.ShouldContain("TableLock | SqlBulkCopyOptions.KeepIdentity | SqlBulkCopyOptions.CheckConstraints;");

        vm.KeepIdentity = false;
        vm.CheckConstraints = false;
        vm.Timeout = 90;
        vm.Concurrency = 7;
        vm.BatchSize = 40_000;
        vm.ErrorMode = ErrorMode.FailFast;

        vm.BulkOptionsText.ShouldBe("TABLOCK · no KeepIdentity ·\nno CheckConstraints · timeout 90 s");
        vm.CodeSnippet.ShouldContain("SqlBulkCopyOptions.TableLock;");
        vm.CodeSnippet.ShouldContain("MaxDegreeOfParallelism = 7,");
        vm.CodeSnippet.ShouldContain("ErrorMode = ErrorMode.FailFast");
        vm.CodeSnippet.ShouldContain("batchSize: 40000, bulkCopyTimeout: 90,");
        vm.StreamsCaption.ShouldBe("7 streams");
        vm.TotalBatches.ShouldBe(3);
        vm.BatchRows.Select(static r => r.RowsText).ShouldBe(["40,000", "40,000", "20,000"]);
    });

    [Fact]
    public Task SetSourceType_SwitchesSource() => Ui.Run(static () =>
    {
        var vm = new SqlServerViewModel();
        vm.IsDataTable.ShouldBeTrue();

        vm.SetSourceTypeCommand.Execute("IDataReader");

        vm.IsIDataReader.ShouldBeTrue();
        vm.IsDataTable.ShouldBeFalse();
        vm.SourceBatchesCaption.ShouldStartWith("Source IDataReader batches (");
        vm.CodeSnippet.ShouldContain("// source: IDataReader");
    });

    [Fact]
    public Task Run_DataTable_CommitsAllBatches() => Ui.Run(static async () =>
    {
        var vm = new SqlServerViewModel { BatchSize = 50_000 };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.RowsText.ShouldBe("100,000 / 100,000");
        vm.PercentText.ShouldBe("100%");
        vm.BatchesText.ShouldBe("2");
        vm.ActiveStreams.ShouldBe(0);
        vm.Errors.ShouldBe(0);
        vm.ThroughputText.ShouldEndWith(" rows/s");
        vm.ThroughputText.ShouldNotBe("0 rows/s");
        vm.BatchRows.ShouldAllBe(static r => r.IsOk && r.StateText == "Committed" && r.ElapsedText.EndsWith(" ms"));
        vm.EmptyStateText.ShouldBe("No bulk-copy errors across 2 batches (100,000 rows committed).");
    });

    [Fact]
    public Task Run_FailFast_StopsAtTheMalformedBatch() => Ui.Run(static async () =>
    {
        // One stream, four batches: the second is malformed, so only the first is committed.
        var vm = new SqlServerViewModel { BatchSize = 25_000, Concurrency = 1, SourceType = "IDataReader", ErrorMode = ErrorMode.FailFast };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.BatchRows.Select(static r => r.StateText).ShouldBe(["Committed", "Failed", "Queued", "Queued"]);
    });

    [Fact]
    public Task Run_IDataReader_ReportsMalformedBatch() => Ui.Run(static async () =>
    {
        var vm = new SqlServerViewModel { BatchSize = 50_000, SourceType = "IDataReader" };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.RowsLoaded.ShouldBe(50_000);
        vm.Errors.ShouldBe(1);
        vm.ErrorRows.ShouldHaveSingleItem().ShouldBe(new DbErrorRow("Batch #02", "IOException", "Malformed row in IDataReader stream"));
        vm.BatchRows.Select(static r => r.StateText).ShouldBe(["Committed", "Failed"]);
        vm.BatchRows[1].IsFail.ShouldBeTrue();

        vm.ResetCommand.Execute(null);

        vm.RowsLoaded.ShouldBe(0);
        vm.Errors.ShouldBe(0);
        vm.ErrorRows.ShouldBeEmpty();
        vm.BatchRows.ShouldAllBe(static r => r.IsQueued);
    });
}
