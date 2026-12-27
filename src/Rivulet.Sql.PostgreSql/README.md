# Rivulet.Sql.PostgreSql

<!-- DESCRIPTION_START -->
PostgreSQL-specific optimizations for Rivulet.Sql including COPY command integration for fast bulk inserts.
<!-- DESCRIPTION_END -->

**Watch the demo:**

https://github.com/user-attachments/assets/59375047-1edc-4a8f-9537-414eacbca156

<!-- KEY_FEATURES_START -->
## Features

- **COPY Command Integration**: Ultra-high performance bulk inserts using COPY
- **Multiple Formats**: Binary, CSV, and text formats supported
- **Parallel Operations**: Process multiple batches in parallel
- **Streaming Import**: Efficient memory usage with streaming
- **Custom Delimiters**: Support for CSV with custom delimiters
- **Header Support**: Handle CSV files with headers
<!-- KEY_FEATURES_END -->

<!-- FEATURES_START -->
## API

- **BulkInsertUsingCopyAsync** - COPY command binary integration
- **BulkInsertUsingCopyCsvAsync** - COPY command CSV format integration
- **BulkInsertUsingCopyTextAsync** - COPY command text format integration
<!-- FEATURES_END -->

## Installation

```bash
dotnet add package Rivulet.Sql.PostgreSql
```

## Usage

### Binary COPY (Fastest)

```csharp
using Npgsql;
using Rivulet.Sql.PostgreSql;

var users = GetUsers(); // IEnumerable<User>

await users.BulkInsertUsingCopyAsync(
    () => new NpgsqlConnection(connectionString),
    "users",
    columns: new[] { "id", "name", "email" },
    mapToRow: user => new object?[] { user.Id, user.Name, user.Email },
    options: new ParallelOptionsRivulet { MaxDegreeOfParallelism = 4 },
    batchSize: 5000
);
```

### CSV COPY

```csharp
var csvLines = File.ReadLines("users.csv");

await csvLines.BulkInsertUsingCopyCsvAsync(
    () => new NpgsqlConnection(connectionString),
    "users",
    columns: new[] { "id", "name", "email" },
    options: new ParallelOptionsRivulet { MaxDegreeOfParallelism = 2 },
    hasHeader: true, // Skips the first line
    delimiter: ','
);
```

Batches are split between lines, so every element must hold one complete CSV record. If quoted fields contain newlines, `File.ReadLines` breaks the record apart. Pass each such record as a single string instead.

### Schema-Qualified Tables

Use `schema.table` to target another schema, e.g. `"sales.orders"`. Each part is quoted separately, so names are case-sensitive. A dot is always a separator: table names that contain a dot are not supported.

### Text COPY (Tab-Delimited)

```csharp
var textLines = File.ReadLines("users.txt");

await textLines.BulkInsertUsingCopyTextAsync(
    () => new NpgsqlConnection(connectionString),
    "users",
    columns: new[] { "id", "name", "email" },
    options: new ParallelOptionsRivulet { MaxDegreeOfParallelism = 4 },
    batchSize: 10000
);
```

### Advanced: Custom Object Mapping

```csharp
record Product(int Id, string Name, decimal Price, DateTime CreatedAt);

var products = GetProducts();

await products.BulkInsertUsingCopyAsync(
    () => new NpgsqlConnection(connectionString),
    "products",
    columns: new[] { "id", "name", "price", "created_at" },
    mapToRow: product => new object?[]
    {
        product.Id,
        product.Name,
        product.Price,
        product.CreatedAt
    },
    options: new ParallelOptionsRivulet
    {
        MaxDegreeOfParallelism = 4,
        ErrorMode = ErrorMode.CollectAndContinue
    }
);
```

## Performance

There are no published benchmark numbers for this package yet. The gain over batched `INSERT` statements depends on row size, indexes, network latency and server settings, so measure with your own data.

### Format Performance

| Format | Speed | Memory Usage | Use Case |
|--------|-------|--------------|----------|
| Binary | Fastest | Low | Typed data, best performance |
| CSV | Fast | Low | CSV files, text data |
| Text | Fast | Low | Tab-delimited data |

### Recommended Settings

- **Batch Size**: 5,000-10,000 rows per batch
- **Max Parallelism**: 2-4 for most workloads
- **Format**: Binary for best performance

## When to Use

✅ **Use Rivulet.Sql.PostgreSql when:**
- Inserting 1,000+ rows
- Maximum performance is critical
- Using PostgreSQL exclusively

❌ **Use base Rivulet.Sql when:**
- Multi-database support needed
- Smaller datasets (<1,000 rows)
- Cross-platform compatibility required

## Requirements

- .NET 10.0, .NET 11
- PostgreSQL 10 or later
- Npgsql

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

**Made with ❤️ by Jeffeek** | [NuGet](https://www.nuget.org/packages/Rivulet.Sql.PostgreSql/) | [GitHub](https://github.com/Jeffeek/Rivulet)
