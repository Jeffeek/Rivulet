using System.Text;
using Rivulet.Base.Tests;

namespace Rivulet.IO.Tests;

public sealed class FileInfoExtensionsTests : TempDirectoryFixture
{
    [Fact]
    public async Task ReadAllTextParallelAsync_WithMultipleFileInfos_ShouldReadCorrectly()
    {
        // Arrange
        var file1 = new FileInfo(Path.Join(TestDirectory, "file1.txt"));
        var file2 = new FileInfo(Path.Join(TestDirectory, "file2.txt"));
        var file3 = new FileInfo(Path.Join(TestDirectory, "file3.txt"));

        await File.WriteAllTextAsync(file1.FullName, "Content 1", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(file2.FullName, "Content 2", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(file3.FullName, "Content 3", TestContext.Current.CancellationToken);

        var files = new[] { file1, file2, file3 };

        // Act
        var results = await files.ReadAllTextParallelAsync(
            new() { ParallelOptions = new() { OrderedOutput = true } },
            TestContext.Current.CancellationToken);

        // Assert
        results.Count.ShouldBe(3);
        results[0].ShouldBe("Content 1");
        results[1].ShouldBe("Content 2");
        results[2].ShouldBe("Content 3");
    }

    [Fact]
    public async Task ReadAllBytesParallelAsync_WithMultipleFileInfos_ShouldReadCorrectly()
    {
        // Arrange
        var file1 = new FileInfo(Path.Join(TestDirectory, "bytes1.bin"));
        var file2 = new FileInfo(Path.Join(TestDirectory, "bytes2.bin"));

        var data1 = new byte[] { 1, 2, 3 };
        var data2 = new byte[] { 4, 5, 6 };

        await File.WriteAllBytesAsync(file1.FullName, data1, TestContext.Current.CancellationToken);
        await File.WriteAllBytesAsync(file2.FullName, data2, TestContext.Current.CancellationToken);

        var files = new[] { file1, file2 };

        // Act
        var results = await files.ReadAllBytesParallelAsync(
            new() { ParallelOptions = new() { OrderedOutput = true } },
            TestContext.Current.CancellationToken);

        // Assert
        results.Count.ShouldBe(2);
        results[0].ShouldBe(data1);
        results[1].ShouldBe(data2);
    }

    [Fact]
    public async Task ReadAllTextAsync_WithSingleFileInfo_ShouldReadCorrectly()
    {
        // Arrange
        var file = new FileInfo(Path.Join(TestDirectory, "single.txt"));
        await File.WriteAllTextAsync(file.FullName, "Single file content", TestContext.Current.CancellationToken);

        // Act
        var result = await file.ReadAllTextAsync(cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        result.ShouldBe("Single file content");
    }

    [Fact]
    public async Task ReadAllBytesAsync_WithSingleFileInfo_ShouldReadCorrectly()
    {
        // Arrange
        var file = new FileInfo(Path.Join(TestDirectory, "single.bin"));
        var data = new byte[] { 10, 20, 30, 40 };
        await File.WriteAllBytesAsync(file.FullName, data, TestContext.Current.CancellationToken);

        // Act
        var result = await file.ReadAllBytesAsync(cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        result.ShouldBe(data);
    }

    [Fact]
    public async Task WriteAllTextAsync_ShouldWriteCorrectly()
    {
        // Arrange
        var file = new FileInfo(Path.Join(TestDirectory, "write.txt"));
        const string content = "Written content";

        // Act
        await file.WriteAllTextAsync(content, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var readContent = await File.ReadAllTextAsync(file.FullName, TestContext.Current.CancellationToken);
        readContent.ShouldBe(content);
    }

    [Fact]
    public async Task WriteAllTextAsync_WithExistingFile_ShouldThrowWhenOverwriteFalse()
    {
        // Arrange
        var file = new FileInfo(Path.Join(TestDirectory, "existing.txt"));
        await File.WriteAllTextAsync(file.FullName, "Original", TestContext.Current.CancellationToken);

        var options = new FileOperationOptions { OverwriteExisting = false };

        // Act
        var act = () => file.WriteAllTextAsync("New content", options).AsTask();

        // Assert
        await act.ShouldThrowAsync<IOException>();
    }

    [Fact]
    public async Task WriteAllBytesAsync_ShouldWriteCorrectly()
    {
        // Arrange
        // ReSharper disable once StringLiteralTypo
        var file = new FileInfo(Path.Join(TestDirectory, "writebytes.bin"));
        var data = "def"u8.ToArray();

        // Act
        await file.WriteAllBytesAsync(data, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        var readData = await File.ReadAllBytesAsync(file.FullName, TestContext.Current.CancellationToken);
        readData.ShouldBe(data);
    }

    [Fact]
    public async Task CopyToAsync_ShouldCopyFileCorrectly()
    {
        // Arrange
        var sourceFile = new FileInfo(Path.Join(TestDirectory, "source.txt"));
        var destPath = Path.Join(TestDirectory, "dest.txt");

        await File.WriteAllTextAsync(sourceFile.FullName, "Source content", TestContext.Current.CancellationToken);

        // Act
        await sourceFile.CopyToAsync(destPath, cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        File.Exists(destPath).ShouldBeTrue();
        var destContent = await File.ReadAllTextAsync(destPath, TestContext.Current.CancellationToken);
        destContent.ShouldBe("Source content");
    }

    [Fact]
    public async Task CopyToAsync_WithExistingDestination_ShouldThrowWhenOverwriteFalse()
    {
        // Arrange
        var sourceFile = new FileInfo(Path.Join(TestDirectory, "source2.txt"));
        var destPath = Path.Join(TestDirectory, "dest2.txt");

        await File.WriteAllTextAsync(sourceFile.FullName, "Source", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(destPath, "Existing", TestContext.Current.CancellationToken);

        var options = new FileOperationOptions { OverwriteExisting = false };

        // Act
        var act = () => sourceFile.CopyToAsync(destPath, options).AsTask();

        // Assert
        await act.ShouldThrowAsync<IOException>();
    }

    [Fact]
    public async Task DeleteAsync_ShouldDeleteFileCorrectly()
    {
        // Arrange
        // ReSharper disable once StringLiteralTypo
        var file = new FileInfo(Path.Join(TestDirectory, "todelete.txt"));
        await File.WriteAllTextAsync(file.FullName, "Will be deleted", TestContext.Current.CancellationToken);

        // Act
        await file.DeleteAsync(cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        File.Exists(file.FullName).ShouldBeFalse();
    }

    [Fact]
    public async Task ReadWriteAsync_WithCustomEncoding_ShouldWorkCorrectly()
    {
        // Arrange
        var file = new FileInfo(Path.Join(TestDirectory, "encoding.txt"));
        const string content = "Special chars: ñ, é, ü";
        var options = new FileOperationOptions { Encoding = Encoding.Unicode };

        // Act
        await file.WriteAllTextAsync(content, options, TestContext.Current.CancellationToken);
        var readContent = await file.ReadAllTextAsync(options, TestContext.Current.CancellationToken);

        // Assert
        readContent.ShouldBe(content);
    }

    [Fact]
    public async Task WriteAllTextAsync_WithCallbacks_ShouldInvokeCallbacks()
    {
        // Arrange
        var file = new FileInfo(Path.Join(TestDirectory, "callbacks.txt"));
        var startCalled = false;
        var completeCalled = false;
        long bytesProcessed = 0;

        var options = new FileOperationOptions
        {
            OnFileStartAsync = _ =>
            {
                startCalled = true;
                return ValueTask.CompletedTask;
            },
            OnFileCompleteAsync = (_, operationResult) =>
            {
                completeCalled = true;
                bytesProcessed = operationResult.BytesProcessed;
                return ValueTask.CompletedTask;
            }
        };

        // Act
        await file.WriteAllTextAsync("Test content", options, TestContext.Current.CancellationToken);

        // Assert
        startCalled.ShouldBeTrue();
        completeCalled.ShouldBeTrue();
        bytesProcessed.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task ReadAllTextAsync_WithError_ShouldInvokeErrorCallback()
    {
        // Arrange
        var file = new FileInfo(Path.Join(TestDirectory, "nonexistent.txt"));
        var errorCalled = false;
        Exception? capturedException = null;

        var options = new FileOperationOptions
        {
            OnFileErrorAsync = (_, ex) =>
            {
                errorCalled = true;
                capturedException = ex;
                return ValueTask.CompletedTask;
            }
        };

        // Act
        var act = () => file.ReadAllTextAsync(options).AsTask();

        // Assert
        await act.ShouldThrowAsync<FileNotFoundException>();
        errorCalled.ShouldBeTrue();
        capturedException.ShouldNotBeNull();
    }

    [Fact]
    public void FileOperationOptions_FileShareModes_CanBeOverridden()
    {
        var options = new FileOperationOptions { ReadFileShare = FileShare.ReadWrite, WriteFileShare = FileShare.Read };

        options.ReadFileShare.ShouldBe(FileShare.ReadWrite);
        options.WriteFileShare.ShouldBe(FileShare.Read);
    }

    [Fact]
    public async Task WriteMethods_ShouldReturnFileLength()
    {
        var ct = TestContext.Current.CancellationToken;
        var textFile = new FileInfo(Path.Join(TestDirectory, "length.txt"));
        var bytesFile = new FileInfo(Path.Join(TestDirectory, "length.bin"));

        var textLength = await textFile.WriteAllTextAsync("h\u00e9llo \u4e16\u754c", cancellationToken: ct);
        var bytesLength = await bytesFile.WriteAllBytesAsync([1, 2, 3], cancellationToken: ct);

        textFile.Refresh();
        textLength.ShouldBe((int)textFile.Length);
        bytesLength.ShouldBe(3);
    }
}
