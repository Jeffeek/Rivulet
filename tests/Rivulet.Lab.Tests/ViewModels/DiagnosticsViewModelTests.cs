using Rivulet.Lab.Models;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Tests.ViewModels;

public sealed class DiagnosticsViewModelTests
{
    [Fact]
    public Task Constructor_ShowsEmptyHealthyState() => Ui.Run(static () =>
    {
        var vm = new DiagnosticsViewModel();

        PackageCatalog.Find(vm.PackageKey).ShouldNotBeNull().PackageName.ShouldBe(vm.PackageLabel);
        vm.HasMetrics.ShouldBeFalse();
        vm.ErrorRate.ShouldBe(0);
        vm.HealthText.ShouldBe("Healthy");
        vm.IsHealthy.ShouldBeTrue();
        vm.HealthyThresholdText.ShouldBe("Healthy (<10% error rate)");
        vm.CompletedText.ShouldBe("0");
        vm.CompletedPercentText.ShouldBe("0.0%");
        vm.ActiveSinks.ShouldBe(5);
        vm.ListenerCards.Select(static c => c.Name).ShouldBe(["Console", "File", "Structured JSON", "Prometheus", "MetricsAggregator"]);
        vm.ListenerCards.ShouldAllBe(static c => c.IsOn && !c.IsOff);
        vm.AggregatorRows.ShouldBe(
        [
            new AggregatorRow("items/s", "—", "—", "—", "—"),
            new AggregatorRow("latency ms", "—", "—", "—", "—"),
            new AggregatorRow("active", "—", "—", "—", "—")
        ]);
    });

    [Theory, InlineData(100, 9, "Healthy", "Healthy (<10% error rate)"), InlineData(100, 10, "Degraded", "Degraded (≥10% error rate)"),
     InlineData(100, 50, "Unhealthy", "Unhealthy (≥ 50 failures)")]
    public Task Health_FollowsThresholds(
        int started,
        int failures,
        string health,
        string threshold
    ) => Ui.Run(() =>
    {
        var vm = new DiagnosticsViewModel { MaxFailureCount = 50, Started = started, Failures = failures };

        vm.HealthText.ShouldBe(health);
        vm.IsHealthy.ShouldBe(health == "Healthy");
        vm.IsDegraded.ShouldBe(health == "Degraded");
        vm.IsUnhealthy.ShouldBe(health == "Unhealthy");
        vm.HealthyThresholdText.ShouldBe(threshold);
        vm.ErrorRateText.ShouldBe($"{failures}.0% error rate");
        vm.ErrorRateGaugeText.ShouldBe($"{failures}.0% / 10%");
        vm.ErrorRateGaugeValue.ShouldBe(failures);
        vm.FailureGaugeText.ShouldBe($"{failures} / 50");
        vm.FailureGaugeValue.ShouldBe(failures);
        vm.FailureGaugeMax.ShouldBe(50);
    });

    [Fact]
    public Task GaugeMaximums_NeverDropBelowOne() => Ui.Run(static () =>
    {
        var vm = new DiagnosticsViewModel { MaxErrorRate = 0, MaxFailureCount = 0 };

        vm.ErrorRateGaugeMax.ShouldBe(1);
        vm.FailureGaugeMax.ShouldBe(1);
    });

    [Fact]
    public Task Settings_UpdateCardsAndSnippet() => Ui.Run(static () =>
    {
        var vm = new DiagnosticsViewModel
        {
            FilePath = "a.log",
            RotateMb = 3,
            JsonPath = "b.json",
            AggregationWindowSeconds = 20,
            PollIntervalMs = 500,
            FailureRate = 25,
            MaxErrorRate = 250
        };

        vm.FilesizeText.ShouldBe("a.log · rotate 3 MB");
        vm.JsonFileText.ShouldBe("b.json");
        vm.ListenerCards[1].Caption.ShouldBe("a.log · rotate 3 MB");
        vm.ListenerCards[2].Caption.ShouldBe("b.json · NDJSON");
        vm.ListenerCards[4].Caption.ShouldBe("window 20 s");
        vm.AggregatorTitle.ShouldBe("MetricsAggregator (20 s)");
        vm.SinksText.ShouldBe("5 active sinks · 500 ms poll");
        vm.PollIntervalText.ShouldBe("500 ms poll");
        vm.RateSummary.ShouldBe("25% fault rate");
        vm.CodeSnippet.ShouldContain(".AddFileListener(\"a.log\", maxFileSizeBytes: 3L * 1024 * 1024)");
        vm.CodeSnippet.ShouldContain(".AddStructuredLogListener(\"b.json\")");
        vm.CodeSnippet.ShouldContain(".AddMetricsAggregator(TimeSpan.FromSeconds(20))");
        vm.CodeSnippet.ShouldContain("ErrorRateThreshold = 1, FailureCountThreshold = 1000");
        vm.CodeSnippet.ShouldContain("report interval: 500 ms");
    });

    [Fact]
    public Task DisabledSinks_AreRemovedFromSnippetAndCards() => Ui.Run(static () =>
    {
        var vm = new DiagnosticsViewModel
        {
            IsConsoleOn = false,
            IsFileOn = false,
            IsJsonOn = false,
            IsPrometheusOn = false,
            IsAggregatorOn = false
        };

        vm.ActiveSinks.ShouldBe(0);
        vm.ListenerCards.ShouldAllBe(static c => c.IsOff && c.Caption == "disabled");
        vm.CodeSnippet.ShouldBe("using var builder = new DiagnosticsBuilder()\n    .Build();\n// Progress/Metrics report interval: 1000 ms");
    });

    [Fact]
    public Task Counters_AreExposedInPreviews() => Ui.Run(static () =>
    {
        var vm = new DiagnosticsViewModel { Started = 7, Completed = 5, Retries = 3, Failures = 2, Throttles = 1, Items = 10 };

        vm.CompletedPercentText.ShouldBe("50.0%");
        vm.RetriesThrottlesText.ShouldBe("3 retries · 1 throttles");
        vm.PrometheusPreview.ShouldContain("\nrivulet_items_started 7\n");
        vm.PrometheusPreview.ShouldContain("\nrivulet_items_completed 5\n");
        vm.PrometheusPreview.ShouldContain("\nrivulet_retries_total 3\n");
        vm.PrometheusPreview.ShouldContain("\nrivulet_failures_total 2\n");
        vm.PrometheusPreview.ShouldEndWith("\nrivulet_throttle_events 1");
        vm.JsonPreview.ShouldContain("\"items-started\":7,\"items-completed\":5,\"total-retries\":3,\"total-failures\":2}");
        vm.ConsolePreview.ShouldContain("items-started=7 items-completed=5 total-retries=3 total-failures=2 throttle-events=1 drain-events=0");
    });

    [Fact]
    public Task Run_WithInjectedFaults_ReportsDegradedTotals() => Ui.Run(static async () =>
    {
        var vm = new DiagnosticsViewModel { Items = 20, FailureRate = 50, IsConsoleOn = false };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.Started.ShouldBe(20);
        vm.Completed.ShouldBe(10);
        vm.Failures.ShouldBe(10);
        vm.Retries.ShouldBe(10);
        vm.ActiveWorkers.ShouldBe(0);
        vm.HealthText.ShouldBe("Degraded");
        vm.AggregatorRows[1].Cur.ShouldNotBe("—");
        vm.AggregatorRows[2].Cur.ShouldBe("0");

        vm.ResetCommand.Execute(null);

        vm.Started.ShouldBe(0);
        vm.HasMetrics.ShouldBeFalse();
        vm.AggregatorRows.ShouldAllBe(static r => r.Cur == "—");
    });
}
