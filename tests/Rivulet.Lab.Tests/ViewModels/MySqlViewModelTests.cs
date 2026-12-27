using Rivulet.Lab.Models;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Tests.ViewModels;

public sealed class MySqlViewModelTests
{
    [Fact]
    public Task Constructor_ShowsCsvFileDefaults() => Ui.Run(static () =>
    {
        var vm = new MySqlViewModel();

        PackageCatalog.Find(vm.PackageKey).ShouldNotBeNull().PackageName.ShouldBe(vm.PackageLabel);
        vm.TotalRowsText.ShouldBe("50,000");
        vm.RowsText.ShouldBe("0 / 50,000");
        vm.TargetTable.ShouldBe("db.users");
        vm.TerminatorsText.ShouldBe("Columns: id, name, email\nTerminators: ',' and '\\n'");
        vm.MappingRows[0].ShouldBe(new MappingRow("csv.id", "db.users.id"));
        vm.TotalBatches.ShouldBe(10);
        vm.BatchesText.ShouldBe("0");
        vm.ThroughputText.ShouldBe("0 rows/s");
        vm.ActiveWorkersText.ShouldBe("0 active");
        vm.BatchRows.Select(static r => r.TypeText).ShouldBe(["users-01.csv", "users-02.csv", "users-03.csv", "users-04.csv"]);
        vm.FileRows.Count.ShouldBe(8);
        vm.FileRows[0].File.ShouldBe("users-01.csv");
        vm.FileRows[0].Rows.ShouldBe("6,250");
        vm.FileRows[0].Size.ShouldBe("1.0 MB");
        vm.FileRows[0].IsQueued.ShouldBeTrue();
        vm.HasNoErrors.ShouldBeTrue();
    });

    [Fact]
    public Task SetSource_SwitchesBetweenFilesAndStrings() => Ui.Run(static () =>
    {
        var vm = new MySqlViewModel();
        vm.IsCsvFiles.ShouldBeTrue();
        vm.FilesCaption.ShouldBe("8 CSV files");
        vm.FilesValueText.ShouldBe("8");

        vm.SetSourceCommand.Execute("CSV strings");

        vm.IsCsvStrings.ShouldBeTrue();
        vm.IsCsvFiles.ShouldBeFalse();
        vm.SourceCaption.ShouldBe("CSV strings");
        vm.FilesHeader.ShouldBe("CSV strings");
        vm.FilesCaption.ShouldBe("in-memory CSV strings");
        vm.FilesValueText.ShouldBe("0");
        vm.BatchRows[0].TypeText.ShouldBe("in-memory chunk #01");
        vm.FileRows.Select(static r => r.File).ShouldBe(["strings-batch #01", "strings-batch #02", "strings-batch #03", "strings-batch #04"]);
        vm.FileRows.ShouldAllBe(static r => r.Rows == "5,000" && r.Size == "0.8 MB" && r.IsQueued);
        vm.CodeSnippet.ShouldContain("// source: CSV strings");
    });

    [Fact]
    public Task Options_AreReflectedInTextsAndSnippet() => Ui.Run(static () =>
    {
        var vm = new MySqlViewModel
        {
            Table = "orders (id, sku, qty)",
            FieldTerminator = ";",
            LineTerminator = @"\r\n",
            Concurrency = 2,
            BatchSize = 25_000,
            ActiveWorkers = 3
        };

        vm.TargetTable.ShouldBe("db.orders");
        vm.ColumnsText.ShouldBe("id, sku, qty");
        vm.TerminatorsText.ShouldBe("Columns: id, sku, qty\nTerminators: ';' and '\\r\\n'");
        vm.MappingRows[2].ShouldBe(new MappingRow("csv.qty", "db.orders.qty"));
        vm.CodeSnippet.ShouldContain("\"orders\", [\"id\", \"sku\", \"qty\"]");
        vm.CodeSnippet.ShouldContain("MaxDegreeOfParallelism = 2,");
        vm.CodeSnippet.ShouldContain("batchSize: 25000, fieldSeparator: \";\", lineTerminator: \"\\r\\n\"");
        vm.TotalBatches.ShouldBe(2);
        vm.BatchRows.Count.ShouldBe(2);
        vm.ActiveWorkersText.ShouldBe("3 active");
    });

    [Fact]
    public Task RowsLoadedAndErrors_UpdateDerivedState() => Ui.Run(static () =>
    {
        var vm = new MySqlViewModel { RowsLoaded = 10_000, Errors = 1 };

        vm.RowsText.ShouldBe("10,000 / 50,000");
        vm.PercentText.ShouldBe("20%");
        vm.Percent.ShouldBe(20);
        vm.CommittedRows.ShouldBe("10,000");
        vm.HasErrors.ShouldBeTrue();
        vm.HasNoErrors.ShouldBeFalse();
    });

    [Theory, InlineData("CSV files", 6_250, 8, 8), InlineData("CSV strings", 25_000, 2, 2)]
    public Task Run_LoadsEveryBatch(
        string source,
        int batchSize,
        int batches,
        int files
    ) => Ui.Run(async () =>
    {
        var vm = new MySqlViewModel { Source = source, BatchSize = batchSize };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.RowsText.ShouldBe("50,000 / 50,000");
        vm.Batches.ShouldBe(batches);
        vm.BatchesText.ShouldBe(vm.Batches.ToString());
        vm.ActiveWorkers.ShouldBe(0);
        vm.Errors.ShouldBe(0);
        vm.ErrorRows.ShouldBeEmpty();
        vm.ThroughputText.ShouldNotBe("0 rows/s");
        vm.BatchRows.ShouldAllBe(static r => r.IsOk && r.StateText == "Loaded" && r.ElapsedText.EndsWith(" ms"));
        vm.FileRows.Count.ShouldBe(files);
        vm.FileRows.ShouldAllBe(static r => r.IsOk && r.State == "Loaded");

        vm.ResetCommand.Execute(null);

        vm.RowsLoaded.ShouldBe(0);
        vm.FileRows.ShouldAllBe(static r => r.IsQueued);
    });

    [Fact]
    public Task NewScreen_CsvFiles_AreAllQueued() => Ui.Run(static () =>
    {
        var vm = new MySqlViewModel();

        vm.FileRows.Count.ShouldBe(DemoSpec.MySqlFileCount);
        vm.FileRows.ShouldAllBe(static r => r.State == "Queued");
    });

    [Fact]
    public Task TargetTable_TwoColumns_MapsOnlyThose() => Ui.Run(static () =>
    {
        var vm = new MySqlViewModel { Table = "t (id, sku)" };

        vm.MappingRows.Count.ShouldBe(2);
        vm.MappingRows[1].Source.ShouldBe("csv.sku");
    });
}
