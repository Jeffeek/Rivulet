using System.Diagnostics.Tracing;
using Rivulet.Core;
using Rivulet.Core.Observability;
using Rivulet.Diagnostics.Internal;

namespace Rivulet.Diagnostics.Tests;

/// <summary>
///     Regression tests for listener construction failures, disposal races and handler failures.
///     An EventListener enables the Rivulet.Core EventSource for as long as it is registered, so
///     <see cref="System.Diagnostics.Tracing.EventSource.IsEnabled()" /> is used to observe that no listener was leaked.
/// </summary>
[Collection(TestCollections.SerialEventSource)]
public sealed class ListenerLifecycleTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static void AssertNoListenerRegistered()
    {
        // Make sure the EventSource exists, otherwise IsEnabled is trivially false
        RivuletEventSource.Log.ShouldNotBeNull();
        RivuletEventSource.Log.IsEnabled().ShouldBeFalse("a listener is still registered");
    }

    [Fact]
    public void FileListener_WhenConstructorThrows_ShouldNotLeakListener()
    {
        AssertNoListenerRegistered();
        var blocker = Path.GetTempFileName();

        try
        {
            // A parent "directory" that is actually a file makes InitializeWriter fail after registration
            Should.Throw<IOException>(() => new RivuletFileListener(Path.Join(blocker, "x.log")));
            Should.Throw<ArgumentNullException>(static () => new RivuletFileListener(null!));
            AssertNoListenerRegistered();
        }
        finally
        {
            File.Delete(blocker);
        }
    }

    [Fact]
    public void FileListener_WhenEventArrivesDuringConstruction_ShouldIgnoreIt()
    {
        AssertNoListenerRegistered();
        var filePath = Path.GetTempFileName();
        var errors = new List<Exception?>();

        // The listener accepts events once it has enabled its first source. A second source with the same name
        // makes it enable another one while its constructor is still running, which raises an event right there.
        using var second = new SecondRivuletSource();
        second.EventCommandExecuted += RaiseCounterEvent;
        RivuletEventSource.Log.EventCommandExecuted += RaiseCounterEvent;

        try
        {
            using (new RivuletFileListener(filePath))
                errors.Count.ShouldBeGreaterThanOrEqualTo(2);

            errors.ShouldAllBe(static e => e == null);
            File.ReadAllText(filePath).ShouldNotContain("probe");
        }
        finally
        {
            RivuletEventSource.Log.EventCommandExecuted -= RaiseCounterEvent;
            File.Delete(filePath);
        }

        return;

        void RaiseCounterEvent(object? sender, EventCommandEventArgs args)
        {
            if (args.Command == EventCommand.Enable)
                // ReSharper disable once AccessToDisposedClosure
                errors.Add(Record.Exception(() => second.Write("EventCounters", new { Payload = new { Name = "probe", Mean = 1.0 } })));
        }
    }

    [Fact]
    public void StructuredLogListener_WhenConstructorThrows_ShouldNotLeakListener()
    {
        AssertNoListenerRegistered();
        var blocker = Path.GetTempFileName();

        try
        {
            Should.Throw<IOException>(() => new RivuletStructuredLogListener(Path.Join(blocker, "x.json")));
            Should.Throw<ArgumentNullException>(static () => new RivuletStructuredLogListener((string)null!));
            Should.Throw<ArgumentNullException>(static () => new RivuletStructuredLogListener((Action<string>)null!));
            AssertNoListenerRegistered();
        }
        finally
        {
            File.Delete(blocker);
        }
    }

    [
        Theory,
        InlineData(0),
        InlineData(-1),
        InlineData(-5000)
    ]
    public void MetricsAggregator_WithNonPositiveWindow_ShouldThrowAndNotLeakListener(int milliseconds)
    {
        AssertNoListenerRegistered();

        Should.Throw<ArgumentOutOfRangeException>(() => new MetricsAggregator(TimeSpan.FromMilliseconds(milliseconds)));
        Should.Throw<ArgumentOutOfRangeException>(static () => new MetricsAggregator(System.Threading.Timeout.InfiniteTimeSpan));
        AssertNoListenerRegistered();
    }

    [Fact]
    public void MetricsAggregator_WithWindowTooLargeForTimer_ShouldNotLeakListener()
    {
        AssertNoListenerRegistered();

        Should.Throw<ArgumentOutOfRangeException>(static () => new MetricsAggregator(TimeSpan.FromDays(100)));
        AssertNoListenerRegistered();
    }

    [Fact]
    public void FileListenerBase_ExecuteUnderLock_ShouldSkipAction_AfterDispose()
    {
        using var listener = new TestFileListener(null);
        listener.Run(static () => { }).ShouldBeTrue();

        // ReSharper disable once DisposeOnUsingVariable
        listener.Dispose();

        listener.Run(static () => { }).ShouldBeFalse();
    }

    [Fact]
    public void FileListenerBase_Dispose_WhenFinalFlushThrows_ShouldStillUnregister()
    {
        AssertNoListenerRegistered();
        var listener = new TestFileListener(CreateFailingWriter());

        Should.Throw<IOException>(listener.Dispose);

        AssertNoListenerRegistered();
    }

    [Fact]
    public async Task FileListenerBase_DisposeAsync_WhenFinalFlushThrows_ShouldStillUnregister()
    {
        AssertNoListenerRegistered();
        var listener = new TestFileListener(CreateFailingWriter());

        await Should.ThrowAsync<IOException>(async () => await listener.DisposeAsync());

        AssertNoListenerRegistered();
    }

    [Fact]
    public async Task MetricsAggregator_WhenHandlerThrows_ShouldKeepRunningAndNotifyOtherHandlers()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(Timeout);
        var goodCalls = 0;
        var twoCalls = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // Ensure the EventSource exists so counters are published to the aggregator
        RivuletEventSource.Log.ShouldNotBeNull();
        await using var aggregator = new MetricsAggregator(TimeSpan.FromSeconds(2));
        aggregator.OnAggregation += static _ => throw new InvalidOperationException("handler failure");
        aggregator.OnAggregation += _ =>
        {
            if (Interlocked.Increment(ref goodCalls) == 2) twoCalls.TrySetResult();
        };

        // Without the fix the exception on the timer thread terminates the test host
        await twoCalls.Task.WaitAsync(cts.Token);
    }

    [
        Theory,
        InlineData(DisposeKind.Sync),
        InlineData(DisposeKind.AsyncBlocking),
        InlineData(DisposeKind.Builder)
    ]
    public async Task MetricsAggregator_DisposedFromOwnHandler_ShouldNotDeadlock(DisposeKind kind)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(Timeout);
        var returned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        RivuletEventSource.Log.ShouldNotBeNull();
        var window = TimeSpan.FromSeconds(2);
        var builder = new DiagnosticsBuilder();

        if (kind == DisposeKind.Builder)
        {
            builder.AddMetricsAggregator(
                window,
                _ =>
                {
                    builder.Dispose();
                    returned.TrySetResult();
                });
        }
        else
        {
            var aggregator = new MetricsAggregator(window);
            aggregator.OnAggregation += _ =>
            {
                if (kind == DisposeKind.Sync)
                    aggregator.Dispose();
                else
                    aggregator.DisposeAsync().AsTask().Wait(CancellationToken.None);

                returned.TrySetResult();
            };
        }

        // Without the fix the handler waits for its own callback to finish and never returns
        await returned.Task.WaitAsync(cts.Token);

        AssertNoListenerRegistered();
    }

    [Fact]
    public async Task MetricsAggregator_ConcurrentDisposeAndDisposeAsync_ShouldNotHang()
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(Timeout);

        for (var i = 0; i < 200; i++)
        {
            var aggregator = new MetricsAggregator(TimeSpan.FromSeconds(30));
            using var barrier = new Barrier(2);
            var first = Task.Run(() =>
                {
                    // ReSharper disable once AccessToDisposedClosure
                    barrier.SignalAndWait(CancellationToken.None);
                    aggregator.Dispose();
                },
                cts.Token);
            var second = Task.Run(async () =>
                {
                    // ReSharper disable once AccessToDisposedClosure
                    barrier.SignalAndWait(CancellationToken.None);
                    await aggregator.DisposeAsync();
                },
                cts.Token);

            await Task.WhenAll(first, second).WaitAsync(cts.Token);
        }

        AssertNoListenerRegistered();
    }

    [Fact]
    public void DiagnosticsBuilder_WhenAddThrows_ShouldDisposeEarlierListeners()
    {
        AssertNoListenerRegistered();

        Should.Throw<ArgumentNullException>(static () =>
        {
            using var _ = new DiagnosticsBuilder()
                .AddStructuredLogListener(static _ => { })
                .AddFileListener(null!);
        });

        AssertNoListenerRegistered();
    }

    [Fact]
    public void DiagnosticsBuilder_AddAfterDispose_ShouldThrowObjectDisposedException()
    {
        var builder = new DiagnosticsBuilder();
        builder.Dispose();

        Should.Throw<ObjectDisposedException>(() => builder.AddConsoleListener());
        Should.Throw<ObjectDisposedException>(() => builder.AddFileListener("unused.log"));
        Should.Throw<ObjectDisposedException>(() => builder.AddStructuredLogListener("unused.json"));
        Should.Throw<ObjectDisposedException>(() => builder.AddStructuredLogListener(static _ => { }));
        Should.Throw<ObjectDisposedException>(() => builder.AddMetricsAggregator(TimeSpan.FromSeconds(1), static _ => { }));
        Should.Throw<ObjectDisposedException>(() => builder.AddPrometheusExporter(out _));
        using var exporter = new PrometheusExporter();
        Should.Throw<ObjectDisposedException>(() => builder.AddHealthCheck(exporter));

        File.Exists("unused.log").ShouldBeFalse();
        File.Exists("unused.json").ShouldBeFalse();
    }

    public enum DisposeKind
    {
        Sync,
        AsyncBlocking,
        Builder
    }

    private static StreamWriter CreateFailingWriter()
    {
        var writer = new StreamWriter(new FailingStream());
        writer.Write("pending");
        return writer;
    }

    private sealed class TestFileListener : FileEventListenerBase
    {
        public TestFileListener(StreamWriter? writer) => Writer = writer;

        public bool Run(Action action)
        {
            var ran = false;
            ExecuteUnderLock(() =>
            {
                ran = true;
                action();
            });
            return ran;
        }

        protected override void OnCounterReceived(string name, string displayName, double value, string displayUnits) { }
    }

    private sealed class FailingStream : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("disk full");
        public override void Write(ReadOnlySpan<byte> buffer) => throw new IOException("disk full");

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            throw new IOException("disk full");

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            throw new IOException("disk full");
    }

    /// <summary>Has the name the listeners look for. The runtime rejects a second source with the same GUID.</summary>
    [EventSource(Name = RivuletSharedConstants.RivuletCore, Guid = "5b0c1f0e-6f0b-4c55-9d5e-3a1c7e2f8b41")]
    private sealed class SecondRivuletSource() : EventSource(EventSourceSettings.EtwSelfDescribingEventFormat | EventSourceSettings.ThrowOnEventWriteErrors);
}
