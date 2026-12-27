using System.Globalization;
using Rivulet.Lab.Models;

namespace Rivulet.Lab.Tests.Models;

public sealed class PipelineModelsTests
{
    [Theory, InlineData(false, "8 workers", "×8"), InlineData(true, "size 8", "size 8")]
    public void StageItem_ConcurrencyLabels_DependOnBatching(bool isBatch, string extra, string concurrency)
    {
        var stage = new StageItem("Fetch", "SelectParallel", 8, isBatch: isBatch);

        stage.Extra.ShouldBe(extra);
        stage.ConcurrencyText.ShouldBe(concurrency);
        stage.TypeLabel.ShouldBe("SelectParallel");
    }

    [Fact]
    public void StageItem_MetricTexts_AreCultureInvariant()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var stage = new StageItem("S", "Batch", 4)
            {
                Throughput = 12.54,
                Utilization = 66.6,
                AvgLatencyMs = 3.25,
                P95Ms = 9.7,
                InCount = 7,
                OutCount = 5,
                BufferedAfter = 2,
                BufferCapacityAfter = 64
            };

            stage.ThroughputText.ShouldBe("12.5/s");
            stage.UtilizationText.ShouldBe("67% util");
            stage.AvgLatencyText.ShouldBe("Avg latency: 3.3 ms ·");
            stage.P95Text.ShouldBe("p95: 10 ms");
            stage.InOutText.ShouldBe("In 7 · Out 5");
            stage.BufferAfterText.ShouldBe("2/64");
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void StageItem_PropertyChanges_NotifyDerivedProperties()
    {
        var stage = new StageItem("S", "Batch", 5, isBatch: true);
        var changed = new List<string?>();
        stage.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        stage.IsLast = true;
        stage.InCount = 3;
        stage.OutCount = 1;
        stage.Throughput = 1;
        stage.Utilization = 1;
        stage.AvgLatencyMs = 1;
        stage.P95Ms = 1;
        stage.BufferedAfter = 1;
        stage.BufferCapacityAfter = 2;
        stage.IsActive = true;

        string[] derived =
        [
            nameof(StageItem.IsNotLast), nameof(StageItem.InOutText), nameof(StageItem.BatchFormingText),
            nameof(StageItem.ThroughputText), nameof(StageItem.UtilizationText), nameof(StageItem.AvgLatencyText),
            nameof(StageItem.P95Text), nameof(StageItem.BufferAfterText), nameof(StageItem.ShowBatchForming)
        ];
        derived.ShouldBeSubsetOf(changed);
        stage.IsNotLast.ShouldBeFalse();
        stage.BatchFormingText.ShouldBe("#1 (3/5)");
    }

    [Theory, InlineData(true, true, true), InlineData(true, false, false), InlineData(false, true, false)]
    public void StageItem_ShowBatchForming_OnlyForActiveBatchStage(bool isBatch, bool isActive, bool expected) =>
        new StageItem("S", "Batch", 5, isBatch: isBatch) { IsActive = isActive }.ShowBatchForming.ShouldBe(expected);

    [Fact]
    public void PipelineTableRows_KeepColumnOrder()
    {
        var error = new PipelineErrorRow("Fetch", "#1", "IOException", "boom", "12:00:00");
        var metric = new PipelineStageMetric("Fetch",
            "SelectParallel",
            "10",
            "9",
            "4.5/s",
            "50%");

        (error.Stage, error.Item, error.Exception, error.Detail, error.Time).ShouldBe(("Fetch", "#1", "IOException", "boom", "12:00:00"));
        (metric.Stage, metric.Type, metric.In, metric.Out, metric.Throughput, metric.Util)
            .ShouldBe(("Fetch", "SelectParallel", "10", "9", "4.5/s", "50%"));
    }

    [Fact]
    public void PipelineBufferRow_FormatsOccupancy()
    {
        var row = new PipelineBufferRow("A → B", 3, 100);

        row.Edge.ShouldBe("A → B");
        row.Text.ShouldBe("3 / 100");
    }

    [Theory, InlineData(0, "#1 (0/5)"), InlineData(7, "#2 (2/5)")]
    public void StageItem_BatchFormingText_NumbersTheFormingBatch(int inCount, string expected) =>
        new StageItem("S", "Batch", 5) { InCount = inCount }.BatchFormingText.ShouldBe(expected);
}
