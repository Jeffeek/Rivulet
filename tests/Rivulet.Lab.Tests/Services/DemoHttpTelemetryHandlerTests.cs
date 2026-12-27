using System.Net;
using System.Net.Http.Headers;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.Tests.Services;

public sealed class DemoHttpTelemetryHandlerTests
{
    private static HttpMessageInvoker Invoker(DemoRunMonitor monitor, Func<HttpResponseMessage> respond) =>
        new(new DemoHttpTelemetryHandler(monitor) { InnerHandler = new StubHandler(respond) });

    private static async Task Send(HttpMessageInvoker invoker, string url)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = await invoker.SendAsync(request, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Send_Response_RecordsStatusRetryAfterAndAttemptPerPath()
    {
        var monitor = new DemoRunMonitor();
        using var invoker = Invoker(monitor,
            static () => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
            {
                Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(90)) }
            });

        await Send(invoker, "http://localhost/a?x=1");
        await Send(invoker, "http://localhost/a");
        await Send(invoker, "http://localhost/b");

        monitor.HttpAttempts.Select(static a => (a.Path, a.Attempt, a.StatusCode, a.RetryAfter))
            .ShouldBe([("/a", 1, 429, "90"), ("/a", 2, 429, "90"), ("/b", 1, 429, "90")]);
    }

    [Fact]
    public async Task Send_DateRetryAfter_IsNotRecorded()
    {
        var monitor = new DemoRunMonitor();
        using var invoker = Invoker(monitor,
            static () => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Headers = { RetryAfter = new RetryConditionHeaderValue(DateTimeOffset.UnixEpoch) }
            });

        await Send(invoker, "http://localhost/a");

        monitor.HttpAttempts.ShouldHaveSingleItem().RetryAfter.ShouldBeNull();
    }

    [Fact]
    public async Task Send_TransportError_RecordsStatusZeroAndRethrows()
    {
        var monitor = new DemoRunMonitor();
        using var invoker = Invoker(monitor, static () => throw new HttpRequestException("boom"));

        var error = await Should.ThrowAsync<HttpRequestException>(() => Send(invoker, "http://localhost/a"));

        error.Message.ShouldBe("boom");
        monitor.HttpAttempts.ShouldHaveSingleItem().StatusCode.ShouldBe(0);
    }

    private sealed class StubHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond());
    }
}
