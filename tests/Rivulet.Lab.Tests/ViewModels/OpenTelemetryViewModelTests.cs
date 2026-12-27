using Rivulet.Lab.Models;
using Rivulet.Lab.Tests.Infrastructure;
using Rivulet.Lab.ViewModels;

namespace Rivulet.Lab.Tests.ViewModels;

public sealed class OpenTelemetryViewModelTests
{
    [Fact]
    public Task Constructor_ShowsNoTrace() => Ui.Run(static () =>
    {
        var vm = new OpenTelemetryViewModel();

        PackageCatalog.Find(vm.PackageKey).ShouldNotBeNull().PackageName.ShouldBe(vm.PackageLabel);
        vm.ActiveTraceMeta.ShouldBe("Rivulet.FetchUrls  —");
        vm.RecentTraceMeta.ShouldBe("No trace yet — press Run");
        vm.SpanEventsText.ShouldBe("—");
        vm.ErrorSpanPercent.ShouldBe("0.0%");
        vm.ErrorSpanHint.ShouldBe("none");
        vm.HasNoTraces.ShouldBeTrue();
        vm.HasTraces.ShouldBeFalse();
        vm.SelectedSpanTitle.ShouldBe("TAGS · RIVULET.FETCHURLS.ITEM");
        vm.SelectedItemIndex.ShouldBe(0);
        new[] { vm.AxisLabel1, vm.AxisLabel2, vm.AxisLabel3, vm.AxisLabelEnd }.ShouldBe(["500 ms", "1000 ms", "1500 ms", "2000 ms"]);
    });

    [Theory, InlineData(0, "OTLP :4317"), InlineData(1, "Jaeger :14268"), InlineData(2, "Prometheus :9090")]
    public Task ExportTarget_HasShortLabel(int index, string expected) => Ui.Run(() =>
    {
        var vm = new OpenTelemetryViewModel();

        vm.ExportTarget = vm.ExportTargets[index];

        vm.ExportTargetShort.ShouldBe(expected);
        vm.CodeSnippet.ShouldContain($"// Export target: {vm.ExportTargets[index]}");
    });

    [Fact]
    public Task Instrumentation_IsReflectedInBadgeAndSnippet() => Ui.Run(static () =>
    {
        var vm = new OpenTelemetryViewModel { Concurrency = 3 };
        vm.InstrumentationBadge.ShouldBe("Tracing + Retries + CB + AIMD");
        vm.CodeSnippet.ShouldContain("MaxDegreeOfParallelism = 3, MaxRetries = 1,");
        vm.CodeSnippet.ShouldContain("FailureThreshold = 1");
        vm.CodeSnippet.ShouldContain("MaxConcurrency = 3 }");
        vm.CodeSnippet.ShouldContain(".WithOpenTelemetryTracingAndRetries(\"FetchUrls\", trackRetries: true)");
        vm.WorkersCaption.ShouldBe("3 workers");

        vm.Tracing = false;
        vm.RetryEvents = false;
        vm.CircuitEvents = false;
        vm.AdaptiveEvents = false;

        vm.InstrumentationBadge.ShouldBe("None");
        vm.CodeSnippet.ShouldContain("MaxRetries = 0,");
        vm.CodeSnippet.ShouldContain("CircuitBreaker = null,");
        vm.CodeSnippet.ShouldContain("AdaptiveConcurrency = null,");
        vm.CodeSnippet.ShouldContain("// tracing disabled");
        vm.RecentTraceMeta.ShouldBe("Tracing disabled");
        vm.MoreSpansText.ShouldBe("Tracing is disabled — no spans recorded.");
    });

    [Fact]
    public Task Counters_AreFormattedAsMetrics() => Ui.Run(static () =>
    {
        var vm = new OpenTelemetryViewModel { Retries = 2 };
        vm.SpanEventsText.ShouldBe("2 retries · 0 state events");

        vm.ItemsTraced = 8;
        vm.ErrorSpans = 2;
        vm.SpanEvents = 3;
        vm.TraceDuration = 1.25;
        vm.Operation = "Load";

        vm.SpanEventsText.ShouldBe("2 retries · 3 state events");
        vm.ActiveTraceMeta.ShouldBe("Rivulet.Load  1.3 s · 9 spans");
        vm.TraceName.ShouldBe("Rivulet.Load");
        vm.ItemsTracedText.ShouldBe("8");
        vm.ErrorSpansText.ShouldBe("2");
        vm.ErrorSpanPercent.ShouldBe("25.0%");
        vm.ErrorSpanHint.ShouldBe("non-transient");
        vm.EventCountText.ShouldBe("3");
        vm.MetricsStartedText.ShouldBe("8");
        vm.MetricsCompletedText.ShouldBe("6");
        vm.MetricsRetriesText.ShouldBe("2");
        vm.MetricsFailuresText.ShouldBe("2");
        vm.MetricsErrorRateText.ShouldBe("0.250");
    });

    [Fact]
    public Task Run_RecordsSpansAndSelectsFailedItem() => Ui.Run(static async () =>
    {
        // Circuit breaker and AIMD off: only items 0 and 10 retry, and only item 0 fails for good.
        var vm = new OpenTelemetryViewModel { Items = 12, CircuitEvents = false, AdaptiveEvents = false };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.ItemsTraced.ShouldBe(12);
        vm.ErrorSpans.ShouldBe(1);
        vm.Retries.ShouldBe(2);
        vm.TraceDuration.ShouldBeGreaterThan(0);
        vm.SpanRows.Count.ShouldBe(9);
        var root = vm.SpanRows[0];
        root.IsRootRow.ShouldBeTrue();
        root.IsChild.ShouldBeFalse();
        root.Top.ShouldBe(8);
        vm.SpanRows.Skip(1).ShouldAllBe(static r => r.IsChild && Math.Abs(r.Top - 7) < 0.001 && r.Left >= 0 && r.Width >= 3);
        vm.SpanRows.ShouldAllBe(static r => Math.Abs(r.StatusLeft - (r.Left + r.Width + 6)) < 0.001 && Math.Abs(r.MarkerTextLeft - (r.MarkerLeft + 12)) < 0.001);
        vm.MoreSpansText.ShouldBe("  +4 more child spans");
        vm.SelectedItemIndex.ShouldBe(0);
        vm.SpanTags.ShouldContain(static t => t.Key == "rivulet.error.transient" && t.IsError);
        vm.SpanTags.ShouldContain(new OtelTagRow("export.target", vm.ExportTarget, false));
        // Retry events are not state events: only the exception of the item that fails for good counts.
        vm.SpanEvents.ShouldBe(1);
        vm.SpanEventsList.ShouldNotBeEmpty();
        vm.SpanEventsList.ShouldAllBe(static e => e.StartsWith("[+"));
        var trace = vm.RecentTraces.ShouldHaveSingleItem();
        trace.IsSelected.ShouldBeTrue();
        trace.Meta.ShouldBe(vm.RecentTraceMeta);
        trace.Name.ShouldContain("FetchUrls");
        vm.HasTraces.ShouldBeTrue();

        vm.Tracing = false;

        vm.SpanRows.ShouldBeEmpty();
        vm.SpanTags.ShouldBeEmpty();
        vm.HasNoTraces.ShouldBeTrue();

        vm.Tracing = true;
        vm.ResetCommand.Execute(null);

        vm.ItemsTraced.ShouldBe(0);
        vm.SpanRows.ShouldBeEmpty();
        vm.RecentTraces.ShouldBeEmpty();
        vm.AxisLabelEnd.ShouldBe("2000 ms");
    });

    [Fact]
    public Task Run_WithTracingOff_CountsRetriesOnly() => Ui.Run(static async () =>
    {
        var vm = new OpenTelemetryViewModel { Items = 12, Tracing = false, CircuitEvents = false, AdaptiveEvents = false };

        await DemoViewModelBaseTests.RunToCompletion(vm);

        vm.Retries.ShouldBe(2);
        vm.ItemsTraced.ShouldBe(0);
        vm.TraceDuration.ShouldBe(0);
        vm.SpanRows.ShouldBeEmpty();
        vm.RecentTraces.ShouldBeEmpty();
        vm.SpanEventsText.ShouldBe("2 retries · 0 state events");
    });
}
