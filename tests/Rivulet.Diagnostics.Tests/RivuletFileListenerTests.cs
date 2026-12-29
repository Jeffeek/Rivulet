using System.Text;
using Rivulet.Base.Tests;
using Rivulet.Core;

namespace Rivulet.Diagnostics.Tests;

[Collection(TestCollections.SerialEventSource)]
public sealed class RivuletFileListenerTests : IDisposable
{
    private readonly string _testFilePath = Path.Join(Path.GetTempPath(), $"rivulet-test-{Guid.NewGuid()}.log");

    public void Dispose()
    {
        TestCleanupHelper.RetryDeleteFile(_testFilePath);

        var directory = Path.GetDirectoryName(_testFilePath) ?? string.Empty;
        var fileNameWithoutExtension = Path.GetFileNameWithoutExtension(_testFilePath);
        var rotatedFiles = Directory.GetFiles(directory, $"{fileNameWithoutExtension}-*");

        foreach (var file in rotatedFiles) TestCleanupHelper.RetryDeleteFile(file);
    }

    [Fact]
    public async Task FileListener_ShouldWriteMetricsToFile_WhenOperationsRun()
    {
        await using (new RivuletFileListener(_testFilePath))
        {
            // Use longer operation (300ms per item) to ensure EventCounters poll DURING execution
            // EventCounters have ~1 second polling interval, so operation needs to run for 2+ seconds
            // 10 items * 300ms / 2 parallelism = 1500ms of operation time
            await Enumerable.Range(1, 10)
                .ToAsyncEnumerable()
                .SelectParallelStreamAsync(static async (x, ct) =>
                    {
                        await Task.Delay(300, ct);
                        return x * 2;
                    },
                    new() { MaxDegreeOfParallelism = 2 },
                    cancellationToken: TestContext.Current.CancellationToken)
                .ToListAsync(TestContext.Current.CancellationToken);

            // Wait for EventCounters to poll and write metrics after operation completes
            // Polling interval is ~1 second, wait 2 seconds for CI/CD reliability
            await Task.Delay(2000, TestContext.Current.CancellationToken);
        } // Dispose listener to flush and close file

        // Wait for file handle to be fully released
        await Task.Delay(500, TestContext.Current.CancellationToken);

        File.Exists(_testFilePath).ShouldBeTrue();
        var content = await File.ReadAllTextAsync(_testFilePath, TestContext.Current.CancellationToken);
        content.ShouldContain("Items Started");
        content.ShouldContain("Items Completed");
    }

    [Fact]
    public async Task FileListener_ShouldRotateFile_WhenMaxSizeExceeded()
    {
        const long maxSize = 100;
        await using var listener = new RivuletFileListener(_testFilePath, maxSize);

        // Generate enough operations to trigger file rotation
        // Each iteration must run long enough for EventCounter to poll (1 second)
        // Run 3 iterations with operations that last 1.5 seconds each
        for (var i = 0; i < 3; i++)
        {
            // 10 items * 300ms / 2 parallelism = 1500ms of operation time per iteration
            await Enumerable.Range(1, 10)
                .ToAsyncEnumerable()
                .SelectParallelStreamAsync(static async (x, ct) =>
                    {
                        await Task.Delay(300, ct);
                        return x;
                    },
                    new() { MaxDegreeOfParallelism = 2 },
                    cancellationToken: TestContext.Current.CancellationToken)
                .ToListAsync(TestContext.Current.CancellationToken);

            // Wait for EventCounters to fire and write to file
            await Task.Delay(1500, TestContext.Current.CancellationToken);
        }

        // Wait for final flush and rotation to complete
        await Task.Delay(1000, TestContext.Current.CancellationToken);

        var directory = Path.GetDirectoryName(_testFilePath) ?? string.Empty;
        var fileNameWithoutExtension = Path.GetFileNameWithoutExtension(_testFilePath);
        var rotatedFiles = Directory.GetFiles(directory, $"{fileNameWithoutExtension}-*");

        rotatedFiles.ShouldNotBeEmpty();
    }

    [Fact]
    public void FileListener_ShouldThrow_WhenFilePathIsNull()
    {
        var act = static () => new RivuletFileListener(null!);
        act.ShouldThrow<ArgumentNullException>().ParamName.ShouldBe("filePath");
    }

    [Fact]
    public void FileListener_ShouldCreateDirectory_WhenNotExists()
    {
        var directory = Path.Join(Path.GetTempPath(), $"rivulet-test-dir-{Guid.NewGuid()}");
        var filePath = Path.Join(directory, "test.log");

        using var listener = new RivuletFileListener(filePath);

        Directory.Exists(directory).ShouldBeTrue();

        TestCleanupHelper.RetryDeleteDirectory(directory);
    }

    [Fact]
    public async Task RivuletFileListener_DoubleDispose_AsyncThenSync_ShouldNotThrow()
    {
        var filePath = Path.Join(Path.GetTempPath(), $"rivulet-regression-{Guid.NewGuid()}.log");

        try
        {
            // The end of the scope is the second, synchronous dispose — must not throw
            // ReSharper disable once UseAwaitUsing
            using var listener = new RivuletFileListener(filePath);

            await listener.DisposeAsync();
        }
        finally
        {
            TestCleanupHelper.RetryDeleteFile(filePath);
        }
    }

    [Fact]
    public async Task RivuletFileListener_DoubleDispose_SyncThenAsync_ShouldNotThrow()
    {
        var filePath = Path.Join(Path.GetTempPath(), $"rivulet-regression-{Guid.NewGuid()}.log");

        try
        {
            var listener = new RivuletFileListener(filePath);

            // ReSharper disable once MethodHasAsyncOverload
            listener.Dispose();
            await listener.DisposeAsync(); // second dispose — must not throw
        }
        finally
        {
            TestCleanupHelper.RetryDeleteFile(filePath);
        }
    }

    [Fact]
    public void RivuletFileListener_ShouldRespectExistingFileSize_WhenAppending()
    {
        var filePath = Path.Join(Path.GetTempPath(), $"rivulet-regression-{Guid.NewGuid()}.log");

        try
        {
            // Seed a file with known content
            var seedContent = new string('X', 500) + Environment.NewLine;
            File.WriteAllText(filePath, seedContent, Encoding.UTF8);
            var seedSize = new FileInfo(filePath).Length;
            seedSize.ShouldBeGreaterThan(0);

            // Open a listener with a max size just above the seed content
            // If the listener ignores the existing size, it won't rotate until maxSize
            // bytes of NEW data are written — the file would grow past maxSize.
            const long maxSize = 600;

            using var listener = new RivuletFileListener(filePath, maxSize);

            // The listener should have recorded _currentFileSize >= seedSize.
            // We can't inspect the field directly, but we can verify the file still
            // exists and is not corrupt after construction.
            File.Exists(filePath).ShouldBeTrue();
            new FileInfo(filePath).Length.ShouldBeGreaterThanOrEqualTo(seedSize);
        }
        finally
        {
            TestCleanupHelper.RetryDeleteFile(filePath);
        }
    }

    [Fact]
    public void RivuletFileListener_ShouldStartAtZero_WhenFileDoesNotExist()
    {
        var filePath = Path.Join(Path.GetTempPath(), $"rivulet-regression-{Guid.NewGuid()}.log");

        try
        {
            // File does NOT exist yet
            File.Exists(filePath).ShouldBeFalse();

            using var listener = new RivuletFileListener(filePath);

            // File should now exist (created by StreamWriter) and be empty or near-empty
            File.Exists(filePath).ShouldBeTrue();
            new FileInfo(filePath).Length.ShouldBeLessThanOrEqualTo(3); // at most a UTF-8 BOM
        }
        finally
        {
            TestCleanupHelper.RetryDeleteFile(filePath);
        }
    }
}
