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
    private int _renderedCompletions;
    private int _renderedErrors;
    private long _rowsMaterialized;

    [ObservableProperty]
    private int _statements;
    [ObservableProperty]
    private int _selectedTab;
    [ObservableProperty]
    private string _mode = SqlRunOptions.Default.Mode;
    [ObservableProperty]
    private string _provider = SqlRunOptions.Default.Provider;
    [ObservableProperty]
    private int _commandTimeout = SqlRunOptions.Default.CommandTimeout;
    [ObservableProperty]
    private string _isolation = SqlRunOptions.Default.Isolation;
    [ObservableProperty]
    private bool _useTransaction = SqlRunOptions.Default.UseTransaction;
    [ObservableProperty]
    private int _concurrency = SqlRunOptions.Default.Concurrency;
    [ObservableProperty]
    private ErrorMode _errorMode = SqlRunOptions.Default.ErrorMode;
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
    public int TotalStatements => Mode == "Bulk" ? Math.Max(1, DemoSpec.SqlBulkRowCount / DemoSpec.SqlBulkBatchSize) : DemoSpec.SqlStatementCount;
    public string StatementsText => $"{Statements} / {TotalStatements}";
    public bool IsQueries => Mode == "Queries";
    public bool IsCommands => Mode == "Commands";
    public bool IsBulk => Mode == "Bulk";
    public bool HasErrors => Errors > 0;
    public bool HasNoErrors => Errors == 0;
    public string ThroughputText => string.Format(CultureInfo.InvariantCulture, "{0:0} rows/s", RowsPerSecond);
    public int PoolMax => Math.Clamp(Concurrency, 1, 32);
    public int Waiting => Math.Max(0, TotalStatements - (Monitor?.Started ?? 0));
    public string PoolSummary => $"{PoolConnections}  {PoolMax} max · {Waiting} waiting";
    public string PoolLarge => $"Active {PoolConnections} /\nPool {PoolMax}";
    public string PoolCaption => $"{PoolMax} max · {Waiting} waiting";
    public string TimeoutCaption => $"{CommandTimeout} s timeout";
    public string WaitingText => $"Waiting: {Waiting}";
    public string RowsMaterializedText => _rowsMaterialized.ToString("N0", CultureInfo.InvariantCulture);

    public string LatencyText => Monitor is { Completed: > 0 } monitor
        ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} ms", monitor.AverageLatencyMs)
        : "—";

    public string PoolTabSummary => $"Active {PoolConnections} · Idle {PoolMax - PoolConnections} · Waiting {Waiting} · Max pool size {PoolMax}";

    public string TableName => DemoSpec.SqlTableName(Provider);

    public string FlowQueryText => Mode switch
    {
        "Commands" => UseTransaction
            ? $"INSERT INTO {TableName} ... ON CONFLICT DO UPDATE (transactional)"
            : $"INSERT INTO {TableName} ...",
        "Bulk" => $"BulkInsert {TableName} · batches of {DemoSpec.SqlBulkBatchSize} · UseTransaction={UseTransaction.ToString().ToLowerInvariant()}",
        _ => $"SELECT COUNT(*) FROM {TableName} WHERE CustomerId = @id"
    };

    public string ProviderBadge => Provider == "SQLite" ? "Microsoft.Data.Sqlite · in-memory" : $"{Provider} table mapping → SQLite in-memory";

    public ObservableCollection<DbErrorRow> ErrorRows { get; } = [];
    public ObservableCollection<SqlPoolSlot> PoolSlots { get; } = [];
    public ObservableCollection<SqlStatementRow> StatementsList { get; } = [];
    public ObservableCollection<SqlStatementRow> LaneRows { get; } = [];
    public IReadOnlyList<string> Providers { get; } = ["SQLite", "SQL Server", "PostgreSQL", "MySQL"];
    public IReadOnlyList<string> IsolationLevels { get; } = ["ReadCommitted", "ReadUncommitted", "RepeatableRead", "Serializable"];
    public IReadOnlyList<ErrorMode> ErrorModes { get; } = [.. Enum.GetValues<ErrorMode>()];

    public string CodeSnippet
    {
        get
        {
            var query = Mode switch
            {
                "Commands" => CodeText.Lines(
                    $"var commands = Enumerable.Range(1, {DemoSpec.SqlStatementCount}).Select(i =>",
                    "{",
                    UseTransaction ? $"    var cmd = \"INSERT INTO {TableName} ... ON CONFLICT DO UPDATE\";" : $"    var cmd = \"INSERT INTO {TableName} ...\";",
                    "    return (cmd, (Action<IDbCommand>)(c => ConfigureParams(c, i)));",
                    "});",
                    "var affected = await commands.ExecuteCommandsParallelAsync(() => new SqliteConnection(cs), options, ct);"),
                "Bulk" => CodeText.Lines(
                    $"var bulk = new BulkOperationOptions {{ BatchSize = {DemoSpec.SqlBulkBatchSize}, UseTransaction = {UseTransaction.ToString().ToLowerInvariant()}, SqlOptions = options }};",
                    "var affected = await rows.BulkInsertAsync(() => new SqliteConnection(cs), BuildBatchCommand, bulk, ct);"),
                _ => CodeText.Lines(
                    $"var queries = Enumerable.Range(1, {DemoSpec.SqlStatementCount}).Select(i => (\"SELECT COUNT(*) FROM {TableName} WHERE CustomerId = @id\", ConfigureId));",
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
        OnPropertyChanged(nameof(TotalStatements));
        OnPropertyChanged(nameof(StatementsText));
        OnPropertyChanged(nameof(Waiting));
        OnPropertyChanged(nameof(WaitingText));
        OnPropertyChanged(nameof(PoolCaption));
        OnPropertyChanged(nameof(PoolSummary));
        OnPropertyChanged(nameof(PoolTabSummary));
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
        _renderedCompletions = 0;
        _renderedErrors = 0;
        Statements = 0;
        PoolConnections = 0;
        Errors = 0;
        RowsPerSecond = 0;
        _rowsMaterialized = 0;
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
        BeginRun();
        NotifyComputed();
    }

    protected override void OnTick()
    {
        var monitor = Monitor;
        if (monitor is null)
        {
            FinishRun();
            return;
        }

        Statements = Math.Min(TotalStatements, monitor.Completed + monitor.ErrorCount);
        PoolConnections = monitor.Active;
        _rowsMaterialized = monitor.RowsMaterialized;
        var elapsed = monitor.Elapsed.TotalSeconds;
        RowsPerSecond = elapsed > 0.05 ? monitor.RowsMaterialized / elapsed : 0;

        var completions = monitor.Completions;
        while (_renderedCompletions < completions.Count)
            AddRow(completions[_renderedCompletions++]);

        var errors = monitor.Errors;
        while (_renderedErrors < errors.Count)
        {
            var e = errors[_renderedErrors++];
            ErrorRows.Insert(0, new DbErrorRow($"@id = {e.ItemIndex + 1}", e.ExceptionType, e.Message));
        }

        Errors = monitor.ErrorCount + monitor.Fallbacks;

        UpdatePoolSlots();
        RebuildLanes();
        NotifyComputed();

        if (!monitor.IsCompleted)
            return;

        PoolConnections = 0;
        UpdatePoolSlots();
        FinishRun();
    }

    private void AddRow(DemoCompletionSnapshot completion)
    {
        var kind = completion.Failed ? "fail" : completion.Attempts > 1 ? "warn" : "ok";
        var outcome = completion.Failed
            ? "Failed"
            : completion.Attempts > 1
                ? $"Retried ({completion.Attempts} attempts)"
                : Mode switch
                {
                    "Bulk" => "batch committed",
                    _ => "completed"
                };
        StatementsList.Insert(0,
            new SqlStatementRow
            {
                Key = $"@id = {completion.Index + 1}",
                Command = Mode switch
                {
                    "Queries" => $"SELECT {TableName}",
                    "Commands" => $"INSERT {TableName}",
                    _ => $"BULK {TableName}"
                },
                DurationText = string.Format(CultureInfo.InvariantCulture, "{0:0} ms", completion.DurationMs),
                Connection = $"conn #{(completion.Index % Math.Max(1, PoolMax)) + 1}",
                Outcome = outcome,
                Kind = kind
            });
        while (StatementsList.Count > 40)
            StatementsList.RemoveAt(StatementsList.Count - 1);
    }

    private void RebuildLanes()
    {
        LaneRows.Clear();
        foreach (var row in StatementsList.Take(5)) LaneRows.Add(row);
        var started = Monitor?.Started ?? Statements;
        if (LaneRows.Count >= 5 || Monitor is null || Monitor.IsCompleted)
            return;

        for (var i = LaneRows.Count; i < 5; i++)
        {
            LaneRows.Add(new SqlStatementRow
            {
                Key = $"@id = {started + i + 1}",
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
        RunMonitoredAsync((token, monitor) => DemoExecutor.RunSqlAsync(
                token,
                new SqlRunOptions(
                    Provider,
                    Mode,
                    CommandTimeout,
                    Concurrency,
                    Isolation,
                    UseTransaction,
                    ErrorMode),
                monitor),
            ct);
}

public sealed partial class SqlServerViewModel : DemoViewModelBase
{
    private int _renderedErrors;

    [ObservableProperty]
    private int _rowsLoaded;
    [ObservableProperty]
    private int _selectedTab;
    [ObservableProperty]
    private string _sourceType = "DataTable";
    [ObservableProperty]
    private int _batchSize = DemoSpec.SqlProviderBatchSize;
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
    public int TotalRows => DemoSpec.SqlServerTotalRows;
    public string RowsText => string.Format(CultureInfo.InvariantCulture, "{0:N0} / {1:N0}", RowsLoaded, TotalRows);
    public string TotalRowsText => TotalRows.ToString("N0", CultureInfo.InvariantCulture);
    public string PercentText => string.Format(CultureInfo.InvariantCulture, "{0:0}%", RowsLoaded * 100.0 / TotalRows);
    public double Percent => RowsLoaded * 100.0 / TotalRows;
    public string CommittedRows => RowsLoaded.ToString("N0", CultureInfo.InvariantCulture);
    public bool IsDataTable => SourceType == "DataTable";
    public bool IsIDataReader => SourceType == "IDataReader";
    public string EmptyStateText => $"No bulk-copy errors across {Batches} batches ({CommittedRows} rows committed).";
    public string BulkOptionsText => $"TABLOCK · {(KeepIdentity ? "KeepIdentity" : "no KeepIdentity")} ·\n{(CheckConstraints ? "CheckConstraints" : "no CheckConstraints")} · timeout {Timeout} s";
    public int Batches => Monitor is null ? 0 : Monitor.Completed + Monitor.ErrorCount;
    public string BatchesText => Batches.ToString(CultureInfo.InvariantCulture);
    public int ActiveStreams => Monitor?.Active ?? 0;
    public int TotalBatches => (int)Math.Ceiling(TotalRows / (double)Math.Max(1, BatchSize));
    public string BatchCaption => $"{ActiveStreams} active · {BatchSize / 1000.0:0.#}k/batch";

    public string ThroughputText => RowsLoaded == 0 || Monitor is null
        ? "0 rows/s"
        : string.Format(CultureInfo.InvariantCulture, "{0:N0} rows/s", RowsLoaded / Math.Max(0.1, Monitor.Elapsed.TotalSeconds));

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
        $"    columnMappings: new Dictionary<string, string> {{ {string.Join(", ", Mappings.Select(static m => $"[\"{m.Source}\"] = \"{m.Destination}\""))} }},",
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

    private void RebuildBatches() => RebuildBatches(Monitor);

    private void RebuildBatches(DemoRunMonitor? monitor)
    {
        BatchRows.Clear();
        SourceBatchRows.Clear();
        var current = monitor is null ? 0 : Math.Min(TotalBatches, monitor.Completed + monitor.ErrorCount);
        var from = Math.Max(1, current - 1);
        var to = Math.Min(TotalBatches, Math.Max(current + 3, from + 3));
        for (var b = from; b <= to; b++)
        {
            var index = b - 1;
            var completion = monitor?.Completions.FirstOrDefault(c => c.Index == index);
            var failed = monitor?.Errors.FirstOrDefault(e => e.ItemIndex == index) is not null;
            var streaming = monitor?.ActiveItems.Any(a => a.Index == index) == true;
            var rows = Math.Min(BatchSize, TotalRows - (index * BatchSize));
            var state = failed ? "Failed" : completion is not null ? "Committed" : streaming ? "Streaming" : "Queued";
            var kind = failed ? "fail" : completion is not null ? "ok" : streaming ? "run" : "queued";
            var rowsText = rows.ToString("N0", CultureInfo.InvariantCulture);
            BatchRows.Add(new ProviderBatchRow
            {
                Label = $"Batch #{b:00}",
                TypeText = $"stream {((b - 1) % Math.Max(1, Concurrency)) + 1}",
                RowsText = rowsText,
                ElapsedText = completion is not null
                    ? string.Format(CultureInfo.InvariantCulture, "{0:0} ms", completion.DurationMs)
                    : streaming
                        ? "running"
                        : "—",
                StateText = state,
                Kind = kind
            });
            SourceBatchRows.Add(new ProviderBatchRow
            {
                Label = $"Batch #{b:00}",
                TypeText = "rows",
                RowsText = rowsText,
                StateText = state,
                Kind = kind
            });
        }
    }

    protected override void OnReset()
    {
        _renderedErrors = 0;
        RowsLoaded = 0;
        Errors = 0;
        ErrorRows.Clear();
        SelectedTab = 0;
        RebuildBatches(null);
        NotifyComputed();
    }

    protected override void OnStarted()
    {
        OnReset();
        BeginRun();
    }

    protected override void OnTick()
    {
        var monitor = Monitor;
        if (monitor is null)
        {
            FinishRun();
            return;
        }

        RowsLoaded = (int)Math.Min(int.MaxValue, monitor.RowsMaterialized);
        var errors = monitor.Errors;
        while (_renderedErrors < errors.Count)
        {
            var e = errors[_renderedErrors++];
            ErrorRows.Insert(0, new DbErrorRow($"Batch #{e.ItemIndex + 1:00}", e.ExceptionType, e.Message));
        }

        Errors = monitor.ErrorCount;
        RebuildBatches(monitor);
        NotifyComputed();

        if (!monitor.IsCompleted)
            return;

        NotifyComputed();
        FinishRun();
    }

    private void NotifyComputed()
    {
        OnPropertyChanged(nameof(BatchCaption));
        OnPropertyChanged(nameof(ThroughputText));
        OnPropertyChanged(nameof(EmptyStateText));
        OnPropertyChanged(nameof(ErrorsCaption));
    }

    protected override Task RunLibraryDemoAsync(CancellationToken ct) =>
        RunMonitoredAsync((token, monitor) => DemoExecutor.RunSqlServerSimulatedAsync(
                token,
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
                    CheckConstraints),
                monitor),
            ct);
}

// ReSharper disable once MemberCanBeInternal
public sealed partial class PostgreSqlViewModel : DemoViewModelBase
{
    private int _renderedErrors;

    [ObservableProperty]
    private int _rowsLoaded;
    [ObservableProperty]
    private string _format = "Binary";
    [ObservableProperty]
    private int _selectedTab;
    [ObservableProperty]
    private string _table = TableSpec.DefaultTableInput;
    [ObservableProperty]
    private int _batchSize = DemoSpec.SqlProviderBatchSize;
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
    public int TotalRows => DemoSpec.PostgreSqlTotalRows;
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
    public int Batches => Monitor is null ? 0 : Monitor.Completed + Monitor.ErrorCount;
    public string BatchesText => Batches.ToString(CultureInfo.InvariantCulture);
    public int TotalBatches => (int)Math.Ceiling(TotalRows / (double)Math.Max(1, BatchSize));
    public int ActiveImporters => Monitor?.Active ?? 0;
    public string BatchCaption => $"{ActiveImporters} active";

    public string ThroughputText => RowsLoaded == 0 || Monitor is null
        ? "0 rows/s"
        : string.Format(CultureInfo.InvariantCulture, "{0:N0} rows/s", RowsLoaded / Math.Max(0.1, Monitor.Elapsed.TotalSeconds));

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

    private (string Name, List<string> Columns) ParseTable() => TableSpec.Parse(Table);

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
        IEnumerable<string> sourceCols = cols.Count > 0 ? cols : TableSpec.DefaultColumns;
        foreach (var c in sourceCols)
            MappingRows.Add(new MappingRow($"source.{c}", $"{TargetTable}.{c}"));
    }

    private void RebuildBatches() => RebuildBatches(Monitor);

    private void RebuildBatches(DemoRunMonitor? monitor)
    {
        ChunkRows.Clear();
        BatchRows.Clear();
        var current = monitor is null ? 0 : Math.Min(TotalBatches, monitor.Completed + monitor.ErrorCount);
        var from = Math.Max(1, current - 1);
        var to = Math.Min(TotalBatches, Math.Max(current + 3, from + 3));
        for (var b = from; b <= to; b++)
        {
            var index = b - 1;
            var completion = monitor?.Completions.FirstOrDefault(c => c.Index == index);
            var failed = monitor?.Errors.FirstOrDefault(e => e.ItemIndex == index) is not null;
            var streaming = monitor?.ActiveItems.Any(a => a.Index == index) == true;
            var rows = Math.Min(BatchSize, TotalRows - (index * BatchSize));
            var state = failed ? "Failed" : completion is not null ? "Committed" : streaming ? "Streaming" : "Queued";
            var kind = failed ? "fail" : completion is not null ? "ok" : streaming ? "run" : "queued";
            var rowsText = rows.ToString("N0", CultureInfo.InvariantCulture);
            ChunkRows.Add(new ProviderBatchRow
            {
                Label = $"Chunk #{b:00}",
                TypeText = "rows",
                RowsText = rowsText,
                StateText = state,
                Kind = kind
            });
            BatchRows.Add(new ProviderBatchRow
            {
                Label = $"#{b:00}",
                TypeText = "COPY",
                RowsText = rowsText,
                ElapsedText = completion is not null
                    ? string.Format(CultureInfo.InvariantCulture, "{0:0} ms", completion.DurationMs)
                    : streaming
                        ? "running"
                        : "—",
                StateText = state,
                Kind = kind
            });
        }
    }

    protected override void OnReset()
    {
        _renderedErrors = 0;
        RowsLoaded = 0;
        Errors = 0;
        ErrorRows.Clear();
        SelectedTab = 0;
        RebuildMappings();
        RebuildBatches(null);
        NotifyComputed();
    }

    protected override void OnStarted()
    {
        OnReset();
        BeginRun();
    }

    protected override void OnTick()
    {
        var monitor = Monitor;
        if (monitor is null)
        {
            FinishRun();
            return;
        }

        RowsLoaded = (int)Math.Min(int.MaxValue, monitor.RowsMaterialized);
        var errors = monitor.Errors;
        while (_renderedErrors < errors.Count)
        {
            var e = errors[_renderedErrors++];
            ErrorRows.Insert(0, new DbErrorRow($"Chunk #{e.ItemIndex + 1:00}", e.ExceptionType, e.Message));
        }

        Errors = monitor.ErrorCount;
        RebuildBatches(monitor);
        NotifyComputed();

        if (!monitor.IsCompleted)
            return;

        NotifyComputed();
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
        RunMonitoredAsync((token, monitor) => DemoExecutor.RunPostgreSqlSimulatedAsync(token,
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
                    TotalRows),
                monitor),
            ct);
}

// ReSharper disable once MemberCanBeInternal
public sealed partial class MySqlViewModel : DemoViewModelBase
{
    private int _renderedErrors;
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
    private string _table = TableSpec.DefaultTableInput;
    [ObservableProperty]
    private string _fieldTerminator = ",";
    [ObservableProperty]
    private string _lineTerminator = "\\n";
    [ObservableProperty]
    private int _batchSize = DemoSpec.SqlProviderBatchSize;
    [ObservableProperty]
    private int _concurrency = 4;
    [ObservableProperty]
    private int _errors;
    [ObservableProperty]
    private int _activeWorkers;

    // ReSharper disable once MemberCanBeMadeStatic.Global
    // ReSharper disable once MemberCanBePrivate.Global
    public int TotalRows => DemoSpec.MySqlTotalRows;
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
    public int Batches => Monitor is null ? 0 : Monitor.Completed + Monitor.ErrorCount;
    public string BatchesText => Batches.ToString(CultureInfo.InvariantCulture);

    public string ThroughputText => RowsLoaded == 0 || Monitor is null
        ? "0 rows/s"
        : string.Format(CultureInfo.InvariantCulture, "{0:N0} rows/s", RowsLoaded / Math.Max(0.1, Monitor.Elapsed.TotalSeconds));

    public string FilesCaption => IsCsvFiles ? $"{DemoSpec.MySqlFileCount} CSV files" : "in-memory CSV strings";
    public string FilesValueText => IsCsvFiles ? DemoSpec.MySqlFileCount.ToString(CultureInfo.InvariantCulture) : "0";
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

    private (string Name, List<string> Columns) ParseTable() => TableSpec.Parse(Table);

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
        IEnumerable<string> sourceCols = cols.Count > 0 ? cols : TableSpec.DefaultColumns;
        foreach (var c in sourceCols)
            MappingRows.Add(new MappingRow($"csv.{c}", $"{TargetTable}.{c}"));
    }

    private void RebuildBatches() => RebuildBatches(Monitor);

    private void RebuildBatches(DemoRunMonitor? monitor)
    {
        BatchRows.Clear();
        var current = monitor is null ? 0 : Math.Min(TotalBatches, monitor.Completed + monitor.ErrorCount);
        var from = Math.Max(1, current - 1);
        var to = Math.Min(TotalBatches, Math.Max(current + 3, from + 3));
        for (var b = from; b <= to; b++)
        {
            var index = b - 1;
            var completion = monitor?.Completions.FirstOrDefault(c => c.Index == index);
            var failed = monitor?.Errors.FirstOrDefault(e => e.ItemIndex == index) is not null;
            var streaming = monitor?.ActiveItems.Any(a => a.Index == index) == true;
            var rows = Math.Min(BatchSize, TotalRows - (index * BatchSize));
            var state = failed ? "1 error" : completion is not null ? "Loaded" : streaming ? "Streaming" : "Queued";
            var kind = failed ? "fail" : completion is not null ? "ok" : streaming ? "run" : "queued";
            BatchRows.Add(new ProviderBatchRow
            {
                Label = $"#{b:00}",
                TypeText = BatchSource(b),
                RowsText = rows.ToString("N0", CultureInfo.InvariantCulture),
                ElapsedText = completion is not null
                    ? string.Format(CultureInfo.InvariantCulture, "{0:0} ms", completion.DurationMs)
                    : streaming
                        ? "running"
                        : "—",
                StateText = state,
                Kind = kind
            });
        }
    }

    private string BatchSource(int batch) =>
        IsCsvFiles ? $"users-{((batch - 1) % DemoSpec.MySqlFileCount) + 1:00}.csv" : $"in-memory chunk #{batch:00}";

    private void RebuildFiles() => RebuildFiles(Monitor);

    private void RebuildFiles(DemoRunMonitor? monitor)
    {
        FileRows.Clear();
        if (IsCsvFiles)
        {
            const int fileCount = DemoSpec.MySqlFileCount;
            var rowsPerFile = TotalRows / fileCount;
            for (var f = 1; f <= fileCount; f++)
            {
                // Batches that hold rows of this file; neighboring files share a batch when the sizes do not line up.
                var first = (f - 1) * rowsPerFile / Math.Max(1, BatchSize);
                var last = Math.Min(TotalBatches, (int)Math.Ceiling(f * rowsPerFile / (double)Math.Max(1, BatchSize)));
                var failed = Enumerable.Range(first, Math.Max(0, last - first))
                    .Any(i => monitor?.Errors.Any(e => e.ItemIndex == i) == true);
                var completed = Enumerable.Range(first, Math.Max(0, last - first))
                    .Count(i => monitor?.Completions.Any(c => c.Index == i) == true);
                var active = Enumerable.Range(first, Math.Max(0, last - first))
                    .Any(i => monitor?.ActiveItems.Any(a => a.Index == i) == true);
                var state = failed ? "1 error" : completed >= last - first ? "Loaded" : completed > 0 || active ? "Streaming" : "Queued";
                var kind = failed ? "fail" : state == "Loaded" ? "ok" : state == "Streaming" ? "run" : "queued";
                FileRows.Add(new MySqlFileRow
                {
                    File = $"users-{f:00}.csv",
                    Rows = rowsPerFile.ToString("N0", CultureInfo.InvariantCulture),
                    Size = string.Format(CultureInfo.InvariantCulture, "{0:0.0} MB", rowsPerFile * DemoSpec.MySqlCsvBytesPerRow / (1024.0 * 1024.0)),
                    State = state,
                    Kind = kind
                });
            }
        }
        else
        {
            var current = monitor is null ? 0 : Math.Min(TotalBatches, monitor.Completed + monitor.ErrorCount);
            var from = Math.Max(1, current - 1);
            var to = Math.Min(Math.Max(1, TotalBatches), Math.Max(current + 3, from + 3));
            for (var b = from; b <= to; b++)
            {
                var index = b - 1;
                var completion = monitor?.Completions.FirstOrDefault(c => c.Index == index);
                var failed = monitor?.Errors.FirstOrDefault(e => e.ItemIndex == index) is not null;
                var active = monitor?.ActiveItems.Any(a => a.Index == index) == true;
                var state = failed ? "1 error" : completion is not null ? "Loaded" : active ? "Streaming" : "Queued";
                var kind = failed ? "fail" : completion is not null ? "ok" : active ? "run" : "queued";
                var rows = Math.Min(BatchSize, TotalRows - (index * BatchSize));
                FileRows.Add(new MySqlFileRow
                {
                    File = $"strings-batch #{b:00}",
                    Rows = rows.ToString("N0", CultureInfo.InvariantCulture),
                    Size = string.Format(CultureInfo.InvariantCulture, "{0:0.0} MB", rows * DemoSpec.MySqlCsvBytesPerRow / (1024.0 * 1024.0)),
                    State = state,
                    Kind = kind
                });
            }
        }
    }

    protected override void OnReset()
    {
        _renderedErrors = 0;
        RowsLoaded = 0;
        Errors = 0;
        ActiveWorkers = 0;
        ErrorRows.Clear();
        SelectedTab = 0;
        RebuildMappings();
        RebuildBatches(null);
        RebuildFiles(null);
        NotifyComputed();
    }

    protected override void OnStarted()
    {
        OnReset();
        BeginRun();
    }

    protected override void OnTick()
    {
        var monitor = Monitor;
        if (monitor is null)
        {
            FinishRun();
            return;
        }

        RowsLoaded = (int)Math.Min(int.MaxValue, monitor.RowsMaterialized);
        var errors = monitor.Errors;
        while (_renderedErrors < errors.Count)
        {
            var e = errors[_renderedErrors++];
            ErrorRows.Insert(0, new DbErrorRow($"Batch #{e.ItemIndex + 1:00}", e.ExceptionType, e.Message));
        }

        Errors = monitor.ErrorCount;
        ActiveWorkers = monitor.Active;
        RebuildBatches(monitor);
        RebuildFiles(monitor);
        NotifyComputed();

        if (!monitor.IsCompleted)
            return;

        ActiveWorkers = 0;
        NotifyComputed();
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
        RunMonitoredAsync((token, monitor) => DemoExecutor.RunMySqlSimulatedAsync(token,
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
                    LineTerminator: LineTerminator),
                monitor),
            ct);
}
