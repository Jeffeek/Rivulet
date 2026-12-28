using System.Collections;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using Rivulet.Base.Tests;

namespace Rivulet.Sql.Tests;

[SuppressMessage("ReSharper", "AccessToDisposedClosure")]
public sealed class SqlBulkExtensionsTests
{
    [Fact]
    public async Task BulkInsertAsync_WithValidItems_ShouldInsertAllBatches()
    {
        var items = Enumerable.Range(1, 2500).Select(static i => new { Id = i, Name = $"User{i}" }).ToList();
        var totalAffectedRows = 0;

        var result = await items.BulkInsertAsync(
            () => new TestDbConnection(executeNonQueryFunc: cmd =>
            {
                var batchSize = cmd.CommandText.Split(';', StringSplitOptions.RemoveEmptyEntries).Length;
                totalAffectedRows += batchSize;
                return batchSize;
            }),
            static async (batch, cmd, _) =>
            {
                cmd.CommandText = string.Join(";",
                    batch.Select(static item =>
                        $"INSERT INTO Users (Id, Name) VALUES ({item.Id}, '{item.Name}')"));
                await Task.CompletedTask;
            },
            new() { BatchSize = 1000 },
            cancellationToken: TestContext.Current.CancellationToken);

        result.ShouldBeGreaterThan(0);
        totalAffectedRows.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task BulkInsertAsync_WithNullItems_ShouldThrowArgumentNullException()
    {
        IEnumerable<object> items = null!;

        await Assert.ThrowsAsync<ArgumentNullException>(async () => await items.BulkInsertAsync(
            static () => new TestDbConnection(),
            static (_, _, _) => ValueTask.CompletedTask,
            cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task BulkInsertAsync_WithNullConnectionFactory_ShouldThrowArgumentNullException()
    {
        var items = new[] { 1, 2, 3 };

        await Assert.ThrowsAsync<ArgumentNullException>(async () => await items.BulkInsertAsync(
            null!,
            static (_, _, _) => ValueTask.CompletedTask,
            cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task BulkInsertAsync_WithNullCommandBuilder_ShouldThrowArgumentNullException()
    {
        var items = new[] { 1, 2, 3 };

        await Assert.ThrowsAsync<ArgumentNullException>(async () => await items.BulkInsertAsync(
            static () => new TestDbConnection(),
            null!,
            cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task BulkUpdateAsync_WithValidItems_ShouldUpdateAllBatches()
    {
        var items = Enumerable.Range(1, 1500).Select(static i => new { Id = i, Name = $"UpdatedUser{i}" }).ToList();
        var batchesExecuted = 0;

        var result = await items.BulkUpdateAsync(
            () => new TestDbConnection(executeNonQueryFunc: _ =>
            {
                Interlocked.Increment(ref batchesExecuted);
                return 500;
            }),
            static async (batch, cmd, _) =>
            {
                cmd.CommandText = string.Join(";",
                    batch.Select(static item =>
                        $"UPDATE Users SET Name = '{item.Name}' WHERE Id = {item.Id}"));
                await Task.CompletedTask;
            },
            new() { BatchSize = 500 },
            cancellationToken: TestContext.Current.CancellationToken);

        result.ShouldBe(1500);
        batchesExecuted.ShouldBe(3);
    }

    [Fact]
    public async Task BulkDeleteAsync_WithValidItems_ShouldDeleteAllBatches()
    {
        var ids = Enumerable.Range(1, 2000).ToList();
        var result = await ids.BulkDeleteAsync(static () => new TestDbConnection(executeNonQueryFunc: static _ => 1000),
            static async (batch, cmd, _) =>
            {
                cmd.CommandText = $"DELETE FROM Users WHERE Id IN ({string.Join(",", batch)})";
                await Task.CompletedTask;
            },
            new() { BatchSize = 1000 },
            cancellationToken: TestContext.Current.CancellationToken);

        result.ShouldBe(2000);
    }

    [Fact]
    public async Task BulkInsertAsync_WithTransactions_ShouldUseTransactions()
    {
        var items = Enumerable.Range(1, 100).ToList();
        TestDbTransaction? capturedTransaction = null;

        var result = await items.BulkInsertAsync(
            () =>
            {
                var conn = new TestDbConnection(executeNonQueryFunc: cmd =>
                {
                    capturedTransaction = cmd.Transaction as TestDbTransaction;
                    return 100;
                });
                return conn;
            },
            static async (_, cmd, _) =>
            {
                cmd.CommandText = "INSERT INTO Users (Id) VALUES (...)";
                await Task.CompletedTask;
            },
            new() { UseTransaction = true, BatchSize = 100 },
            cancellationToken: TestContext.Current.CancellationToken);

        result.ShouldBe(100);
        capturedTransaction.ShouldNotBeNull();
        capturedTransaction!.IsCommitted.ShouldBeTrue();
    }

    [Fact]
    public async Task BulkInsertAsync_WithTransactionAndError_ShouldRollback()
    {
        var items = Enumerable.Range(1, 100).ToList();
        TestDbTransaction? capturedTransaction = null;

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await items.BulkInsertAsync(
                () =>
                {
                    var conn = new TestDbConnection(executeNonQueryFunc: cmd =>
                    {
                        capturedTransaction = cmd.Transaction as TestDbTransaction;
                        throw new InvalidOperationException("Insert failed");
                    });
                    return conn;
                },
                static async (_, cmd, _) =>
                {
                    cmd.CommandText = "INSERT INTO Users (Id) VALUES (...)";
                    await Task.CompletedTask;
                },
                new()
                {
                    UseTransaction = true, BatchSize = 100,
                    SqlOptions = new() { ParallelOptions = new() { MaxRetries = 0 } }
                },
                cancellationToken: TestContext.Current.CancellationToken));

        capturedTransaction.ShouldNotBeNull();
        capturedTransaction!.IsRolledBack.ShouldBeTrue();
    }

    [Fact]
    public async Task BulkInsertAsync_WithBatchCallbacks_ShouldInvokeCallbacks()
    {
        var items = Enumerable.Range(1, 300).ToList();
        var batchStarted = new List<int>();
        var batchCompleted = new List<int>();
        var lockObj = new object();

        var result = await items.BulkInsertAsync(
            static () => new TestDbConnection(executeNonQueryFunc: static _ => 100),
            static async (_, cmd, _) =>
            {
                cmd.CommandText = "INSERT INTO Users (Id) VALUES (...)";
                await Task.CompletedTask;
            },
            new()
            {
                BatchSize = 100,
                OnBatchStartAsync = (_, batchNum) =>
                {
                    lock (lockObj) batchStarted.Add(batchNum);

                    return ValueTask.CompletedTask;
                },
                OnBatchCompleteAsync = (_, batchNum, _) =>
                {
                    lock (lockObj) batchCompleted.Add(batchNum);

                    return ValueTask.CompletedTask;
                }
            },
            cancellationToken: TestContext.Current.CancellationToken);

        result.ShouldBe(300);
        batchStarted.Count.ShouldBe(3);
        batchCompleted.Count.ShouldBe(3);
        batchStarted.ShouldContain(0);
        batchStarted.ShouldContain(1);
        batchStarted.ShouldContain(2);
        batchCompleted.ShouldContain(0);
        batchCompleted.ShouldContain(1);
        batchCompleted.ShouldContain(2);
    }

    [Fact]
    public async Task BulkInsertAsync_WithBatchError_ShouldInvokeErrorCallback()
    {
        var items = Enumerable.Range(1, 100).ToList();
        var errorBatchNumber = -1;
        Exception? errorException = null;

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await items.BulkInsertAsync(static () =>
                    new TestDbConnection(executeNonQueryFunc: static _ =>
                        throw new InvalidOperationException("Batch failed")),
                static async (_, cmd, _) =>
                {
                    cmd.CommandText = "INSERT INTO Users (Id) VALUES (...)";
                    await Task.CompletedTask;
                },
                new()
                {
                    BatchSize = 100,
                    OnBatchErrorAsync = (_, batchNum, ex) =>
                    {
                        errorBatchNumber = batchNum;
                        errorException = ex;
                        return ValueTask.CompletedTask;
                    },
                    SqlOptions = new() { ParallelOptions = new() { MaxRetries = 0 } }
                },
                cancellationToken: TestContext.Current.CancellationToken));

        errorBatchNumber.ShouldBe(0);
        errorException.ShouldNotBeNull();
        errorException.ShouldBeOfType<InvalidOperationException>();
    }

    [Fact]
    public async Task BulkInsertAsync_WithCustomBatchSize_ShouldCreateCorrectNumberOfBatches()
    {
        var items = Enumerable.Range(1, 2500).ToList();
        var batchesExecuted = 0;

        var result = await items.BulkInsertAsync(
            () => new TestDbConnection(executeNonQueryFunc: _ =>
            {
                Interlocked.Increment(ref batchesExecuted);
                return 250;
            }),
            static async (_, cmd, _) =>
            {
                cmd.CommandText = "INSERT INTO Users (Id) VALUES (...)";
                await Task.CompletedTask;
            },
            new() { BatchSize = 250 },
            cancellationToken: TestContext.Current.CancellationToken);

        result.ShouldBeGreaterThan(0);
        batchesExecuted.ShouldBe(10);
    }

    [Fact]
    public async Task BulkInsertAsync_WithParallelExecution_ShouldRespectConcurrency()
    {
        var items = Enumerable.Range(1, 2000).ToList();
        var maxConcurrent = 0;
        var currentConcurrent = 0;
        var lockObj = new object();

        var result = await items.BulkInsertAsync(
            () => new TestDbConnection(executeNonQueryFunc: _ =>
            {
                lock (lockObj)
                {
                    currentConcurrent++;
                    maxConcurrent = Math.Max(maxConcurrent, currentConcurrent);
                }

                Task.Delay(50, TestContext.Current.CancellationToken).Wait();

                lock (lockObj) currentConcurrent--;

                return 500;
            }),
            static async (_, cmd, _) =>
            {
                cmd.CommandText = "INSERT INTO Users (Id) VALUES (...)";
                await Task.CompletedTask;
            },
            new() { BatchSize = 500, SqlOptions = new() { ParallelOptions = new() { MaxDegreeOfParallelism = 3 } } },
            cancellationToken: TestContext.Current.CancellationToken);

        result.ShouldBeGreaterThan(0);
        maxConcurrent.ShouldBeLessThanOrEqualTo(3);
    }

    [Fact]
    public async Task BulkInsertAsync_WithIsolationLevel_ShouldUseCorrectIsolation()
    {
        var items = Enumerable.Range(1, 100).ToList();
        IsolationLevel? capturedIsolationLevel = null;

        var result = await items.BulkInsertAsync(
            () =>
            {
                var conn = new TestDbConnection(executeNonQueryFunc: cmd =>
                {
                    capturedIsolationLevel = (cmd.Transaction as TestDbTransaction)?.IsolationLevel;
                    return 100;
                });
                return conn;
            },
            static async (_, cmd, _) =>
            {
                cmd.CommandText = "INSERT INTO Users (Id) VALUES (...)";
                await Task.CompletedTask;
            },
            new()
            {
                UseTransaction = true, BatchSize = 100,
                SqlOptions = new() { IsolationLevel = IsolationLevel.Serializable }
            },
            cancellationToken: TestContext.Current.CancellationToken);

        result.ShouldBe(100);
        capturedIsolationLevel.ShouldBe(IsolationLevel.Serializable);
    }

    [Fact]
    public async Task BulkUpdateAsync_WithRetryOnTransientError_ShouldRetry()
    {
        var items = Enumerable.Range(1, 100).ToList();
        var attemptCount = 0;

        var result = await items.BulkUpdateAsync(
            () => new TestDbConnection(executeNonQueryFunc: _ =>
            {
                attemptCount++;
                return attemptCount < 2 ? throw new TimeoutException("Timeout occurred") : 100;
            }),
            static async (_, cmd, _) =>
            {
                cmd.CommandText = "UPDATE Users SET Name = 'Updated'";
                await Task.CompletedTask;
            },
            new()
            {
                BatchSize = 100,
                SqlOptions = new()
                    { ParallelOptions = new() { MaxRetries = 3, BaseDelay = TimeSpan.FromMilliseconds(10) } }
            },
            cancellationToken: TestContext.Current.CancellationToken);

        attemptCount.ShouldBe(2);
        result.ShouldBe(100);
    }

    [Fact]
    public async Task BulkInsertAsync_WithCancellation_ShouldThrowOperationCanceledException()
    {
        var items = Enumerable.Range(1, 10000).ToList();
        using var cts = new CancellationTokenSource();

        cts.CancelAfter(50);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await items.BulkInsertAsync(
            () => new TestDbConnection(executeNonQueryFunc: _ =>
            {
                Task.Delay(200, cts.Token).Wait(cts.Token);
                return 1000;
            }),
            static async (_, cmd, _) =>
            {
                cmd.CommandText = "INSERT INTO Users (Id) VALUES (...)";
                await Task.CompletedTask;
            },
            new() { BatchSize = 1000 },
            cts.Token));
    }

    [Fact]
    public async Task BulkInsertAsync_WithNullOptions_ShouldUseDefaultOptions()
    {
        var items = Enumerable.Range(1, 10).ToList();

        var result = await items.BulkInsertAsync(static () => new TestDbConnection(executeNonQueryFunc: static _ => 10),
            static async (_, cmd, _) =>
            {
                cmd.CommandText = "INSERT INTO Users (Id) VALUES (...)";
                await Task.CompletedTask;
            },
            cancellationToken: TestContext.Current.CancellationToken);

        result.ShouldBe(10);
    }

    [Fact]
    public async Task BulkUpdateAsync_WithNullOptions_ShouldUseDefaultOptions()
    {
        var items = Enumerable.Range(1, 10).ToList();

        var result = await items.BulkUpdateAsync(static () => new TestDbConnection(executeNonQueryFunc: static _ => 10),
            static async (_, cmd, _) =>
            {
                cmd.CommandText = "UPDATE Users SET Name = 'Updated'";
                await Task.CompletedTask;
            },
            cancellationToken: TestContext.Current.CancellationToken);

        result.ShouldBe(10);
    }

    [Fact]
    public async Task BulkDeleteAsync_WithNullOptions_ShouldUseDefaultOptions()
    {
        var items = Enumerable.Range(1, 10).ToList();

        var result = await items.BulkDeleteAsync(static () => new TestDbConnection(executeNonQueryFunc: static _ => 10),
            static async (_, cmd, _) =>
            {
                cmd.CommandText = "DELETE FROM Users WHERE Id IN (...)";
                await Task.CompletedTask;
            },
            cancellationToken: TestContext.Current.CancellationToken);

        result.ShouldBe(10);
    }

    [Fact]
    public async Task BulkInsertAsync_WithAutoManageConnection_ShouldCloseConnectionAfterBatch()
    {
        var items = Enumerable.Range(1, 10).ToList();
        TestDbConnection? capturedConnection = null;

        var result = await items.BulkInsertAsync(
            () =>
            {
                var conn = new TestDbConnection(executeNonQueryFunc: static _ => 10);
                capturedConnection = conn;
                return conn;
            },
            static async (_, cmd, _) =>
            {
                cmd.CommandText = "INSERT INTO Users (Id) VALUES (...)";
                await Task.CompletedTask;
            },
            new() { BatchSize = 10, SqlOptions = new() { AutoManageConnection = true } },
            cancellationToken: TestContext.Current.CancellationToken);

        result.ShouldBe(10);
        capturedConnection.ShouldNotBeNull();
        capturedConnection!.State.ShouldBe(ConnectionState.Closed);
    }

    [Fact]
    public async Task BulkInsertAsync_WithNonDbConnection_ShouldUseTaskRunFallback()
    {
        var items = Enumerable.Range(1, 10).ToList();
        var openCalled = false;

        var result = await items.BulkInsertAsync(
            () => new NonDbConnectionMock(() => openCalled = true, static () => 10),
            static async (_, cmd, _) =>
            {
                cmd.CommandText = "INSERT INTO Users (Id) VALUES (...)";
                await Task.CompletedTask;
            },
            new() { BatchSize = 10 },
            cancellationToken: TestContext.Current.CancellationToken);

        result.ShouldBe(10);
        openCalled.ShouldBeTrue();
    }

    [Fact]
    public async Task BulkInsertAsync_WithNonDbCommand_ShouldUseTaskRunFallback()
    {
        var items = Enumerable.Range(1, 10).ToList();
        var executeNonQueryCalled = false;

        var result = await items.BulkInsertAsync(
            () => new NonDbConnectionWithNonDbCommandMock(() =>
            {
                executeNonQueryCalled = true;
                return 10;
            }),
            static async (_, cmd, _) =>
            {
                cmd.CommandText = "INSERT INTO Users (Id) VALUES (...)";
                await Task.CompletedTask;
            },
            new() { BatchSize = 10 },
            cancellationToken: TestContext.Current.CancellationToken);

        result.ShouldBe(10);
        executeNonQueryCalled.ShouldBeTrue();
    }

    [Fact]
    public async Task BulkInsertAsync_WithAutoManageConnectionFalse_ShouldLeaveSharedConnectionOpen()
    {
        await using var connection = new TestDbConnection(executeNonQueryFunc: static _ => 1);
        connection.Open();

        var result = await new[] { 1, 2 }.BulkInsertAsync(
            () => connection,
            static (_, _, _) => ValueTask.CompletedTask,
            new()
            {
                BatchSize = 1,
                SqlOptions = new() { AutoManageConnection = false, ParallelOptions = new() { MaxDegreeOfParallelism = 1 } }
            },
            cancellationToken: TestContext.Current.CancellationToken);

        result.ShouldBe(2);
        connection.State.ShouldBe(ConnectionState.Open);
    }

    [
        Theory,
        InlineData(true),
        InlineData(false)
    ]
    public async Task BulkInsertAsync_WhenBatchCompleteCallbackThrows_ShouldNotRetryRollbackOrReportBatchError(bool useTransaction)
    {
        var executions = 0;
        var batchErrors = 0;
        TestDbTransaction? transaction = null;
        var failure = new TimeoutException("callback failed");

        var thrown = await Assert.ThrowsAsync<TimeoutException>(() => new[] { 1 }.BulkInsertAsync(
            () => new TestDbConnection(executeNonQueryFunc: cmd =>
            {
                transaction = cmd.Transaction as TestDbTransaction;
                return ++executions;
            }),
            static (_, _, _) => ValueTask.CompletedTask,
            new()
            {
                UseTransaction = useTransaction,
                SqlOptions = new() { ParallelOptions = new() { IsTransient = static _ => true, BaseDelay = TimeSpan.FromMilliseconds(1) } },
                OnBatchCompleteAsync = (_, _, _) => throw failure,
                OnBatchErrorAsync = (_, _, _) =>
                {
                    batchErrors++;
                    return ValueTask.CompletedTask;
                }
            },
            TestContext.Current.CancellationToken));

        thrown.ShouldBeSameAs(failure);
        executions.ShouldBe(1);
        batchErrors.ShouldBe(0);
        transaction?.IsRolledBack.ShouldBeFalse();
    }

    [Fact]
    public async Task BulkInsertAsync_WhenRollbackThrows_ShouldKeepOriginalExceptionAndRetry()
    {
        var attempts = 0;
        var failure = new TimeoutException("insert failed");
        Exception? reported = null;

        var result = await new[] { 1 }.BulkInsertAsync(
            () => new NonDbConnectionMock(static () => { },
                () => ++attempts == 1 ? throw failure : 1,
                new FailingRollbackTransaction()),
            static (_, _, _) => ValueTask.CompletedTask,
            new()
            {
                SqlOptions = new() { ParallelOptions = new() { BaseDelay = TimeSpan.FromMilliseconds(1) } },
                OnBatchErrorAsync = (_, _, ex) =>
                {
                    reported = ex;
                    return ValueTask.CompletedTask;
                }
            },
            TestContext.Current.CancellationToken);

        result.ShouldBe(1);
        attempts.ShouldBe(2);
        reported.ShouldBeSameAs(failure);
    }

    // Mock IDbConnection that does NOT extend DbConnection
    private sealed class NonDbConnectionMock(
        Action onOpen,
        Func<int> executeNonQueryFunc,
        IDbTransaction? transaction = null
    ) : IDbConnection
    {
        [AllowNull]
        public string ConnectionString { get; set; } = string.Empty;

        public int ConnectionTimeout => 30;
        public string Database => "TestDB";
        public ConnectionState State { get; private set; } = ConnectionState.Closed;

        public void Open()
        {
            State = ConnectionState.Open;
            onOpen();
        }

        public void Close() => State = ConnectionState.Closed;

        public IDbTransaction BeginTransaction() => transaction ?? new NonDbTransactionMock();
        public IDbTransaction BeginTransaction(IsolationLevel il) => BeginTransaction();
        public void ChangeDatabase(string databaseName) { }

        public IDbCommand CreateCommand() => new NonDbCommandMock(executeNonQueryFunc);

        public void Dispose() => State = ConnectionState.Closed;
    }

    // Mock IDbCommand that does NOT extend DbCommand
    private sealed class NonDbCommandMock(Func<int> executeNonQueryFunc) : IDbCommand
    {
        [AllowNull]
        public string CommandText { get; set; } = string.Empty;

        public int CommandTimeout { get; set; }
        public CommandType CommandType { get; set; }
        public IDbConnection? Connection { get; set; }
        public IDataParameterCollection Parameters { get; } = new NonDbParameterCollectionMock();
        public IDbTransaction? Transaction { get; set; }
        public UpdateRowSource UpdatedRowSource { get; set; }

        public int ExecuteNonQuery() => executeNonQueryFunc();
        public IDataReader ExecuteReader() => throw new NotImplementedException();
        public IDataReader ExecuteReader(CommandBehavior behavior) => throw new NotImplementedException();
        public object ExecuteScalar() => throw new NotImplementedException();
        public void Cancel() { }
        public IDbDataParameter CreateParameter() => throw new NotImplementedException();
        public void Prepare() { }
        public void Dispose() { }
    }

    private sealed class NonDbTransactionMock : IDbTransaction
    {
        public IDbConnection? Connection => null;
        public IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;
        public void Commit() { }
        public void Rollback() { }
        public void Dispose() { }
    }

    private sealed class FailingRollbackTransaction : IDbTransaction
    {
        public IDbConnection? Connection => null;
        public IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;
        public void Commit() { }
        public void Rollback() => throw new InvalidOperationException("Transaction already ended");
        public void Dispose() { }
    }

    private sealed class NonDbParameterCollectionMock : IDataParameterCollection
    {
        private readonly List<object?> _items = [];

        public object this[string parameterName]
        {
            get => throw new NotImplementedException();
            set => throw new NotImplementedException();
        }

        public object? this[int index]
        {
            get => _items[index];
            set => _items[index] = value;
        }

        public bool IsFixedSize => false;
        public bool IsReadOnly => false;
        public int Count => _items.Count;
        public bool IsSynchronized => false;
        public object SyncRoot => this;

        public int Add(object? value)
        {
            _items.Add(value);
            return _items.Count - 1;
        }

        public void Clear() => _items.Clear();
        public bool Contains(object? value) => _items.Contains(value);
        public bool Contains(string parameterName) => throw new NotImplementedException();
        public void CopyTo(Array array, int index) => throw new NotImplementedException();
        IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();
        public int IndexOf(object? value) => _items.IndexOf(value);
        public int IndexOf(string parameterName) => throw new NotImplementedException();
        public void Insert(int index, object? value) => _items.Insert(index, value);
        public void Remove(object? value) => _items.Remove(value);
        public void RemoveAt(int index) => _items.RemoveAt(index);
        public void RemoveAt(string parameterName) => throw new NotImplementedException();
    }

    // Mock that uses NonDbCommandMock for testing
    private sealed class NonDbConnectionWithNonDbCommandMock(Func<int> executeNonQueryFunc) : IDbConnection
    {
        [AllowNull]
        public string ConnectionString { get; set; } = string.Empty;

        public int ConnectionTimeout => 30;
        public string Database => "TestDB";
        public ConnectionState State { get; private set; } = ConnectionState.Closed;

        public void Open() => State = ConnectionState.Open;
        public void Close() => State = ConnectionState.Closed;
        public IDbTransaction BeginTransaction() => new NonDbTransactionMock();
        public IDbTransaction BeginTransaction(IsolationLevel il) => new NonDbTransactionMock();
        public void ChangeDatabase(string databaseName) { }
        public IDbCommand CreateCommand() => new NonDbCommandMock(executeNonQueryFunc);
        public void Dispose() => State = ConnectionState.Closed;
    }
}
