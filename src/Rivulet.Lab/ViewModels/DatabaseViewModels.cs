using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rivulet.Core;
using Rivulet.Lab.Models;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public sealed record DbErrorRow(string Key, string Exception, string Detail);

public sealed record MappingRow(string Source, string Destination);

public sealed class SqlPoolSlot
{
    public bool IsActive { get; init; }
    public bool IsIdle => !IsActive;
}

public sealed class SqlStatementRow
{
    public string Key { get; init; } = string.Empty;
    public string Command { get; init; } = string.Empty;
    public string DurationText { get; init; } = string.Empty;
    public string Connection { get; init; } = string.Empty;
    public string Outcome { get; init; } = string.Empty;
    public string Kind { get; init; } = "ok";
    public bool IsOk => Kind == "ok";
    public bool IsWarn => Kind == "warn";
    public bool IsFail => Kind == "fail";
    public bool IsRun => Kind == "run";
    public bool IsQueued => Kind == "queued";
}

public sealed class ProviderBatchRow
{
    public string Label { get; init; } = string.Empty;
    public string TypeText { get; init; } = string.Empty;
    public string RowsText { get; init; } = string.Empty;
    public string ElapsedText { get; init; } = string.Empty;
    public string StateText { get; init; } = string.Empty;
    public string Kind { get; init; } = "queued";
    public bool IsOk => Kind == "ok";
    public bool IsRun => Kind == "run";
    public bool IsFail => Kind == "fail";
    public bool IsQueued => Kind == "queued";
}

public sealed class MySqlFileRow
{
    public string File { get; init; } = string.Empty;
    public string Rows { get; init; } = string.Empty;
    public string Size { get; init; } = string.Empty;
    public string State { get; init; } = string.Empty;
    public string Kind { get; init; } = "queued";
    public bool IsOk => Kind == "ok";
    public bool IsRun => Kind == "run";
    public bool IsFail => Kind == "fail";
    public bool IsQueued => Kind == "queued";
}

public sealed record FormatOptionRow(
    string Name,
    string Api,
    string Detail,
    bool IsCurrent
)
{
    public bool IsNotCurrent => !IsCurrent;
}

public sealed partial class SqlViewModel : DemoViewModelBase
{
    private int _tick;
    private long _rowsMaterialized;
    private double _latencySum;
    private int _latencyCount;
    private readonly HashSet<int> _emittedErrors = [];

    [ObservableProperty]
    private int _statements;
    [ObservableProperty]
    private int _selectedTab;
    [ObservableProperty]
    private string _mode = "Queries";
    [ObservableProperty]
    private string _provider = "SQLite";
    [ObservableProperty]
    private int _commandTimeout = 30;
    [ObservableProperty]
    private string _isolation = "ReadCommitted";
    [ObservableProperty]
    private bool _useTransaction = true;
    [ObservableProperty]
    private int _concurrency = 8;
    [ObservableProperty]
    private ErrorMode _errorMode = ErrorMode.CollectAndContinue;
    [ObservableProperty]
    private int _poolConnections;
    [ObservableProperty]
    private int _errors;
    [ObservableProperty]
    private double _rowsPerSecond;

    public override string PackageKey => "Sql";
    public override string PackageLabel => "Rivulet.Sql";
    public override string ScreenTitle => "Parallel ADO.NET queries, commands & bulk inserts";
    public override string ScreenSubtitle => "Connection-pool-aware parallel DbConnection execution against a real in-memory SQLite database with per-item retries.";

    // ReSharper disable once MemberCanBeMadeStatic.Global
    public int TotalStatements => 40;
    public string StatementsText => $"{Statements} / {TotalStatements}";
    public bool IsQueries => Mode == "Queries";
    public bool IsCommands => Mode == "Commands";
    public bool IsBulk => Mode == "Bulk";
    public bool HasErrors => Errors > 0;
    public bool HasNoErrors => Errors == 0;
    public string ThroughputText => string.Format(CultureInfo.InvariantCulture, "{0:0} rows/s", RowsPerSecond);
    public int PoolMax => Math.Clamp(Concurrency, 1, 32);
    public int Waiting => Statements > 0 && Statements < TotalStatements ? Math.Max(0, Math.Min(Concurrency, TotalStatements - Statements) - PoolConnections) : 0;
    public string PoolSummary => $"{PoolConnections}  {PoolMax} max · {Waiting} waiting";
    public string PoolLarge => $"Active {PoolConnections} /\nPool {PoolMax}";
    public string PoolCaption => $"{PoolMax} max · {Waiting} waiting";
    public string TimeoutCaption => $"{CommandTimeout} s timeout";
    public string WaitingText => $"Waiting: {Waiting}";
    public string RowsMaterializedText => _rowsMaterialized.ToString("N0", CultureInfo.InvariantCulture);
    public string LatencyText => _latencyCount > 0 ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} ms", _latencySum / _latencyCount) : "—";
    public string PoolTabSummary => $"Active {PoolConnections} · Idle {PoolMax - PoolConnections} · Waiting {Waiting} · Max pool size {PoolMax}";

    public string TableName => Provider switch
    {
        "SQL Server" => "SqlServerOrders",
        "PostgreSQL" => "PostgresOrders",
        "MySQL" => "MySqlOrders",
        _ => "Orders"
    };

    public string FlowQueryText => Mode switch
    {
        "Commands" => UseTransaction
            ? $"INSERT INTO {TableName} ... ON CONFLICT DO UPDATE (transactional)"
            : $"INSERT INTO {TableName} ...",
        "Bulk" => $"BulkInsert {TableName} · batches of 25 · UseTransaction={UseTransaction.ToString().ToLowerInvariant()}",
        _ => $"SELECT COUNT(*) FROM {TableName} WHERE CustomerId = @id"
    };

    public string ProviderBadge => Provider == "SQLite" ? "Microsoft.Data.Sqlite · in-memory" : $"{Provider} table mapping → SQLite in-memory";

    public ObservableCollection<DbErrorRow> ErrorRows { get; } = [];
    public ObservableCollection<SqlPoolSlot> PoolSlots { get; } = [];
    public ObservableCollection<SqlStatementRow> StatementsList { get; } = [];
    public ObservableCollection<SqlStatementRow> LaneRows { get; } = [];
    public IReadOnlyList<string> Providers { get; } = ["SQLite", "SQL Server", "PostgreSQL", "MySQL"];
    public IReadOnlyList<string> IsolationLevels { get; } = ["ReadCommitted", "ReadUncommitted", "RepeatableRead", "Serializable"];
    public IReadOnlyList<string> ErrorModes { get; } = ["CollectAndContinue", "FailFast", "BestEffort"];

    public string CodeSnippet
    {
        get
        {
            var query = Mode switch
            {
                "Commands" => CodeText.Lines(
                    "var commands = Enumerable.Range(1, 40).Select(i =>",
                    "{",
                    UseTransaction ? $"    var cmd = \"INSERT INTO {TableName} ... ON CONFLICT DO UPDATE\";" : $"    var cmd = \"INSERT INTO {TableName} ...\";",
                    "    return (cmd, (Action<IDbCommand>)(c => ConfigureParams(c, i)));",
                    "});",
                    "var affected = await commands.ExecuteCommandsParallelAsync(() => new SqliteConnection(cs), options, ct);"),
                "Bulk" => CodeText.Lines(
                    $"var bulk = new BulkOperationOptions {{ BatchSize = 25, UseTransaction = {UseTransaction.ToString().ToLowerInvariant()}, SqlOptions = options }};",
                    "var affected = await rows.BulkInsertAsync(() => new SqliteConnection(cs), BuildBatchCommand, bulk, ct);"),
                _ => CodeText.Lines(
                    $"var queries = Enumerable.Range(1, 40).Select(i => (\"SELECT COUNT(*) FROM {TableName} WHERE CustomerId = @id\", ConfigureId));",
                    "var results = await queries.ExecuteQueriesParallelAsync(() => new SqliteConnection(cs), ReadRow, options, ct);")
            };
            return CodeText.Lines(
                $"// Provider: {Provider} · Mode: {Mode} · real SQLite in-memory connection",
                "var options = new SqlOptions",
                "{",
                $"    CommandTimeout = {CommandTimeout},",
                $"    IsolationLevel = IsolationLevel.{Isolation},",
                "    AutoManageConnection = true,",
                "    ParallelOptions = new ParallelOptionsRivulet",
                "    {",
                $"        MaxDegreeOfParallelism = {Concurrency},",
                $"        ErrorMode = ErrorMode.{ErrorMode},",
                "        MaxRetries = 1, IsTransient = _ => true",
                "    }",
                "};",
                query);
        }
    }

    internal SqlViewModel() => OnReset();

    [RelayCommand]
    private void SetMode(string m) => Mode = m;

    // ReSharper disable UnusedParameterInPartialMethod
    partial void OnModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsQueries));
        OnPropertyChanged(nameof(IsCommands));
        OnPropertyChanged(nameof(IsBulk));
        OnPropertyChanged(nameof(FlowQueryText));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnProviderChanged(string value)
    {
        OnPropertyChanged(nameof(TableName));
        OnPropertyChanged(nameof(FlowQueryText));
        OnPropertyChanged(nameof(ProviderBadge));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnUseTransactionChanged(bool value)
    {
        OnPropertyChanged(nameof(FlowQueryText));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnIsolationChanged(string value) => OnPropertyChanged(nameof(CodeSnippet));

    partial void OnStatementsChanged(int value)
    {
        OnPropertyChanged(nameof(StatementsText));
        OnPropertyChanged(nameof(Waiting));
        OnPropertyChanged(nameof(WaitingText));
        OnPropertyChanged(nameof(PoolCaption));
        OnPropertyChanged(nameof(PoolSummary));
        OnPropertyChanged(nameof(PoolTabSummary));
    }

    partial void OnErrorsChanged(int value)
    {
        OnPropertyChanged(nameof(HasErrors));
        OnPropertyChanged(nameof(HasNoErrors));
    }

    partial void OnPoolConnectionsChanged(int value)
    {
        OnPropertyChanged(nameof(PoolSummary));
        OnPropertyChanged(nameof(PoolLarge));
        OnPropertyChanged(nameof(PoolTabSummary));
        OnPropertyChanged(nameof(PoolCaption));
        UpdatePoolSlots();
    }

    partial void OnCommandTimeoutChanged(int value)
    {
        OnPropertyChanged(nameof(TimeoutCaption));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnRowsPerSecondChanged(double value) => OnPropertyChanged(nameof(ThroughputText));
    partial void OnErrorModeChanged(ErrorMode value) => OnPropertyChanged(nameof(CodeSnippet));

    partial void OnConcurrencyChanged(int value)
    {
        OnPropertyChanged(nameof(PoolMax));
        OnPropertyChanged(nameof(PoolCaption));
        OnPropertyChanged(nameof(PoolSummary));
        OnPropertyChanged(nameof(PoolLarge));
        OnPropertyChanged(nameof(PoolTabSummary));
        OnPropertyChanged(nameof(CodeSnippet));
        UpdatePoolSlots();
    }
    // ReSharper restore UnusedParameterInPartialMethod

    private void UpdatePoolSlots()
    {
        PoolSlots.Clear();
        for (var i = 0; i < PoolMax; i++)
            PoolSlots.Add(new SqlPoolSlot { IsActive = i < PoolConnections });
    }

    protected override void OnReset()
    {
        _tick = 0;
        Statements = 0;
        PoolConnections = 0;
        Errors = 0;
        RowsPerSecond = 0;
        _rowsMaterialized = 0;
        _latencySum = 0;
        _latencyCount = 0;
        _emittedErrors.Clear();
        ErrorRows.Clear();
        StatementsList.Clear();
        LaneRows.Clear();
        SelectedTab = 0;
        UpdatePoolSlots();
        NotifyComputed();
    }

    protected override void OnStarted()
    {
        OnReset();
        PoolConnections = Math.Min(Concurrency, PoolMax);
        UpdatePoolSlots();
        NotifyComputed();
    }

    protected override void OnTick()
    {
        if (Statements >= TotalStatements)
        {
            FinishRun();
            return;
        }

        _tick++;
        if (_tick % 2 != 0)
            return;

        Statements = Math.Min(TotalStatements, Statements + 1);
        var remaining = TotalStatements - Statements;
        PoolConnections = remaining == 0 ? 0 : Math.Min(Concurrency, Math.Min(PoolMax, Math.Max(1, remaining)));
        RowsPerSecond = 120 + (Statements * 12.2);
        var latency = 14 + ((Statements % 7) * 2.1) + (60.0 / Math.Max(1, Concurrency));
        _latencySum += latency;
        _latencyCount++;
        var rows = Mode switch
        {
            "Queries" => 13 + (Statements % 7),
            "Bulk" => 2 + (Statements % 3),
            _ => 1
        };
        _rowsMaterialized += rows;

        string outcome;
        string kind;
        switch (Statements)
        {
            case 8 when UseTransaction && Mode != "Bulk" && _emittedErrors.Add(8):
            {
                Errors++;
                outcome = "Deadlock · Retry 1/2";
                kind = "warn";
                ErrorRows.Add(new DbErrorRow("@id = 19", "DbException", "Deadlock victim chosen after retry attempt"));
                if (ErrorMode == ErrorMode.FailFast)
                {
                    AddRow(outcome, kind, latency);
                    FinishRun();
                    return;
                }

                break;
            }
            case 20 when CommandTimeout <= 30 && _emittedErrors.Add(20):
            {
                Errors++;
                outcome = $"Timeout ({CommandTimeout} s)";
                kind = "fail";
                ErrorRows.Add(new DbErrorRow("@id = 45", "SqlTimeoutException", $"CommandTimeout ({CommandTimeout} s) expired waiting on lock"));
                if (ErrorMode == ErrorMode.FailFast)
                {
                    AddRow(outcome, kind, latency);
                    FinishRun();
                    return;
                }

                break;
            }
            default:
                outcome = Mode switch
                {
                    "Queries" => $"{rows} rows",
                    "Bulk" => $"{rows} rows affected",
                    _ => $"{rows} row affected{(UseTransaction ? " · tx" : "")}"
                };
                kind = "ok";
            break;
        }

        AddRow(outcome, kind, latency);
        NotifyComputed();
        if (Statements >= TotalStatements)
            FinishRun();
    }

    private void AddRow(string outcome, string kind, double latency)
    {
        StatementsList.Insert(0,
            new SqlStatementRow
            {
                Key = $"@id = {18 + Statements}",
                Command = Mode switch
                {
                    "Queries" => $"SELECT {TableName}",
                    "Commands" => $"INSERT {TableName}",
                    _ => $"BULK {TableName}"
                },
                DurationText = string.Format(CultureInfo.InvariantCulture, "{0:0} ms", latency),
                Connection = $"conn #{(Statements % Math.Max(1, PoolMax)) + 1}",
                Outcome = outcome,
                Kind = kind
            });
        while (StatementsList.Count > 40)
            StatementsList.RemoveAt(StatementsList.Count - 1);
        RebuildLanes();
    }

    private void RebuildLanes()
    {
        LaneRows.Clear();
        foreach (var row in StatementsList.Take(5)) LaneRows.Add(row);
        if (LaneRows.Count >= 5 || StatementsList.Count <= 0 || Statements >= TotalStatements)
            return;

        for (var i = LaneRows.Count; i < 5; i++)
        {
            LaneRows.Add(new SqlStatementRow
            {
                Key = $"@id = {18 + Statements + i + 1}",
                Command = Mode == "Queries" ? $"SELECT {TableName}" : $"INSERT {TableName}",
                DurationText = "queued",
                Connection = "—",
                Outcome = "Queued",
                Kind = "queued"
            });
        }
    }

    private void NotifyComputed()
    {
        OnPropertyChanged(nameof(RowsMaterializedText));
        OnPropertyChanged(nameof(LatencyText));
        OnPropertyChanged(nameof(ThroughputText));
        OnPropertyChanged(nameof(PoolCaption));
        OnPropertyChanged(nameof(PoolSummary));
        OnPropertyChanged(nameof(PoolLarge));
        OnPropertyChanged(nameof(PoolTabSummary));
        OnPropertyChanged(nameof(Waiting));
        OnPropertyChanged(nameof(WaitingText));
    }

    protected override Task RunLibraryDemoAsync(CancellationToken ct) =>
        DemoExecutor.RunSqlAsync(
            ct,
            new SqlRunOptions(
                Provider,
                Mode,
                CommandTimeout,
                Concurrency,
                Isolation,
                UseTransaction,
                ErrorMode)
        );
}

public sealed partial class SqlServerViewModel : DemoViewModelBase
{
    private double _elapsedSeconds;
    private readonly HashSet<int> _emittedErrors = [];

    [ObservableProperty]
    private int _rowsLoaded;
    [ObservableProperty]
    private int _selectedTab;
    [ObservableProperty]
    private string _sourceType = "DataTable";
    [ObservableProperty]
    private int _batchSize = 5000;
    [ObservableProperty]
    private int _timeout = 60;
    [ObservableProperty]
    private bool _keepIdentity = true;
    [ObservableProperty]
    private bool _checkConstraints = true;
    [ObservableProperty]
    private int _concurrency = 4;
    [ObservableProperty]
    private ErrorMode _errorMode = ErrorMode.CollectAndContinue;
    [ObservableProperty]
    private int _errors;

    public override string PackageKey => "SqlServer";
    public override string PackageLabel => "Rivulet.Sql.SqlServer";
    public override string ScreenTitle => "High-speed parallel SqlBulkCopy";
    public override string ScreenSubtitle => "Simulated partitioned SqlBulkCopy streams with explicit column mappings, KeepIdentity, and CheckConstraints.";

    // ReSharper disable once MemberCanBeMadeStatic.Global
    public int TotalRows => 100000;
    public string RowsText => string.Format(CultureInfo.InvariantCulture, "{0:N0} / {1:N0}", RowsLoaded, TotalRows);
    public string TotalRowsText => TotalRows.ToString("N0", CultureInfo.InvariantCulture);
    public string PercentText => string.Format(CultureInfo.InvariantCulture, "{0:0}%", RowsLoaded * 100.0 / TotalRows);
    public double Percent => RowsLoaded * 100.0 / TotalRows;
    public string CommittedRows => RowsLoaded.ToString("N0", CultureInfo.InvariantCulture);
    public bool IsDataTable => SourceType == "DataTable";
    public bool IsIDataReader => SourceType == "IDataReader";
    public string EmptyStateText => $"No bulk-copy errors across {Batches} batches ({CommittedRows} rows committed).";
    public string BulkOptionsText => $"TABLOCK · {(KeepIdentity ? "KeepIdentity" : "no KeepIdentity")} ·\n{(CheckConstraints ? "CheckConstraints" : "no CheckConstraints")} · timeout {Timeout} s";
    public int Batches => RowsLoaded == 0 ? 0 : (RowsLoaded + BatchSize - 1) / Math.Max(1, BatchSize);
    public string BatchesText => Batches.ToString(CultureInfo.InvariantCulture);
    public int ActiveStreams => RowsLoaded >= TotalRows ? 0 : Math.Min(Concurrency, Math.Max(1, TotalBatches - Batches));
    public int TotalBatches => (int)Math.Ceiling(TotalRows / (double)Math.Max(1, BatchSize));
    public string BatchCaption => $"{ActiveStreams} active · {BatchSize / 1000.0:0.#}k/batch";
    public string ThroughputText => RowsLoaded == 0 ? "0 rows/s" : string.Format(CultureInfo.InvariantCulture, "{0:N0} rows/s", RowsLoaded / Math.Max(0.1, _elapsedSeconds));
    public string ErrorsText => Errors.ToString(CultureInfo.InvariantCulture);
    public string ErrorsCaption => Errors > 0 ? $"{Errors} failed batch{(Errors == 1 ? "" : "es")}" : RowsLoaded > 0 ? "clean run" : "no errors";
    public string StreamsCaption => $"{Concurrency} streams";
    public string SourceBatchesCaption => $"Source {(IsDataTable ? "DataTable" : "IDataReader")} batches ({BatchSize:N0} rows)";
    public string MappingSummary => string.Join(" · ", Mappings.Select(static m => $"{m.Source} → {m.Destination}"));
    public bool HasErrors => Errors > 0;
    public bool HasNoErrors => Errors == 0;
    public IReadOnlyList<ErrorMode> ErrorModes { get; } = [.. Enum.GetValues<ErrorMode>()];

    public IReadOnlyList<MappingRow> Mappings { get; } =
    [
        new("UserId", "Id"),
        new("FullName", "Name"),
        new("EmailAddress", "Email")
    ];

    public ObservableCollection<DbErrorRow> ErrorRows { get; } = [];
    public ObservableCollection<ProviderBatchRow> BatchRows { get; } = [];
    public ObservableCollection<ProviderBatchRow> SourceBatchRows { get; } = [];

    public string CodeSnippet => CodeText.Lines(
        "var options = new ParallelOptionsRivulet",
        "{",
        $"    MaxDegreeOfParallelism = {Concurrency},",
        $"    ErrorMode = ErrorMode.{ErrorMode}",
        "};",
        $"var bulkOptions = SqlBulkCopyOptions.TableLock{(KeepIdentity ? " | SqlBulkCopyOptions.KeepIdentity" : "")}{(CheckConstraints ? " | SqlBulkCopyOptions.CheckConstraints" : "")};",
        "await source.BulkInsertUsingSqlBulkCopyAsync(",
        "    connectionFactory, \"Users\", MapToDataTable,",
        "    columnMappings: new Dictionary<string, string> { [\"UserId\"] = \"Id\", [\"FullName\"] = \"Name\", [\"EmailAddress\"] = \"Email\" },",
        $"    options: options, bulkCopyOptions: bulkOptions, batchSize: {BatchSize}, bulkCopyTimeout: {Timeout}, cancellationToken: ct);",
        $"// source: {SourceType} · simulated (no SQL Server required)");

    internal SqlServerViewModel() => OnReset();

    [RelayCommand]
    private void SetSourceType(string s) => SourceType = s;

    // ReSharper disable UnusedParameterInPartialMethod
    partial void OnSourceTypeChanged(string value)
    {
        OnPropertyChanged(nameof(IsDataTable));
        OnPropertyChanged(nameof(IsIDataReader));
        OnPropertyChanged(nameof(SourceBatchesCaption));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnRowsLoadedChanged(int value)
    {
        OnPropertyChanged(nameof(RowsText));
        OnPropertyChanged(nameof(PercentText));
        OnPropertyChanged(nameof(Percent));
        OnPropertyChanged(nameof(CommittedRows));
        OnPropertyChanged(nameof(EmptyStateText));
        OnPropertyChanged(nameof(BatchesText));
        OnPropertyChanged(nameof(ThroughputText));
        OnPropertyChanged(nameof(ErrorsCaption));
        OnPropertyChanged(nameof(BatchCaption));
        RebuildBatches();
    }

    partial void OnBatchSizeChanged(int value)
    {
        OnPropertyChanged(nameof(BatchCaption));
        OnPropertyChanged(nameof(SourceBatchesCaption));
        OnPropertyChanged(nameof(BatchesText));
        OnPropertyChanged(nameof(TotalBatches));
        OnPropertyChanged(nameof(CodeSnippet));
        RebuildBatches();
    }

    partial void OnConcurrencyChanged(int value)
    {
        OnPropertyChanged(nameof(BatchCaption));
        OnPropertyChanged(nameof(StreamsCaption));
        OnPropertyChanged(nameof(CodeSnippet));
        RebuildBatches();
    }

    partial void OnKeepIdentityChanged(bool value)
    {
        OnPropertyChanged(nameof(BulkOptionsText));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnCheckConstraintsChanged(bool value)
    {
        OnPropertyChanged(nameof(BulkOptionsText));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnTimeoutChanged(int value)
    {
        OnPropertyChanged(nameof(BulkOptionsText));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnErrorModeChanged(ErrorMode value) => OnPropertyChanged(nameof(CodeSnippet));

    partial void OnErrorsChanged(int value)
    {
        OnPropertyChanged(nameof(ErrorsText));
        OnPropertyChanged(nameof(ErrorsCaption));
        OnPropertyChanged(nameof(HasErrors));
        OnPropertyChanged(nameof(HasNoErrors));
        RebuildBatches();
    }
    // ReSharper restore UnusedParameterInPartialMethod

    private void RebuildBatches()
    {
        BatchRows.Clear();
        SourceBatchRows.Clear();
        if (RowsLoaded == 0 && TotalBatches > 0)
        {
            for (var b = 1; b <= Math.Min(3, TotalBatches); b++)
            {
                BatchRows.Add(new ProviderBatchRow
                {
                    Label = $"Batch #{b:00}",
                    TypeText = $"stream {((b - 1) % Math.Max(1, Concurrency)) + 1}",
                    RowsText = Math.Min(BatchSize, TotalRows - ((b - 1) * BatchSize)).ToString("N0", CultureInfo.InvariantCulture),
                    ElapsedText = "queued",
                    StateText = "Queued",
                    Kind = "queued"
                });
                SourceBatchRows.Add(new ProviderBatchRow
                {
                    Label = $"Batch #{b:00}",
                    TypeText = "rows", RowsText = Math.Min(BatchSize, TotalRows - ((b - 1) * BatchSize)).ToString("N0", CultureInfo.InvariantCulture),
                    StateText = "Queued",
                    Kind = "queued"
                });
            }

            return;
        }

        var current = Batches;
        var failedBatch = Errors > 0 ? 2 : -1;
        var from = Math.Max(1, current - 2);
        var to = Math.Min(TotalBatches, Math.Max(current + 2, from + 4));
        for (var b = from; b <= to; b++)
        {
            var rows = Math.Min(BatchSize, TotalRows - ((b - 1) * BatchSize));
            var state = b <= current ? "Committed" : b == current + 1 ? "Streaming" : "Queued";
            var kind = b <= current ? "ok" : b == current + 1 ? "run" : "queued";
            if (b == failedBatch)
            {
                state = "Failed";
                kind = "fail";
            }

            BatchRows.Add(new ProviderBatchRow
            {
                Label = $"Batch #{b:00}",
                TypeText = $"stream {((b - 1) % Math.Max(1, Concurrency)) + 1}",
                RowsText = rows.ToString("N0", CultureInfo.InvariantCulture),
                ElapsedText = b <= current
                    ? string.Format(CultureInfo.InvariantCulture, "{0:0} ms", 14 + ((b % 7) * 9))
                    : b == current + 1
                        ? "running"
                        : "—",
                StateText = state,
                Kind = kind
            });
            SourceBatchRows.Add(new ProviderBatchRow
            {
                Label = $"Batch #{b:00}",
                TypeText = "rows",
                RowsText = rows.ToString("N0", CultureInfo.InvariantCulture),
                StateText = state,
                Kind = kind
            });
        }
    }

    protected override void OnReset()
    {
        _elapsedSeconds = 0;
        RowsLoaded = 0;
        Errors = 0;
        _emittedErrors.Clear();
        ErrorRows.Clear();
        SelectedTab = 0;
        RebuildBatches();
        NotifyComputed();
    }

    protected override void OnStarted() => OnReset();

    protected override void OnTick()
    {
        if (RowsLoaded >= TotalRows)
        {
            FinishRun();
            return;
        }

        _elapsedSeconds += 0.1;
        var optionFactor = (CheckConstraints ? 0.9 : 1.0) * (KeepIdentity ? 0.95 : 1.0) * (Timeout < 10 ? 0.8 : 1.0);
        var step = (int)Math.Max(100, BatchSize * Math.Max(1, Concurrency) / 5.0 * optionFactor);
        RowsLoaded = Math.Min(TotalRows, RowsLoaded + step);
        if (IsIDataReader && RowsLoaded >= Math.Min(BatchSize * 2, TotalRows / 4) && _emittedErrors.Add(2))
        {
            Errors++;
            ErrorRows.Add(new DbErrorRow("Batch #02", "InvalidOperationException", "Malformed row in IDataReader stream: column EmailAddress was DBNull"));
            if (ErrorMode == ErrorMode.FailFast)
            {
                NotifyComputed();
                FinishRun();
                return;
            }
        }

        RebuildBatches();
        NotifyComputed();
        if (RowsLoaded >= TotalRows) FinishRun();
    }

    private void NotifyComputed()
    {
        OnPropertyChanged(nameof(BatchCaption));
        OnPropertyChanged(nameof(ThroughputText));
        OnPropertyChanged(nameof(EmptyStateText));
        OnPropertyChanged(nameof(ErrorsCaption));
    }

    protected override Task RunLibraryDemoAsync(CancellationToken ct) =>
        DemoExecutor.RunSqlServerSimulatedAsync(
            ct,
            new ProviderRunOptions(
                BatchSize,
                Concurrency,
                ErrorMode,
                "Binary",
                SourceType,
                "dbo.Users",
                ",",
                "\"",
                true,
                "Source",
                TotalRows,
                Timeout,
                KeepIdentity,
                CheckConstraints)
        );
}

public sealed partial class PostgreSqlViewModel : DemoViewModelBase
{
    private double _elapsedSeconds;
    private bool _emittedError;
    private int _errorChunk = -1;

    [ObservableProperty]
    private int _rowsLoaded;
    [ObservableProperty]
    private string _format = "Binary";
    [ObservableProperty]
    private int _selectedTab;
    [ObservableProperty]
    private string _table = "public.users (id, name, email)";
    [ObservableProperty]
    private int _batchSize = 5000;
    [ObservableProperty]
    private int _concurrency = 4;
    [ObservableProperty]
    private string _delimiter = ",";
    [ObservableProperty]
    private string _quote = "\"";
    [ObservableProperty]
    private bool _header = true;
    [ObservableProperty]
    private int _errors;

    public override string PackageKey => "PostgreSql";
    public override string PackageLabel => "Rivulet.Sql.PostgreSql";
    public override string ScreenTitle => "Parallel Npgsql binary COPY streams";
    public override string ScreenSubtitle => "Simulated high-throughput NpgsqlBeginBinaryImport workers streaming typed rows into PostgreSQL tables.";

    // ReSharper disable once MemberCanBeMadeStatic.Global
    public int TotalRows => 100000;
    public string TotalRowsText => TotalRows.ToString("N0", CultureInfo.InvariantCulture);
    public bool IsBinary => Format == "Binary";
    public bool IsCsv => Format == "CSV";
    public bool IsText => Format == "Text";
    public bool UsesTextOptions => !IsBinary;
    public string RowsText => string.Format(CultureInfo.InvariantCulture, "{0:N0} / {1:N0}", RowsLoaded, TotalRows);
    public string PercentText => string.Format(CultureInfo.InvariantCulture, "{0:0}%", RowsLoaded * 100.0 / TotalRows);
    public double Percent => RowsLoaded * 100.0 / TotalRows;
    public string CommittedRows => RowsLoaded.ToString("N0", CultureInfo.InvariantCulture);
    public string FormatSpeedHint => Format switch { "Binary" => "Fastest · lowest memory", "CSV" => "CSV text with delimiter, quote and header", _ => "Delimited text stream" };

    // ReSharper disable once MemberCanBeMadeStatic.Global
    public string FormatBadge => "Binary > CSV > Text";

    public string CopyCommandText
    {
        get
        {
            var (name, cols) = ParseTable();
            var columnList = string.Join(", ", cols);
            return Format switch
            {
                "CSV" => $"COPY {name} ({columnList}) FROM STDIN (FORMAT CSV{(Header ? ", HEADER" : "")}, DELIMITER '{Delimiter}', QUOTE '{Quote}')",
                "Text" => $"COPY {name} ({columnList}) FROM STDIN (FORMAT TEXT, DELIMITER '{Delimiter}')",
                _ => $"COPY {name} ({columnList}) FROM STDIN (FORMAT BINARY)"
            };
        }
    }

    public string TargetTable => ParseTable().Name;
    public string ColumnsText => string.Join(", ", ParseTable().Columns);
    public bool HasErrors => Errors > 0;
    public bool HasNoErrors => Errors == 0;
    public int Batches => RowsLoaded == 0 ? 0 : (RowsLoaded + BatchSize - 1) / Math.Max(1, BatchSize);
    public string BatchesText => Batches.ToString(CultureInfo.InvariantCulture);
    public int TotalBatches => (int)Math.Ceiling(TotalRows / (double)Math.Max(1, BatchSize));
    public int ActiveImporters => RowsLoaded >= TotalRows ? 0 : Math.Min(Concurrency, Math.Max(1, TotalBatches - Batches));
    public string BatchCaption => $"{ActiveImporters} active";
    public string ThroughputText => RowsLoaded == 0 ? "0 rows/s" : string.Format(CultureInfo.InvariantCulture, "{0:N0} rows/s", RowsLoaded / Math.Max(0.1, _elapsedSeconds));
    public string ImportersCaption => $"{Concurrency} parallel importers";
    public string FormatTabHint => Format;
    public string ImporterName => Format switch { "Binary" => "NpgsqlBeginBinaryImport", "CSV" => "NpgsqlBeginTextImport", _ => "COPY FROM STDIN" };
    public ObservableCollection<FormatOptionRow> FormatRows { get; } = [];
    public ObservableCollection<DbErrorRow> ErrorRows { get; } = [];
    public ObservableCollection<ProviderBatchRow> ChunkRows { get; } = [];
    public ObservableCollection<ProviderBatchRow> BatchRows { get; } = [];
    public ObservableCollection<MappingRow> MappingRows { get; } = [];

    public string CodeSnippet
    {
        get
        {
            var (name, cols) = ParseTable();
            var columnLiteral = string.Join(", ", cols.Select(static c => $"\"{c}\""));
            return CodeText.Lines(
                "var options = new ParallelOptionsRivulet",
                "{",
                $"    MaxDegreeOfParallelism = {Concurrency},",
                "    ErrorMode = ErrorMode.CollectAndContinue",
                "};",
                $"// Format = CopyFormat.{Format} · table = \"{name}\" · BatchSize = {BatchSize}",
                "await source.BulkInsertUsingCopyAsync(",
                $"    connectionFactory, \"{name}\", [{columnLiteral}], MapToRow,",
                $"    options: options, batchSize: {BatchSize}, cancellationToken: ct);",
                "// simulated COPY stream · no PostgreSQL required");
        }
    }

    internal PostgreSqlViewModel()
    {
        RefreshFormats();
        OnReset();
    }

    private void RefreshFormats()
    {
        FormatRows.Clear();
        FormatRows.Add(new FormatOptionRow("Binary", "NpgsqlBeginBinaryImport", "Fastest · lowest memory", IsBinary));
        FormatRows.Add(new FormatOptionRow("CSV", "NpgsqlBeginTextImport", "Supports header, delimiter and quote", IsCsv));
        FormatRows.Add(new FormatOptionRow("Text", "COPY FROM STDIN", "Delimited text stream", IsText));
    }

    [RelayCommand]
    private void SetFormat(string f) => Format = f;

    private (string Name, List<string> Columns) ParseTable()
    {
        var text = Table.Trim();
        if (string.IsNullOrWhiteSpace(text))
            text = "users (id, name, email)";
        var open = text.IndexOf('(');
        if (open < 0)
            return (text, ["id", "name", "email"]);

        var name = text[..open].Trim();
        if (string.IsNullOrWhiteSpace(name))
            name = "users";
        var close = text.IndexOf(')', open);
        var inside = close > open ? text[(open + 1)..close] : text[(open + 1)..];
        var cols = inside.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (cols.Count == 0)
            cols = ["id", "name", "email"];
        return (name, cols);
    }

    // ReSharper disable UnusedParameterInPartialMethod
    partial void OnFormatChanged(string value)
    {
        OnPropertyChanged(nameof(IsBinary));
        OnPropertyChanged(nameof(IsCsv));
        OnPropertyChanged(nameof(IsText));
        OnPropertyChanged(nameof(UsesTextOptions));
        OnPropertyChanged(nameof(FormatSpeedHint));
        OnPropertyChanged(nameof(CopyCommandText));
        OnPropertyChanged(nameof(CodeSnippet));
        OnPropertyChanged(nameof(FormatTabHint));
        OnPropertyChanged(nameof(ImporterName));
        RefreshFormats();
        RebuildBatches();
    }

    partial void OnHeaderChanged(bool value)
    {
        OnPropertyChanged(nameof(CopyCommandText));
        RebuildMappings();
    }

    partial void OnDelimiterChanged(string value) => OnPropertyChanged(nameof(CopyCommandText));
    partial void OnQuoteChanged(string value) => OnPropertyChanged(nameof(CopyCommandText));

    partial void OnTableChanged(string value)
    {
        OnPropertyChanged(nameof(CopyCommandText));
        OnPropertyChanged(nameof(TargetTable));
        OnPropertyChanged(nameof(ColumnsText));
        OnPropertyChanged(nameof(CodeSnippet));
        RebuildMappings();
    }

    partial void OnRowsLoadedChanged(int value)
    {
        OnPropertyChanged(nameof(RowsText));
        OnPropertyChanged(nameof(PercentText));
        OnPropertyChanged(nameof(Percent));
        OnPropertyChanged(nameof(CommittedRows));
        OnPropertyChanged(nameof(BatchesText));
        OnPropertyChanged(nameof(ThroughputText));
        OnPropertyChanged(nameof(BatchCaption));
        RebuildBatches();
    }

    partial void OnBatchSizeChanged(int value)
    {
        OnPropertyChanged(nameof(BatchesText));
        OnPropertyChanged(nameof(TotalBatches));
        OnPropertyChanged(nameof(BatchCaption));
        OnPropertyChanged(nameof(CodeSnippet));
        RebuildBatches();
    }

    partial void OnConcurrencyChanged(int value)
    {
        OnPropertyChanged(nameof(BatchCaption));
        OnPropertyChanged(nameof(ImportersCaption));
        OnPropertyChanged(nameof(CodeSnippet));
        RebuildBatches();
    }

    partial void OnErrorsChanged(int value)
    {
        OnPropertyChanged(nameof(HasErrors));
        OnPropertyChanged(nameof(HasNoErrors));
        RebuildBatches();
    }

    // ReSharper restore UnusedParameterInPartialMethod

    private void RebuildMappings()
    {
        MappingRows.Clear();
        var (_, cols) = ParseTable();
        var sourceCols = cols.Count >= 3 ? cols : ["id", "name", "email"];
        foreach (var c in sourceCols)
            MappingRows.Add(new MappingRow($"source.{c}", $"{TargetTable}.{c}"));
    }

    private void RebuildBatches()
    {
        ChunkRows.Clear();
        BatchRows.Clear();
        if (RowsLoaded == 0)
        {
            RebuildMappings();
            return;
        }

        var current = Batches;
        var failedBatch = Errors > 0 ? _errorChunk : -1;
        var from = Math.Max(1, current - 2);
        var to = Math.Min(TotalBatches, Math.Max(current + 2, from + 3));
        for (var b = from; b <= to; b++)
        {
            var rows = Math.Min(BatchSize, TotalRows - ((b - 1) * BatchSize));
            var isCurrent = b == current + 1 && RowsLoaded < TotalRows;
            var state = b == failedBatch ? "Failed" : b <= current ? "Committed" : isCurrent ? "Streaming" : "Queued";
            var kind = b == failedBatch ? "fail" : b <= current ? "ok" : isCurrent ? "run" : "queued";
            ChunkRows.Add(new ProviderBatchRow
            {
                Label = $"Chunk #{b:00}",
                TypeText = "rows",
                RowsText = rows.ToString("N0", CultureInfo.InvariantCulture),
                StateText = state,
                Kind = kind
            });
            BatchRows.Add(new ProviderBatchRow
            {
                Label = $"#{b:00}",
                TypeText = "COPY",
                RowsText = rows.ToString("N0", CultureInfo.InvariantCulture),
                ElapsedText = b <= current ? string.Format(CultureInfo.InvariantCulture, "{0:0} ms", 17 + ((b % 7) * 11)) : isCurrent ? "running" : "—",
                StateText = state,
                Kind = kind
            });
        }
    }

    protected override void OnReset()
    {
        _elapsedSeconds = 0;
        RowsLoaded = 0;
        Errors = 0;
        _emittedError = false;
        _errorChunk = -1;
        ErrorRows.Clear();
        SelectedTab = 0;
        RebuildMappings();
        RebuildBatches();
        NotifyComputed();
    }

    protected override void OnStarted() => OnReset();

    protected override void OnTick()
    {
        if (RowsLoaded >= TotalRows)
        {
            FinishRun();
            return;
        }

        _elapsedSeconds += 0.1;
        var weight = Format switch
        {
            "Binary" => 1.0,
            "CSV" => 0.8, _ => 0.65
        };
        var step = (int)Math.Max(100, BatchSize * Math.Max(1, Concurrency) * weight / 5);
        RowsLoaded = Math.Min(TotalRows, RowsLoaded + step);
        if (!_emittedError && RowsLoaded >= TotalRows / 4)
        {
            _emittedError = true;
            Errors++;
            var chunk = Math.Max(1, (RowsLoaded / Math.Max(1, BatchSize)) + 1);
            _errorChunk = chunk;
            var (name, _) = ParseTable();
            var tableLeaf = name.Contains('.') ? name[(name.LastIndexOf('.') + 1)..] : name;
            ErrorRows.Add(new DbErrorRow($"Chunk #{chunk:00}", "PostgresException", $"23505: duplicate key value violates unique constraint \"{tableLeaf}_email_key\""));
        }

        RebuildBatches();
        NotifyComputed();
        if (RowsLoaded >= TotalRows)
            FinishRun();
    }

    private void NotifyComputed()
    {
        OnPropertyChanged(nameof(BatchCaption));
        OnPropertyChanged(nameof(ThroughputText));
        OnPropertyChanged(nameof(BatchesText));
        OnPropertyChanged(nameof(TotalBatches));
    }

    protected override Task RunLibraryDemoAsync(CancellationToken ct) =>
        DemoExecutor.RunPostgreSqlSimulatedAsync(ct,
            new ProviderRunOptions(
                BatchSize,
                Concurrency,
                ErrorMode.CollectAndContinue,
                Format,
                "Source",
                TargetTable,
                Delimiter,
                Quote,
                Header,
                "Rows",
                TotalRows)
        );
}

// ReSharper disable once MemberCanBeInternal
public sealed partial class MySqlViewModel : DemoViewModelBase
{
    private double _elapsedSeconds;
    private bool _emittedError;
    public override string PackageKey => "MySql";
    public override string PackageLabel => "Rivulet.Sql.MySql";
    public override string ScreenTitle => "Parallel MySqlBulkLoader ingestion";
    public override string ScreenSubtitle => "Simulated high-speed parallel LOAD DATA LOCAL INFILE workers using MySqlConnector MySqlBulkLoader.";

    [ObservableProperty]
    private int _rowsLoaded;
    [ObservableProperty]
    private string _source = "CSV files";
    [ObservableProperty]
    private int _selectedTab;
    [ObservableProperty]
    private string _table = "users (id, name, email)";
    [ObservableProperty]
    private string _fieldTerminator = ",";
    [ObservableProperty]
    private string _lineTerminator = "\\n";
    [ObservableProperty]
    private int _batchSize = 5000;
    [ObservableProperty]
    private int _concurrency = 4;
    [ObservableProperty]
    private int _errors;
    [ObservableProperty]
    private int _activeWorkers;

    // ReSharper disable once MemberCanBeMadeStatic.Global
    // ReSharper disable once MemberCanBePrivate.Global
    public int TotalRows => 50000;
    public string TotalRowsText => TotalRows.ToString("N0", CultureInfo.InvariantCulture);
    public bool IsCsvFiles => Source == "CSV files";
    public bool IsCsvStrings => Source == "CSV strings";
    public string SourceCaption => Source;
    public string RowsText => string.Format(CultureInfo.InvariantCulture, "{0:N0} / {1:N0}", RowsLoaded, TotalRows);
    public string PercentText => string.Format(CultureInfo.InvariantCulture, "{0:0}%", RowsLoaded * 100.0 / TotalRows);
    public double Percent => RowsLoaded * 100.0 / TotalRows;
    public string CommittedRows => RowsLoaded.ToString("N0", CultureInfo.InvariantCulture);
    public string TerminatorsText => $"Columns: {ColumnsText}\nTerminators: '{FieldTerminator}' and '{LineTerminator}'";
    public string ColumnsText => string.Join(", ", ParseTable().Columns);
    public string TargetTable => "db." + ParseTable().Name;
    public string ActiveWorkersText => $"{ActiveWorkers} active";
    public int TotalBatches => (int)Math.Ceiling(TotalRows / (double)Math.Max(1, BatchSize));
    public int Batches => RowsLoaded == 0 ? 0 : (RowsLoaded + BatchSize - 1) / Math.Max(1, BatchSize);
    public string BatchesText => Batches.ToString(CultureInfo.InvariantCulture);
    public string ThroughputText => RowsLoaded == 0 ? "0 rows/s" : string.Format(CultureInfo.InvariantCulture, "{0:N0} rows/s", RowsLoaded / Math.Max(0.1, _elapsedSeconds));
    public string FilesCaption => IsCsvFiles ? "8 CSV files" : "in-memory CSV strings";
    public string FilesValueText => IsCsvFiles ? "8" : "0";
    public string FilesHeader => Source;
    public bool HasErrors => Errors > 0;
    public bool HasNoErrors => Errors == 0;
    public ObservableCollection<DbErrorRow> ErrorRows { get; } = [];
    public ObservableCollection<ProviderBatchRow> BatchRows { get; } = [];
    public ObservableCollection<MySqlFileRow> FileRows { get; } = [];
    public ObservableCollection<MappingRow> MappingRows { get; } = [];

    public string CodeSnippet
    {
        get
        {
            var (name, cols) = ParseTable();
            var columnLiteral = string.Join(", ", cols.Select(static c => $"\"{c}\""));
            return CodeText.Lines(
                "var options = new ParallelOptionsRivulet",
                "{",
                $"    MaxDegreeOfParallelism = {Concurrency},",
                "    ErrorMode = ErrorMode.CollectAndContinue",
                "};",
                $"// source: {Source} · table: {name} · BatchSize = {BatchSize}",
                "await csvLines.BulkInsertUsingMySqlBulkLoaderAsync(",
                $"    connectionFactory, \"{name}\", [{columnLiteral}], options: options,",
                $"    batchSize: {BatchSize}, fieldSeparator: \"{FieldTerminator}\", lineTerminator: \"{LineTerminator}\", cancellationToken: ct);",
                "// simulated bulk load · no MySQL required");
        }
    }

    public MySqlViewModel() => OnReset();

    [RelayCommand]
    private void SetSource(string s) => Source = s;

    private (string Name, List<string> Columns) ParseTable()
    {
        var text = Table.Trim();
        if (string.IsNullOrWhiteSpace(text))
            text = "users (id, name, email)";
        var open = text.IndexOf('(');
        if (open < 0)
            return (text, ["id", "name", "email"]);

        var name = text[..open].Trim();
        if (string.IsNullOrWhiteSpace(name))
            name = "users";
        var close = text.IndexOf(')', open);
        var inside = close > open ? text[(open + 1)..close] : text[(open + 1)..];
        var cols = inside.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (cols.Count == 0)
            cols = ["id", "name", "email"];
        return (name, cols);
    }

    // ReSharper disable UnusedParameterInPartialMethod
    partial void OnSourceChanged(string value)
    {
        OnPropertyChanged(nameof(IsCsvFiles));
        OnPropertyChanged(nameof(IsCsvStrings));
        OnPropertyChanged(nameof(SourceCaption));
        OnPropertyChanged(nameof(FilesCaption));
        OnPropertyChanged(nameof(FilesValueText));
        OnPropertyChanged(nameof(FilesHeader));
        OnPropertyChanged(nameof(CodeSnippet));
        RebuildBatches();
        RebuildFiles();
    }

    partial void OnFieldTerminatorChanged(string value)
    {
        OnPropertyChanged(nameof(TerminatorsText));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnLineTerminatorChanged(string value)
    {
        OnPropertyChanged(nameof(TerminatorsText));
        OnPropertyChanged(nameof(CodeSnippet));
    }

    partial void OnTableChanged(string value)
    {
        OnPropertyChanged(nameof(TerminatorsText));
        OnPropertyChanged(nameof(ColumnsText));
        OnPropertyChanged(nameof(TargetTable));
        OnPropertyChanged(nameof(CodeSnippet));
        RebuildMappings();
    }

    partial void OnConcurrencyChanged(int value)
    {
        OnPropertyChanged(nameof(CodeSnippet));
        RebuildBatches();
    }

    partial void OnBatchSizeChanged(int value)
    {
        OnPropertyChanged(nameof(TotalBatches));
        OnPropertyChanged(nameof(CodeSnippet));
        RebuildBatches();
        RebuildFiles();
    }

    partial void OnRowsLoadedChanged(int value)
    {
        OnPropertyChanged(nameof(RowsText));
        OnPropertyChanged(nameof(PercentText));
        OnPropertyChanged(nameof(Percent));
        OnPropertyChanged(nameof(CommittedRows));
        OnPropertyChanged(nameof(ActiveWorkersText));
        OnPropertyChanged(nameof(ThroughputText));
        RebuildBatches();
        RebuildFiles();
    }

    partial void OnActiveWorkersChanged(int value) => OnPropertyChanged(nameof(ActiveWorkersText));

    partial void OnErrorsChanged(int value)
    {
        OnPropertyChanged(nameof(HasErrors));
        OnPropertyChanged(nameof(HasNoErrors));
        RebuildBatches();
        RebuildFiles();
    }

    // ReSharper restore UnusedParameterInPartialMethod

    private void RebuildMappings()
    {
        MappingRows.Clear();
        var (_, cols) = ParseTable();
        var sourceCols = cols.Count >= 3 ? cols : ["id", "name", "email"];
        foreach (var c in sourceCols)
            MappingRows.Add(new MappingRow($"csv.{c}", $"{TargetTable}.{c}"));
    }

    private void RebuildBatches()
    {
        BatchRows.Clear();
        if (RowsLoaded == 0 && TotalBatches > 0)
        {
            for (var b = 1; b <= Math.Min(3, TotalBatches); b++)
            {
                BatchRows.Add(new ProviderBatchRow
                {
                    Label = $"#{b:00}",
                    TypeText = BatchSource(b),
                    RowsText = Math.Min(BatchSize, TotalRows - ((b - 1) * BatchSize)).ToString("N0", CultureInfo.InvariantCulture),
                    ElapsedText = "queued",
                    StateText = "Queued",
                    Kind = "queued"
                });
            }

            return;
        }

        var current = Batches;
        var errorBatch = Errors > 0 ? Math.Max(1, TotalRows / 3 / Math.Max(1, BatchSize)) : -1;
        var from = Math.Max(1, current - 2);
        var to = Math.Min(TotalBatches, Math.Max(current + 2, from + 3));
        for (var b = from; b <= to; b++)
        {
            var rows = Math.Min(BatchSize, TotalRows - ((b - 1) * BatchSize));
            var isCurrent = b == current + 1 && RowsLoaded < TotalRows;
            var state = b == errorBatch ? "1 error" : b <= current ? "Loaded" : isCurrent ? "Streaming" : "Queued";
            var kind = b == errorBatch ? "fail" : b <= current ? "ok" : isCurrent ? "run" : "queued";
            var type = BatchSource(b);
            BatchRows.Add(new ProviderBatchRow
            {
                Label = $"#{b:00}",
                TypeText = type,
                RowsText = rows.ToString("N0", CultureInfo.InvariantCulture),
                ElapsedText = b <= current
                    ? string.Format(CultureInfo.InvariantCulture, "{0:0} ms", 12 + ((b % 6) * 9))
                    : isCurrent
                        ? "running"
                        : "—",
                StateText = state,
                Kind = kind
            });
        }
    }

    private string BatchSource(int batch) => IsCsvFiles ? $"users-{((batch - 1) % 8) + 1:00}.csv" : $"in-memory chunk #{batch:00}";

    private void RebuildFiles()
    {
        FileRows.Clear();
        if (IsCsvFiles)
        {
            const int fileCount = 8;
            var rowsPerFile = TotalRows / fileCount;
            var batchesPerFile = (int)Math.Ceiling(rowsPerFile / (double)Math.Max(1, BatchSize));
            var currentBatch = Batches;
            var errorFile = Errors > 0 ? ((Math.Max(1, TotalRows / 3 / Math.Max(1, BatchSize)) - 1) % fileCount) + 1 : -1;
            for (var f = 1; f <= fileCount; f++)
            {
                var lastBatch = f * batchesPerFile;
                var state = f == errorFile ? "1 error" : currentBatch >= lastBatch ? "Loaded" : currentBatch >= ((f - 1) * batchesPerFile) + 1 ? "Streaming" : "Queued";
                var kind = f == errorFile ? "fail" : currentBatch >= lastBatch ? "ok" : currentBatch >= ((f - 1) * batchesPerFile) + 1 ? "run" : "queued";
                FileRows.Add(new MySqlFileRow
                {
                    File = $"users-{f:00}.csv",
                    Rows = rowsPerFile.ToString("N0", CultureInfo.InvariantCulture),
                    Size = string.Format(CultureInfo.InvariantCulture, "{0:0.0} MB", rowsPerFile * 0.00016),
                    State = state,
                    Kind = kind
                });
            }
        }
        else
        {
            var current = Batches;
            var from = Math.Max(1, current - 2);
            var to = Math.Min(Math.Max(1, TotalBatches), Math.Max(current + 2, from + 3));
            for (var b = from; b <= to; b++)
            {
                var isCurrent = b == current + 1 && RowsLoaded < TotalRows;
                var state = b <= current ? "Loaded" : isCurrent ? "Streaming" : "Queued";
                var kind = b <= current ? "ok" : isCurrent ? "run" : "queued";
                FileRows.Add(new MySqlFileRow
                {
                    File = $"strings-batch #{b:00}",
                    Rows = Math.Min(BatchSize, TotalRows - ((b - 1) * BatchSize)).ToString("N0", CultureInfo.InvariantCulture),
                    Size = string.Format(CultureInfo.InvariantCulture, "{0:0.0} MB", Math.Min(BatchSize, TotalRows - ((b - 1) * BatchSize)) * 0.00016),
                    State = state,
                    Kind = kind
                });
            }
        }
    }

    protected override void OnReset()
    {
        _elapsedSeconds = 0;
        RowsLoaded = 0;
        Errors = 0;
        _emittedError = false;
        ActiveWorkers = 0;
        ErrorRows.Clear();
        SelectedTab = 0;
        RebuildMappings();
        RebuildBatches();
        RebuildFiles();
        NotifyComputed();
    }

    protected override void OnStarted()
    {
        OnReset();
        ActiveWorkers = Math.Min(Concurrency, TotalBatches);
        OnPropertyChanged(nameof(ActiveWorkersText));
    }

    protected override void OnTick()
    {
        if (RowsLoaded >= TotalRows)
        {
            FinishRun();
            return;
        }

        _elapsedSeconds += 0.1;
        var weight = IsCsvFiles ? 1.0 : 0.8;
        var step = (int)Math.Max(100, BatchSize * Math.Max(1, Concurrency) * weight / 5);
        RowsLoaded = Math.Min(TotalRows, RowsLoaded + step);
        ActiveWorkers = RowsLoaded >= TotalRows ? 0 : Math.Min(Concurrency, Math.Max(1, TotalBatches - Batches));
        if (!_emittedError && RowsLoaded >= TotalRows / 3)
        {
            _emittedError = true;
            Errors++;
            var batchIdx = Math.Max(1, TotalRows / 3 / Math.Max(1, BatchSize));
            var key = IsCsvFiles ? $"users-{((batchIdx - 1) % 8) + 1:00}.csv" : $"strings-batch #{batchIdx:00}";
            var (name, _) = ParseTable();
            ErrorRows.Add(new DbErrorRow(key, "MySqlException", $"Duplicate entry '44192' for key '{name}.PRIMARY'"));
        }

        RebuildBatches();
        RebuildFiles();
        NotifyComputed();
        if (RowsLoaded >= TotalRows)
            FinishRun();
    }

    private void NotifyComputed()
    {
        OnPropertyChanged(nameof(ActiveWorkersText));
        OnPropertyChanged(nameof(ThroughputText));
        OnPropertyChanged(nameof(BatchesText));
        OnPropertyChanged(nameof(Batches));
        OnPropertyChanged(nameof(TotalBatches));
    }

    protected override Task RunLibraryDemoAsync(CancellationToken ct) =>
        DemoExecutor.RunMySqlSimulatedAsync(ct,
            new ProviderRunOptions(
                BatchSize,
                Concurrency,
                ErrorMode.CollectAndContinue,
                "CSV",
                "Source",
                TargetTable,
                FieldTerminator,
                "\"",
                false,
                Source,
                TotalRows,
                LineTerminator: LineTerminator)
        );
}
