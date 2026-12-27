using Rivulet.Lab.Models;

namespace Rivulet.Lab.Tests.Models;

public sealed class DemoRunMonitorConcurrencyTests
{
    private const int Items = 2000;

    [Fact]
    public async Task ConcurrentItemAndStageHooks_LoseNoUpdatesWhileBeingRead()
    {
        var monitor = new DemoRunMonitor();

        var writers = RunConcurrently(i =>
        {
            monitor.ItemStarted(i);
            monitor.StageItemStarted("S", i);
            if (i % 4 == 0) monitor.ItemRetried(i, 1, new IOException("retry"));
            if (i % 5 == 0)
            {
                monitor.ItemFailed(i, new IOException("fail"), true);
                monitor.StageItemFailed("S", i, new IOException("fail"));
            }
            else
            {
                monitor.ItemCompleted(i);
                monitor.StageItemCompleted("S", i);
            }

            monitor.AddRowsMaterialized(2);
        });

        do
        {
            monitor.Events.Count.ShouldBeLessThanOrEqualTo(250);
            monitor.ActiveItems.Count.ShouldBeLessThanOrEqualTo(Items);
            monitor.Stages.Count.ShouldBeLessThanOrEqualTo(1);
            monitor.P95LatencyMs.ShouldBeGreaterThanOrEqualTo(0);
        } while (!writers.IsCompleted);

        await writers;

        monitor.Started.ShouldBe(Items);
        monitor.Completed.ShouldBe(1600);
        monitor.ErrorCount.ShouldBe(800); // item and stage failures share the run-wide total
        monitor.Retries.ShouldBe(500);
        monitor.Active.ShouldBe(0);
        monitor.MaxActive.ShouldBeInRange(1, Items);
        monitor.Completions.Count.ShouldBe(Items);
        monitor.Errors.Count.ShouldBe(400);
        monitor.RowsMaterialized.ShouldBe(Items * 2);
        var stage = monitor.Stages.ShouldHaveSingleItem();
        (stage.Started, stage.Completed, stage.Failed, stage.Active).ShouldBe((Items, 1600, 400, 0));
        monitor.StageErrors.Count.ShouldBe(400);
    }

    [Fact]
    public async Task ConcurrentAttemptHooks_AssignEachAttemptNumberOnce()
    {
        var monitor = new DemoRunMonitor();

        await RunConcurrently(_ =>
        {
            monitor.HttpAttempt("/same", 200, null, 1);
            var attempt = monitor.PollyAttemptStarted(1);
            monitor.PollyAttemptCompleted(1, attempt, 0, "Success", "");
        });

        var expected = Enumerable.Range(1, Items).ToArray();
        monitor.HttpAttempts.Select(static a => a.Attempt).Order().ShouldBe(expected);
        monitor.PollyAttempts.Select(static a => a.Attempt).Order().ShouldBe(expected);
        monitor.PollyActiveAttempts.ShouldBe(0);
    }

    private static Task RunConcurrently(Action<int> body)
    {
        var token = TestContext.Current.CancellationToken;
        return Task.Run(
            () => Parallel.For(0, Items, new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = token }, body),
            token);
    }
}
