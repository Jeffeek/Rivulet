using Rivulet.Lab.Models;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Tests.ViewModels;

public sealed class HttpViewModelTests
{
    [Fact]
    public Task NewScreen_ShowsQueuedRequestBoard() => Ui.Run(static () =>
    {
        var vm = new HttpViewModel();

        vm.BoardRows.Select(static r => r.Path).ShouldBe(Enumerable.Range(1, 6).Select(static i => $"/items/{i}"));
        vm.RequestRows.ShouldBeSameAs(vm.BoardRows);
        vm.BoardRows.ShouldAllBe(static r => r.IsPending && !r.HasKind && r.StatusText == "Queued" && r.Meta == "—");
        vm.TotalRequests.ShouldBe(6);
        vm.CompletedText.ShouldBe("0 / 6");
        vm.ActiveText.ShouldBe("0 active");
        vm.ThroughputText.ShouldBe("0.0 req/s");
        vm.BoardCaption.ShouldBe("Active: 0 · Rate limit: 50/s");
        vm.RateLimitCaption.ShouldBe("50/s limit");
        vm.CanvasTitle.ShouldBe("Request board");
        vm.PoolCaption.ShouldBe("Pool · 6 connections");
        vm.RetriedHint.ShouldBe("408, 429, 5xx");
        vm.ErrorHint.ShouldBe("none");
        vm.HasNoErrors.ShouldBeTrue();
        vm.HasErrors.ShouldBeFalse();
        vm.ResumeBadgeText.ShouldBe("Resume enabled");
        vm.ResumeEnabled.ShouldBeTrue();
        vm.ResumeDisabled.ShouldBeFalse();
        vm.DownloadFileName.ShouldBe("downloads/file-1.bin");
        vm.DownloadSizeText.ShouldBe("0.00 MB / 0.00 MB");
        vm.DownloadPercentText.ShouldBe("0%");
        vm.ClientCaption.ShouldBe("\"api\"");
    });

    [Theory]
    [InlineData("ok")]
    [InlineData("warn")]
    [InlineData("fail")]
    [InlineData("run")]
    [InlineData("pending")]
    public void RequestRow_KindDrivesFlags(string kind)
    {
        var row = new HttpRequestRow("/a") { Kind = kind };

        (row.IsOk, row.IsWarn, row.IsFail, row.IsRunning, row.IsPending)
            .ShouldBe((kind == "ok", kind == "warn", kind == "fail", kind == "run", kind == "pending"));
        row.HasKind.ShouldBe(kind != "pending");
        row.Method.ShouldBe("GET");
        row.UrlText.ShouldBe("GET /a");
    }

    [Fact]
    public Task SetMode_Downloads_RebuildsBoard() => Ui.Run(static () =>
    {
        var vm = new HttpViewModel();

        vm.SetModeCommand.Execute("Downloads");

        vm.IsDownloads.ShouldBeTrue();
        vm.IsRequests.ShouldBeFalse();
        vm.IsNotDownloads.ShouldBeFalse();
        vm.CanvasTitle.ShouldBe("Download board");
        vm.BoardRows.Select(static r => r.Path).ShouldBe(Enumerable.Range(1, 6).Select(static i => $"/downloads/file-{i}.bin"));
        vm.BoardCaption.ShouldBe("Resume=on  ·  ValidateContentLength=on");

        vm.EnableResume = false;
        vm.ValidateContentLength = false;

        vm.BoardCaption.ShouldBe("Resume=off  ·  ValidateContentLength=off");
        vm.ResumeBadgeText.ShouldBe("Resume disabled");
        vm.ResumeDisabled.ShouldBeTrue();

        vm.SetModeCommand.Execute("Requests");

        vm.IsRequests.ShouldBeTrue();
        vm.BoardRows[0].Path.ShouldBe("/items/1");
    });

    [Fact]
    public Task Endpoints_WhenStopped_RebuildsBoard() => Ui.Run(static () =>
    {
        var vm = new HttpViewModel();

        vm.Endpoints = "/a, /b";

        vm.BoardRows.Select(static r => r.Path).ShouldBe(["/a", "/b"]);
        vm.CompletedText.ShouldBe("0 / 2");
    });

    [Fact]
    public Task Endpoints_WhileRunning_KeepsBoard() => Ui.Run(static () =>
    {
        var vm = new HttpViewModel { Endpoints = "/items/1" };
        vm.PrimaryActionCommand.Execute(null);

        vm.Endpoints = "/a, /b";

        vm.BoardRows.ShouldHaveSingleItem().Path.ShouldBe("/items/1");
        vm.ResetCommand.Execute(null);
    });

    [Fact]
    public Task CodeSnippet_ReflectsOptions() => Ui.Run(static () =>
    {
        var vm = new HttpViewModel();
        var snippet = vm.CodeSnippet;
        snippet.ShouldContain("MaxDegreeOfParallelism = 6, MaxRetries = 3,");
        snippet.ShouldContain("TokensPerSecond = 50");
        snippet.ShouldContain("RetriableStatusCodes = [((HttpStatusCode)408), ((HttpStatusCode)429), HttpStatusCode.ServiceUnavailable],");
        snippet.ShouldContain("// Named client \"api\" · endpoints: /items/1..6");
        snippet.ShouldContain("uris.GetParallelAsync(client, options, ct);");

        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        vm.Concurrency = 2;
        vm.Retries = 1;
        vm.RateLimit = 9;
        vm.ClientName = "";
        vm.RetriableStatuses = " ";
        vm.DestinationFolder = "/out/";
        vm.EnableResume = false;
        vm.Mode = "Downloads";

        raised.ShouldContain(nameof(HttpViewModel.CodeSnippet));
        raised.ShouldContain(nameof(HttpViewModel.ClientCaption));
        raised.ShouldContain(nameof(HttpViewModel.DownloadFileName));
        vm.ClientCaption.ShouldBe("default client");
        vm.RetriedHint.ShouldBe("none");
        vm.PoolCaption.ShouldBe("Pool · 2 connections");
        vm.RateLimitCaption.ShouldBe("9/s limit");
        vm.DownloadFileName.ShouldBe("out/file-1.bin");
        snippet = vm.CodeSnippet;
        snippet.ShouldContain("MaxDegreeOfParallelism = 2, MaxRetries = 1,");
        snippet.ShouldContain("RetriableStatusCodes = [],");
        snippet.ShouldContain("DownloadParallelAsync(client");
        snippet.ShouldContain("EnableResume = false,");
        snippet.ShouldContain("ValidateContentLength = true,");
    });

    [Fact]
    public Task RunRequests_MarksRetriedRequestsAndLogsAttempts() => Ui.Run(static async () =>
    {
        var vm = new HttpViewModel { Endpoints = "/items/1, /items/3, /items/4" };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.RequestsCompleted.ShouldBe(3);
        vm.CompletedText.ShouldBe("3 / 3");
        vm.ActiveRequests.ShouldBe(0);
        vm.Errors.ShouldBe(0);
        vm.Retried.ShouldBe(2);

        var ok = vm.BoardRows[0];
        ok.IsOk.ShouldBeTrue();
        ok.StatusText.ShouldBe("200 OK");
        ok.Meta.ShouldEndWith(" ms");

        vm.BoardRows[1].IsWarn.ShouldBeTrue();
        vm.BoardRows[1].StatusText.ShouldBe("429 Too Many Requests → 200");
        vm.BoardRows[1].Meta.ShouldStartWith("Attempt 2 · Retry-After 1s · ");
        vm.BoardRows[2].StatusText.ShouldBe("503 Service Unavailable → 200");

        vm.RetryLog.Count.ShouldBe(5);
        vm.RetryLog.ShouldContain(static l => l.Contains("GET /items/3 · attempt 1 · 429 · Retry-After 1s"));
        vm.RetryLog.ShouldContain(static l => l.Contains("GET /items/3 · attempt 2 · 200"));
    });

    [Fact]
    public Task RunRequests_NonRetriableFailure_ShowsErrorRow() => Ui.Run(static async () =>
    {
        var vm = new HttpViewModel { Endpoints = "/items/1, /items/3", Retries = 0, RetriableStatuses = "" };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.Errors.ShouldBe(1);
        vm.HasErrors.ShouldBeTrue();
        vm.HasNoErrors.ShouldBeFalse();
        var error = vm.ErrorRows.ShouldHaveSingleItem();
        error.Endpoint.ShouldBe("GET /items/3");
        error.Exception.ShouldEndWith("Exception");
        error.Detail.ShouldNotBeNullOrWhiteSpace();
        error.Time.ShouldNotBeNullOrWhiteSpace();
        vm.ErrorHint.ShouldBe(error.Exception.Replace("Exception", "", StringComparison.Ordinal));
        vm.BoardRows[1].IsFail.ShouldBeTrue();
        vm.BoardRows[1].StatusText.ShouldBe("429 Too Many Requests");
        vm.BoardRows[1].Meta.ShouldStartWith("Attempt 1 · ");
        vm.BoardRows[0].IsOk.ShouldBeTrue();
        vm.RequestsCompleted.ShouldBe(2);

        vm.ResetCommand.Execute(null);

        vm.Errors.ShouldBe(0);
        vm.ErrorRows.ShouldBeEmpty();
        vm.RetryLog.ShouldBeEmpty();
        vm.BoardRows.ShouldAllBe(static r => r.IsPending);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task RunDownloads_CompletesEveryFile(bool resume) => Ui.Run(async () =>
    {
        var vm = new HttpViewModel { Mode = "Downloads", EnableResume = resume };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.Errors.ShouldBe(0);
        vm.RequestsCompleted.ShouldBe(DemoSpec.HttpFileCount);
        vm.DownloadProgress.ShouldBe(100);
        vm.DownloadPercentText.ShouldBe("100%");
        var sizes = vm.DownloadSizeText.Split(" / ");
        sizes[1].ShouldBe(sizes[0]);
        sizes[0].ShouldNotBe("0.00 MB");
        vm.BoardRows.ShouldAllBe(static r => r.IsOk && r.Meta.Contains(" KB · "));
        vm.BoardRows.Count(static r => r.StatusText == "206 Partial").ShouldBe(resume ? 2 : 0);
        vm.BoardRows.Count(static r => r.StatusText == "200 OK").ShouldBe(resume ? 4 : 6);
        vm.RetryLog.Count(static l => l.Contains("Range resume offset")).ShouldBe(resume ? 2 : 0);
    });
}
