using Rivulet.Lab.Models;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Tests.ViewModels;

public sealed class IoViewModelTests
{
    [Fact]
    public Task NewScreen_ShowsQueuedAtomicTransform() => Ui.Run(static () =>
    {
        var vm = new IoViewModel();

        IoViewModel.TotalFiles.ShouldBe(24);
        vm.GlobRows.Count.ShouldBe(24);
        vm.GlobRows[0].Name.ShouldBe("event-001.json");
        vm.GlobRows[^1].Name.ShouldBe("event-024.json");
        vm.GlobRows.ShouldAllBe(static r => r.IsQueued && !r.IsActive && !r.IsDone && r.StateText == "Queued");
        vm.WorkerRows.Select(static w => w.Name).ShouldBe(["W1", "W2", "W3", "W4"]);
        vm.ThroughputText.ShouldBe("0.0 MB/s");
        vm.TransformedText.ShouldBe("0 / 24");
        vm.ActiveWorkersText.ShouldBe("0 active");
        vm.ErrorsDetail.ShouldBe("none");
        vm.HasNoErrors.ShouldBeTrue();
        vm.GlobCaption.ShouldBe("Glob: data/*.json");
        vm.WorkersCaption.ShouldBe("Workers (4 max · read → transform → write)");
        vm.DestinationCaption.ShouldBe("Destination: processed/");
        vm.DestinationCommitText.ShouldBe("no file committed yet");
        vm.LatestFileName.ShouldBe("event-001.json");
        vm.BytesWrittenText.ShouldBe("0.0 KB");
        vm.CompletedFilesText.ShouldBe("0");
    });

    [
        Theory,
        InlineData("Read", "read", "files.ReadAllTextParallelAsync("),
        InlineData("Write", "write", "writes.WriteAllTextParallelAsync("),
        InlineData("Copy", "copy", "CopyDirectoryFilesParallelAsync(\"data/\", \"processed/\", \"*.json\""),
        InlineData("Delete", "delete", "DeleteDirectoryFilesParallelAsync(\"data/\", \"*.json\""),
        InlineData("Transform", "transform", "TransformDirectoryFilesParallelAsync(\"data/\", \"processed/\", \"*.json\"")
    ]
    public Task SetOperation_UpdatesFlagsVerbAndSnippet(string operation, string verb, string call) => Ui.Run(() =>
    {
        var vm = new IoViewModel();

        vm.SetOperationCommand.Execute(operation);

        (vm.IsRead, vm.IsWrite, vm.IsTransform, vm.IsCopy, vm.IsDelete)
            .ShouldBe((operation == "Read", operation == "Write", operation == "Transform", operation == "Copy", operation == "Delete"));
        vm.OperationVerb.ShouldBe(verb);
        vm.CodeSnippet.ShouldContain(call);
    });

    [
        Theory,
        InlineData(true,
            "Atomic",
            "tmp → replace",
            "Atomic ON",
            "tmp → replace commit",
            "event-003.json.tmp → event-003.json"),
        InlineData(false,
            "Direct",
            "overwrite in place",
            "Atomic OFF",
            "direct overwrite",
            "event-003.json overwritten in place")]
    public Task AtomicWrite_DrivesWriteModeTexts(
        bool atomic,
        string mode,
        string detail,
        string badge,
        string title,
        string commit
    ) => Ui.Run(() =>
    {
        var vm = new IoViewModel { AtomicWrite = atomic, Transformed = 3 };

        vm.WriteModeText.ShouldBe(mode);
        vm.WriteModeDetail.ShouldBe(detail);
        vm.AtomicBadge.ShouldBe(badge);
        vm.DestinationCommitTitle.ShouldBe(title);
        vm.DestinationCommitText.ShouldBe(commit);
        vm.FlowCaption.ShouldBe($"data/*.json → processed/*.json · {(atomic ? "Atomic tmp → replace" : "Direct overwrite")}");
        vm.CodeSnippet.ShouldContain(atomic ? "// write mode: atomic tmp" : "// write mode: direct overwrite");
    });

    [
        Theory,
        InlineData("*.csv", "event-001.csv"),
        InlineData("*", "event-001.json")
    ]
    public Task GlobPattern_WhenStopped_RenamesRows(string pattern, string first) => Ui.Run(() =>
    {
        var vm = new IoViewModel { GlobPattern = pattern };

        vm.GlobRows.Count.ShouldBe(24);
        vm.GlobRows[0].Name.ShouldBe(first);
        vm.LatestFileName.ShouldBe(first);
        vm.GlobCaption.ShouldBe($"Glob: data/{pattern}");
    });

    [Fact]
    public Task CodeSnippet_ReflectsOptions() => Ui.Run(static () =>
    {
        var vm = new IoViewModel();
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.SourceDir = "in/";
        vm.TargetDir = "out/";
        vm.Concurrency = 9;
        vm.Retries = 0;
        vm.CreateDirectories = false;
        vm.OverwriteExisting = false;

        raised.ShouldContain(nameof(IoViewModel.CodeSnippet));
        raised.ShouldContain(nameof(IoViewModel.DestinationCaption));
        vm.DestinationCaption.ShouldBe("Destination: out/");
        vm.GlobCaption.ShouldBe("Glob: in/*.json");
        vm.WorkersCaption.ShouldStartWith("Workers (9 max");
        vm.CodeSnippet.ShouldContain("MaxDegreeOfParallelism = 9, MaxRetries = 0,");
        vm.CodeSnippet.ShouldContain("CreateDirectoriesIfNotExist = false,");
        vm.CodeSnippet.ShouldContain("OverwriteExisting = false,");
        vm.CodeSnippet.ShouldContain("\"in/\", \"out/\"");
    });

    [
        Theory,
        InlineData("Read", true, "data"),
        InlineData("Write", true, "processed"),
        InlineData("Copy", false, "processed"),
        InlineData("Delete", true, "data"),
        InlineData("Transform", true, "processed"),
        InlineData("Transform", false, "processed")
    ]
    public Task Run_CompletesEveryFileAndLogsIt(string operation, bool atomic, string directory) => Ui.Run(async () =>
    {
        var vm = new IoViewModel { Operation = operation, AtomicWrite = atomic };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.Errors.ShouldBe(0);
        vm.Transformed.ShouldBe(DemoSpec.IoFileCount);
        vm.TransformedText.ShouldBe("24 / 24");
        vm.ActiveWorkers.ShouldBe(0);
        vm.GlobRows.ShouldAllBe(static r => r.IsDone && !r.IsActive && !r.IsQueued && r.StateText == "Done");
        vm.WorkerRows.ShouldAllBe(static w => w.Progress == 0 && w.File == "—");
        vm.OutputRows.Count.ShouldBe(20);
        vm.OutputRows.ShouldAllBe(l => l.StartsWith(directory, StringComparison.Ordinal));
        vm.OutputRows.ShouldAllBe(l => l.Contains(atomic ? "written atomically" : "overwritten directly"));
        vm.FileDetailRows.Count.ShouldBe(2);
        vm.FileDetailRows.ShouldAllBe(r =>
            r.Path.StartsWith(directory, StringComparison.Ordinal) && r.Size.EndsWith(" KB", StringComparison.Ordinal) &&
            r.Elapsed.EndsWith(" ms", StringComparison.Ordinal));
        (vm.BytesWrittenText == "0.0 KB").ShouldBe(operation == "Delete");

        vm.ResetCommand.Execute(null);

        vm.Transformed.ShouldBe(0);
        vm.OutputRows.ShouldBeEmpty();
        vm.FileDetailRows.ShouldBeEmpty();
        vm.BytesWrittenText.ShouldBe("0.0 KB");
    });

    [Fact]
    public Task Run_TransformWithoutRetries_ReportsSharingViolation() => Ui.Run(static async () =>
    {
        var vm = new IoViewModel { Retries = 0, AtomicWrite = false };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.Errors.ShouldBe(1);
        vm.HasNoErrors.ShouldBeFalse();
        vm.ErrorsDetail.ShouldBe("IO");
        var error = vm.ErrorRows.ShouldHaveSingleItem();
        error.File.ShouldBe(Path.Combine("data/", "event-009.json"));
        error.Exception.ShouldBe("IOException");
        error.Detail.ShouldContain("sharing violation");
        vm.GlobRows[8].StateText.ShouldBe("Failed");
        vm.Transformed.ShouldBe(DemoSpec.IoFileCount);
    });
}
