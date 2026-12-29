using Rivulet.Base.Tests;

namespace Rivulet.IO.Tests;

public sealed class DirectoryParallelExtensionsTests : TempDirectoryFixture
{
    [Fact]
    public async Task ProcessFilesParallelAsync_WithMultipleFiles_ShouldProcessAll()
    {
        // Arrange
        var file1 = Path.Join(TestDirectory, "process1.txt");
        var file2 = Path.Join(TestDirectory, "process2.txt");

        await File.WriteAllTextAsync(file1, "Content 1", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(file2, "Content 2", TestContext.Current.CancellationToken);

        var files = new[] { file1, file2 };

        // Act
        var results = await files.ProcessFilesParallelAsync(static async (path, ct) =>
            {
                var content = await File.ReadAllTextAsync(path, ct);
                return content.Length;
            },
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        results.Count.ShouldBe(2);
        results.ShouldContain(9); // "Content 1".Length
        results.ShouldContain(9); // "Content 2".Length
    }

    [Fact]
    public async Task ProcessFilesParallelAsync_WithNullProcessFunc_ShouldThrow()
    {
        // Arrange
        var files = new[] { "file.txt" };

        // Act
        var act = () => files.ProcessFilesParallelAsync<int>(null!);

        // Assert
        await act.ShouldThrowAsync<ArgumentNullException>();
    }

    [Fact]
    public async Task ProcessDirectoryFilesParallelAsync_WithSearchPattern_ShouldProcessMatchingFiles()
    {
        // Arrange
        var txtFile1 = Path.Join(TestDirectory, "file1.txt");
        var txtFile2 = Path.Join(TestDirectory, "file2.txt");
        var csvFile = Path.Join(TestDirectory, "file3.csv");

        await File.WriteAllTextAsync(txtFile1, "Text 1", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(txtFile2, "Text 2", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(csvFile, "CSV data", TestContext.Current.CancellationToken);

        // Act
        var results = await DirectoryParallelExtensions.ProcessDirectoryFilesParallelAsync(
            TestDirectory,
            "*.txt",
            static async (path, ct) =>
            {
                var content = await File.ReadAllTextAsync(path, ct);
                return content;
            },
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        results.Count.ShouldBe(2);
        results.ShouldContain("Text 1");
        results.ShouldContain("Text 2");
        results.ShouldNotContain("CSV data");
    }

    [Fact]
    public async Task ProcessDirectoryFilesParallelAsync_WithNonExistentDirectory_ShouldThrow()
    {
        // Arrange
        var nonExistent = Path.Join(TestDirectory, "nonexistent");

        // Act
        var act = () => DirectoryParallelExtensions.ProcessDirectoryFilesParallelAsync(
            nonExistent,
            "*.*",
            static (path, _) => ValueTask.FromResult(path));

        // Assert
        await act.ShouldThrowAsync<DirectoryNotFoundException>();
    }

    [Fact]
    public async Task ProcessDirectoryFilesParallelAsync_WithSubdirectories_ShouldProcessRecursively()
    {
        // Arrange
        var subDir = Path.Join(TestDirectory, "sub_dir");
        Directory.CreateDirectory(subDir);

        var file1 = Path.Join(TestDirectory, "root.txt");
        var file2 = Path.Join(subDir, "nested.txt");

        await File.WriteAllTextAsync(file1, "Root", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(file2, "Nested", TestContext.Current.CancellationToken);

        // Act
        var results = await DirectoryParallelExtensions.ProcessDirectoryFilesParallelAsync(
            TestDirectory,
            "*.txt",
            static async (path, ct) =>
            {
                var content = await File.ReadAllTextAsync(path, ct);
                return content;
            },
            SearchOption.AllDirectories,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        results.Count.ShouldBe(2);
        results.ShouldContain("Root");
        results.ShouldContain("Nested");
    }

    [Fact]
    public async Task ReadDirectoryFilesParallelAsync_WithMultipleFiles_ShouldReturnDictionary()
    {
        // Arrange
        var file1 = Path.Join(TestDirectory, "read1.txt");
        var file2 = Path.Join(TestDirectory, "read2.txt");

        await File.WriteAllTextAsync(file1, "Content 1", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(file2, "Content 2", TestContext.Current.CancellationToken);

        // Act
        var results = await DirectoryParallelExtensions.ReadDirectoryFilesParallelAsync(
            TestDirectory,
            "*.txt",
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        results.Count.ShouldBe(2);
        results.ContainsKey(file1).ShouldBeTrue();
        results[file1].ShouldBe("Content 1");
        results.TryGetValue(file2, out var value2).ShouldBeTrue();
        value2.ShouldBe("Content 2");
    }

    [Fact]
    public async Task TransformDirectoryFilesParallelAsync_WithTransformation_ShouldTransformAllFiles()
    {
        // Arrange
        var sourceDir = Path.Join(TestDirectory, "source");
        var destDir = Path.Join(TestDirectory, "dest");

        Directory.CreateDirectory(sourceDir);
        Directory.CreateDirectory(destDir);

        var file1 = Path.Join(sourceDir, "file1.txt");
        var file2 = Path.Join(sourceDir, "file2.txt");

        await File.WriteAllTextAsync(file1, "hello", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(file2, "world", TestContext.Current.CancellationToken);

        // Act
        var results = await DirectoryParallelExtensions.TransformDirectoryFilesParallelAsync(
            sourceDir,
            destDir,
            "*.txt",
            static (_, content) => ValueTask.FromResult(content.ToUpperInvariant()),
            options: new() { OverwriteExisting = true },
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        results.Count.ShouldBe(2);

        var destFile1 = Path.Join(destDir, "file1.txt");
        var destFile2 = Path.Join(destDir, "file2.txt");

        File.Exists(destFile1).ShouldBeTrue();
        File.Exists(destFile2).ShouldBeTrue();

        var content1 = await File.ReadAllTextAsync(destFile1, TestContext.Current.CancellationToken);
        var content2 = await File.ReadAllTextAsync(destFile2, TestContext.Current.CancellationToken);

        content1.ShouldBe("HELLO");
        content2.ShouldBe("WORLD");
    }

    [Fact]
    public async Task CopyDirectoryFilesParallelAsync_WithMultipleFiles_ShouldCopyAll()
    {
        // Arrange
        var sourceDir = Path.Join(TestDirectory, "copy_source");
        var destDir = Path.Join(TestDirectory, "copy_dest");

        Directory.CreateDirectory(sourceDir);
        Directory.CreateDirectory(destDir);

        var file1 = Path.Join(sourceDir, "copy1.txt");
        var file2 = Path.Join(sourceDir, "copy2.txt");

        await File.WriteAllTextAsync(file1, "Copy 1", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(file2, "Copy 2", TestContext.Current.CancellationToken);

        // Act
        var results = await DirectoryParallelExtensions.CopyDirectoryFilesParallelAsync(
            sourceDir,
            destDir,
            options: new() { OverwriteExisting = true },
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        results.Count.ShouldBe(2);

        var destFile1 = Path.Join(destDir, "copy1.txt");
        var destFile2 = Path.Join(destDir, "copy2.txt");

        File.Exists(destFile1).ShouldBeTrue();
        File.Exists(destFile2).ShouldBeTrue();

        var content1 = await File.ReadAllTextAsync(destFile1, TestContext.Current.CancellationToken);
        var content2 = await File.ReadAllTextAsync(destFile2, TestContext.Current.CancellationToken);

        content1.ShouldBe("Copy 1");
        content2.ShouldBe("Copy 2");
    }

    [Fact]
    public async Task DeleteDirectoryFilesParallelAsync_WithMatchingPattern_ShouldDeleteMatchingFiles()
    {
        // Arrange
        var file1 = Path.Join(TestDirectory, "delete1.txt");
        var file2 = Path.Join(TestDirectory, "delete2.txt");
        var file3 = Path.Join(TestDirectory, "keep.csv");

        await File.WriteAllTextAsync(file1, "Delete 1", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(file2, "Delete 2", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(file3, "Keep this", TestContext.Current.CancellationToken);

        // Act
        var results = await DirectoryParallelExtensions.DeleteDirectoryFilesParallelAsync(
            TestDirectory,
            "*.txt",
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        results.Count.ShouldBe(2);

        File.Exists(file1).ShouldBeFalse();
        File.Exists(file2).ShouldBeFalse();
        File.Exists(file3).ShouldBeTrue(); // CSV file should not be deleted
    }

    [Fact]
    public async Task ProcessMultipleDirectoriesParallelAsync_WithMultipleDirectories_ShouldProcessAllFiles()
    {
        // Arrange
        var dir1 = Path.Join(TestDirectory, "dir1");
        var dir2 = Path.Join(TestDirectory, "dir2");

        Directory.CreateDirectory(dir1);
        Directory.CreateDirectory(dir2);

        var file1 = Path.Join(dir1, "file1.txt");
        var file2 = Path.Join(dir2, "file2.txt");

        await File.WriteAllTextAsync(file1, "Dir1 Content", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(file2, "Dir2 Content", TestContext.Current.CancellationToken);

        var directories = new[] { dir1, dir2 };

        // Act
        var results = await directories.ProcessMultipleDirectoriesParallelAsync(
            "*.txt",
            static async (path, ct) =>
            {
                var content = await File.ReadAllTextAsync(path, ct);
                return content.Length;
            },
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        results.Count.ShouldBe(2);
        results.ShouldContain(12); // "Dir1 Content".Length
        results.ShouldContain(12); // "Dir2 Content".Length
    }

    [Fact]
    public async Task ProcessMultipleDirectoriesParallelAsync_WithNonExistentDirectory_ShouldSkipNonExistent()
    {
        // Arrange
        var existingDir = Path.Join(TestDirectory, "existing");
        var nonExistentDir = Path.Join(TestDirectory, "nonexistent");

        Directory.CreateDirectory(existingDir);

        var file = Path.Join(existingDir, "file.txt");
        await File.WriteAllTextAsync(file, "Content", TestContext.Current.CancellationToken);

        var directories = new[] { existingDir, nonExistentDir };

        // Act
        var results = await directories.ProcessMultipleDirectoriesParallelAsync(
            "*.txt",
            static async (path, ct) =>
            {
                var content = await File.ReadAllTextAsync(path, ct);
                return content;
            },
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        results.Count.ShouldBe(1);
        results.ShouldContain("Content");
    }

    [Fact]
    public async Task ProcessFilesParallelAsync_WithCallbacks_ShouldInvokeCallbacks()
    {
        // Arrange
        var file = Path.Join(TestDirectory, "callback.txt");
        await File.WriteAllTextAsync(file, "Callback test", TestContext.Current.CancellationToken);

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
        await new[] { file }.ProcessFilesParallelAsync(static (path, _) => ValueTask.FromResult(path),
            options,
            TestContext.Current.CancellationToken);

        // Assert
        startCalled.ShouldBeTrue();
        completeCalled.ShouldBeTrue();
    }

    [Fact]
    public async Task CopyDirectoryFilesParallelAsync_WithSubdirectories_ShouldPreserveStructure()
    {
        // Arrange
        var sourceDir = Path.Join(TestDirectory, "source_nested");
        var destDir = Path.Join(TestDirectory, "dest_nested");
        var subDir = Path.Join(sourceDir, "sub_dir");

        Directory.CreateDirectory(sourceDir);
        Directory.CreateDirectory(subDir);
        Directory.CreateDirectory(destDir);

        var rootFile = Path.Join(sourceDir, "root.txt");
        var nestedFile = Path.Join(subDir, "nested.txt");

        await File.WriteAllTextAsync(rootFile, "Root content", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(nestedFile, "Nested content", TestContext.Current.CancellationToken);

        // Act
        var results = await DirectoryParallelExtensions.CopyDirectoryFilesParallelAsync(
            sourceDir,
            destDir,
            searchOption: SearchOption.AllDirectories,
            options: new() { OverwriteExisting = true },
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        results.Count.ShouldBe(2);

        var destRootFile = Path.Join(destDir, "root.txt");
        var destNestedFile = Path.Join(destDir, "sub_dir", "nested.txt");

        File.Exists(destRootFile).ShouldBeTrue();
        File.Exists(destNestedFile).ShouldBeTrue();

        var rootContent = await File.ReadAllTextAsync(destRootFile, TestContext.Current.CancellationToken);
        var nestedContent = await File.ReadAllTextAsync(destNestedFile, TestContext.Current.CancellationToken);

        rootContent.ShouldBe("Root content");
        nestedContent.ShouldBe("Nested content");
    }

    [Fact]
    public async Task ProcessFilesParallelAsync_WhenProcessFuncDeletesFile_ShouldSucceedAndReportZeroBytes()
    {
        var path = Path.Join(TestDirectory, "consumed.txt");
        await File.WriteAllTextAsync(path, "content", TestContext.Current.CancellationToken);
        long? reported = null;
        var options = new FileOperationOptions
        {
            OnFileCompleteAsync = (_, result) =>
            {
                reported = result.BytesProcessed;
                return ValueTask.CompletedTask;
            }
        };

        var results = await new[] { path }.ProcessFilesParallelAsync(static (file, _) =>
            {
                File.Delete(file);
                return ValueTask.FromResult(1);
            },
            options,
            TestContext.Current.CancellationToken);

        results.ShouldBe([1]);
        reported.ShouldBe(0);
    }

    [Fact]
    public async Task ProcessFilesParallelAsync_OnFileCompleteThrows_ShouldNotProcessFileAgain()
    {
        var path = Path.Join(TestDirectory, "complete-throws.txt");
        await File.WriteAllTextAsync(path, "content", TestContext.Current.CancellationToken);
        var processed = 0;
        var options = new FileOperationOptions
        {
            OnFileCompleteAsync = static (_, _) => throw new IOException("callback"),
            ParallelOptions = new() { MaxRetries = 2, BaseDelay = TimeSpan.FromMilliseconds(1), IsTransient = static _ => true }
        };

        var exception = await Should.ThrowAsync<IOException>(() => new[] { path }.ProcessFilesParallelAsync(
            (_, _) => ValueTask.FromResult(++processed),
            options,
            TestContext.Current.CancellationToken));

        exception.Message.ShouldBe("callback");
        processed.ShouldBe(1);
    }
}
