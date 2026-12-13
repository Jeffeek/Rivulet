using System.Collections.Concurrent;
using System.Diagnostics;
using Rivulet.Core.Resilience;
using static Rivulet.StressTests.StressTestSupport;

namespace Rivulet.StressTests;

[Collection(TestCollections.StressSequential)]
public sealed class CircuitBreakerStressTests
{
    private static readonly HashSet<(CircuitBreakerState From, CircuitBreakerState To)> LegalTransitions =
    [
        (CircuitBreakerState.Closed, CircuitBreakerState.Open),
        (CircuitBreakerState.Open, CircuitBreakerState.HalfOpen),
        (CircuitBreakerState.HalfOpen, CircuitBreakerState.Open),
        (CircuitBreakerState.HalfOpen, CircuitBreakerState.Closed)
    ];

    [Fact(Explicit = true, Timeout = 60_000)]
    public async Task ConcurrentFailures_TripToOpen_ThenFailFast()
    {
        var ct = TestContext.Current.CancellationToken;
        const int workers = 64, callsPerWorker = 200, threshold = 10;
        var cb = new CircuitBreaker(new() { FailureThreshold = threshold, OpenTimeout = TimeSpan.FromMinutes(5) });
        int executed = 0, rejected = 0;

        await Task.WhenAll(Enumerable.Range(0, workers).Select(_ => Task.Run(async () =>
            {
                for (var i = 0; i < callsPerWorker; i++)
                {
                    try
                    {
                        await cb.ExecuteAsync(async () =>
                            {
                                Interlocked.Increment(ref executed);
                                await Task.Yield();
                                return Fail();
                            },
                            ct);
                    }
                    catch (InvalidOperationException) { }
                    catch (CircuitBreakerOpenException)
                    {
                        Interlocked.Increment(ref rejected);
                    }
                }
            },
            ct)));

        Log($"Executed {executed}, rejected {rejected} of {workers * callsPerWorker}; state {cb.State}");
        cb.State.ShouldBe(CircuitBreakerState.Open);
        // At most threshold-1 completed failures before the trip, plus one in-flight call per worker.
        executed.ShouldBeLessThanOrEqualTo(threshold - 1 + workers);
        rejected.ShouldBe((workers * callsPerWorker) - executed);
    }

    [Fact(Explicit = true, Timeout = 60_000)]
    public async Task HalfOpen_AdmitsAtMostSuccessThresholdConcurrentTrialCalls()
    {
        var ct = TestContext.Current.CancellationToken;
        const int callers = 64, successThreshold = 3, rounds = 20;

        for (var round = 0; round < rounds; round++)
        {
            var cb = new CircuitBreaker(new() { FailureThreshold = 1, SuccessThreshold = successThreshold, OpenTimeout = TimeSpan.FromMilliseconds(50) });
            await Should.ThrowAsync<InvalidOperationException>(() => cb.ExecuteAsync(static () => ValueTask.FromResult(Fail()), ct).AsTask());
            cb.State.ShouldBe(CircuitBreakerState.Open);
            await Task.Delay(100, ct);

            // Admitted calls hold on the gate, so the admitted count is the number running concurrently.
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int admitted = 0, rejected = 0;
            var calls = Enumerable.Range(0, callers).Select(_ => Task.Run(async () =>
                {
                    await start.Task;
                    try
                    {
                        await cb.ExecuteAsync(async () =>
                            {
                                // ReSharper disable once AccessToModifiedClosure
                                Interlocked.Increment(ref admitted);
                                await gate.Task.WaitAsync(ct);
                                return 0;
                            },
                            ct);
                    }
                    catch (CircuitBreakerOpenException)
                    {
                        // ReSharper disable once AccessToModifiedClosure
                        Interlocked.Increment(ref rejected);
                    }
                },
                ct)).ToArray();

            start.SetResult();
            var wait = Stopwatch.StartNew();
            while (Volatile.Read(ref admitted) + Volatile.Read(ref rejected) < callers && wait.Elapsed < TimeSpan.FromSeconds(10))
                await Task.Delay(5, ct);
            var concurrentTrials = Volatile.Read(ref admitted);

            gate.SetResult();
            await Task.WhenAll(calls);

            if (round == 0 || concurrentTrials != successThreshold)
                Log($"Round {round}: {concurrentTrials} concurrent trial calls admitted, {rejected} rejected; final {cb.State}");
            concurrentTrials.ShouldBe(successThreshold);
            rejected.ShouldBe(callers - successThreshold);
            cb.State.ShouldBe(CircuitBreakerState.Closed);
        }
    }

    [Fact(Explicit = true, Timeout = 60_000)]
    public async Task MixedLoad_OnlyLegalTransitions()
    {
        var ct = TestContext.Current.CancellationToken;
        var transitions = new ConcurrentQueue<(CircuitBreakerState From, CircuitBreakerState To)>();
        var cb = new CircuitBreaker(new()
        {
            FailureThreshold = 5, SuccessThreshold = 2, OpenTimeout = TimeSpan.FromMilliseconds(20),
            OnStateChange = (from, to) =>
            {
                transitions.Enqueue((from, to));
                return ValueTask.CompletedTask;
            }
        });

        var clock = Stopwatch.StartNew();
        await Task.WhenAll(Enumerable.Range(0, 32).Select(w => Task.Run(async () =>
            {
                var rng = new Random(w);
                while (clock.Elapsed < TimeSpan.FromSeconds(5))
                {
                    // Alternating 100 ms phases: 80% failures, then healthy.
                    var failing = clock.ElapsedMilliseconds / 100 % 2 == 0;
                    try
                    {
                        await cb.ExecuteAsync(async () =>
                            {
                                await Task.Yield();
                                return failing && rng.NextDouble() < 0.8 ? Fail() : 0;
                            },
                            ct);
                    }
                    catch (InvalidOperationException) { }
                    catch (CircuitBreakerOpenException) { await Task.Delay(1, ct); }
                }
            },
            ct)));

        var final = cb.State;
        await Task.Delay(500, ct); // fixed drain for fire-and-forget callbacks; poll for stability if this flakes
        var list = transitions.ToArray();
        var co = Count(CircuitBreakerState.Closed, CircuitBreakerState.Open);
        var oh = Count(CircuitBreakerState.Open, CircuitBreakerState.HalfOpen);
        var ho = Count(CircuitBreakerState.HalfOpen, CircuitBreakerState.Open);
        var hc = Count(CircuitBreakerState.HalfOpen, CircuitBreakerState.Closed);
        Log($"{list.Length} transitions: Closed->Open {co}, Open->HalfOpen {oh}, HalfOpen->Open {ho}, HalfOpen->Closed {hc}; final {final}");

        list.Where(static t => !LegalTransitions.Contains(t)).ShouldBeEmpty();
        co.ShouldBeGreaterThan(0);
        oh.ShouldBeGreaterThan(0);
        hc.ShouldBeGreaterThan(0);
        // Every entry into a state is matched by an exit, except for the final state (order-independent check).
        (co + ho - oh).ShouldBe(final == CircuitBreakerState.Open ? 1 : 0);
        (oh - ho - hc).ShouldBe(final == CircuitBreakerState.HalfOpen ? 1 : 0);
        return;

        int Count(CircuitBreakerState f, CircuitBreakerState t) => list.Count(x => x.From == f && x.To == t);
    }

    private static int Fail() => throw new InvalidOperationException("stress failure");
}
