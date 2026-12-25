using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rivulet.Lab.Services;

namespace Rivulet.Lab.ViewModels;

public sealed record DbErrorRow(string Key, string Exception, string Detail);

public partial class SqlViewModel : DemoViewModelBase
{
    private int _tick;
    public override string PackageKey => "Sql";
    public override string PackageLabel => "Rivulet.Sql";
    public override string ScreenTitle => "Parallel ADO.NET queries, commands & bulk inserts";
    public override string ScreenSubtitle => "Connection-pool-aware parallel DbConnection execution with per-item transactions and transient deadlock retries.";
    public override string InfoText => "Rivulet.Sql executes queries, commands, and bulk operations over any ADO.NET DbConnection in parallel while respecting connection-pool limits. Options cover CommandTimeout, IsolationLevel, AutoManageConnection, and OnSqlErrorAsync.";

    [ObservableProperty] private int _statements;
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private string _mode = "Queries";
    [ObservableProperty] private string _provider = "Generic ADO.NET";
    [ObservableProperty] private int _commandTimeout = 30;
    [ObservableProperty] private string _isolation = "ReadCommitted";
    [ObservableProperty] private bool _useTransaction = true;
    [ObservableProperty] private int _concurrency = 8;
    [ObservableProperty] private string _errorMode = "CollectAndContinue";
    [ObservableProperty] private int _poolConnections;
    [ObservableProperty] private int _errors;
    [ObservableProperty] private double _rowsPerSecond;
    public int TotalStatements => 40;
    public string StatementsText => $"{Statements} / {TotalStatements}";
    public bool IsQueries => Mode == "Queries";
    public bool IsCommands => Mode == "Commands";
    public bool IsBulk => Mode == "Bulk";
    public bool HasErrors => Errors > 0;
    public bool HasNoErrors => Errors == 0;
    public string ErrorModeText => ErrorMode;
    public string ThroughputText => $"{RowsPerSecond:0} rows/s";
    public string PoolSummary => $"{PoolConnections}  10 max · 1 waiting";
    public string PoolLarge => $"Active {PoolConnections} /\nPool 10";
    public string PoolCaption => $"10 max · {Waiting} waiting";
    public string TimeoutCaption => $"{CommandTimeout} s timeout";
    public int Waiting => Statements > 0 && Statements < TotalStatements ? 1 : 0;
    public string WaitingText => $"Waiting: {Waiting}";
    public string RowsMaterializedText => (Statements * 410).ToString("N0", CultureInfo.InvariantCulture);
    public string LatencyText => Statements > 0 ? "21.4 ms" : "—";
    public string PoolTabSummary => $"Active {PoolConnections} · Idle {Math.Max(0, 8 - PoolConnections)} · Waiting {Waiting} · Max pool size 10";
    public ObservableCollection<DbErrorRow> ErrorRows { get; } = [];
    public IReadOnlyList<string> Providers { get; } = ["Generic ADO.NET", "SQL Server", "PostgreSQL", "MySQL"];
    public IReadOnlyList<string> IsolationLevels { get; } = ["ReadCommitted", "ReadUncommitted", "RepeatableRead", "Serializable"];
    public IReadOnlyList<string> ErrorModes { get; } = ["CollectAndContinue", "FailFast", "BestEffort"];

    public SqlViewModel() => OnReset();
    [RelayCommand] private void SetMode(string m) => Mode = m;
    partial void OnModeChanged(string value) { OnPropertyChanged(nameof(IsQueries)); OnPropertyChanged(nameof(IsCommands)); OnPropertyChanged(nameof(IsBulk)); }
    partial void OnStatementsChanged(int value)
    {
        OnPropertyChanged(nameof(StatementsText)); OnPropertyChanged(nameof(Waiting)); OnPropertyChanged(nameof(WaitingText));
        OnPropertyChanged(nameof(PoolCaption)); OnPropertyChanged(nameof(RowsMaterializedText)); OnPropertyChanged(nameof(LatencyText));
        OnPropertyChanged(nameof(PoolTabSummary));
    }
    partial void OnErrorsChanged(int value) { OnPropertyChanged(nameof(HasErrors)); OnPropertyChanged(nameof(HasNoErrors)); }
    partial void OnPoolConnectionsChanged(int value)
    {
        OnPropertyChanged(nameof(PoolSummary)); OnPropertyChanged(nameof(PoolLarge)); OnPropertyChanged(nameof(PoolTabSummary));
    }
    partial void OnCommandTimeoutChanged(int value) => OnPropertyChanged(nameof(TimeoutCaption));
    partial void OnRowsPerSecondChanged(double value) => OnPropertyChanged(nameof(ThroughputText));
    partial void OnErrorModeChanged(string value) => OnPropertyChanged(nameof(ErrorModeText));

    protected override void OnReset() { _tick = 0; Statements = 0; PoolConnections = 0; Errors = 0; RowsPerSecond = 0; ErrorRows.Clear(); SelectedTab = 0; }
    protected override void OnStarted() { OnReset(); PoolConnections = Math.Min(Concurrency, 8); OnPropertyChanged(nameof(PoolSummary)); OnPropertyChanged(nameof(PoolLarge)); }
    protected override void OnTick()
    {
        if (Statements >= TotalStatements) { FinishRun(); return; }
        _tick++;
        if (_tick % 2 != 0) return;
        Statements = Math.Min(TotalStatements, Statements + 1);
        PoolConnections = Statements >= TotalStatements ? 0 : Math.Min(Concurrency, Math.Min(8, Statements + 2));
        RowsPerSecond = 120 + Statements * 12.2;
        if (Errors == 0 && Statements == 8)
        {
            Errors++;
            ErrorRows.Add(new DbErrorRow("@id = 19", "DbException", "Deadlock victim chosen after 3 retry attempts"));
        }
        if (Errors == 1 && Statements == 20)
        {
            Errors++;
            ErrorRows.Add(new DbErrorRow("@id = 45", "SqlTimeoutException", $"CommandTimeout ({CommandTimeout} s) expired waiting on lock"));
        }
        if (Statements >= TotalStatements) FinishRun();
    }
    protected override Task RunLibraryDemoAsync(CancellationToken ct) =>
        DemoExecutor.RunSqlAsync(ct, CommandTimeout, Concurrency, ErrorMode);
}

public partial class SqlServerViewModel : DemoViewModelBase
{
    private int _tick;
    public override string PackageKey => "SqlServer";
    public override string PackageLabel => "Rivulet.Sql.SqlServer";
    public override string ScreenTitle => "High-speed parallel SqlBulkCopy";
    public override string ScreenSubtitle => "Partitioned SqlBulkCopy streams with explicit column mappings, KeepIdentity, and CheckConstraints.";
    public override string InfoText => "Rivulet.Sql.SqlServer partitions a source (DataTable or IDataReader) into batches and runs SqlBulkCopy in parallel with configurable BatchSize, BulkCopyTimeout, SqlBulkCopyOptions, and custom column mappings.";

    [ObservableProperty] private int _rowsLoaded;
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private string _sourceType = "DataTable";
    [ObservableProperty] private int _batchSize = 5000;
    [ObservableProperty] private int _timeout = 60;
    [ObservableProperty] private bool _keepIdentity = true;
    [ObservableProperty] private bool _checkConstraints = true;
    [ObservableProperty] private int _concurrency = 4;
    [ObservableProperty] private string _errorMode = "CollectAndContinue";
    public int TotalRows => 100000;
    public string RowsText => $"{RowsLoaded:N0} / {TotalRows:N0}";
    public string PercentText => $"{RowsLoaded * 100 / TotalRows}%";
    public double Percent => RowsLoaded * 100.0 / TotalRows;
    public string CommittedRows => RowsLoaded.ToString("N0", CultureInfo.InvariantCulture);
    public bool IsDataTable => SourceType == "DataTable";
    public bool IsIDataReader => SourceType == "IDataReader";
    public string EmptyStateText => $"No bulk-copy errors across {Batches} batches ({CommittedRows} rows committed).";
    public string BulkOptionsText => $"TABLOCK · {(KeepIdentity ? "KeepIdentity" : "no KeepIdentity")} ·\n{(CheckConstraints ? "CheckConstraints" : "no CheckConstraints")}";
    public int Batches => RowsLoaded == 0 ? 0 : (RowsLoaded + BatchSize - 1) / Math.Max(1, BatchSize);
    public string BatchesText => Batches.ToString(CultureInfo.InvariantCulture);
    public string BatchCaption => $"{Math.Min(Concurrency, 4)} active · {BatchSize / 1000.0:0.#}k/batch";
    public string ThroughputText => RowsLoaded == 0 ? "0 rows/s" : $"{RowsLoaded / Math.Max(1, _tick * 0.1):N0} rows/s";
    public string ErrorsText => "0";
    public string ErrorsCaption => RowsLoaded > 0 ? "clean run" : "no errors";
    public string StreamsCaption => $"{Concurrency} streams";
    public string SourceBatchesCaption => $"Source DataTable batches ({BatchSize:N0} rows)";
    public string MappingSummary => "UserId → Id · FullName → Name · EmailAddress → Email";
    public IReadOnlyList<string> SourceTypes { get; } = ["DataTable", "IDataReader"];
    public IReadOnlyList<string> ErrorModes { get; } = ["CollectAndContinue", "FailFast", "BestEffort"];

    public SqlServerViewModel() => OnReset();
    [RelayCommand] private void SetSourceType(string s) => SourceType = s;
    partial void OnSourceTypeChanged(string value) { OnPropertyChanged(nameof(IsDataTable)); OnPropertyChanged(nameof(IsIDataReader)); }
    partial void OnRowsLoadedChanged(int value)
    {
        OnPropertyChanged(nameof(RowsText)); OnPropertyChanged(nameof(PercentText));
        OnPropertyChanged(nameof(Percent)); OnPropertyChanged(nameof(CommittedRows)); OnPropertyChanged(nameof(EmptyStateText));
        OnPropertyChanged(nameof(Batches)); OnPropertyChanged(nameof(BatchesText)); OnPropertyChanged(nameof(ThroughputText));
        OnPropertyChanged(nameof(ErrorsCaption));
    }
    partial void OnBatchSizeChanged(int value) { OnPropertyChanged(nameof(BatchCaption)); OnPropertyChanged(nameof(SourceBatchesCaption)); OnPropertyChanged(nameof(Batches)); OnPropertyChanged(nameof(BatchesText)); }
    partial void OnConcurrencyChanged(int value) { OnPropertyChanged(nameof(BatchCaption)); OnPropertyChanged(nameof(StreamsCaption)); }
    partial void OnKeepIdentityChanged(bool value) => OnPropertyChanged(nameof(BulkOptionsText));
    partial void OnCheckConstraintsChanged(bool value) => OnPropertyChanged(nameof(BulkOptionsText));

    protected override void OnReset() { _tick = 0; RowsLoaded = 0; SelectedTab = 0; }
    protected override void OnStarted() { OnReset(); }
    protected override void OnTick()
    {
        if (RowsLoaded >= TotalRows) { FinishRun(); return; }
        _tick++;
        if (_tick % 2 != 0) return;
        var step = Math.Max(100, BatchSize * Math.Max(1, Concurrency) / 5);
        RowsLoaded = Math.Min(TotalRows, RowsLoaded + step);
        if (RowsLoaded >= TotalRows) FinishRun();
    }
    protected override Task RunLibraryDemoAsync(CancellationToken ct) => DemoExecutor.RunSqlServerSimulatedAsync(ct, BatchSize, Concurrency);
}

public partial class PostgreSqlViewModel : DemoViewModelBase
{
    private int _tick;
    public override string PackageKey => "PostgreSql";
    public override string PackageLabel => "Rivulet.Sql.PostgreSql";
    public override string ScreenTitle => "Parallel Npgsql binary COPY streams";
    public override string ScreenSubtitle => "High-throughput NpgsqlBeginBinaryImport workers streaming typed rows into PostgreSQL tables.";
    public override string InfoText => "Rivulet.Sql.PostgreSql streams rows into PostgreSQL tables in parallel using COPY through NpgsqlBinaryImporter, NpgsqlRawCopyStream, or text COPY. Choose Binary, CSV, or Text format with batch size and column configuration.";

    [ObservableProperty] private int _rowsLoaded;
    [ObservableProperty] private string _format = "Binary";
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private string _table = "users (id, name, email)";
    [ObservableProperty] private int _batchSize = 5000;
    [ObservableProperty] private int _concurrency = 4;
    [ObservableProperty] private string _delimiter = ",";
    [ObservableProperty] private string _quote = "\"";
    [ObservableProperty] private bool _header = true;
    [ObservableProperty] private int _errors;
    public int TotalRows => 100000;
    public bool IsBinary => Format == "Binary";
    public bool IsCsv => Format == "CSV";
    public bool IsText => Format == "Text";
    public bool UsesTextOptions => !IsBinary;
    public string RowsText => $"{RowsLoaded:N0} / {TotalRows:N0}";
    public string PercentText => $"{RowsLoaded * 100 / TotalRows}%";
    public double Percent => RowsLoaded * 100.0 / TotalRows;
    public string CommittedRows => RowsLoaded.ToString("N0", CultureInfo.InvariantCulture);
    public string FormatSpeedHint => Format switch { "Binary" => "Fastest · lowest memory", "CSV" => "CSV text with delimiter and header", _ => "Tab-delimited text stream" };
    public string CopyCommandText => Format switch
    {
        "CSV" => $"COPY users (id, name, email) FROM STDIN (FORMAT CSV{(Header ? ", HEADER" : "")}, DELIMITER '{Delimiter}')",
        "Text" => $"COPY users (id, name, email) FROM STDIN (FORMAT TEXT, DELIMITER '{Delimiter}')",
        _ => "COPY users (id, name, email) FROM STDIN (FORMAT BINARY)"
    };
    public bool HasErrors => Errors > 0;
    public bool HasNoErrors => Errors == 0;
    public int Batches => RowsLoaded == 0 ? 0 : (RowsLoaded + BatchSize - 1) / Math.Max(1, BatchSize);
    public string BatchesText => Batches.ToString(CultureInfo.InvariantCulture);
    public string BatchCaption => $"{Concurrency} active";
    public string ThroughputText => RowsLoaded == 0 ? "0 rows/s" : $"{RowsLoaded / Math.Max(1, _tick * 0.1):N0} rows/s";
    public string ImportersCaption => $"{Concurrency} parallel importers";
    public ObservableCollection<DbErrorRow> ErrorRows { get; } = [];

    public PostgreSqlViewModel() => OnReset();
    [RelayCommand] private void SetFormat(string f) => Format = f;
    partial void OnFormatChanged(string value)
    {
        OnPropertyChanged(nameof(IsBinary)); OnPropertyChanged(nameof(IsCsv)); OnPropertyChanged(nameof(IsText));
        OnPropertyChanged(nameof(UsesTextOptions)); OnPropertyChanged(nameof(FormatSpeedHint)); OnPropertyChanged(nameof(CopyCommandText));
    }
    partial void OnHeaderChanged(bool value) => OnPropertyChanged(nameof(CopyCommandText));
    partial void OnDelimiterChanged(string value) => OnPropertyChanged(nameof(CopyCommandText));
    partial void OnRowsLoadedChanged(int value)
    {
        OnPropertyChanged(nameof(RowsText)); OnPropertyChanged(nameof(PercentText));
        OnPropertyChanged(nameof(Percent)); OnPropertyChanged(nameof(CommittedRows));
        OnPropertyChanged(nameof(Batches)); OnPropertyChanged(nameof(BatchesText)); OnPropertyChanged(nameof(ThroughputText));
    }
    partial void OnBatchSizeChanged(int value) { OnPropertyChanged(nameof(Batches)); OnPropertyChanged(nameof(BatchesText)); }
    partial void OnConcurrencyChanged(int value) { OnPropertyChanged(nameof(BatchCaption)); OnPropertyChanged(nameof(ImportersCaption)); }
    partial void OnErrorsChanged(int value) { OnPropertyChanged(nameof(HasErrors)); OnPropertyChanged(nameof(HasNoErrors)); }

    protected override void OnReset() { _tick = 0; RowsLoaded = 0; Errors = 0; ErrorRows.Clear(); SelectedTab = 0; }
    protected override void OnStarted() { OnReset(); }
    protected override void OnTick()
    {
        if (RowsLoaded >= TotalRows) { FinishRun(); return; }
        _tick++;
        if (_tick % 2 != 0) return;
        var step = Math.Max(100, BatchSize * Math.Max(1, Concurrency) / 5);
        RowsLoaded = Math.Min(TotalRows, RowsLoaded + step);
        if (Errors == 0 && RowsLoaded >= TotalRows / 4)
        {
            Errors++;
            ErrorRows.Add(new DbErrorRow("Chunk #11", "PostgresException", "23505: duplicate key value violates unique constraint \"users_email_key\""));
        }
        if (RowsLoaded >= TotalRows) FinishRun();
    }
    protected override Task RunLibraryDemoAsync(CancellationToken ct) => DemoExecutor.RunPostgreSqlSimulatedAsync(ct, Format, BatchSize, Concurrency);
}

public partial class MySqlViewModel : DemoViewModelBase
{
    private int _tick;
    public override string PackageKey => "MySql";
    public override string PackageLabel => "Rivulet.Sql.MySql";
    public override string ScreenTitle => "Parallel MySqlBulkLoader ingestion";
    public override string ScreenSubtitle => "High-speed parallel LOAD DATA LOCAL INFILE workers using MySqlConnector MySqlBulkLoader.";
    public override string InfoText => "Rivulet.Sql.MySql runs parallel MySqlBulkLoader loads from CSV files or in-memory CSV strings with configurable field separator, line terminator, columns, batch size, and error handling.";

    [ObservableProperty] private int _rowsLoaded;
    [ObservableProperty] private string _source = "CSV files";
    [ObservableProperty] private int _selectedTab;
    [ObservableProperty] private string _table = "users (id, name, email)";
    [ObservableProperty] private string _fieldTerminator = ",";
    [ObservableProperty] private string _lineTerminator = "\\n";
    [ObservableProperty] private int _batchSize = 5000;
    [ObservableProperty] private int _concurrency = 4;
    [ObservableProperty] private int _errors;
    public int TotalRows => 50000;
    public bool IsCsvFiles => Source == "CSV files";
    public bool IsCsvStrings => Source == "CSV strings";
    public string RowsText => $"{RowsLoaded:N0} / {TotalRows:N0}";
    public string PercentText => $"{RowsLoaded * 100 / TotalRows}%";
    public double Percent => RowsLoaded * 100.0 / TotalRows;
    public string CommittedRows => RowsLoaded.ToString("N0", CultureInfo.InvariantCulture);
    public string TerminatorsText => $"Columns: id, name, email\nTerminators: '{FieldTerminator}' and '{LineTerminator}'";
    public string ActiveWorkersText => RowsLoaded == 0 ? "0 active" : $"{Math.Min(Concurrency, IsCsvFiles ? 8 : 1)} active";
    public string ThroughputText => RowsLoaded == 0 ? "0 rows/s" : $"{RowsLoaded / Math.Max(1, _tick * 0.1):N0} rows/s";
    public string FilesCaption => IsCsvFiles ? "8 CSV files" : "in-memory CSV";
    public string FilesValueText => IsCsvFiles ? "8" : "0";
    public bool HasErrors => Errors > 0;
    public bool HasNoErrors => Errors == 0;
    public ObservableCollection<DbErrorRow> ErrorRows { get; } = [];

    public MySqlViewModel() => OnReset();
    [RelayCommand] private void SetSource(string s) => Source = s;
    partial void OnSourceChanged(string value)
    {
        OnPropertyChanged(nameof(IsCsvFiles)); OnPropertyChanged(nameof(IsCsvStrings));
        OnPropertyChanged(nameof(ActiveWorkersText)); OnPropertyChanged(nameof(FilesCaption)); OnPropertyChanged(nameof(FilesValueText));
    }
    partial void OnFieldTerminatorChanged(string value) => OnPropertyChanged(nameof(TerminatorsText));
    partial void OnLineTerminatorChanged(string value) => OnPropertyChanged(nameof(TerminatorsText));
    partial void OnConcurrencyChanged(int value) => OnPropertyChanged(nameof(ActiveWorkersText));
    partial void OnRowsLoadedChanged(int value)
    {
        OnPropertyChanged(nameof(RowsText)); OnPropertyChanged(nameof(PercentText));
        OnPropertyChanged(nameof(Percent)); OnPropertyChanged(nameof(CommittedRows));
        OnPropertyChanged(nameof(ActiveWorkersText)); OnPropertyChanged(nameof(ThroughputText));
    }
    partial void OnErrorsChanged(int value) { OnPropertyChanged(nameof(HasErrors)); OnPropertyChanged(nameof(HasNoErrors)); }

    protected override void OnReset() { _tick = 0; RowsLoaded = 0; Errors = 0; ErrorRows.Clear(); SelectedTab = 0; }
    protected override void OnStarted() { OnReset(); }
    protected override void OnTick()
    {
        if (RowsLoaded >= TotalRows) { FinishRun(); return; }
        _tick++;
        if (_tick % 2 != 0) return;
        var step = Math.Max(100, BatchSize * Math.Max(1, Concurrency) / 5);
        RowsLoaded = Math.Min(TotalRows, RowsLoaded + step);
        if (Errors == 0 && RowsLoaded >= TotalRows / 3)
        {
            Errors++;
            ErrorRows.Add(new DbErrorRow("users-08.csv", "MySqlException", "Duplicate entry '44192' for key 'users.PRIMARY'"));
        }
        if (RowsLoaded >= TotalRows) FinishRun();
    }
    protected override Task RunLibraryDemoAsync(CancellationToken ct) => DemoExecutor.RunMySqlSimulatedAsync(ct, Source, BatchSize, Concurrency);
}
