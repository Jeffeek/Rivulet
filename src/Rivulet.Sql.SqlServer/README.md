# Rivulet.Sql.SqlServer

<!-- DESCRIPTION_START -->
SQL Server-specific optimizations for Rivulet.Sql including SqlBulkCopy integration for fast bulk inserts.
<!-- DESCRIPTION_END -->

**Watch the demo:**

https://github.com/user-attachments/assets/f2dae6c8-ef47-4ac6-b621-c39f848cdde2

<!-- KEY_FEATURES_START -->
## Features

- **SqlBulkCopy Integration**: High-throughput bulk inserts
- **Parallel Bulk Operations**: Process multiple batches in parallel
- **Automatic Column Mapping**: Maps DataTable columns to SQL Server table columns
- **Custom Column Mappings**: Support for explicit source-to-destination column mappings
- **DataReader Support**: Bulk insert from IDataReader sources
- **Configurable Batching**: Control batch size and timeout settings
<!-- KEY_FEATURES_END -->

<!-- FEATURES_START -->
## API

- **BulkInsertUsingSqlBulkCopyAsync** - Optimized bulk insert (3 overloads)
<!-- FEATURES_END -->

## Installation

```bash
dotnet add package Rivulet.Sql.SqlServer
```

## Usage

### Basic SqlBulkCopy

```csharp
using Rivulet.Sql.SqlServer;

var users = GetUsers(); // IEnumerable<User>

await users.BulkInsertUsingSqlBulkCopyAsync(
    () => new SqlConnection(connectionString),
    "Users",
    batch => MapToDataTable(batch), // Convert to DataTable
    options: new ParallelOptionsRivulet { MaxDegreeOfParallelism = 4 },
    batchSize: 5000
);

// Helper method to map objects to DataTable
DataTable MapToDataTable(IEnumerable<User> users)
{
    var table = new DataTable();
    table.Columns.Add("Id", typeof(int));
    table.Columns.Add("Name", typeof(string));
    table.Columns.Add("Email", typeof(string));

    foreach (var user in users)
    {
        table.Rows.Add(user.Id, user.Name, user.Email);
    }

    return table;
}
```

### Custom Column Mappings

```csharp
var columnMappings = new Dictionary<string, string>
{
    ["UserId"] = "Id",
    ["FullName"] = "Name",
    ["EmailAddress"] = "Email"
};

await users.BulkInsertUsingSqlBulkCopyAsync(
    () => new SqlConnection(connectionString),
    "Users",
    batch => MapToDataTable(batch),
    columnMappings,
    options: new ParallelOptionsRivulet { MaxDegreeOfParallelism = 4 }
);
```

### DataReader Bulk Insert

```csharp
var readers = GetDataReaders(); // IEnumerable<IDataReader>

await readers.BulkInsertUsingSqlBulkCopyAsync(
    () => new SqlConnection(connectionString),
    "Users",
    options: new ParallelOptionsRivulet { MaxDegreeOfParallelism = 2 },
    batchSize: 10000
);
```

### Advanced Options

```csharp
await users.BulkInsertUsingSqlBulkCopyAsync(
    () => new SqlConnection(connectionString),
    "Users",
    batch => MapToDataTable(batch),
    options: new ParallelOptionsRivulet
    {
        MaxDegreeOfParallelism = 4,
        ErrorMode = ErrorMode.CollectAndContinue
    },
    bulkCopyOptions: SqlBulkCopyOptions.KeepIdentity | SqlBulkCopyOptions.CheckConstraints,
    batchSize: 5000,
    bulkCopyTimeout: 60
);
```

### Cancellation and Timeouts

Cancelling the token stops a running bulk insert with an `OperationCanceledException`.

There is one exception: while the insert waits for a lock that another transaction holds on the table, `Microsoft.Data.SqlClient` does not react to the token. The call then ends only when it gets the lock or when `bulkCopyTimeout` (default: 30 seconds) expires, and a timeout throws an `InvalidOperationException` with the `SqlException` inside.

- Lower `bulkCopyTimeout` if you need cancellation to take effect sooner on contended tables.
- Avoid `bulkCopyTimeout: 0`. It means no limit, so a cancelled insert can wait for as long as the lock is held.

## Performance

There are no published benchmark numbers for this package yet. The gain over batched `INSERT` statements depends on row size, indexes, network latency and server settings, so measure with your own data.

### Recommended Settings

- **Batch Size**: 5,000-10,000 rows per batch
- **Max Parallelism**: 2-4 for most workloads
- **Timeout**: 30-60 seconds depending on data size

## When to Use

✅ **Use Rivulet.Sql.SqlServer when:**
- Inserting 1,000+ rows
- Maximum performance is critical
- Using SQL Server exclusively

❌ **Use base Rivulet.Sql when:**
- Multi-database support needed
- Smaller datasets (<1,000 rows)
- Cross-platform compatibility required

## Requirements

- .NET 10.0, .NET 11.0
- SQL Server 2012 or later
- Microsoft.Data.SqlClient

## Framework Support

- .NET 10.0
- .NET 11.0

## Documentation & Source

- **GitHub Repository**: [https://github.com/Jeffeek/Rivulet](https://github.com/Jeffeek/Rivulet)
- **Report Issues**: [https://github.com/Jeffeek/Rivulet/issues](https://github.com/Jeffeek/Rivulet/issues)
- **License**: MIT

## License

MIT License - see LICENSE file for details

---

**Made with ❤️ by Jeffeek** | [NuGet](https://www.nuget.org/packages/Rivulet.Sql.SqlServer/) | [GitHub](https://github.com/Jeffeek/Rivulet)
