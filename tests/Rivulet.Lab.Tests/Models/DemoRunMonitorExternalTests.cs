using System.Diagnostics;
using System.Globalization;
using Rivulet.IO.Base;
using Rivulet.Lab.Models;

namespace Rivulet.Lab.Tests.Models;

public sealed class DemoRunMonitorExternalTests
{
    private readonly DemoRunMonitor _monitor = new();

    [Fact]
    public void FileHooks_TrackStateInFirstSeenOrder()
    {
        _monitor.FileStarted("b.csv");
        _monitor.FileStarted("a.csv");
        _monitor.FileCompleted("B.CSV", new FileOperationResult { BytesProcessed = 42, RecordCount = 3 });

        var files = _monitor.Files;
        files.Select(static f => f.Path).ShouldBe(["b.csv", "a.csv"]);
        (files[0].Active, files[0].Completed, files[0].Failed, files[0].Bytes, files[0].Records).ShouldBe((false, true, false, 42L, 3L));
        (files[1].Active, files[1].Completed).ShouldBe((true, false));
        files.ShouldAllBe(static f => f.ElapsedMs >= 0 && f.StartedAt != default);
    }

    [Fact]
    public void FileStarted_AfterFailure_ResetsTheRow()
    {
        _monitor.FileStarted("a");
        _monitor.FileCompleted("a", new FileOperationResult { BytesProcessed = 10, RecordCount = 1 });
        _monitor.FileFailed("a");
        _monitor.Files.ShouldHaveSingleItem().Failed.ShouldBeTrue();

        _monitor.FileStarted("a");

        var file = _monitor.Files.ShouldHaveSingleItem();
        (file.Active, file.Completed, file.Failed, file.Bytes, file.Records).ShouldBe((true, false, false, 0L, null));
    }

    [Fact]
    public void FileCompletionOrFailure_WithoutStart_StillListsTheFile()
    {
        _monitor.FileCompleted("done", new FileOperationResult { BytesProcessed = 1 });
        _monitor.FileFailed("bad");

        _monitor.Files.Select(static f => (f.Path, f.Completed, f.Failed)).ShouldBe([("done", true, false), ("bad", true, true)]);
    }

    [Fact]
    public void HttpAttempt_NumbersAttemptsPerPath()
    {
        _monitor.HttpAttempt("/a", 429, "1", 3.5);
        _monitor.HttpAttempt("/b", 200, null, 1);
        _monitor.HttpAttempt("/A", 200, null, 2);

        _monitor.HttpAttempts.Select(static a => (a.Path, a.Attempt, a.StatusCode, a.RetryAfter, a.ElapsedMs))
            .ShouldBe([("/a", 1, 429, "1", 3.5), ("/b", 1, 200, null, 1d), ("/A", 2, 200, null, 2d)]);
    }

    [Fact]
    public void DownloadHooks_MergeProgressPerUriPath()
    {
        var uri = new Uri("http://localhost:1/downloads/file-1.bin");

        _monitor.DownloadResumed(uri, 100);
        _monitor.DownloadProgress(uri, 500, 1000);
        _monitor.DownloadProgress(uri, 300, null);

        var partial = _monitor.Downloads.ShouldHaveSingleItem();
        partial.ShouldBe(new DemoDownloadSnapshot("/downloads/file-1.bin",
            500,
            1000,
            true,
            100,
            false));

        _monitor.DownloadCompleted(uri, 900);

        _monitor.Downloads.ShouldHaveSingleItem().ShouldBe(partial with { Bytes = 900, Completed = true });
    }

    [Fact]
    public void DownloadCompleted_WithUnknownTotal_UsesFinalSize()
    {
        _monitor.DownloadCompleted(new Uri("http://localhost/x"), 64);

        _monitor.Downloads.ShouldHaveSingleItem().TotalBytes.ShouldBe(64);
    }

    [Fact]
    public void PollyHooks_NumberAttemptsAndTrackActive()
    {
        _monitor.PollyAttemptStarted(1).ShouldBe(1);
        _monitor.PollyAttemptStarted(1).ShouldBe(2);
        _monitor.PollyAttemptStarted(2).ShouldBe(1);
        _monitor.PollyActiveAttempts.ShouldBe(3);

        _monitor.PollyAttemptCompleted(1, 2, -1000, "Success", "ok");
        _monitor.PollyAttemptCompleted(1, 1, double.MaxValue, "Canceled", "hedge lost");

        _monitor.PollyActiveAttempts.ShouldBe(1);
        var attempts = _monitor.PollyAttempts;
        (attempts[0].Item, attempts[0].Attempt, attempts[0].Outcome, attempts[0].Detail).ShouldBe((1, 2, "Success", "ok"));
        // Duration is measured from the start offset to now.
        attempts[0].StartOffsetMs.ShouldBe(-1000);
        attempts[0].DurationMs.ShouldBeInRange(1000, 1000 + _monitor.Elapsed.TotalMilliseconds);
        attempts[1].DurationMs.ShouldBe(0);
    }

    [Fact]
    public void PollyAttemptCompleted_WithoutStart_KeepsActiveAtZero()
    {
        _monitor.PollyAttemptCompleted(1, 1, 0, "Success", "");

        _monitor.PollyActiveAttempts.ShouldBe(0);
    }

    [Fact]
    public void OtelHooks_BuildRootAndItemSpansRelativeToTraceStart()
    {
        var traceStart = new DateTime(2026,
            1,
            1,
            0,
            0,
            0,
            DateTimeKind.Utc);
        using var root = StartActivity("pipeline", traceStart);
        using var item = StartActivity("item", traceStart.AddMilliseconds(10));
        item.SetTag("rivulet.item_index", 7);
        item.AddTag("note", null);
        item.SetTag("ratio", 1.5);
        item.SetTag("rivulet.error.transient", false);
        item.AddEvent(new ActivityEvent("fault", traceStart.AddMilliseconds(12), new ActivityTagsCollection { { "code", 503 } }));
        item.SetStatus(ActivityStatusCode.Error);
        _monitor.OtelActivityStarted(item);
        _monitor.OtelActivityStarted(root);

        Stop(item, traceStart.AddMilliseconds(15));
        Stop(root, traceStart.AddMilliseconds(30));

        // Tag text must not follow the UI culture (de-DE would write "1,5").
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            _monitor.OtelActivityStopped(item);
            _monitor.OtelActivityStopped(root);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }

        var spans = _monitor.OtelSpans;
        var span = spans[0];
        (span.Name, span.IsRoot, span.ItemIndex, span.StartOffsetMs, span.DurationMs).ShouldBe(("item", false, 7, 10d, 5d));
        (span.IsError, span.IsWarn, span.Completed).ShouldBe((true, false, true));
        span.Tags.ShouldContain(new KeyValuePair<string, string>("ratio", "1.5"));
        span.Tags.ShouldContain(new KeyValuePair<string, string>("note", ""));
        var fault = span.Events.ShouldHaveSingleItem();
        (fault.Name, fault.OffsetMs).ShouldBe(("fault", 12d));
        fault.Tags.ShouldHaveSingleItem().ShouldBe(new KeyValuePair<string, string>("code", "503"));
        (spans[1].IsRoot, spans[1].ItemIndex, spans[1].StartOffsetMs, spans[1].DurationMs, spans[1].IsError, spans[1].IsWarn)
            .ShouldBe((true, null, 0d, 30d, false, false));
    }

    [
        Theory,
        InlineData("retry", ActivityStatusCode.Unset, false),
        InlineData("other", ActivityStatusCode.Error, true)
    ]
    public void OtelSpan_WarnsOnRetryOrTransientError(string eventName, ActivityStatusCode status, bool isError)
    {
        using var activity = StartActivity("item", DateTime.UtcNow);
        activity.SetTag("rivulet.item_index", "3");
        activity.AddEvent(new ActivityEvent(eventName));
        activity.SetStatus(status);

        _monitor.OtelActivityStopped(activity);

        var span = _monitor.OtelSpans.ShouldHaveSingleItem();
        span.IsError.ShouldBe(isError);
        span.IsWarn.ShouldBeTrue();
        span.StartOffsetMs.ShouldBe(0);
    }

    private static Activity StartActivity(string name, DateTime startUtc)
    {
        Activity.Current = null;
        return new Activity(name).SetStartTime(startUtc).Start();
    }

    private static void Stop(Activity activity, DateTime endUtc)
    {
        activity.SetEndTime(endUtc);
        activity.Stop();
    }
}
