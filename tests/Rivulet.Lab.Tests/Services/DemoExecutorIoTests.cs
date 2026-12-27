using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.Tests.Services;

public sealed class DemoExecutorIoTests
{
    private static readonly IoRunOptions Default = IoRunOptions.Default;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<DemoRunMonitor> Run(IoRunOptions options)
    {
        var monitor = new DemoRunMonitor();
        await DemoExecutor.RunIoAsync(Token, options, monitor);
        return monitor;
    }

    private static void ShouldHaveCleanedUp(DemoRunMonitor monitor) =>
        Directory.Exists(Path.GetDirectoryName(Path.GetDirectoryName(monitor.Files[0].Path))).ShouldBeFalse();

    private static int CountIn(DemoRunMonitor monitor, string directory) =>
        monitor.Files.Count(f => Path.GetFileName(Path.GetDirectoryName(f.Path)) == directory);

    [
        Theory,
        InlineData("Read", true, 0),
        InlineData("Write", true, 24),
        InlineData("Copy", true, 0),
        InlineData("Delete", true, 0),
        InlineData("Transform", true, 0),
        InlineData("Transform", false, 24)
    ]
    // The non-atomic transform reports the read of each source and the write of each destination.
    public async Task RunIo_Operation_ProcessesEveryFile(string operation, bool atomic, int destinations)
    {
        var monitor = await Run(Default with { Operation = operation, AtomicWrite = atomic });

        CountIn(monitor, "processed").ShouldBe(destinations);
        CountIn(monitor, "data").ShouldBe(operation == "Write" ? 0 : 24);
        monitor.Files.ShouldAllBe(static f => f.Completed && !f.Failed);
        monitor.ErrorCount.ShouldBe(0);
        ShouldHaveCleanedUp(monitor);
    }

    [
        Theory,
        InlineData(true),
        InlineData(false)
    ]
    public async Task RunIo_Transform_RetriesTheSharingViolationOnce(bool atomic)
    {
        var monitor = await Run(Default with { AtomicWrite = atomic });

        monitor.Retries.ShouldBe(1);
        monitor.Completed.ShouldBe(24);
    }

    [
        Theory,
        InlineData(true),
        InlineData(false)
    ]
    public async Task RunIo_TransformWithoutRetries_FailsTheFaultedFile(bool atomic)
    {
        var monitor = new DemoRunMonitor();

        var error = await Should.ThrowAsync<AggregateException>(() =>
            DemoExecutor.RunIoAsync(Token, Default with { AtomicWrite = atomic, Retries = -1 }, monitor));

        error.InnerExceptions.ShouldHaveSingleItem().ShouldBeOfType<IOException>();
        monitor.Errors.ShouldHaveSingleItem().IsTransient.ShouldBeTrue();
        monitor.Completed.ShouldBe(23);
        ShouldHaveCleanedUp(monitor);
    }

    [
        Theory,
        InlineData(true),
        InlineData(false)
    ]
    public async Task RunIo_NarrowGlob_ReportsTheFailedFileByItsOwnIndex(bool atomic)
    {
        var monitor = new DemoRunMonitor();
        var pattern = DemoSpec.IoFileName(DemoSpec.IoSharingFaultFile, ".json");

        await Should.ThrowAsync<AggregateException>(() =>
            DemoExecutor.RunIoAsync(Token, Default with { AtomicWrite = atomic, Retries = 0, GlobPattern = pattern }, monitor));

        monitor.Errors.ShouldHaveSingleItem().ItemIndex.ShouldBe(DemoSpec.IoSharingFaultFile - 1);
    }

    [
        Theory,
        InlineData("*.csv", 24, ".csv"),
        InlineData("*", 24, ".json"),
        InlineData("", 24, ".json"),
        InlineData("event-00?.json", 9, ".json")
    ]
    public async Task RunIo_GlobPattern_SelectsMatchingFiles(string pattern, int expected, string extension)
    {
        var monitor = await Run(Default with { GlobPattern = pattern });

        monitor.Files.Count.ShouldBe(expected);
        monitor.Files.ShouldAllBe(f => Path.GetExtension(f.Path) == extension);
    }

    [Fact]
    public async Task RunIo_AtomicTransformWithoutDirectoryCreation_Throws() =>
        await Should.ThrowAsync<DirectoryNotFoundException>(static () => Run(Default with { CreateDirectories = false }));

    [
        Theory,
        InlineData("Write"),
        InlineData("Copy")
    ]
    public async Task RunIo_WithoutDirectoryCreation_FailsEveryFile(string operation)
    {
        var monitor = new DemoRunMonitor();

        var error = await Should.ThrowAsync<AggregateException>(() =>
            DemoExecutor.RunIoAsync(Token, Default with { Operation = operation, CreateDirectories = false, Retries = 0 }, monitor));

        error.InnerExceptions.Count.ShouldBe(24);
        monitor.ErrorCount.ShouldBe(24);
    }

    [Fact]
    public async Task RunIo_ConcurrencyBelowLimit_IsClampedToOne()
    {
        var monitor = await Run(Default with { Concurrency = 0 });

        monitor.MaxActive.ShouldBe(1);
    }

    [Fact]
    public async Task RunIo_CanceledToken_Throws()
    {
        var monitor = new DemoRunMonitor();

        await Should.ThrowAsync<OperationCanceledException>(() => DemoExecutor.RunIoAsync(new CancellationToken(true), Default, monitor));

        monitor.Files.ShouldBeEmpty();
    }
}
