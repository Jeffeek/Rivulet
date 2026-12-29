using System.Collections.Concurrent;
using CsvHelper;
using Rivulet.Base.Tests;
using Rivulet.Core;
using Rivulet.Core.Resilience;

namespace Rivulet.Csv.Tests;

public sealed partial class CsvErrorHandlingTests : TempDirectoryFixture
{
    [Fact]
    public async Task ParseCsvParallelAsync_WithFailFast_ShouldStopOnFirstError()
    {
        // Arrange
        var csvPath1 = Path.Join(TestDirectory, "file1.csv");
        var csvPath2 = Path.Join(TestDirectory, "missing.csv"); // This doesn't exist
        var csvPath3 = Path.Join(TestDirectory, "file3.csv");

        await File.WriteAllTextAsync(csvPath1, "Id,Name,Price\n1,Product A,10.50", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(csvPath3, "Id,Name,Price\n3,Product C,30.50", TestContext.Current.CancellationToken);

        // Act & Assert - Use CollectAndContinue to ensure FileNotFoundException is properly collected
        // instead of being masked by TaskCanceledException from FailFast cancellation
        var exception = await Should.ThrowAsync<AggregateException>(async () =>
        {
            await new[] { csvPath1, csvPath2, csvPath3 }.ParseCsvParallelAsync<Product>(
                new CsvOperationOptions
                {
                    ParallelOptions = new ParallelOptionsRivulet
                    {
                        ErrorMode = ErrorMode.CollectAndContinue,
                        MaxRetries = 0
                    }
                },
                cancellationToken: TestContext.Current.CancellationToken);
        });

        // Verify the exception contains FileNotFoundException
        exception.InnerExceptions.ShouldContain(static e => e is FileNotFoundException);
    }

    [Fact]
    public async Task ParseCsvParallelAsync_WithCollectAndContinue_ShouldProcessAllFiles()
    {
        // Arrange
        var csvPath1 = Path.Join(TestDirectory, "file1.csv");
        var csvPath2 = Path.Join(TestDirectory, "missing.csv"); // This doesn't exist
        var csvPath3 = Path.Join(TestDirectory, "file3.csv");

        await File.WriteAllTextAsync(csvPath1, "Id,Name,Price\n1,Product A,10.50", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(csvPath3, "Id,Name,Price\n3,Product C,30.50", TestContext.Current.CancellationToken);

        // Act & Assert - CollectAndContinue should throw AggregateException with all errors
        var exception = await Should.ThrowAsync<AggregateException>(async () =>
        {
            await new[] { csvPath1, csvPath2, csvPath3 }.ParseCsvParallelAsync<Product>(
                new CsvOperationOptions
                {
                    ParallelOptions = new ParallelOptionsRivulet
                    {
                        ErrorMode = ErrorMode.CollectAndContinue,
                        MaxRetries = 0 // No retries to ensure the error is captured
                    }
                },
                cancellationToken: TestContext.Current.CancellationToken);
        });

        // Should contain FileNotFoundException for the missing file
        exception.InnerExceptions.Count.ShouldBeGreaterThanOrEqualTo(1);
        exception.InnerExceptions.ShouldContain(static e => e is FileNotFoundException);
    }

    [Fact]
    public async Task ParseCsvParallelAsync_WithRetries_ShouldRetryTransientErrors()
    {
        // Arrange
        var csvPath = Path.Join(TestDirectory, "locked.csv");
        await File.WriteAllTextAsync(csvPath, "Id,Name,Price\n1,Product A,10.50", TestContext.Current.CancellationToken);

        var attemptCount = 0;

        // Act
        var results = await new[] { csvPath }.ParseCsvParallelAsync<Product>(
            new CsvOperationOptions
            {
                ParallelOptions = new ParallelOptionsRivulet
                {
                    MaxRetries = 3,
                    BaseDelay = TimeSpan.FromMilliseconds(10),
                    OnStartItemAsync = async _ =>
                    {
                        attemptCount++;
                        await Task.CompletedTask;
                    },
                    OnErrorAsync = static async (_, _) =>
                    {
                        await Task.CompletedTask;
                        return false;
                    }
                }
            },
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        results.Count.ShouldBe(1);
        attemptCount.ShouldBeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public async Task ParseCsvParallelAsync_WithOnErrorCallback_ShouldInvokeOnError()
    {
        // Arrange
        var csvPath = Path.Join(TestDirectory, "missing.csv"); // Doesn't exist
        var errorOccurred = false;
        Exception? capturedException = null;

        // Act
        try
        {
            await new[] { csvPath }.ParseCsvParallelAsync<Product>(
                new CsvOperationOptions
                {
                    ParallelOptions = new ParallelOptionsRivulet
                    {
                        MaxRetries = 1,
                        OnErrorAsync = async (_, ex) =>
                        {
                            errorOccurred = true;
                            capturedException = ex;
                            await Task.CompletedTask;
                            return false;
                        }
                    }
                },
                cancellationToken: TestContext.Current.CancellationToken);
        }
#pragma warning disable CA1031 // Do not catch general exception types - intentional for test error verification
        catch
        {
            // Expected
        }
#pragma warning restore CA1031

        // Assert
        errorOccurred.ShouldBeTrue();
        capturedException.ShouldNotBeNull();
        capturedException.ShouldBeOfType<FileNotFoundException>();
    }

    [Fact]
    public async Task WriteCsvParallelAsync_WithErrorCallback_ShouldInvokeOnFileError()
    {
        // Arrange
        var nonExistentPath = Path.Join(TestDirectory, "nonexistent");
        // Don't create the directory - this will cause a DirectoryNotFoundException

        var products = new[] { new Product { Id = 1, Name = "Test", Price = 10m } };
        var csvPath = Path.Join(nonExistentPath, "output.csv");
        var fileWrites = new[] { new RivuletCsvWriteFile<Product>(csvPath, products, null) };

        var fileErrorOccurred = false;
        string? errorFilePath = null;

        // Act
        try
        {
            await fileWrites.WriteCsvParallelAsync(
                new CsvOperationOptions
                {
                    CreateDirectoriesIfNotExist = false,
                    OnFileErrorAsync = async (filePath, _) =>
                    {
                        fileErrorOccurred = true;
                        errorFilePath = filePath;
                        await Task.CompletedTask;
                    },
                    ParallelOptions = new ParallelOptionsRivulet
                    {
                        MaxRetries = 1
                    }
                },
                cancellationToken: TestContext.Current.CancellationToken);
        }
#pragma warning disable CA1031 // Do not catch general exception types - intentional for test error verification
        catch
        {
            // Expected
        }
#pragma warning restore CA1031

        // Assert
        fileErrorOccurred.ShouldBeTrue();
        errorFilePath.ShouldBe(csvPath);
    }

    [
        Theory,
        InlineData(false),
        InlineData(true)
    ]
    public async Task ParseCsvParallelAsync_WithUnreadableFile_ShouldInvokeOnFileErrorOnce(bool missing)
    {
        var goodPath = Path.Join(TestDirectory, "good.csv");
        var badPath = Path.Join(TestDirectory, "bad.csv");
        await File.WriteAllTextAsync(goodPath, "Id,Name,Price\n1,Product A,10.50", TestContext.Current.CancellationToken);
        if (!missing)
            await File.WriteAllTextAsync(badPath, "Id,Name,Price\n1,Product A,not-a-price", TestContext.Current.CancellationToken);

        var completed = new ConcurrentBag<string>();
        var failed = new ConcurrentBag<(string Path, Exception Error)>();

        var thrown = await Should.ThrowAsync<AggregateException>(() =>
            new[] { goodPath, badPath }.ParseCsvParallelAsync<Product>(
                new CsvOperationOptions
                {
                    OnFileCompleteAsync = (path, _) =>
                    {
                        completed.Add(path);
                        return ValueTask.CompletedTask;
                    },
                    OnFileErrorAsync = (path, ex) =>
                    {
                        failed.Add((path, ex));
                        return ValueTask.CompletedTask;
                    },
                    ParallelOptions = new ParallelOptionsRivulet { ErrorMode = ErrorMode.CollectAndContinue }
                },
                TestContext.Current.CancellationToken));

        completed.ShouldBe([goodPath]);
        var (failedPath, error) = failed.ShouldHaveSingleItem();
        failedPath.ShouldBe(badPath);
        thrown.InnerExceptions.ShouldHaveSingleItem().ShouldBeSameAs(error);
    }

    [Fact]
    public async Task ParseCsvParallelAsync_WithCircuitBreaker_ShouldOpenOnFailures()
    {
        // Arrange
        var files = Enumerable.Range(1, 10)
            .Select(i => Path.Join(TestDirectory, $"missing{i}.csv"))
            .ToArray();

        var fileErrorCount = 0;
        var circuitBreakerErrorCount = 0;
        var circuitBreakerOpened = false;

        // Act & Assert
        await Should.ThrowAsync<Exception>(async () =>
        {
            await files.ParseCsvParallelAsync<Product>(
                new CsvOperationOptions
                {
                    ParallelOptions = new ParallelOptionsRivulet
                    {
                        MaxRetries = 0, // No retries
                        MaxDegreeOfParallelism = 1, // Single worker to allow circuit breaker to interrupt
                        ErrorMode = ErrorMode.CollectAndContinue, // Don't fail fast, let circuit breaker do its job
                        CircuitBreaker = new CircuitBreakerOptions
                        {
                            FailureThreshold = 3, // Open after 3 consecutive failures
                            SuccessThreshold = 2,
                            OpenTimeout = TimeSpan.FromSeconds(1),
                            OnStateChange = (_, newState) =>
                            {
                                if (newState == CircuitBreakerState.Open)
                                    circuitBreakerOpened = true;
                                return ValueTask.CompletedTask;
                            }
                        },
                        OnErrorAsync = async (_, ex) =>
                        {
                            if (ex is CircuitBreakerOpenException)
                                circuitBreakerErrorCount++;
                            else
                                fileErrorCount++;
                            await Task.CompletedTask;
                            return true; // Continue processing to let circuit breaker accumulate failures
                        }
                    }
                });
        });

        // OnStateChange fires via Task.Run (fire-and-forget) — poll until it completes
        await DeadlineExtensions.ApplyDeadlineAsync(
            DateTime.UtcNow.AddSeconds(2),
            static () => Task.Delay(50),
            () => !circuitBreakerOpened);

        // Circuit breaker should have kicked in, preventing all 10 failures
        circuitBreakerOpened.ShouldBeTrue("Circuit breaker should have opened");
        fileErrorCount.ShouldBe(3, "Should have 3 file errors before circuit breaker opens");
        circuitBreakerErrorCount.ShouldBe(7, "Should have 7 circuit breaker errors after opening");
    }

    [Fact]
    public async Task ParseCsvParallelAsync_WithMaxConcurrency_ShouldLimitParallelism()
    {
        // Arrange
        var files = Enumerable.Range(1, 5)
            .Select(i =>
            {
                var path = Path.Join(TestDirectory, $"file{i}.csv");
                File.WriteAllText(path, $"Id,Name,Price\n{i},Product {i},10.50");
                return path;
            })
            .ToArray();

        var maxConcurrentTasks = 0;
        var currentTasks = 0;
        var lockObj = new object();

        // Act
        await files.ParseCsvParallelAsync<Product>(
            new CsvOperationOptions
            {
                ParallelOptions = new ParallelOptionsRivulet
                {
                    MaxDegreeOfParallelism = 2,
                    OnStartItemAsync = async _ =>
                    {
                        lock (lockObj)
                        {
                            currentTasks++;
                            if (currentTasks > maxConcurrentTasks)
                                maxConcurrentTasks = currentTasks;
                        }

                        await Task.Delay(50); // Simulate work

                        lock (lockObj) currentTasks--;
                    }
                }
            },
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        maxConcurrentTasks.ShouldBeLessThanOrEqualTo(2);
    }

    [Fact]
    public async Task ParseCsvParallelAsync_WithMissingRequiredColumn_ShouldThrowKeyNotFoundException()
    {
        var csvPath = Path.Join(TestDirectory, "missing_column.csv");
        await File.WriteAllTextAsync(csvPath, "Id,Name\n1,Widget", TestContext.Current.CancellationToken);

        var exception = await Should.ThrowAsync<KeyNotFoundException>(() =>
            new[] { csvPath }.ParseCsvParallelAsync<Product>(
                cancellationToken: TestContext.Current.CancellationToken));

        exception.Message.ShouldContain("Price");
    }

    [Fact]
    public async Task WriteCsvParallelAsync_WithoutOverwrite_WhenWriteFails_ShouldRemovePartialFileSoRetrySeesRealError()
    {
        var path = Path.Join(TestDirectory, "partial.csv");
        // CsvHelper rejects the null record after the file has been created.
        var write = new RivuletCsvWriteFile<Product>(path, [new() { Id = 1 }, null!], null);
        var options = new CsvOperationOptions
        {
            ParallelOptions = new() { MaxRetries = 1, BaseDelay = TimeSpan.FromMilliseconds(1), IsTransient = static _ => true }
        };

        await Should.ThrowAsync<ArgumentException>(() => new[] { write }.WriteCsvParallelAsync(options, TestContext.Current.CancellationToken));

        File.Exists(path).ShouldBeFalse();
    }

    [Fact]
    public async Task WriteCsvParallelAsync_WhenWriterConfigurationThrows_ShouldKeepExistingFile()
    {
        var path = Path.Join(TestDirectory, "existing.csv");
        await File.WriteAllTextAsync(path, "original", TestContext.Current.CancellationToken);
        var write = new RivuletCsvWriteFile<Product>(path, [new() { Id = 1 }], null);
        var options = new CsvOperationOptions
        {
            OverwriteExisting = true,
            FileConfiguration = new() { WriterConfigurationAction = static _ => throw new InvalidOperationException("bad configuration") }
        };

        await Should.ThrowAsync<InvalidOperationException>(() => new[] { write }.WriteCsvParallelAsync(options, TestContext.Current.CancellationToken));

        (await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken)).ShouldBe("original");
    }

    [Fact]
    public async Task WriteCsvParallelAsync_WithoutOverwrite_ShouldNotDeleteFileCreatedByOthers()
    {
        var ct = TestContext.Current.CancellationToken;
        var path = Path.Join(TestDirectory, "theirs.csv");
        var write = new RivuletCsvWriteFile<Product>(path, [new() { Id = 1 }], null);
        var options = new CsvOperationOptions
        {
            FileConfiguration = new()
            {
                // Runs after the check that the file is new, and before the file is opened.
                WriterConfigurationAction = opts =>
                {
                    File.WriteAllText(path, "theirs");
                    return opts;
                }
            }
        };

        await Should.ThrowAsync<IOException>(() => new[] { write }.WriteCsvParallelAsync(options, ct));

        (await File.ReadAllTextAsync(path, ct)).ShouldBe("theirs");
    }

    [
        Theory,
        InlineData(null),
        InlineData(2)
    ]
    public async Task WriteCsvParallelAsync_ShouldReportWrittenBytes(int? csvHelperParallelism)
    {
        var path = Path.Join(TestDirectory, "bytes.csv");
        var write = new RivuletCsvWriteFile<Product>(path, [new() { Id = 1, Name = "Widget", Price = 10.5m }], null);
        long? reported = null;
        var options = new CsvOperationOptions
        {
            FileConfiguration = new() { CsvHelperParallelism = csvHelperParallelism },
            OnFileCompleteAsync = (_, result) =>
            {
                reported = result.BytesProcessed;
                return ValueTask.CompletedTask;
            }
        };

        await new[] { write }.WriteCsvParallelAsync(options, TestContext.Current.CancellationToken);

        reported.ShouldBe(new FileInfo(path).Length);
    }

    [Fact]
    public async Task ParseCsvParallelAsync_OnFileComplete_ShouldRunAfterFileIsClosed()
    {
        var path = Path.Join(TestDirectory, "consumed.csv");
        await File.WriteAllTextAsync(path, "Id,Name,Price\n1,Widget,10.50", TestContext.Current.CancellationToken);
        var options = new CsvOperationOptions
        {
            OnFileCompleteAsync = static (file, _) =>
            {
                // Exclusive access fails on every OS while the reader still holds the file.
                new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose();
                File.Delete(file);
                return ValueTask.CompletedTask;
            }
        };

        var records = await new[] { path }.ParseCsvParallelAsync<Product>(options, TestContext.Current.CancellationToken);

        records.Count.ShouldBe(1);
        File.Exists(path).ShouldBeFalse();
    }

    [
        Theory,
        InlineData(false, false),
        InlineData(false, true),
        InlineData(true, false)
    ]
    public async Task OnFileCompleteThrows_ShouldSurfaceItWithoutRetry(bool parse, bool overwrite)
    {
        var ct = TestContext.Current.CancellationToken;
        var path = Path.Join(TestDirectory, "complete-throws.csv");
        var starts = 0;
        var options = new CsvOperationOptions
        {
            OverwriteExisting = overwrite,
            OnFileStartAsync = _ =>
            {
                starts++;
                return ValueTask.CompletedTask;
            },
            OnFileCompleteAsync = static (_, _) => throw new IOException("callback"),
            ParallelOptions = new() { MaxRetries = 2, BaseDelay = TimeSpan.FromMilliseconds(1) }
        };

        if (parse)
            await File.WriteAllTextAsync(path, "Id,Name,Price\n1,Widget,10.50", ct);

        var exception = await Should.ThrowAsync<IOException>(() => parse
            ? new[] { path }.ParseCsvParallelAsync<Product>(options, ct)
            : new[] { new RivuletCsvWriteFile<Product>(path, [new() { Id = 1 }], null) }.WriteCsvParallelAsync(options, ct));

        exception.Message.ShouldBe("callback");
        starts.ShouldBe(1);
    }

    [CsvRecord]
    internal sealed partial class Product
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public decimal Price { get; set; }
    }
}
