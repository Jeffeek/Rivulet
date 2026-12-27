using Rivulet.Core;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Tests.ViewModels;

public sealed class CsvViewModelTests
{
    [Fact]
    public Task NewScreen_ShowsQueuedTransform() => Ui.Run(static () =>
    {
        var vm = new CsvViewModel();

        CsvViewModel.InputFiles.ShouldBe(["orders-2025-q1.csv", "orders-2025-q2.csv", "orders-2025-q3.csv", "orders-2025-q4.csv"]);
        CsvViewModel.FilesCountText.ShouldBe("4");
        vm.SourceRows.Select(static r => r.Name).ShouldBe(CsvViewModel.InputFiles);
        vm.SourceRows.ShouldAllBe(static r => r.IsQueued && r.StateText == "Queued" && r.RowsText == "0 / 3,000 rows");
        vm.WorkerRows.Select(static w => w.Name).ShouldBe(["Worker 1", "Worker 2", "Worker 3", "Worker 4"]);
        vm.OutputRows.Select(static r => r.Name).ShouldBe(["enriched-q1.csv", "enriched-q2.csv", "enriched-q3.csv", "enriched-q4.csv"]);
        vm.PreviewRows.ShouldBeEmpty();
        vm.ProcessedText.ShouldBe("0 / 12,000");
        vm.PercentText.ShouldBe("0%");
        vm.StreamLabel.ShouldBe("Stream · Ordered");
        vm.WorkerCaption.ShouldBe("Worker lanes (4 max · 0 active)");
        vm.ActiveWorkersText.ShouldBe("0 active workers");
        vm.MultiTypeLabel.ShouldBe("2 types (Order → Enriched)");
        vm.HasNoErrors.ShouldBeTrue();
        vm.HasNoErrors.ShouldBeTrue();
        CsvViewModel.Cultures.ShouldContain(vm.Culture);
        CsvViewModel.Encodings.ShouldContain(vm.Encoding);
        CsvViewModel.ErrorModes.ShouldBe(Enum.GetValues<ErrorMode>());
    });

    [
        Theory,
        InlineData(3000, 750, "750 / 3,000 rows", 25, "25%"),
        InlineData(0, 5, "5 / 0 rows", 0, "0%")
    ]
    public Task SourceRow_Processed_UpdatesProgressTexts(
        int total,
        int processed,
        string rows,
        double percent,
        string percentText
    ) => Ui.Run(() =>
    {
        var row = new CsvSourceRow("a.csv", total);
        var raised = new List<string?>();
        row.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        row.Processed = processed;

        row.RowsText.ShouldBe(rows);
        row.Percent.ShouldBe(percent);
        row.PercentText.ShouldBe(percentText);
        raised.ShouldContain(nameof(CsvSourceRow.PercentText));
    });

    [Fact]
    public void OutputRow_Written_IsGroupedByThousands()
    {
        var row = new CsvOutputRow("out.csv") { Written = 1234 };

        row.WrittenText.ShouldBe("1,234 written");
    }

    [
        Theory,
        InlineData("Parse",
            true,
            "Order + EnrichedOrder",
            "Parse · OrderedOutput: true",
            "Parsed records (in memory)",
            "In-memory parsed records",
            1),
        InlineData("Parse",
            false,
            "Order (single type)",
            "Parse · OrderedOutput: true",
            "Parsed records (in memory)",
            "In-memory parsed records",
            1),
        InlineData("Write",
            true,
            "Order → copy",
            "Parse → Write · OrderedOutput: true",
            "Output files (copy)",
            "copy-q1.csv",
            4),
        InlineData("Write",
            false,
            "Order (single type)",
            "Parse → Write · OrderedOutput: true",
            "Output files (copy)",
            "copy-q1.csv",
            4),
        InlineData("Transform",
            false,
            "Order",
            "Parse → Transform → Write · OrderedOutput: true",
            "Output files (enriched)",
            "enriched-q1.csv",
            4)]
    public Task SetMode_UpdatesCaptionsAndOutputs(
        string mode,
        bool multiType,
        string mapping,
        string flow,
        string caption,
        string firstOutput,
        int outputs
    ) => Ui.Run(() =>
    {
        var vm = new CsvViewModel { IsMultiType = multiType };
        // Start from another mode so the output rows have to be rebuilt.
        vm.SetModeCommand.Execute(mode == "Transform" ? "Write" : "Transform");

        vm.SetModeCommand.Execute(mode);

        (vm.IsParse, vm.IsTransform, vm.IsWrite).ShouldBe((mode == "Parse", mode == "Transform", mode == "Write"));
        vm.MappingText.ShouldBe(mapping);
        vm.FlowCaption.ShouldBe(flow);
        vm.OutputCaption.ShouldBe(caption);
        vm.OutputRows.Count.ShouldBe(outputs);
        vm.OutputRows[0].Name.ShouldBe(firstOutput);
    });

    [Fact]
    public Task CodeSnippet_ReflectsOptions() => Ui.Run(static () =>
    {
        var vm = new CsvViewModel();
        var snippet = vm.CodeSnippet;
        snippet.ShouldContain("Culture = CultureInfo.InvariantCulture,");
        snippet.ShouldContain("Encoding = new UTF8Encoding(false),");
        snippet.ShouldContain("BufferSize = 81920,");
        snippet.ShouldContain("HasHeader = true");
        snippet.ShouldContain("MaxDegreeOfParallelism = 4, MaxRetries = 3, OrderedOutput = true,");
        snippet.ShouldContain("ErrorMode = ErrorMode.CollectAndContinue");

        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        vm.Culture = "de-DE";
        vm.Encoding = "Latin1";
        vm.BufferSize = 4096;
        vm.Header = false;
        vm.Concurrency = 2;
        vm.Retries = 0;
        vm.StreamOrdered = false;
        vm.ErrorMode = ErrorMode.FailFast;

        raised.ShouldContain(nameof(CsvViewModel.CodeSnippet));
        raised.ShouldContain(nameof(CsvViewModel.StreamLabel));
        vm.StreamLabel.ShouldBe("Stream · Unordered");
        vm.WorkerCaption.ShouldBe("Worker lanes (2 max · 0 active)");
        snippet = vm.CodeSnippet;
        snippet.ShouldContain("Culture = CultureInfo.GetCultureInfo(\"de-DE\"),");
        snippet.ShouldContain("Encoding = Encoding.Latin1,");
        snippet.ShouldContain("BufferSize = 4096,");
        snippet.ShouldContain("HasHeader = false");
        snippet.ShouldContain("MaxDegreeOfParallelism = 2, MaxRetries = 0, OrderedOutput = false,");
        snippet.ShouldContain("ErrorMode = ErrorMode.FailFast");
    });

    [
        Theory,
        InlineData("Parse", true, "reads.ParseCsvParallelGroupedAsync(enrichedReads"),
        InlineData("Parse", false, "reads.ParseCsvParallelAsync<Order>("),
        InlineData("Write", true, "fileWrites.WriteCsvParallelAsync("),
        InlineData("Transform", true, "pairs.TransformCsvParallelAsync(Enrich")
    ]
    public Task CodeSnippet_CallsApiForMode(string mode, bool multiType, string call) => Ui.Run(() =>
    {
        var vm = new CsvViewModel { Mode = mode, IsMultiType = multiType };

        vm.CodeSnippet.ShouldContain(call);
    });

    [
        Theory,
        InlineData(0, 1),
        InlineData(2, 2),
        InlineData(20, 8)
    ]
    public Task Reset_SizesWorkerLanesFromConcurrency(int concurrency, int lanes) => Ui.Run(() =>
    {
        var vm = new CsvViewModel { Concurrency = concurrency, SelectedTab = 1 };

        vm.ResetCommand.Execute(null);

        vm.WorkerRows.Count.ShouldBe(lanes);
        vm.SelectedTab.ShouldBe(0);
    });

    [Fact]
    public Task RunTransform_ReportsMalformedFileAndEnrichesTheRest() => Ui.Run(static async () =>
    {
        var vm = new CsvViewModel();

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.Errors.ShouldBe(1);
        vm.HasNoErrors.ShouldBeFalse();
        var error = vm.ErrorRows.ShouldHaveSingleItem();
        error.File.ShouldBe("orders-2025-q4.csv");
        error.Exception.ShouldNotBeNullOrWhiteSpace();
        error.Detail.ShouldNotBeNullOrWhiteSpace();
        vm.SourceRows.Take(3).ShouldAllBe(static r =>
            r.IsDone && !r.HasError && !r.IsActive && !r.IsQueued && r.StateText == "Done" && r.Processed == 3000);
        vm.SourceRows[3].HasError.ShouldBeTrue();
        vm.SourceRows[3].StateText.ShouldBe("Failed");
        vm.RowsProcessed.ShouldBeGreaterThanOrEqualTo(9000);
        vm.OutputRows.Take(3).ShouldAllBe(static r => r.Written == 3000);
        vm.WorkerRows.ShouldAllBe(static w => w.Progress == 0 && w.File == "—");
        vm.PreviewRows.Count.ShouldBe(3);
        vm.PreviewRows.ShouldAllBe(static r =>
            r.OrderId.StartsWith('#') && r.Customer.StartsWith("CUSTOMER ", StringComparison.Ordinal) &&
            (r.Segment == "SMB" || r.Segment == "Enterprise"));

        vm.ResetCommand.Execute(null);

        vm.Errors.ShouldBe(0);
        vm.RowsProcessed.ShouldBe(0);
        vm.ErrorRows.ShouldBeEmpty();
        vm.PreviewRows.ShouldBeEmpty();
        vm.SourceRows.ShouldAllBe(static r => r.IsQueued && !r.HasError);
    });

    [
        Theory,
        InlineData("Parse", true),
        InlineData("Parse", false),
        InlineData("Write", false)
    ]
    public Task Run_OtherModes_PreviewSourceRecords(string mode, bool multiType) => Ui.Run(async () =>
    {
        var vm = new CsvViewModel { Mode = mode, IsMultiType = multiType };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.Errors.ShouldBeGreaterThan(0);
        vm.ErrorRows.Count.ShouldBe(vm.Errors);
        vm.PreviewRows.Count.ShouldBe(3);
        vm.PreviewRows.ShouldAllBe(static r => r.Customer.StartsWith("Customer ", StringComparison.Ordinal) && r.Segment == "—");
        if (mode == "Parse") vm.OutputRows.ShouldHaveSingleItem().Written.ShouldBe(vm.RowsProcessed);
    });
}
