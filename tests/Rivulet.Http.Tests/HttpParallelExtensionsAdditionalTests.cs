using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Rivulet.Base.Tests;
using Rivulet.Core;

namespace Rivulet.Http.Tests;

/// <summary>
///     Additional tests to improve branch coverage for HTTP parallel extensions.
/// </summary>
public sealed class HttpParallelExtensionsAdditionalTests
{
    private static HttpClient CreateTestClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        => TestHttpClientFactory.CreateTestClient(handler);

    [Fact]
    public async Task GetParallelAsync_WithRetryAfterHeader_ShouldRespectRetryDelay()
    {
        var uris = new[] { new Uri("http://test.local/rate-limited") };
        var attemptCount = 0;

        using var httpClient = CreateTestClient((_, _) =>
        {
            attemptCount++;
            if (attemptCount != 1)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("Success after retry") });

            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new(TimeSpan.FromMilliseconds(50));
            return Task.FromResult(response);
        });

        var options = new HttpOptions
        {
            RespectRetryAfterHeader = true,
            ParallelOptions = new() { MaxRetries = 3, BaseDelay = TimeSpan.FromMilliseconds(10) }
        };

        var results = await uris.GetParallelAsync(httpClient, options, TestContext.Current.CancellationToken);

        attemptCount.ShouldBe(2); // Initial + 1 retry
        results.Count.ShouldBe(1);
        results[0].StatusCode.ShouldBe(HttpStatusCode.OK);

        foreach (var response in results) response.Dispose();
    }

    [Fact]
    public async Task GetParallelAsync_WithRetryAfterHeaderDisabled_ShouldNotWait()
    {
        var uris = new[] { new Uri("http://test.local/rate-limited") };
        var attemptCount = 0;

        using var httpClient = CreateTestClient((_, _) =>
        {
            attemptCount++;
            if (attemptCount != 1) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));

            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new(TimeSpan.FromSeconds(10));
            return Task.FromResult(response);
        });

        var options = new HttpOptions
        {
            RespectRetryAfterHeader = false,
            ParallelOptions = new() { MaxRetries = 3, BaseDelay = TimeSpan.FromMilliseconds(10) }
        };

        var results = await uris.GetParallelAsync(httpClient, options, TestContext.Current.CancellationToken);

        attemptCount.ShouldBe(2);
        results[0].StatusCode.ShouldBe(HttpStatusCode.OK);

        foreach (var response in results) response.Dispose();
    }

    [Fact]
    public async Task GetParallelAsync_WithRetryAfterDate_ShouldHandle()
    {
        var uris = new[] { new Uri("http://test.local/rate-limited") };
        var attemptCount = 0;

        using var httpClient = CreateTestClient((_, _) =>
        {
            attemptCount++;
            if (attemptCount != 1) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));

            var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            response.Headers.RetryAfter = new(DateTimeOffset.UtcNow.AddSeconds(1));
            return Task.FromResult(response);
        });

        var options = new HttpOptions
        {
            RespectRetryAfterHeader = true,
            ParallelOptions = new() { MaxRetries = 3, BaseDelay = TimeSpan.FromMilliseconds(10) }
        };

        var results = await uris.GetParallelAsync(httpClient, options, TestContext.Current.CancellationToken);

        attemptCount.ShouldBe(2);
        results[0].StatusCode.ShouldBe(HttpStatusCode.OK);

        foreach (var response in results) response.Dispose();
    }

    [Fact]
    public async Task GetParallelAsync_WithHttpRequestException_ShouldInvokeErrorCallback()
    {
        var uris = new[] { new Uri("http://test.local/error") };
        Uri? callbackUri = null;
        HttpStatusCode? callbackStatus = null;

        using var httpClient = CreateTestClient(static (_, _) =>
            throw new HttpRequestException("Network error", null, HttpStatusCode.BadGateway));

        var options = new HttpOptions
        {
            OnHttpErrorAsync = (uri, status, _) =>
            {
                callbackUri = uri;
                callbackStatus = status;
                return ValueTask.CompletedTask;
            },
            ParallelOptions = new() { ErrorMode = ErrorMode.BestEffort, MaxRetries = 0 }
        };

        await uris.GetParallelAsync(httpClient, options, TestContext.Current.CancellationToken);

        callbackUri.ShouldNotBeNull();
        callbackStatus.ShouldBe(HttpStatusCode.BadGateway);
    }

    [Fact]
    public async Task GetParallelAsync_WithNonRetriable404_ShouldThrowAfterCallback()
    {
        var uris = new[] { new Uri("http://test.local/notfound") };
        var callbackInvoked = false;

        using var httpClient = CreateTestClient(static (_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)
                { Content = new StringContent("Not found") }));

        var options = new HttpOptions
        {
            OnHttpErrorAsync = (_, _, _) =>
            {
                callbackInvoked = true;
                return ValueTask.CompletedTask;
            },
            ParallelOptions = new() { ErrorMode = ErrorMode.BestEffort, MaxRetries = 0 }
        };

        await uris.GetParallelAsync(httpClient, options, TestContext.Current.CancellationToken);

        callbackInvoked.ShouldBeTrue();
    }

    [Fact]
    public async Task DownloadToStreamAsync_WithoutContentLength_ShouldStillDownload()
    {
        var uri = new Uri("http://test.local/no-length.txt");
        const string expectedContent = "Content without length";

        using var httpClient = CreateTestClient(static (_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(expectedContent) };
            // Explicitly remove Content-Length header
            response.Content.Headers.ContentLength = null;
            return Task.FromResult(response);
        });

        using var destination = new MemoryStream();

        var options = new StreamingDownloadOptions { ValidateContentLength = false };

        var bytesDownloaded = await HttpStreamingExtensions.DownloadToStreamAsync(
            uri,
            destination,
            httpClient,
            options,
            TestContext.Current.CancellationToken);

        bytesDownloaded.ShouldBe(expectedContent.Length);
        destination.Position = 0;
        using var reader = new StreamReader(destination);
        var downloadedContent = await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
        downloadedContent.ShouldBe(expectedContent);
    }

    [Fact]
    public async Task DownloadParallelAsync_WithOverwriteEnabled_ShouldOverwriteExisting()
    {
        var tempDir = Path.Join(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(tempDir);

        try
        {
            var filePath = Path.Join(tempDir, "overwrite.txt");
            await File.WriteAllTextAsync(filePath, "Old content", TestContext.Current.CancellationToken);

            var downloads = new[] { (uri: new Uri("http://test.local/file.txt"), destinationPath: filePath) };

            using var httpClient = CreateTestClient(static (_, _) =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new StringContent("New content") };
                response.Content.Headers.ContentLength = 11;
                return Task.FromResult(response);
            });

            var options = new StreamingDownloadOptions { OverwriteExisting = true, EnableResume = false };

            var results = await downloads.DownloadParallelAsync(httpClient, options, TestContext.Current.CancellationToken);

            results.Count.ShouldBe(1);
            var newContent = await File.ReadAllTextAsync(filePath, TestContext.Current.CancellationToken);
            newContent.ShouldBe("New content");
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task DownloadParallelAsync_WithServerNotSupportingResume_ShouldStartOver()
    {
        var tempDir = Path.Join(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(tempDir);

        try
        {
            var filePath = Path.Join(tempDir, "partial-no-resume.txt");
            const string partialContent = "Partial";
            await File.WriteAllTextAsync(filePath, partialContent, TestContext.Current.CancellationToken);
            const string fullContent = "Partial is wrong - start over";

            var downloads = new[] { (uri: new Uri("http://test.local/file.txt"), destinationPath: filePath) };

            var headCalled = false;

            using var httpClient = CreateTestClient((request, _) =>
            {
                if (request.Method == HttpMethod.Head)
                {
                    headCalled = true;
                    var headResponse = new HttpResponseMessage(HttpStatusCode.OK);
                    // No Accept-Ranges header means no resume support
                    return Task.FromResult(headResponse);
                }

                // Server doesn't support range, so always return full content
                var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(fullContent) };
                response.Content.Headers.ContentLength = fullContent.Length;
                return Task.FromResult(response);
            });

            var options = new StreamingDownloadOptions { EnableResume = true };

            var results = await downloads.DownloadParallelAsync(httpClient, options, TestContext.Current.CancellationToken);

            results.Count.ShouldBe(1);
            headCalled.ShouldBeTrue();
            var downloadedContent = await File.ReadAllTextAsync(filePath, TestContext.Current.CancellationToken);
            downloadedContent.ShouldBe(fullContent);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public async Task GetParallelAsync_WithRetryAfterHeader_ShouldReplaceBackoff()
    {
        var timestamps = await RequestTwiceAsync(new(TimeSpan.FromMilliseconds(50)), TimeSpan.FromSeconds(20));

        (timestamps[1] - timestamps[0]).ShouldBeLessThan(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task GetParallelAsync_WithRetryAfterDate_ShouldWaitUntilThatDate()
    {
        var retryAt = DateTimeOffset.UtcNow.AddSeconds(2);

        var timestamps = await RequestTwiceAsync(new(retryAt), TimeSpan.FromMilliseconds(1));

        // Timers may fire a few milliseconds early.
        timestamps[1].ShouldBeGreaterThan(retryAt.AddMilliseconds(-100));
    }

    [Fact]
    public async Task GetParallelAsync_WithRetryAfterDateInThePast_ShouldRetryImmediately()
    {
        var timestamps = await RequestTwiceAsync(new(DateTimeOffset.UtcNow.AddMinutes(-5)), TimeSpan.FromSeconds(20));

        (timestamps[1] - timestamps[0]).ShouldBeLessThan(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task GetParallelAsync_WithRetryAfterLongerThanRequestTimeout_ShouldStillWaitForIt()
    {
        var timestamps = await RequestTwiceAsync(
            new(TimeSpan.FromSeconds(2)),
            TimeSpan.FromMilliseconds(1),
            TimeSpan.FromMilliseconds(500));

        (timestamps[1] - timestamps[0]).ShouldBeGreaterThan(TimeSpan.FromSeconds(1.9));
    }

    [Fact]
    public async Task GetParallelAsync_WithRetryAfterAndNoRetriesLeft_ShouldFailWithoutWaiting()
    {
        using var httpClient = CreateTestClient(static (_, _) => Task.FromResult(TooManyRequests(new(TimeSpan.FromSeconds(20)))));
        var elapsed = Stopwatch.StartNew();

        await Should.ThrowAsync<HttpRequestException>(() => new[] { new Uri("http://test.local/") }.GetParallelAsync(
            httpClient,
            new() { ParallelOptions = new() { MaxRetries = 0 } }));

        elapsed.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(10));
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task DownloadParallelAsync_ShouldRespectRetryAfterSetting(bool respectHeader)
    {
        var filePath = Path.GetTempFileName();
        try
        {
            var timestamps = new List<DateTimeOffset>();
            using var httpClient = CreateTestClient((_, _) =>
            {
                timestamps.Add(DateTimeOffset.UtcNow);
                return Task.FromResult(timestamps.Count == 1
                    ? TooManyRequests(new(TimeSpan.FromSeconds(2)))
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("content") });
            });

            await new[] { (new Uri("http://test.local/file"), filePath) }.DownloadParallelAsync(
                httpClient,
                new()
                {
                    EnableResume = false,
                    OverwriteExisting = true,
                    HttpOptions = new()
                    {
                        RespectRetryAfterHeader = respectHeader,
                        ParallelOptions = new() { MaxRetries = 1, BaseDelay = TimeSpan.FromMilliseconds(1) }
                    }
                },
                TestContext.Current.CancellationToken);

            timestamps.Count.ShouldBe(2);
            (timestamps[1] - timestamps[0] > TimeSpan.FromSeconds(1.9)).ShouldBe(respectHeader);
        }
        finally
        {
            File.Delete(filePath);
        }
    }

    private static HttpResponseMessage TooManyRequests(RetryConditionHeaderValue retryAfter)
    {
        var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter = retryAfter;
        return response;
    }

    private static async Task<List<DateTimeOffset>> RequestTwiceAsync(
        RetryConditionHeaderValue retryAfter,
        TimeSpan baseDelay,
        TimeSpan? requestTimeout = null
    )
    {
        var timestamps = new List<DateTimeOffset>();
        using var httpClient = CreateTestClient((_, _) =>
        {
            timestamps.Add(DateTimeOffset.UtcNow);
            return Task.FromResult(timestamps.Count == 1 ? TooManyRequests(retryAfter) : new(HttpStatusCode.OK));
        });

        var responses = await new[] { new Uri("http://test.local/") }.GetParallelAsync(
            httpClient,
            new()
            {
                RequestTimeout = requestTimeout ?? TimeSpan.FromSeconds(60),
                ParallelOptions = new() { MaxRetries = 1, BaseDelay = baseDelay }
            },
            TestContext.Current.CancellationToken);

        foreach (var response in responses) response.Dispose();

        timestamps.Count.ShouldBe(2);
        return timestamps;
    }

    [Theory, InlineData(HttpStatusCode.InternalServerError, 3), InlineData(HttpStatusCode.NotFound, 1)]
    public async Task GetParallelAsync_WithFailedResponse_ShouldInvokeErrorCallbackOncePerAttempt(HttpStatusCode status, int attempts)
    {
        var requests = 0;
        var callbacks = new List<HttpStatusCode?>();
        using var httpClient = CreateTestClient((_, _) =>
        {
            requests++;
            return Task.FromResult(new HttpResponseMessage(status));
        });

        await Should.ThrowAsync<HttpRequestException>(() => new[] { new Uri("http://test.local/") }.GetParallelAsync(
            httpClient,
            new()
            {
                OnHttpErrorAsync = (_, code, _) =>
                {
                    callbacks.Add(code);
                    return ValueTask.CompletedTask;
                },
                ParallelOptions = new() { MaxRetries = 2, BaseDelay = TimeSpan.FromMilliseconds(1) }
            }));

        requests.ShouldBe(attempts);
        callbacks.ShouldBe(Enumerable.Repeat<HttpStatusCode?>(status, attempts));
    }

    [Theory, InlineData(HttpStatusCode.InternalServerError), InlineData(HttpStatusCode.NotFound)]
    public async Task GetParallelAsync_WithFailedResponse_ShouldDisposeResponse(HttpStatusCode status)
    {
        using var content = new DisposeTrackingContent();
        // ReSharper disable once AccessToDisposedClosure
        using var httpClient = CreateTestClient((_, _) => Task.FromResult(new HttpResponseMessage(status) { Content = content }));

        await Should.ThrowAsync<HttpRequestException>(() => new[] { new Uri("http://test.local/") }.GetParallelAsync(
            httpClient,
            new() { ParallelOptions = new() { MaxRetries = 0 } }));

        content.IsDisposed.ShouldBeTrue();
    }

    [Theory, InlineData(ErrorMode.FailFast), InlineData(ErrorMode.CollectAndContinue)]
    public async Task GetParallelAsync_WhenBatchFails_ShouldDisposeSuccessfulResponses(ErrorMode errorMode)
    {
        using var content = new DisposeTrackingContent();
        using var httpClient = CreateTestClient((request, _) => Task.FromResult(request.RequestUri!.AbsolutePath == "/ok"
            // ReSharper disable once AccessToDisposedClosure
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = content }
            : new HttpResponseMessage(HttpStatusCode.NotFound)));

        await Should.ThrowAsync<Exception>(() => new[] { new Uri("http://test.local/ok"), new Uri("http://test.local/missing") }
            .GetParallelAsync(httpClient,
                new() { ParallelOptions = new() { MaxDegreeOfParallelism = 1, ErrorMode = errorMode } },
                TestContext.Current.CancellationToken));

        content.IsDisposed.ShouldBeTrue();
    }

    [Fact]
    public async Task GetParallelAsync_WhenSuccessfulResponseIsDropped_ShouldDisposeOnlyThatOne()
    {
        using var dropped = new DisposeTrackingContent();
        using var returned = new DisposeTrackingContent();
        using var httpClient = CreateTestClient((request, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = request.RequestUri!.AbsolutePath == "/dropped"
                // ReSharper disable AccessToDisposedClosure
                ? dropped
                : returned
                // ReSharper restore AccessToDisposedClosure
        }));

        var results = await new[] { new Uri("http://test.local/dropped"), new Uri("http://test.local/returned") }
            .GetParallelAsync(httpClient,
                new()
                {
                    ParallelOptions = new()
                    {
                        MaxDegreeOfParallelism = 1,
                        ErrorMode = ErrorMode.BestEffort,
                        OnCompleteItemAsync = static index => index == 0 ? throw new InvalidOperationException() : ValueTask.CompletedTask
                    }
                },
                TestContext.Current.CancellationToken);

        results.Count.ShouldBe(1);
        dropped.IsDisposed.ShouldBeTrue();
        returned.IsDisposed.ShouldBeFalse();
        results[0].Dispose();
    }

    [Fact]
    public async Task DownloadParallelAsync_OnComplete_ShouldRunAfterFileAndResponseAreReleased()
    {
        var filePath = Path.Join(Path.GetTempPath(), Guid.NewGuid().ToString());
        var movedPath = filePath + ".done";
        using var content = new DisposeTrackingContent();
        // ReSharper disable once AccessToDisposedClosure
        using var httpClient = CreateTestClient((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content }));
        var responseReleased = false;

        try
        {
            await new[] { (new Uri("http://test.local/file"), filePath) }.DownloadParallelAsync(httpClient,
                new()
                {
                    OnCompleteAsync = (_, path, _) =>
                    {
                        // ReSharper disable once AccessToDisposedClosure
                        responseReleased = content.IsDisposed;
                        File.Move(path, movedPath);
                        return ValueTask.CompletedTask;
                    }
                },
                TestContext.Current.CancellationToken);

            responseReleased.ShouldBeTrue();
            File.Exists(movedPath).ShouldBeTrue();
        }
        finally
        {
            File.Delete(filePath);
            File.Delete(movedPath);
        }
    }

    [Fact]
    public async Task DownloadParallelAsync_WithoutResumeOrOverwrite_ShouldDeletePartialFileOfFailedAttempt()
    {
        var filePath = Path.Join(Path.GetTempPath(), Guid.NewGuid().ToString());
        var requests = 0;
        using var httpClient = CreateTestClient((_, _) =>
        {
            requests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("content") });
        });

        try
        {
            var exception = await Should.ThrowAsync<HttpRequestException>(() => new[] { (new Uri("http://test.local/file"), filePath) }
                .DownloadParallelAsync(httpClient,
                    new()
                    {
                        EnableResume = false,
                        OnProgressAsync = static (_, _, _) =>
                            throw new HttpRequestException("boom", null, HttpStatusCode.ServiceUnavailable),
                        HttpOptions = new() { ParallelOptions = new() { MaxRetries = 1, BaseDelay = TimeSpan.FromMilliseconds(1) } }
                    },
                    TestContext.Current.CancellationToken));

            exception.Message.ShouldBe("boom");
            requests.ShouldBe(2);
            File.Exists(filePath).ShouldBeFalse();
        }
        finally
        {
            File.Delete(filePath);
        }
    }

    [Fact]
    public async Task DownloadParallelAsync_WithoutResumeOrOverwrite_ShouldNotTouchFileCreatedByOthers()
    {
        var filePath = Path.Join(Path.GetTempPath(), Guid.NewGuid().ToString());
        using var httpClient = CreateTestClient((_, _) =>
        {
            File.WriteAllText(filePath, "theirs");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("content") });
        });

        try
        {
            await Should.ThrowAsync<IOException>(() => new[] { (new Uri("http://test.local/file"), filePath) }
                .DownloadParallelAsync(httpClient, new() { EnableResume = false }, TestContext.Current.CancellationToken));

            (await File.ReadAllTextAsync(filePath, TestContext.Current.CancellationToken)).ShouldBe("theirs");
        }
        finally
        {
            File.Delete(filePath);
        }
    }

    private sealed class DisposeTrackingContent() : StringContent("error")
    {
        public bool IsDisposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task DownloadParallelAsync_WhenConnectionDrops_ShouldResumeByDefault(bool reset)
    {
        const int partialLength = 40_000;
        var content = Enumerable.Range(0, 100_000).Select(static i => (byte)i).ToArray();
        var ct = TestContext.Current.CancellationToken;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var server = Task.Run(ServeAsync, ct);
        var uri = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/file");
        var filePath = Path.GetTempFileName();
        File.Delete(filePath);
        try
        {
            long? resumedFrom = null;
            using var httpClient = new HttpClient();

            var results = await new[] { (uri, filePath) }.DownloadParallelAsync(
                httpClient,
                new()
                {
                    OnResumeAsync = (_, offset) =>
                    {
                        resumedFrom = offset;
                        return ValueTask.CompletedTask;
                    }
                },
                ct);

            results.ShouldHaveSingleItem().bytesDownloaded.ShouldBe(content.Length);
            resumedFrom.ShouldNotBeNull();
            (await File.ReadAllBytesAsync(filePath, ct)).ShouldBe(content);
            await server;
        }
        finally
        {
            File.Delete(filePath);
        }

        return;

        // Drops the first GET part-way, then answers the HEAD and the range GET.
        async Task ServeAsync()
        {
            for (var i = 0; i < 3; i++)
            {
                // ReSharper disable once AccessToDisposedClosure
                using var client = await listener.AcceptTcpClientAsync(ct);
                await using var stream = client.GetStream();
                var buffer = new byte[8192];
                var request = Encoding.ASCII.GetString(buffer, 0, await stream.ReadAsync(buffer, ct));

                if (request.StartsWith("HEAD", StringComparison.Ordinal))
                    await SendAsync(stream, "200 OK\r\nAccept-Ranges: bytes", content.Length, default);
                else if (i == 0)
                {
                    await SendAsync(stream, "200 OK", content.Length, content.AsMemory(0, partialLength));
                    await Task.Delay(300, ct); // Let the client store the partial body first.
                    if (reset) client.LingerState = new(true, 0);
                }
                else
                {
                    var offset = int.Parse(Regex.Match(request, @"bytes=(\d+)-").Groups[1].Value);
                    await SendAsync(stream,
                        $"206 Partial Content\r\nContent-Range: bytes {offset}-{content.Length - 1}/{content.Length}",
                        content.Length - offset,
                        content.AsMemory(offset));
                }
            }
        }

        async Task SendAsync(Stream stream, string head, int length, ReadOnlyMemory<byte> body)
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {head}\r\nContent-Length: {length}\r\nConnection: close\r\n\r\n"), ct);
            await stream.WriteAsync(body, ct);
        }
    }

    [Fact]
    public async Task DownloadParallelAsync_WithFileError_ShouldNotRetry()
    {
        var requests = 0;
        using var httpClient = CreateTestClient((_, _) =>
        {
            requests++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("content") });
        });
        var filePath = Path.GetTempFileName();
        try
        {
            await using var locked = new FileStream(filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            await Should.ThrowAsync<IOException>(() => new[] { (new Uri("http://test.local/file"), filePath) }.DownloadParallelAsync(httpClient));

            requests.ShouldBe(1);
        }
        finally
        {
            File.Delete(filePath);
        }
    }

    [
        Theory,
        InlineData(false, false, false),
        InlineData(false, true, false),
        InlineData(true, false, false),
        InlineData(true, false, true)
    ]
    public async Task DownloadParallelAsync_OnCompleteThrows_ShouldSurfaceItWithoutRetry(bool resume, bool overwrite, bool alreadyComplete)
    {
        var filePath = Path.Join(Path.GetTempPath(), Guid.NewGuid().ToString());
        var downloads = 0;
        using var httpClient = CreateTestClient((request, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("content") };
            if (request.Method == HttpMethod.Head)
                response.Headers.AcceptRanges.Add("bytes");
            else
            {
                downloads++;
                if (request.Headers.Range is not null)
                    response.StatusCode = HttpStatusCode.RequestedRangeNotSatisfiable;
            }

            return Task.FromResult(response);
        });

        try
        {
            if (alreadyComplete)
                await File.WriteAllTextAsync(filePath, "content", TestContext.Current.CancellationToken);

            var exception = await Should.ThrowAsync<HttpRequestException>(() => new[] { (new Uri("http://test.local/file"), filePath) }
                .DownloadParallelAsync(httpClient,
                    new()
                    {
                        EnableResume = resume,
                        OverwriteExisting = overwrite,
                        OnCompleteAsync = static (_, _, _) => throw new HttpRequestException("callback", null, HttpStatusCode.ServiceUnavailable),
                        HttpOptions = new() { ParallelOptions = new() { BaseDelay = TimeSpan.FromMilliseconds(1) } }
                    },
                    TestContext.Current.CancellationToken));

            exception.Message.ShouldBe("callback");
            downloads.ShouldBe(1);
            (await File.ReadAllTextAsync(filePath, TestContext.Current.CancellationToken)).ShouldBe("content");
        }
        finally
        {
            File.Delete(filePath);
        }
    }

    [Fact]
    public async Task DownloadParallelAsync_WithoutResumeOrOverwrite_ShouldRetryDroppedConnection()
    {
        var filePath = Path.Join(Path.GetTempPath(), Guid.NewGuid().ToString());
        var requests = 0;
        using var httpClient = CreateTestClient((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = requests++ == 0 ? new StreamContent(new DroppingStream()) : new StringContent("content")
        }));

        try
        {
            await new[] { (new Uri("http://test.local/file"), filePath) }.DownloadParallelAsync(httpClient,
                new()
                {
                    EnableResume = false,
                    HttpOptions = new() { ParallelOptions = new() { BaseDelay = TimeSpan.FromMilliseconds(1) } }
                },
                TestContext.Current.CancellationToken);

            requests.ShouldBe(2);
            (await File.ReadAllTextAsync(filePath, TestContext.Current.CancellationToken)).ShouldBe("content");
        }
        finally
        {
            File.Delete(filePath);
        }
    }

    /// <summary>Returns a few bytes, then fails the way HttpClient does when the connection is lost.</summary>
    private sealed class DroppingStream() : MemoryStream(new byte[10])
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await base.ReadAsync(buffer, cancellationToken);
            return read > 0 ? read : throw new HttpIOException(HttpRequestError.ResponseEnded);
        }
    }
}
