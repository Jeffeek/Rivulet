using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.Tests.Services;

public sealed class DemoExecutorDiagnosticsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("RivuletLabTests-diag-").FullName;

    private DiagnosticsRunOptions Options => DiagnosticsRunOptions.Default with
    {
        Items = 20,
        Console = false,
        FilePath = Path.Combine(_root, "metrics.log"),
        JsonPath = Path.Combine(_root, "nested", "metrics.json")
    };

    public void Dispose() => Directory.Delete(_root, true);

    private static async Task<DemoRunMonitor> Run(DiagnosticsRunOptions options)
    {
        var monitor = new DemoRunMonitor();
        await DemoExecutor.RunDiagnosticsAsync(TestContext.Current.CancellationToken, options, monitor);
        return monitor;
    }

    [
        Theory,
        InlineData(0, 0),
        InlineData(10, 4),
        InlineData(25, 10)
    ]
    public async Task Run_FailureRate_InjectsFaultsWhichAreRetriedOnce(double failureRate, int failures)
    {
        var monitor = await Run(Options with { Items = 40, FailureRate = failureRate });

        monitor.Completed.ShouldBe(40 - failures);
        monitor.ErrorCount.ShouldBe(failures);
        monitor.Retries.ShouldBe(failures);
        monitor.Errors.ShouldAllBe(static e => e.Message == "injected fault" && e.IsTransient);
    }

    [
        Theory,
        InlineData(0, 0, 1, 1),
        InlineData(200, 1000, 200, 64)
    ]
    public async Task Run_ItemsAndConcurrency_AreClamped(
        int items,
        int concurrency,
        int processed,
        int ceiling
    )
    {
        var monitor = await Run(Options with { Items = items, Concurrency = concurrency, FailureRate = 0 });

        monitor.Completed.ShouldBe(processed);
        monitor.MaxActive.ShouldBeInRange(1, ceiling);
    }

    [Fact]
    public async Task Run_FileSinksEnabled_ReplaceStaleLogFiles()
    {
        var options = Options;
        Directory.CreateDirectory(Path.GetDirectoryName(options.JsonPath)!);
        await File.WriteAllTextAsync(options.FilePath, "stale", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(options.JsonPath, "stale", TestContext.Current.CancellationToken);

        await Run(options with { RotateMb = 0, Console = true });

        (await File.ReadAllTextAsync(options.FilePath, TestContext.Current.CancellationToken)).ShouldNotContain("stale");
        (await File.ReadAllTextAsync(options.JsonPath, TestContext.Current.CancellationToken)).ShouldNotContain("stale");
    }

    [Fact]
    public async Task Run_AllSinksDisabled_RemovesOldLogsAndStillProcesses()
    {
        var options = Options with { File = false, Json = false, Prometheus = false, Aggregator = false };
        await File.WriteAllTextAsync(options.FilePath, "stale", TestContext.Current.CancellationToken);

        var monitor = await Run(options with { FailureRate = 0 });

        File.Exists(options.FilePath).ShouldBeFalse();
        File.Exists(options.JsonPath).ShouldBeFalse();
        monitor.Completed.ShouldBe(20);
    }

    [Fact]
    public async Task Run_LockedStaleLog_DoesNotAbortTheRun()
    {
        var options = Options with { File = false, FailureRate = 0 };
        await using var locked = new FileStream(options.FilePath, FileMode.Create, FileAccess.Write, FileShare.None);

        var monitor = await Run(options);

        monitor.Completed.ShouldBe(20);
    }

    [Fact]
    public async Task Run_RelativeAndBlankPaths_ResolveUnderLabTemp()
    {
        var baseDir = Path.Combine(AppContext.BaseDirectory, "lab-temp", "diagnostics");
        var folder = $"test-{Guid.NewGuid():N}";
        try
        {
            await Run(Options with { FilePath = $"  {folder}/relative.log  ", JsonPath = " " });

            File.Exists(Path.Combine(baseDir, folder, "relative.log")).ShouldBeTrue();
            File.Exists(Path.Combine(baseDir, DemoSpec.DefaultMetricsJsonPath)).ShouldBeTrue();
        }
        finally
        {
            if (Directory.Exists(Path.Combine(baseDir, folder))) Directory.Delete(Path.Combine(baseDir, folder), true);
            File.Delete(Path.Combine(baseDir, DemoSpec.DefaultMetricsJsonPath));
        }
    }

    [Fact]
    public async Task Run_CanceledToken_ProcessesNothing()
    {
        var monitor = new DemoRunMonitor();

        var exception = await Record.ExceptionAsync(() => DemoExecutor.RunDiagnosticsAsync(new CancellationToken(true), Options, monitor));

        exception?.ShouldBeAssignableTo<OperationCanceledException>();
        monitor.Started.ShouldBe(0);
    }
}
