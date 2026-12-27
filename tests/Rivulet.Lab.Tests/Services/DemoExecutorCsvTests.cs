using Rivulet.Core;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.Tests.Services;

public sealed class DemoExecutorCsvTests
{
    // The last of the four input files always ends with one malformed row.
    private static readonly CsvRunOptions Lenient = CsvRunOptions.Default with { ErrorMode = ErrorMode.BestEffort };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<DemoRunMonitor> Run(CsvRunOptions options)
    {
        var monitor = new DemoRunMonitor();
        await DemoExecutor.RunCsvAsync(Token, options, monitor);
        return monitor;
    }

    private static IEnumerable<DemoFileSnapshot> Named(DemoRunMonitor monitor, string prefix) =>
        monitor.Files.Where(f => Path.GetFileName(f.Path).StartsWith(prefix, StringComparison.Ordinal));

    [
        Theory,
        InlineData("UTF-8"),
        InlineData("UTF-8 BOM"),
        InlineData("ASCII"),
        InlineData("Latin1")
    ]
    public async Task RunCsv_Transform_EnrichesRecordsAndFailsMalformedFile(string encoding)
    {
        var monitor = await Run(Lenient with { Concurrency = 1, EncodingName = encoding });

        monitor.CsvPreview.ShouldBe(
        [
            new("#1", "CUSTOMER 1-1", "10.50", "SMB"),
            new("#2", "CUSTOMER 1-2", "21.00", "SMB"),
            new("#3", "CUSTOMER 1-3", "31.50", "SMB")
        ]);
        monitor.Errors.ShouldHaveSingleItem().Message.ShouldContain("N/A");
        Named(monitor, "enriched-").Count(static f => f is { Completed: true, Failed: false }).ShouldBe(3);
        monitor.Files.Count(static f => f.Failed).ShouldBe(1);
        Directory.Exists(Path.GetDirectoryName(monitor.Files[0].Path)).ShouldBeFalse();
    }

    [
        Theory,
        InlineData(false),
        InlineData(true)
    ]
    public async Task RunCsv_Parse_PreviewsRawRecords(bool multiType)
    {
        var monitor = await Run(Lenient with { Mode = "Parse", MultiType = multiType });

        monitor.CsvPreview.Count.ShouldBe(3);
        monitor.CsvPreview.ShouldAllBe(static r => r.Segment == "—" && r.Customer.StartsWith("Customer "));
        monitor.Files.Count.ShouldBe(4);
        monitor.Errors.ShouldContain(static e => e.Message.Contains("N/A"));
    }

    [Fact]
    public async Task RunCsv_Write_CopiesParsedRecordsIntoFourFiles()
    {
        var monitor = await Run(Lenient with { Mode = "Write" });

        monitor.CsvPreview[0].ShouldBe(new("#1", "Customer 1-1", "10.50", "—"));
        var copies = Named(monitor, "copy-").ToList();
        copies.Count.ShouldBe(4);
        copies.ShouldAllBe(static f => f.Completed && !f.Failed);
        // Three readable files of 3000 rows, split evenly.
        copies.ShouldAllBe(static f => f.Records == 2250);
    }

    [Fact]
    public async Task RunCsv_TransformCollectAndContinue_ThrowsForTheMalformedFile()
    {
        var error = await Should.ThrowAsync<AggregateException>(static () =>
            Run(CsvRunOptions.Default with { Mode = "Transform", ErrorMode = ErrorMode.CollectAndContinue }));

        error.InnerExceptions.ShouldHaveSingleItem().Message.ShouldContain("N/A");
    }

    [Fact]
    public async Task RunCsv_FailFast_ThrowsTheParseErrorItself()
    {
        var monitor = new DemoRunMonitor();

        var error = await Record.ExceptionAsync(() =>
            DemoExecutor.RunCsvAsync(Token, CsvRunOptions.Default with { ErrorMode = ErrorMode.FailFast }, monitor));

        error.ShouldNotBeNull().Message.ShouldContain("N/A");

        Directory.Exists(Path.GetDirectoryName(monitor.Files[0].Path)).ShouldBeFalse();
    }

    [Fact]
    public async Task RunCsv_CultureWithPointDecimals_FormatsPreview()
    {
        var monitor = await Run(Lenient with { Concurrency = 1, Culture = "en-US" });

        monitor.CsvPreview[0].Total.ShouldBe("10.50");
    }

    [Fact]
    public async Task RunCsv_ValuesBelowLimits_AreClamped()
    {
        var monitor = await Run(Lenient with { Concurrency = 0, Retries = -1, BufferSize = 0 });

        monitor.CsvPreview.Count.ShouldBe(3);
        monitor.MaxActive.ShouldBe(1);
    }

    [Fact]
    public async Task RunCsv_CanceledToken_Throws()
    {
        var monitor = new DemoRunMonitor();

        await Should.ThrowAsync<OperationCanceledException>(() =>
            DemoExecutor.RunCsvAsync(new CancellationToken(true), CsvRunOptions.Default, monitor));

        monitor.Files.ShouldBeEmpty();
    }

    [
        Theory,
        InlineData("Parse"),
        InlineData("Write")
    ]
    public async Task RunCsv_CollectAndContinue_KeepsReadableRecords(string mode)
    {
        var monitor = await Run(CsvRunOptions.Default with { Mode = mode, MultiType = false, ErrorMode = ErrorMode.CollectAndContinue });

        monitor.CsvPreview.Count.ShouldBe(3);
        monitor.Errors.ShouldHaveSingleItem().Message.ShouldContain("N/A");
    }

    [
        Theory,
        InlineData("de-DE"),
        InlineData("fr-FR")
    ]
    public async Task RunCsv_CultureWithCommaDecimals_KeepsTheAmounts(string culture)
    {
        var monitor = await Run(Lenient with { Mode = "Transform", Concurrency = 1, Culture = culture });

        monitor.Errors.ShouldHaveSingleItem().Message.ShouldContain("N/A");
        var first = monitor.CsvPreview.Single(static r => r.OrderId == "#1");
        first.Total.ShouldBe("10,50");
        first.Segment.ShouldBe("SMB");
    }

    [
        Theory,
        InlineData("Transform", false),
        InlineData("Write", false),
        InlineData("Parse", true)
    ]
    public async Task RunCsv_WithoutHeader_ReadsColumnsByPosition(string mode, bool multiType)
    {
        var monitor = await Run(Lenient with { Mode = mode, Header = false, MultiType = multiType });

        monitor.CsvPreview.Count.ShouldBe(3);
        monitor.Errors.ShouldAllBe(static e => e.Message.Contains("N/A"));
    }

    [Fact]
    public async Task RunCsv_MultiType_OnlyTheMalformedRowFails()
    {
        var monitor = await Run(Lenient with { Mode = "Parse", MultiType = true });

        monitor.Errors.ShouldAllBe(static e => e.Message.Contains("N/A"));
    }
}
