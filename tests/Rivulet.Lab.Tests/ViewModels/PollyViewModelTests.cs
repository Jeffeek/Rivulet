using Rivulet.Lab.Models;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Tests.ViewModels;

public sealed class PollyViewModelTests
{
    private static bool EveryItemHasResult(PollyViewModel vm) =>
        vm.CompletedText == "16 / 16"
        && vm.AttemptRows.Where(static a => a.Outcome.StartsWith("Result ")).Select(static a => a.Item).Distinct().Count() == 16;

    [Fact]
    public Task Constructor_ShowsEmptyRace() => Ui.Run(static () =>
    {
        var vm = new PollyViewModel();

        PackageCatalog.Find(vm.PackageKey).ShouldNotBeNull().PackageName.ShouldBe(vm.PackageLabel);
        vm.PollyVersionText.ShouldMatch(@"^Polly v8\.");
        vm.ScreenSubtitle.ShouldContain(vm.PollyVersionText);
        vm.CompletedText.ShouldBe("0 / 16");
        vm.ActiveText.ShouldBe("0 active");
        vm.HedgedWinsText.ShouldBe("Hedged wins: 0");
        vm.HedgedWinsDetail.ShouldBe("Attempt 2 faster");
        vm.RetriesHint.ShouldBe("HTTP 429 backoff");
        vm.ErrorsHint.ShouldBe("fault rate");
        vm.HasNoAttempts.ShouldBeTrue();
        vm.HasNoLogs.ShouldBeTrue();
        vm.HasNoOutput.ShouldBeTrue();
        vm.HasAttempts.ShouldBeFalse();
        vm.HasLogs.ShouldBeFalse();
        vm.HasOutput.ShouldBeFalse();
    });

    [Theory]
    [InlineData("Hedging", "Hedging ×4 → Delay 25 ms", "Hedging race", "SelectParallelWithHedgingAsync")]
    [InlineData("Result retry", "ResultRetry(HTTP 503) ×5", "Result retry", "SelectParallelWithResultRetryAsync")]
    [InlineData("Convert to Polly", "ToPollyPipeline → Retry ×5 → Timeout 9 s", "Converted Polly pipeline", ".ToPollyPipeline();")]
    [InlineData("Apply policy", "Retry ×5 → Timeout 9 s", "Policy execution", ".AddTimeout(TimeSpan.FromSeconds(9))")]
    public Task SetIntegrationMode_DescribesPipeline(string mode, string chain, string title, string snippet) => Ui.Run(() =>
    {
        var vm = new PollyViewModel
        {
            MaxAttempts = 4,
            HedgingDelayMs = 25,
            RetryCount = 5,
            TimeoutSeconds = 9,
            ResultRetry = "HTTP 503",
            ConversionMethod = "ToPollyPipeline"
        };

        vm.SetIntegrationModeCommand.Execute(mode);

        vm.PipelineChain.ShouldBe(chain);
        vm.RaceTitle.ShouldBe(title);
        vm.CodeSnippet.ShouldContain(snippet);
        new[] { vm.IsHedging, vm.IsResultRetry, vm.IsConvert, vm.IsApplyPolicy }
            .ShouldBe([mode == "Hedging", mode == "Result retry", mode == "Convert to Polly", mode == "Apply policy"]);
    });

    [Fact]
    public Task MaxAttemptsOfOne_DisablesHedgingHint() => Ui.Run(static () =>
    {
        var vm = new PollyViewModel { MaxAttempts = 1, Concurrency = 3 };

        vm.HedgedWinsDetail.ShouldBe("hedging disabled (max attempts 1)");
        vm.CodeSnippet.ShouldContain("MaxDegreeOfParallelism = 3,");
    });

    [Theory]
    [InlineData("Hedging", 100)]
    [InlineData("Hedging", 0)]
    [InlineData("Result retry", 100)]
    [InlineData("Apply policy", 100)]
    public Task Run_CompletesAllItemsAndRecordsAttempts(string mode, int hedgingDelayMs) => Ui.Run(async () =>
    {
        var vm = new PollyViewModel { IntegrationMode = mode, HedgingDelayMs = hedgingDelayMs };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.CompletedText.ShouldBe("16 / 16");
        vm.ActiveAttempts.ShouldBe(0);
        vm.Errors.ShouldBe(0);
        vm.AttemptRows.Count.ShouldBeGreaterThanOrEqualTo(16);
        vm.HasAttempts.ShouldBeTrue();
        vm.HasLogs.ShouldBeTrue();
        vm.HasOutput.ShouldBeTrue();
        vm.EventLines.ShouldAllBe(static l => l.Contains("polly.attempt item=#"));
        vm.OutputLines.ShouldAllBe(static l => l.Contains(" → OK · "));
        if (mode == "Hedging")
        {
            // A hedge only wins an item when its first attempt never produced a result.
            vm.HedgedWins.ShouldBe(vm.AttemptRows.GroupBy(static a => a.Item)
                .Count(static g => g.Where(static a => a.Outcome.StartsWith("Result ")).All(static a => a.Attempt != "Attempt 1")));
        }

        vm.RaceRows.Select(static r => r.Item).ShouldBe(Enumerable.Range(1, 16).Select(static i => $"#{i} · /items/{i}"));
        vm.RaceRows.ShouldAllBe(r => r.Caption.StartsWith($"{mode} · ") && r.Bar1Left >= 0 && r.Bar1Width >= 60);
        vm.RaceRows.ShouldAllBe(static r => r.Bar1TextLeft == r.Bar1Left + 8 && r.Bar2TextLeft == r.Bar2Left + 8 && r.Bar2Top == 24);
    });

    [Theory]
    [InlineData("Apply policy", "HTTP 429", "HttpRequestException")]
    [InlineData("Apply policy", "TimeoutException", "TimeoutException")]
    public Task Run_TransientFaults_ShowRetryBar(string mode, string resultRetry, string exception) => Ui.Run(async () =>
    {
        var vm = new PollyViewModel { IntegrationMode = mode, ResultRetry = resultRetry };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.Errors.ShouldBe(0);
        vm.Retries.ShouldBeGreaterThan(0);
        vm.AttemptRows.ShouldContain(r => r.Outcome == exception && r.Attempt == "Attempt 1");
        var retried = vm.RaceRows.First(static r => r.HasAttempt2);
        retried.Bar1Retry.ShouldBeTrue();
        retried.Bar1Text.ShouldStartWith($"{exception} · ");
        retried.Bar2Primary.ShouldBeTrue();
        retried.Bar2Text.ShouldStartWith("Result ");
        retried.Attempt2Label.ShouldNotBe(retried.Attempt1Label);
        retried.IsWarn.ShouldBeTrue();
    });

    [Fact]
    public Task Run_WithoutRetryStrategy_MarksFailedItem() => Ui.Run(static async () =>
    {
        var vm = new PollyViewModel { IntegrationMode = "Convert to Polly", ConversionMethod = "ToPollyTimeoutPipeline" };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.Errors.ShouldBe(1);
        vm.CompletedText.ShouldBe("16 / 16");
        vm.OutputLines.ShouldContain(static l => l.Contains(" → Failed · "));
        var failed = vm.RaceRows.Where(static r => r.Bar1Fail).ShouldHaveSingleItem();
        failed.HasAttempt2.ShouldBeFalse();
        failed.Bar2Width.ShouldBe(0);
        failed.Bar2Text.ShouldBeEmpty();
        failed.IsWarn.ShouldBeTrue();

        vm.ResetCommand.Execute(null);

        vm.Errors.ShouldBe(0);
        vm.RaceRows.ShouldBeEmpty();
        vm.HasNoAttempts.ShouldBeTrue();
        vm.HasNoLogs.ShouldBeTrue();
        vm.HasNoOutput.ShouldBeTrue();
    });

    [Theory]
    [InlineData("loser")]
    [InlineData("hedge")]
    [InlineData("primary")]
    [InlineData("retry")]
    [InlineData("fail")]
    [InlineData("policy")]
    public void RaceRow_BarKind_SetsExactlyOneFlag(string kind)
    {
        var row = new PollyRaceRow { Bar1Kind = kind, Bar2Kind = kind };

        var flags = new[] { "loser", "hedge", "primary", "retry", "fail", "policy" }.Select(k => k == kind).ToArray();
        new[] { row.Bar1Loser, row.Bar1Hedge, row.Bar1Primary, row.Bar1Retry, row.Bar1Fail, row.Bar1Policy }.ShouldBe(flags);
        new[] { row.Bar2Loser, row.Bar2Hedge, row.Bar2Primary, row.Bar2Retry, row.Bar2Fail, row.Bar2Policy }.ShouldBe(flags);
        row.IsWarn.ShouldBe(kind is "retry" or "fail");
    }
}
