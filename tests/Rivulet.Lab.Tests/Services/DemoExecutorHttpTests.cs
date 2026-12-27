using System.Globalization;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;
using Rivulet.Lab.Tests.Infrastructure;

namespace Rivulet.Lab.Tests.Services;

public sealed class DemoExecutorHttpTests
{
    private static readonly HttpRunOptions Fast = HttpRunOptions.Default with { RateLimit = 1000, Endpoints = "/items/1..2" };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<DemoRunMonitor> Run(HttpRunOptions options)
    {
        var monitor = new DemoRunMonitor();
        await DemoExecutor.RunHttpAsync(Token, options, monitor);
        return monitor;
    }

    private static int[] Statuses(DemoRunMonitor monitor, string path) =>
        monitor.HttpAttempts.Where(a => a.Path == path).Select(static a => a.StatusCode).ToArray();

    private static IEnumerable<string> HttpTempDirs()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "lab-temp");
        return Directory.Exists(root) ? Directory.GetDirectories(root, "http-*") : [];
    }

    [Fact]
    public async Task RunHttp_Endpoints_AreRequestedOnceEach()
    {
        var monitor = await Run(Fast with { Endpoints = "GET /items/1..2, http://example.invalid/items/6" });

        Statuses(monitor, "/items/1").ShouldBe([200]);
        Statuses(monitor, "/items/2").ShouldBe([200]);
        Statuses(monitor, "/items/6").ShouldBe([200]);
        monitor.Completed.ShouldBe(3);
        monitor.ErrorCount.ShouldBe(0);
    }

    [Fact]
    public async Task RunHttp_SlowEndpoint_IsRetriedThenFailsAsTransient()
    {
        var monitor = new DemoRunMonitor();

        var error = await Record.ExceptionAsync(() => DemoExecutor.RunHttpAsync(Token, Fast with { Endpoints = "/items/5", Retries = 1 }, monitor));

        error.ShouldBeOfType<AggregateException>();
        Statuses(monitor, "/items/5").ShouldBe([0, 0]);
        monitor.Retries.ShouldBe(1);
        monitor.Errors.ShouldHaveSingleItem().IsTransient.ShouldBeTrue();
    }

    [Fact]
    public async Task RunHttp_CanceledWhileWaiting_Stops()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var monitor = new DemoRunMonitor();
        var run = DemoExecutor.RunHttpAsync(cts.Token, Fast with { Endpoints = "/items/5" }, monitor);

        await Ui.WaitUntil(() => monitor.Started > 0);
        await cts.CancelAsync();

        (await Record.ExceptionAsync(() => run)).ShouldNotBeNull();
        monitor.Completed.ShouldBe(0);
    }

    [Fact]
    public async Task RunHttp_ValuesBelowLimits_AreClamped()
    {
        var monitor = await Run(Fast with { Endpoints = "/items/1", Concurrency = 0, Retries = -1, RateLimit = 0 });

        Statuses(monitor, "/items/1").ShouldBe([200]);
    }

    [
        Theory,
        InlineData(true),
        InlineData(false)
    ]
    public async Task RunHttp_Downloads_CompleteAndResumeSeededFiles(bool resume)
    {
        var before = HttpTempDirs();

        var monitor = await Run(Fast with { DownloadsMode = true, EnableResume = resume });

        var downloads = monitor.Downloads.OrderBy(static d => d.Path, StringComparer.Ordinal).ToList();
        downloads.Select(static d => d.Path).ShouldBe(Enumerable.Range(1, 6).Select(static i => $"/downloads/file-{i}.bin"));
        downloads.ShouldAllBe(static d => d.Completed && d.Bytes > 0 && d.Bytes == d.TotalBytes);
        downloads.Select(static d => d.Resumed).ShouldBe([resume, resume, false, false, false, false]);
        if (resume) downloads.Take(2).ShouldAllBe(static d => d.ResumeOffset == d.TotalBytes / 4);
        HttpTempDirs().Except(before).ShouldBeEmpty();
    }

    [
        Theory,
        InlineData(@"..\..\{0}"),
        InlineData("../../{0}.")
    ]
    public async Task RunHttp_TraversalDestinationFolder_StaysInsideTempRoot(string template)
    {
        var name = $"escape-{Guid.NewGuid():N}";

        var monitor = await Run(Fast with { DownloadsMode = true, DestinationFolder = string.Format(CultureInfo.InvariantCulture, template, name) });

        monitor.Downloads.Count.ShouldBe(6);
        // Unsanitized, "../.." from lab-temp/http-x lands in the base directory and survives cleanup.
        Directory.Exists(Path.Combine(AppContext.BaseDirectory, name)).ShouldBeFalse();
    }

    [
        Theory,
        InlineData(""),
        InlineData("   "),
        InlineData("/"),
        InlineData("../..")
    ]
    public async Task RunHttp_EmptyDestinationFolder_StillDownloads(string folder)
    {
        var monitor = await Run(Fast with { DownloadsMode = true, DestinationFolder = folder });

        monitor.Downloads.Count(static d => d.Completed).ShouldBe(6);
    }

    [
        Theory,
        InlineData("/items/3", 429),
        InlineData("/items/4", 503)
    ]
    public async Task RunHttp_TransientStatus_IsRetriedUntilSuccess(string path, int status)
    {
        var monitor = await Run(Fast with { Endpoints = path, RetriableStatuses = "429, 503" });

        Statuses(monitor, path).ShouldBe([status, 200]);
        monitor.Retries.ShouldBe(1);
        monitor.ErrorCount.ShouldBe(0);
    }

    [Fact]
    public async Task RunHttp_ZeroRetries_SendsOneRequest()
    {
        var monitor = new DemoRunMonitor();

        await Should.ThrowAsync<AggregateException>(() =>
            DemoExecutor.RunHttpAsync(Token, Fast with { Endpoints = "/items/4", RetriableStatuses = "503", Retries = 0 }, monitor));

        Statuses(monitor, "/items/4").ShouldBe([503]);
        monitor.Retries.ShouldBe(0);
    }

    [Fact]
    public async Task RunHttp_StatusNotListedAsRetriable_FailsAtOnce()
    {
        var monitor = new DemoRunMonitor();

        await Should.ThrowAsync<AggregateException>(() =>
            DemoExecutor.RunHttpAsync(Token, Fast with { Endpoints = "/items/4", RetriableStatuses = "408" }, monitor));

        Statuses(monitor, "/items/4").ShouldBe([503]);
    }
}
