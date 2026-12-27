using Rivulet.Lab.Models;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Tests.ViewModels;

public sealed class PostgreSqlViewModelTests
{
    [Fact]
    public Task Constructor_ShowsBinaryCopyDefaults() => Ui.Run(static () =>
    {
        var vm = new PostgreSqlViewModel();

        PackageCatalog.Find(vm.PackageKey).ShouldNotBeNull().PackageName.ShouldBe(vm.PackageLabel);
        vm.TargetTable.ShouldBe("users");
        vm.ColumnsText.ShouldBe("id, name, email");
        vm.MappingRows.ShouldBe(
        [
            new MappingRow("source.id", "users.id"),
            new MappingRow("source.name", "users.name"),
            new MappingRow("source.email", "users.email")
        ]);
        vm.TotalRowsText.ShouldBe("100,000");
        vm.RowsText.ShouldBe("0 / 100,000");
        vm.TotalBatches.ShouldBe(20);
        vm.BatchesText.ShouldBe("0");
        vm.ThroughputText.ShouldBe("0 rows/s");
        vm.BatchCaption.ShouldBe("0 active");
        vm.ImportersCaption.ShouldBe("4 parallel importers");
        vm.ChunkRows.Select(static r => r.Label).ShouldBe(["Chunk #01", "Chunk #02", "Chunk #03", "Chunk #04"]);
        vm.BatchRows.ShouldAllBe(static r => r.IsQueued && r.TypeText == "COPY");
        vm.HasNoErrors.ShouldBeTrue();
    });

    [Theory, InlineData("Binary", "NpgsqlBeginBinaryImport", "Fastest · lowest memory", "COPY users (id, name, email) FROM STDIN (FORMAT BINARY)"),
     InlineData("CSV",
         "NpgsqlBeginTextImport",
         "CSV text with delimiter, quote and header",
         "COPY users (id, name, email) FROM STDIN (FORMAT CSV, HEADER, DELIMITER ',', QUOTE '\"')"),
     InlineData("Text", "COPY FROM STDIN", "Delimited text stream", "COPY users (id, name, email) FROM STDIN (FORMAT TEXT, DELIMITER ',')")]
    public Task SetFormat_UpdatesCopyCommand(
        string format,
        string importer,
        string hint,
        string command
    ) => Ui.Run(() =>
    {
        var vm = new PostgreSqlViewModel();

        vm.SetFormatCommand.Execute(format);

        vm.CopyCommandText.ShouldBe(command);
        vm.ImporterName.ShouldBe(importer);
        vm.FormatSpeedHint.ShouldBe(hint);
        vm.FormatTabHint.ShouldBe(format);
        vm.UsesTextOptions.ShouldBe(format != "Binary");
        new[] { vm.IsBinary, vm.IsCsv, vm.IsText }.ShouldBe([format == "Binary", format == "CSV", format == "Text"]);
        var current = vm.FormatRows.Where(static r => r.IsCurrent).ShouldHaveSingleItem();
        current.Name.ShouldBe(format);
        current.IsNotCurrent.ShouldBeFalse();
        vm.CodeSnippet.ShouldContain($"CopyFormat.{format} ");
    });

    [Fact]
    public Task CsvOptions_AreReflectedInCopyCommand() => Ui.Run(static () =>
    {
        var vm = new PostgreSqlViewModel
        {
            Format = "CSV",
            Header = false,
            Delimiter = ";",
            Quote = "|"
        };

        vm.CopyCommandText.ShouldBe("COPY users (id, name, email) FROM STDIN (FORMAT CSV, DELIMITER ';', QUOTE '|')");
    });

    [Fact]
    public Task Table_IsParsedIntoNameAndColumns() => Ui.Run(static () =>
    {
        var vm = new PostgreSqlViewModel { Table = "sales.orders (id, sku, qty)", Concurrency = 6, BatchSize = 60_000 };

        vm.TargetTable.ShouldBe("sales.orders");
        vm.ColumnsText.ShouldBe("id, sku, qty");
        vm.MappingRows[1].ShouldBe(new MappingRow("source.sku", "sales.orders.sku"));
        vm.CodeSnippet.ShouldContain("\"sales.orders\", [\"id\", \"sku\", \"qty\"], MapToRow,");
        vm.CodeSnippet.ShouldContain("MaxDegreeOfParallelism = 6,");
        vm.CodeSnippet.ShouldContain("batchSize: 60000,");
        vm.ImportersCaption.ShouldBe("6 parallel importers");
        vm.BatchRows.Select(static r => r.RowsText).ShouldBe(["60,000", "40,000"]);
    });

    [Fact]
    public Task RowsLoadedAndErrors_UpdateDerivedState() => Ui.Run(static () =>
    {
        var vm = new PostgreSqlViewModel { RowsLoaded = 50_000, Errors = 2 };

        vm.RowsText.ShouldBe("50,000 / 100,000");
        vm.PercentText.ShouldBe("50%");
        vm.Percent.ShouldBe(50);
        vm.CommittedRows.ShouldBe("50,000");
        vm.HasErrors.ShouldBeTrue();
        vm.HasNoErrors.ShouldBeFalse();
    });

    [Fact]
    public Task Run_CommitsAllChunks() => Ui.Run(static async () =>
    {
        var vm = new PostgreSqlViewModel { BatchSize = 50_000 };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.RowsText.ShouldBe("100,000 / 100,000");
        vm.BatchesText.ShouldBe("2");
        vm.ActiveImporters.ShouldBe(0);
        vm.Errors.ShouldBe(0);
        vm.ErrorRows.ShouldBeEmpty();
        vm.ThroughputText.ShouldNotBe("0 rows/s");
        vm.ChunkRows.Count.ShouldBe(2);
        vm.ChunkRows.ShouldAllBe(static r => r.IsOk && r.StateText == "Committed");
        vm.BatchRows.ShouldAllBe(static r => r.ElapsedText.EndsWith(" ms"));

        vm.ResetCommand.Execute(null);

        vm.RowsLoaded.ShouldBe(0);
        vm.ChunkRows.ShouldAllBe(static r => r.IsQueued);
    });
}
