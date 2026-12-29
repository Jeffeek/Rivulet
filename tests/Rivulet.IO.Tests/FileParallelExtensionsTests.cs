using System.Text;
using Rivulet.Base.Tests;
using Rivulet.Core;
using Rivulet.IO.Internal;

namespace Rivulet.IO.Tests;

public sealed class FileParallelExtensionsTests : TempDirectoryFixture
{
    [Fact]
    public async Task ReadAllTextParallelAsync_WithMultipleFiles_ShouldReadAllCorrectly()
    {
        // Arrange
        var files = new[] { "file1.txt", "file2.txt", "file3.txt" };
        var expectedContents = new[] { "Content 1", "Content 2", "Content 3" };

        for (var i = 0; i < files.Length; i++)
        {
            var path = Path.Join(TestDirectory, files[i]);
            await File.WriteAllTextAsync(path, expectedContents[i], TestContext.Current.CancellationToken);
        }

        var filePaths = files.Select(f => Path.Join(TestDirectory, f));

        // Act
        var results = await filePaths.ReadAllTextParallelAsync(cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        results.Count.ShouldBe(3);
        foreach (var expected in expectedContents) results.ShouldContain(expected);
    }

    [Fact]
    public async Task ReadAllTextParallelAsync_WithNullFilePaths_ShouldThrow()
    {
        // Act
        var act = static () => ((IEnumerable<string>)null!).ReadAllTextParallelAsync();

        // Assert
        await act.ShouldThrowAsync<ArgumentNullException>();
    }

    [Fact]
    public async Task ReadAllBytesParallelAsync_WithMultipleFiles_ShouldReadAllCorrectly()
    {
        // Arrange
        var files = new[] { "byte1.bin", "byte2.bin" };
        var expectedContents = new[] { new byte[] { 1, 2, 3 }, new byte[] { 4, 5, 6 } };

        for (var i = 0; i < files.Length; i++)
        {
            var path = Path.Join(TestDirectory, files[i]);
            await File.WriteAllBytesAsync(path, expectedContents[i], TestContext.Current.CancellationToken);
        }

        var filePaths = files.Select(f => Path.Join(TestDirectory, f)).ToList();

        // Act
        var results = await filePaths.ReadAllBytesParallelAsync(
            new() { ParallelOptions = new() { OrderedOutput = true } },
            TestContext.Current.CancellationToken);

        // Assert
        results.Count.ShouldBe(2);
        results[0].ShouldBe(expectedContents[0]);
        results[1].ShouldBe(expectedContents[1]);
    }

    [Fact]
    public async Task ReadAllLinesParallelAsync_WithMultipleFiles_ShouldReadAllLines()
    {
        // Arrange
        var file1Path = Path.Join(TestDirectory, "lines1.txt");
        var file2Path = Path.Join(TestDirectory, "lines2.txt");

        await File.WriteAllLinesAsync(file1Path, ["Line 1", "Line 2"], TestContext.Current.CancellationToken);
        await File.WriteAllLinesAsync(file2Path, ["Line A", "Line B", "Line C"], TestContext.Current.CancellationToken);

        // Act
        var results = await new[] { file1Path, file2Path }.ReadAllLinesParallelAsync(
            new() { ParallelOptions = new() { OrderedOutput = true } },
            TestContext.Current.CancellationToken);

        // Assert
        results.Count.ShouldBe(2);
        results[0].ShouldBe(["Line 1", "Line 2"]);
        results[1].ShouldBe(["Line A", "Line B", "Line C"]);
    }

    [Fact]
    public async Task WriteAllTextParallelAsync_WithMultipleFiles_ShouldWriteAllCorrectly()
    {
        // Arrange
        var writes = new[]
        {
            (Path.Join(TestDirectory, "write1.txt"), "Content 1"), (Path.Join(TestDirectory, "write2.txt"), "Content 2")
        };

        var options = new FileOperationOptions { OverwriteExisting = true };

        // Act
        var results = await writes.WriteAllTextParallelAsync(options, TestContext.Current.CancellationToken);

        // Assert
        results.Count.ShouldBe(2);

        var content1 = await File.ReadAllTextAsync(writes[0].Item1, TestContext.Current.CancellationToken);
        var content2 = await File.ReadAllTextAsync(writes[1].Item1, TestContext.Current.CancellationToken);

        content1.ShouldBe("Content 1");
        content2.ShouldBe("Content 2");
    }

    [Fact]
    public async Task WriteAllTextParallelAsync_WithExistingFile_ShouldThrowWhenOverwriteFalse()
    {
        // Arrange
        var filePath = Path.Join(TestDirectory, "existing.txt");
        await File.WriteAllTextAsync(filePath, "Existing", TestContext.Current.CancellationToken);

        var writes = new[] { (filePath, "New Content") };
        var options = new FileOperationOptions
        {
            OverwriteExisting = false,
            ParallelOptions = new ParallelOptionsRivulet
            {
                ErrorMode = ErrorMode.CollectAndContinue,
                MaxRetries = 0
            }
        };

        // Act
        var act = () => writes.WriteAllTextParallelAsync(options);

        // Assert
        // Use CollectAndContinue to ensure the IOException is properly collected and re-thrown
        var exception = await act.ShouldThrowAsync<AggregateException>();
        exception.InnerExceptions.ShouldContain(static e => e is IOException);
    }

    [Fact]
    public async Task WriteAllBytesParallelAsync_WithMultipleFiles_ShouldWriteAllCorrectly()
    {
        // Arrange
        var writes = new[]
        {
            (Path.Join(TestDirectory, "bytes1.bin"), [1, 2, 3]),
            (Path.Join(TestDirectory, "bytes2.bin"), new byte[] { 4, 5, 6 })
        };

        var options = new FileOperationOptions { OverwriteExisting = true };

        // Act
        var results = await writes.WriteAllBytesParallelAsync(options, TestContext.Current.CancellationToken);

        // Assert
        results.Count.ShouldBe(2);

        var bytes1 = await File.ReadAllBytesAsync(writes[0].Item1, TestContext.Current.CancellationToken);
        var bytes2 = await File.ReadAllBytesAsync(writes[1].Item1, TestContext.Current.CancellationToken);

        ((IEnumerable<byte>)bytes1).ShouldBe(new byte[] { 1, 2, 3 });
        ((IEnumerable<byte>)bytes2).ShouldBe(new byte[] { 4, 5, 6 });
    }

    [Fact]
    public async Task TransformFilesParallelAsync_WithTransformFunction_ShouldTransformCorrectly()
    {
        // Arrange
        var sourceFile1 = Path.Join(TestDirectory, "source1.txt");
        var sourceFile2 = Path.Join(TestDirectory, "source2.txt");
        var destFile1 = Path.Join(TestDirectory, "dest1.txt");
        var destFile2 = Path.Join(TestDirectory, "dest2.txt");

        await File.WriteAllTextAsync(sourceFile1, "hello", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(sourceFile2, "world", TestContext.Current.CancellationToken);

        var files = new[] { (sourceFile1, destFile1), (sourceFile2, destFile2) };

        // Act
        var results = await files.TransformFilesParallelAsync(
            static (_, content) => ValueTask.FromResult(content.ToUpperInvariant()),
            new() { OverwriteExisting = true },
            TestContext.Current.CancellationToken);

        // Assert
        results.Count.ShouldBe(2);

        var dest1Content = await File.ReadAllTextAsync(destFile1, TestContext.Current.CancellationToken);
        var dest2Content = await File.ReadAllTextAsync(destFile2, TestContext.Current.CancellationToken);

        dest1Content.ShouldBe("HELLO");
        dest2Content.ShouldBe("WORLD");
    }

    [Fact]
    public async Task CopyFilesParallelAsync_WithMultipleFiles_ShouldCopyAllCorrectly()
    {
        // Arrange
        var source1 = Path.Join(TestDirectory, "copy_source1.txt");
        var source2 = Path.Join(TestDirectory, "copy_source2.txt");
        var dest1 = Path.Join(TestDirectory, "copy_dest1.txt");
        var dest2 = Path.Join(TestDirectory, "copy_dest2.txt");

        await File.WriteAllTextAsync(source1, "Copy Content 1", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(source2, "Copy Content 2", TestContext.Current.CancellationToken);

        var files = new[] { (source1, dest1), (source2, dest2) };

        // Act
        var results = await files.CopyFilesParallelAsync(
            new() { OverwriteExisting = true },
            TestContext.Current.CancellationToken);

        // Assert
        results.Count.ShouldBe(2);

        File.Exists(dest1).ShouldBeTrue();
        File.Exists(dest2).ShouldBeTrue();

        var dest1Content = await File.ReadAllTextAsync(dest1, TestContext.Current.CancellationToken);
        var dest2Content = await File.ReadAllTextAsync(dest2, TestContext.Current.CancellationToken);

        dest1Content.ShouldBe("Copy Content 1");
        dest2Content.ShouldBe("Copy Content 2");
    }

    [Fact]
    public async Task DeleteFilesParallelAsync_WithMultipleFiles_ShouldDeleteAllCorrectly()
    {
        // Arrange
        var file1 = Path.Join(TestDirectory, "delete1.txt");
        var file2 = Path.Join(TestDirectory, "delete2.txt");

        await File.WriteAllTextAsync(file1, "To delete 1", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(file2, "To delete 2", TestContext.Current.CancellationToken);

        // Act
        var results = await new[] { file1, file2 }.DeleteFilesParallelAsync(cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        results.Count.ShouldBe(2);
        File.Exists(file1).ShouldBeFalse();
        File.Exists(file2).ShouldBeFalse();
    }

    [Fact]
    public async Task ReadAllTextParallelAsync_WithCallbacks_ShouldInvokeCallbacks()
    {
        // Arrange
        var filePath = Path.Join(TestDirectory, "callback.txt");
        await File.WriteAllTextAsync(filePath, "Callback test", TestContext.Current.CancellationToken);

        var startCalled = false;
        var completeCalled = false;

        var options = new FileOperationOptions
        {
            OnFileStartAsync = _ =>
            {
                startCalled = true;
                return ValueTask.CompletedTask;
            },
            OnFileCompleteAsync = (_, _) =>
            {
                completeCalled = true;
                return ValueTask.CompletedTask;
            }
        };

        // Act
        await new[] { filePath }.ReadAllTextParallelAsync(options, TestContext.Current.CancellationToken);

        // Assert
        startCalled.ShouldBeTrue();
        completeCalled.ShouldBeTrue();
    }

    [Fact]
    public async Task WriteAllTextParallelAsync_WithCreateDirectoriesOption_ShouldCreateDirectories()
    {
        // Arrange
        var nestedPath = Path.Join(TestDirectory, "nested", "deep", "file.txt");
        var writes = new[] { (nestedPath, "Content in nested directory") };

        var options = new FileOperationOptions { CreateDirectoriesIfNotExist = true, OverwriteExisting = true };

        // Act
        await writes.WriteAllTextParallelAsync(options, TestContext.Current.CancellationToken);

        // Assert
        File.Exists(nestedPath).ShouldBeTrue();
        var content = await File.ReadAllTextAsync(nestedPath, TestContext.Current.CancellationToken);
        content.ShouldBe("Content in nested directory");
    }

    [Fact]
    public async Task ReadAllTextParallelAsync_WithCustomEncoding_ShouldUseEncoding()
    {
        // Arrange
        var filePath = Path.Join(TestDirectory, "encoding.txt");
        const string content = "Test with encoding: Привет мир";

        await File.WriteAllTextAsync(filePath, content, Encoding.UTF8, TestContext.Current.CancellationToken);

        var options = new FileOperationOptions { Encoding = Encoding.UTF8 };

        // Act
        var results = await new[] { filePath }.ReadAllTextParallelAsync(options, TestContext.Current.CancellationToken);

        // Assert
        results[0].ShouldBe(content);
    }

    [Fact]
    public async Task TextOperations_WithMultiByteContent_ShouldReportFileSizeAsBytesProcessed()
    {
        const string content = "h\u00e9llo\n\u4e16\u754c";
        var ct = TestContext.Current.CancellationToken;
        var path = Path.Join(TestDirectory, "multibyte.txt");
        var reported = new List<long>();
        var options = new FileOperationOptions
        {
            OnFileCompleteAsync = (_, result) =>
            {
                reported.Add(result.BytesProcessed);
                return ValueTask.CompletedTask;
            }
        };

        await new[] { (path, content) }.WriteAllTextParallelAsync(options, ct);
        await new[] { path }.ReadAllTextParallelAsync(options, ct);
        await new[] { path }.ReadAllLinesParallelAsync(options, ct);

        var size = new FileInfo(path).Length;
        size.ShouldBeGreaterThan(content.Length);
        reported.ShouldBe([size, size, size]);
    }

    [Fact]
    public async Task AtomicWrites_ShouldReplaceTargetsAndLeaveNoTemporaryFiles()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = new FileOperationOptions { AtomicWrites = true, OverwriteExisting = true };
        string[] names = ["text", "bytes", "copied", "transformed"];
        var paths = names.Select(n => Path.Join(TestDirectory, n)).ToArray();
        foreach (var path in paths) await File.WriteAllTextAsync(path, "previous, longer content", ct);

        await new[] { (paths[0], "new") }.WriteAllTextParallelAsync(options, ct);
        await new[] { (paths[1], "new"u8.ToArray()) }.WriteAllBytesParallelAsync(options, ct);
        await new[] { (paths[0], paths[2]) }.CopyFilesParallelAsync(options, ct);
        await new[] { (paths[0], paths[3]) }.TransformFilesParallelAsync(static (_, text) => ValueTask.FromResult(text + "!"), options, ct);

        (await File.ReadAllTextAsync(paths[0], ct)).ShouldBe("new");
        (await File.ReadAllTextAsync(paths[1], ct)).ShouldBe("new");
        (await File.ReadAllTextAsync(paths[2], ct)).ShouldBe("new");
        (await File.ReadAllTextAsync(paths[3], ct)).ShouldBe("new!");
        Directory.GetFiles(TestDirectory).Order().ShouldBe(paths.Order());
    }

    [Fact]
    public async Task AtomicWrites_WhenWriteFails_ShouldKeepExistingTarget()
    {
        var ct = TestContext.Current.CancellationToken;
        var path = Path.Join(TestDirectory, "target.txt");
        await File.WriteAllTextAsync(path, "original", ct);
        var options = new FileOperationOptions
        {
            AtomicWrites = true,
            OverwriteExisting = true,
            // Fails after the target stream was opened, which already truncates the target in the default mode.
            Encoding = Encoding.GetEncoding("us-ascii", EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)
        };

        await Should.ThrowAsync<EncoderFallbackException>(() => new[] { (path, "caf\u00e9") }.WriteAllTextParallelAsync(options, ct));

        (await File.ReadAllTextAsync(path, ct)).ShouldBe("original");
        Directory.GetFiles(TestDirectory).ShouldBe([path]);
    }

    [Fact]
    public async Task AtomicWrites_WithoutOverwrite_ShouldNotReplaceFileCreatedMeanwhile()
    {
        var ct = TestContext.Current.CancellationToken;
        var source = Path.Join(TestDirectory, "source.txt");
        var target = Path.Join(TestDirectory, "target.txt");
        await File.WriteAllTextAsync(source, "source", ct);
        var options = new FileOperationOptions { AtomicWrites = true, Encoding = new CallbackEncoding(() => File.WriteAllText(target, "other")) };

        await Should.ThrowAsync<IOException>(() => new[] { (target, "mine") }.WriteAllTextParallelAsync(options, ct));

        (await File.ReadAllTextAsync(target, ct)).ShouldBe("other");
        Directory.GetFiles(TestDirectory).Length.ShouldBe(2);
    }

    [Fact]
    public async Task WriteAllText_WithoutOverwrite_WhenWriteFails_ShouldRemovePartialFileSoRetrySeesRealError()
    {
        var ct = TestContext.Current.CancellationToken;
        var path = Path.Join(TestDirectory, "partial.txt");
        var options = new FileOperationOptions
        {
            Encoding = Encoding.GetEncoding("us-ascii", EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback),
            ParallelOptions = new() { MaxRetries = 1, BaseDelay = TimeSpan.FromMilliseconds(1), IsTransient = static _ => true }
        };

        await Should.ThrowAsync<EncoderFallbackException>(() => new[] { (path, "caf\u00e9") }.WriteAllTextParallelAsync(options, ct));

        File.Exists(path).ShouldBeFalse();
    }

    [Fact]
    public async Task WriteToFile_WithoutOverwrite_ShouldNotDeleteFileCreatedByOthers()
    {
        var ct = TestContext.Current.CancellationToken;
        var path = Path.Join(TestDirectory, "theirs.txt");
        await File.WriteAllTextAsync(path, "theirs", ct);

        // Called directly, as if the file appeared right after the overwrite check in the public methods.
        await Should.ThrowAsync<IOException>(() =>
            FileOperationHelper.WriteToFileAsync(path, new(), static _ => ValueTask.FromResult(0L)).AsTask());

        (await File.ReadAllTextAsync(path, ct)).ShouldBe("theirs");
    }

    // StreamWriter asks for the encoder after the overwrite check, which lets the test create the target in between.
    private sealed class CallbackEncoding(Action onEncode) : UTF8Encoding
    {
        public override Encoder GetEncoder()
        {
            onEncode();
            return base.GetEncoder();
        }
    }

    [
        Theory,
        InlineData(false),
        InlineData(true)
    ]
    public async Task WriteAllTextParallelAsync_OnFileCompleteThrows_ShouldSurfaceItWithoutRetry(bool overwrite)
    {
        var path = Path.Join(TestDirectory, "complete-throws.txt");
        var starts = 0;
        var options = new FileOperationOptions
        {
            OverwriteExisting = overwrite,
            OnFileStartAsync = _ =>
            {
                starts++;
                return ValueTask.CompletedTask;
            },
            OnFileCompleteAsync = static (_, _) => throw new IOException("callback"),
            ParallelOptions = new() { MaxRetries = 2, BaseDelay = TimeSpan.FromMilliseconds(1), IsTransient = static _ => true }
        };

        var exception = await Should.ThrowAsync<IOException>(() =>
            new[] { (path, "content") }.WriteAllTextParallelAsync(options, TestContext.Current.CancellationToken));

        exception.Message.ShouldBe("callback");
        starts.ShouldBe(1);
        (await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken)).ShouldBe("content");
    }
}
