# Cookbook: Production Recipes — EricksonLopez.DapperExtensions

A curated collection of production-ready recipes demonstrating common data access patterns using strictly the public APIs of the **EricksonLopez.DapperExtensions** ecosystem.

---

## Table of Contents

1. [Recipe 1: Transactional Outbox Pattern with Unit of Work (ADR-016)](#recipe-1-transactional-outbox-pattern-with-unit-of-work-adr-016)
2. [Recipe 2: Multi-Entity Relational Aggregate Hydration (1:N Deduplication)](#recipe-2-multi-entity-relational-aggregate-hydration-1n-deduplication)
3. [Recipe 3: High-Throughput Bulk Ingestion in PostgreSQL (UNNEST)](#recipe-3-high-throughput-bulk-ingestion-in-postgresql-unnest)
4. [Recipe 4: Streaming Binary Bulk Copy in SQL Server (SqlBulkCopy)](#recipe-4-streaming-binary-bulk-copy-in-sql-server-sqlbulkcopy)
5. [Recipe 5: Multi-Row Parameterized Batching in SQLite, MySQL & MariaDB](#recipe-5-multi-row-parameterized-batching-in-sqlite-mysql--mariadb)
6. [Recipe 6: Keyset (Cursor-Based) High-Volume Pagination](#recipe-6-keyset-cursor-based-high-volume-pagination)
7. [Recipe 7: Single Round-Trip Multi-Query Pagination with Total Count](#recipe-7-single-round-trip-multi-query-pagination-with-total-count)
8. [Recipe 8: Partial Transaction Retries with Savepoints (ADR-014)](#recipe-8-partial-transaction-retries-with-savepoints-adr-014)
9. [Recipe 9: Zero-Reflection Native AOT Entity Hydration](#recipe-9-zero-reflection-native-aot-entity-hydration)
10. [Recipe 10: OpenTelemetry Distributed Tracing & Execution Metrics](#recipe-10-opentelemetry-distributed-tracing--execution-metrics)
11. [Recipe 11: Resilient Database Connectivity Health Checks for Kubernetes](#recipe-11-resilient-database-connectivity-health-checks-for-kubernetes)
12. [Recipe 12: Custom Value Object Type Handler & Error Detector](#recipe-12-custom-value-object-type-handler--error-detector)
13. [Recipe 13: Choosing the Right `SqlResilienceExtensions` Query Overload](#recipe-13-choosing-the-right-sqlresilienceextensions-query-overload)

---

## Recipe 1: Transactional Outbox Pattern with Unit of Work (ADR-016)

### Problem
Atomically persist a domain entity change and enqueue its corresponding integration event in a single database transaction, ensuring zero dual-write inconsistency and automatic rollback on failure.

### Solution
Wrap connection acquisition, `BeginUnitOfWorkAsync`, entity persistence, outbox insertion, and `CommitAsync` inside an `IResiliencePipeline` (`SqlResilienceDefaults.ForPostgreSqlPipeline()`) per ADR-016, using source-generated `JsonSerializerContext` for Native AOT payload serialization.

### Complete Code
```csharp
using System;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.DapperExtensions.Resilience;
using EricksonLopez.DapperExtensions.UnitOfWork;
using EricksonLopez.Resilience;

public sealed record OrderPlacedPayload(long OrderId, string OrderNumber, decimal TotalAmount);

[JsonSerializable(typeof(OrderPlacedPayload))]
internal sealed partial class OutboxJsonContext : JsonSerializerContext
{
}

public sealed class OrderAppService
{
    private readonly Func<CancellationToken, ValueTask<DbConnection>> _connectionFactory;
    private readonly IResiliencePipeline _pipeline;

    public OrderAppService(
        Func<CancellationToken, ValueTask<DbConnection>> connectionFactory,
        IResiliencePipeline? pipeline = null)
    {
        _connectionFactory = connectionFactory;
        _pipeline = pipeline ?? SqlResilienceDefaults.ForPostgreSqlPipeline();
    }

    public async Task PlaceOrderAsync(Order order, CancellationToken cancellationToken = default)
    {
        // ADR-016: Resilience pipeline wraps connection acquisition and the entire transactional unit
        await _pipeline.ExecuteAsync(async ct =>
        {
            await using var connection = await _connectionFactory(ct);
            await using var uow = await connection.BeginUnitOfWorkAsync(IsolationLevel.ReadCommitted, ct);

            const string insertOrderSql = """
                INSERT INTO orders (id, customer_id, order_number, status, total_amount, order_date)
                VALUES (@Id, @CustomerId, @OrderNumber, @Status, @TotalAmount, @OrderDate);
                """;

            await connection.ExecuteAsync(new CommandDefinition(
                insertOrderSql,
                new
                {
                    order.Id,
                    order.CustomerId,
                    order.OrderNumber,
                    Status = order.Status.ToString(),
                    order.TotalAmount,
                    OrderDate = order.OrderDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                },
                transaction: uow.Transaction,
                cancellationToken: ct));

            const string insertOutboxSql = """
                INSERT INTO outbox_messages (id, message_type, payload, status, created_at)
                VALUES (@Id, @MessageType, @Payload, 'Pending', @CreatedAt);
                """;

            var payloadJson = JsonSerializer.Serialize(
                new OrderPlacedPayload(order.Id, order.OrderNumber, order.TotalAmount),
                OutboxJsonContext.Default.OrderPlacedPayload);

            await connection.ExecuteAsync(new CommandDefinition(
                insertOutboxSql,
                new
                {
                    Id = Guid.NewGuid().ToString(),
                    MessageType = "OrderPlacedDomainEvent",
                    Payload = payloadJson,
                    CreatedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)
                },
                transaction: uow.Transaction,
                cancellationToken: ct));

            await uow.CommitAsync(ct);
        }, cancellationToken);
    }
}
```

### Explanation
`BeginUnitOfWorkAsync` opens a transaction and returns an `IUnitOfWork` implementing `IAsyncDisposable`. If any transient exception occurs before `CommitAsync`, `DisposeAsync` rolls back and closes the owned connection before the outer `IResiliencePipeline` executes the next retry attempt on a fresh connection.

### Best Practices
- Always pass `uow.Transaction` and `CancellationToken` into every `CommandDefinition` inside the scope.
- Wrap the entire Unit of Work inside a shared singleton `IResiliencePipeline` (ADR-016).
- Use a source-generated `JsonSerializerContext` for outbox payloads to preserve Native AOT compatibility.

### Common Pitfalls
- Calling retry policies inside an already-open `BeginUnitOfWorkAsync` without savepoints, causing PostgreSQL `SQLSTATE 25P02` aborted transaction poisoning.
- Reusing a broken `DbConnection` across retry attempts instead of acquiring a fresh connection per attempt.

---

## Recipe 2: Multi-Entity Relational Aggregate Hydration (1:N Deduplication)

### Problem
Query an aggregate root with nested child collections via SQL `LEFT JOIN` without generating duplicate root instances or triggering runtime reflection in Native AOT.

### Solution
Use `MultiMapBuilder<TReturn>.FromCompiled(SqlResult)` with `[SqlEntity]` partial models and `QueryCompiledGroupedAsync<TKey>` for zero-reflection root deduplication.

### Complete Code
```csharp
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.DapperExtensions.MultiMap;
using EricksonLopez.SqlBuilder.Abstractions;

public static async Task<IEnumerable<Order>> GetOrdersWithLinesAsync(
    IDbConnection connection,
    long customerId,
    CancellationToken ct = default)
{
    const string sql = """
        SELECT o.id AS Id, o.customer_id AS CustomerId, o.order_number AS OrderNumber,
               o.status AS Status, o.payment_method AS PaymentMethod,
               o.total_amount AS TotalAmount, o.order_date AS OrderDate,
               i.id AS ItemSplit, i.id AS Id, i.order_id AS OrderId,
               i.product_id AS ProductId, i.product_name AS ProductName,
               i.quantity AS Quantity, i.unit_price AS UnitPrice
        FROM orders o
        LEFT JOIN order_items i ON i.order_id = o.id
        WHERE o.customer_id = @CustomerId
        ORDER BY o.id, i.id;
        """;

    var compiled = new SqlResult(sql, new Dictionary<string, object?> { ["CustomerId"] = customerId });

    return await MultiMapBuilder<Order>
        .FromCompiled(compiled)
        .Map<OrderItem>("ItemSplit", (order, item) =>
        {
            if (item is not null && item.Id > 0)
            {
                order.Items.Add(item);
            }

            return order;
        })
        .QueryCompiledGroupedAsync(connection, o => o.Id, cancellationToken: ct);
}
```

### Explanation
`FromCompiled(SqlResult)` bypasses runtime AST compilation for 100% Native AOT safety. `SlicedDataReader` partitions the result set at `"ItemSplit"`, skips `DBNull` child slices from `LEFT JOIN`, hydrates `[SqlEntity]` models via `GetMultiMapReaderFactory()`, and deduplicates roots in a dictionary keyed by `o.Id`.

### Best Practices
- Decorate both root (`Order`) and child (`OrderItem`) partial types with `[SqlEntity]` so `MultiMapBuilder<T>` resolves compile-time mappers.
- Use `LEFT JOIN` with an explicit split alias column (e.g., `i.id AS ItemSplit`) so roots with zero children still hydrate cleanly.

### Common Pitfalls
- Omitting the `splitOn` column from the SQL projection, which causes `ArgumentException` when `SlicedDataReader` scans for the split boundary.
- Calling `QueryGroupedAsync` with a runtime `ISqlCompiler` in strict Native AOT builds instead of `FromCompiled` + `QueryCompiledGroupedAsync`.

---

## Recipe 3: High-Throughput Bulk Ingestion in PostgreSQL (UNNEST)

### Problem
Ingest 50,000+ records into PostgreSQL in sub-second time without issuing 50,000 round-trips or risking silent `NULL` padding across mismatched column arrays.

### Solution
Use `BulkParameters.From<T>()` and `BulkExtensions.BulkUpsertAsync` with PostgreSQL `UNNEST`.

### Complete Code
```csharp
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.DapperExtensions.PostgreSql.Bulk;
using NpgsqlTypes;

public static async Task<int> BulkIngestProductsAsync(
    DbConnection connection,
    IReadOnlyList<Product> products,
    CancellationToken ct = default)
{
    var parameters = BulkParameters.From(products)
        .Add("Ids",       p => p.Id,            NpgsqlDbType.Bigint)
        .Add("Skus",      p => p.Sku,           NpgsqlDbType.Text)
        .Add("Names",     p => p.Name,          NpgsqlDbType.Text)
        .Add("Prices",    p => p.Price,         NpgsqlDbType.Numeric)
        .Add("StockQtys", p => p.StockQuantity, NpgsqlDbType.Integer)
        .Build();

    const string sql = """
        INSERT INTO products (id, sku, name, price, stock_quantity)
        SELECT * FROM UNNEST(@Ids, @Skus, @Names, @Prices, @StockQtys)
        ON CONFLICT (id) DO UPDATE
        SET name = EXCLUDED.name,
            price = EXCLUDED.price,
            stock_quantity = EXCLUDED.stock_quantity;
        """;

    return await connection.BulkUpsertAsync(sql, parameters, cancellationToken: ct);
}
```

### Explanation
`BulkParameters<T>` projects each column into a strongly-typed array `NpgsqlParameter` (`NpgsqlDbType.Array | dbType`). `BulkExtensions.BulkUpsertAsync` verifies that all array lengths match identically and executes the command in a single network round-trip.

### Best Practices
- Keep batch sizes between 5,000 and 20,000 rows per `UNNEST` call to balance network payload size and WAL write throughput.
- Serialize nested collections as `NpgsqlDbType.Jsonb` rather than multidimensional arrays.

### Common Pitfalls
- Passing nested arrays (`T[][]`) to `BulkParameters<T>.Add`, which is rejected with `ArgumentException` because PostgreSQL `UNNEST` flattens multidimensional arrays across rows.
- Passing hand-built `NpgsqlParameter[]` arrays of unequal lengths, which triggers an immediate `ArgumentException` guard.

---

## Recipe 4: Streaming Binary Bulk Copy in SQL Server (SqlBulkCopy)

### Problem
Stream large datasets into SQL Server with maximum I/O throughput, constraint enforcement, and minimal memory overhead.

### Solution
Use `BulkDataTableBuilder.From<T>()` and `BulkExtensions.BulkInsertAsync` with `SqlBulkCopyOptions`.

### Complete Code
```csharp
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.DapperExtensions.SqlServer.Bulk;
using Microsoft.Data.SqlClient;

public static async Task<int> BulkCopyCustomersAsync(
    SqlConnection connection,
    IReadOnlyList<Customer> customers,
    CancellationToken ct = default)
{
    var dataTable = BulkDataTableBuilder.From(customers)
        .Column("id",        c => c.Id)
        .Column("email",     c => c.Email)
        .Column("full_name", c => c.FullName)
        .Column("tier",      c => c.Tier.ToString())
        .Build();

    return await connection.BulkInsertAsync(
        destinationTableName: "dbo.customers",
        dataTable: dataTable,
        copyOptions: SqlBulkCopyOptions.CheckConstraints,
        batchSize: 5000,
        bulkCopyTimeout: 60,
        cancellationToken: ct);
}
```

### Explanation
`BulkDataTableBuilder<T>` constructs a typed `DataTable` schema matching the destination columns (unwrapping `Nullable<T>` and mapping `null` to `DBNull.Value`). `BulkInsertAsync` validates the T-SQL table name, maps columns by name, and streams rows over TDS via `SqlBulkCopy`.

### Best Practices
- Pass `SqlBulkCopyOptions.CheckConstraints` when bypassing `SqlBulkCopy` default constraint skipping is undesirable.
- Open the `SqlConnection` explicitly if executing multiple sequential bulk operations within the same caller scope.

### Common Pitfalls
- Supplying a non-`SqlConnection` or mismatched non-`SqlTransaction`, which throws `ArgumentException` rather than silently downgrading.
- Misspelling `DataTable` column names relative to the destination SQL Server table schema.

---

## Recipe 5: Multi-Row Parameterized Batching in SQLite, MySQL & MariaDB

### Problem
Perform large batch inserts in SQLite, MySQL, or MariaDB without constructing SQL strings manually or exceeding provider bind-parameter limits.

### Solution
Use `BulkBuilder.From<T>()` with `.BatchSize(...)` and `BulkExtensions.BulkInsertAsync(builder)` (or `BulkUpsertAsync`).

### Complete Code
```csharp
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.DapperExtensions.Sqlite.Bulk;

public static async Task<int> BatchInsertProductsAsync(
    IDbConnection connection,
    IReadOnlyList<Product> products,
    CancellationToken ct = default)
{
    var builder = BulkBuilder.From(products)
        .Table("products")
        .BatchSize(500)
        .Column("sku", p => p.Sku)
        .Column("name", p => p.Name)
        .Column("price", p => p.Price)
        .Column("stock_quantity", p => p.StockQuantity)
        .Column("is_active", p => p.IsActive ? 1 : 0)
        .Column("release_date", p => p.ReleaseDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

    return await connection.BulkInsertAsync(builder, cancellationToken: ct);
}
```

### Explanation
`BulkBuilder<T>` quotes identifiers safely per dialect, chunks rows so total parameters never exceed `MaxParametersPerStatement` (`32,000` in SQLite; `60,000` in MySQL/MariaDB/Oracle), and `BulkInsertAsync(builder)` executes all batches atomically inside a local transaction when no external transaction is supplied.

### Best Practices
- Pass the `BulkBuilder<T>` directly to `BulkInsertAsync(builder)` or execute `Build()` through `BulkExtensions` so multi-batch payloads execute atomically.
- Use `BuildBatches()` when applying custom per-batch SQL rewrites outside standard `INSERT` / `ON CONFLICT` / `ON DUPLICATE KEY UPDATE` patterns.

### Common Pitfalls
- Calling `Build()` and executing only the returned first tuple via raw Dapper `SqlMapper.ExecuteAsync`, which drops subsequent batches on large collections.
- Passing identifiers containing `\0`, empty dot segments (`schema..table`), or trailing whitespace in MySQL/MariaDB.

---

## Recipe 6: Keyset (Cursor-Based) High-Volume Pagination

### Problem
Paginate multi-million row datasets where `OFFSET` causes linear table scans and degrading I/O latency, while avoiding implicit string-to-integer index conversion hazards.

### Solution
Use `QueryCursorPagedAsync<T, TCursor>` with `CursorPaginationParameters`, binding the decoded cursor value with its native `DbType`.

### Complete Code
```csharp
using System.Data;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.DapperExtensions.Sqlite.Pagination;
using EricksonLopez.Pagination.Abstractions;

public static async Task<ICursorPagedList<Product>> GetProductPageByCursorAsync(
    IDbConnection connection,
    string? afterCursor = null,
    int pageSize = 20,
    CancellationToken ct = default)
{
    var parameters = new CursorPaginationParameters
    {
        First = pageSize,
        After = afterCursor
    };

    return await connection.QueryCursorPagedAsync<Product, long>(
        sql: "SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products",
        cursorColumn: "id",
        parameters: parameters,
        cursorSelector: p => p.Id,
        cursorParser: raw => long.Parse(raw, CultureInfo.InvariantCulture),
        cursorFormatter: id => id.ToString(CultureInfo.InvariantCulture),
        cursorDbType: DbType.Int64,
        cancellationToken: ct);
}
```

### Explanation
The lexer analyzes the base SQL (`AnalyzeTopLevelQueryCore`), rejects any top-level `ORDER BY`, injects `WHERE id > @__cursorValue` (or `AND` if `WHERE` already exists, before `GROUP BY`/`HAVING`/`FOR UPDATE`), binds `@__cursorValue` as `DbType.Int64`, fetches `pageSize + 1` rows to compute `HasNextPage`, and returns an `ICursorPagedList<Product>`.

### Best Practices
- Prefer the strongly-typed `QueryCursorPagedAsync<T, TCursor>` overload with `cursorDbType` on numeric/GUID/timestamp keys to guarantee B-Tree index seeks.
- Wrap `UNION`/`INTERSECT` queries in a derived subquery (`SELECT * FROM (... UNION ALL ...) AS u`) before passing to `QueryCursorPagedAsync`.

### Common Pitfalls
- Including a top-level `ORDER BY` in the base `sql` passed to `QueryCursorPagedAsync`, which throws `ArgumentException`.
- Passing dynamic SQL expressions as `cursorColumn`; only validated `[table.]column` identifiers are permitted.

---

## Recipe 7: Single Round-Trip Multi-Query Pagination with Total Count

### Problem
Retrieve both the paginated items and total item count in a single database round-trip without issuing two separate queries.

### Solution
Use `QueryPagedMultipleAsync<T>` with a two-statement batch (or Oracle 12c+ PL/SQL `SYS_REFCURSOR` wrapping handled automatically by the Oracle provider).

### Complete Code
```csharp
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.DapperExtensions.Sqlite.Pagination;
using EricksonLopez.Pagination.Abstractions;

public static async Task<ICountedPagedList<Product>> GetPagedProductsSingleRoundTripAsync(
    IDbConnection connection,
    int page = 1,
    int pageSize = 10,
    CancellationToken ct = default)
{
    var paginationParams = PaginationParameters.Create(page, pageSize);
    long offset = (long)(page - 1) * pageSize;

    const string multiSql = """
        SELECT id, sku, name, price, stock_quantity AS StockQuantity, is_active AS IsActive, release_date AS ReleaseDate
        FROM products
        WHERE is_active = 1
        ORDER BY id
        LIMIT @PageSize OFFSET @Offset;

        SELECT COUNT(*) FROM products WHERE is_active = 1;
        """;

    return await connection.QueryPagedMultipleAsync<Product>(
        sql: multiSql,
        pagination: paginationParams,
        param: new { PageSize = paginationParams.PageSize, Offset = offset },
        cancellationToken: ct);
}
```

### Explanation
`QueryPagedMultipleAsync` executes a single `QueryMultipleAsync` command, reads the typed item grid (`ReadAsync<T>()`) and the total count (`ReadSingleAsync<long>()`), and returns `PagedList<T>.WithCount` implementing `ICountedPagedList<T>`.

### Best Practices
- Parameterize `@PageSize` and `@Offset` instead of interpolating integers into SQL text.
- Include an explicit deterministic `ORDER BY` on the data `SELECT` statement.

### Common Pitfalls
- Returning result sets in the wrong order (count first, items second) inside the multi-result SQL batch.
- Using unguarded `Page < 1` or `PageSize < 1`, which fails validation in `PaginationParameters.Create`.

---

## Recipe 8: Partial Transaction Retries with Savepoints (ADR-014)

### Problem
Safely retry an unreliable sub-operation within an open `IUnitOfWork` transaction without rolling back preceding work or poisoning the server transaction block.

### Solution
Use `SavepointResilienceExtensions.ExecuteInSavepointWithRetryAsync` on `IUnitOfWork` with an `IResiliencePipeline`.

### Complete Code
```csharp
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.DapperExtensions.Resilience;
using EricksonLopez.DapperExtensions.UnitOfWork;

public static async Task ProcessOrderWithTentativeAuditAsync(
    IDbConnection connection,
    long orderId,
    CancellationToken ct = default)
{
    var pipeline = SqlResilienceDefaults.ForSqlitePipeline();

    await using var uow = await connection.BeginUnitOfWorkAsync(IsolationLevel.ReadCommitted, ct);

    await connection.ExecuteAsync(new CommandDefinition(
        "UPDATE orders SET status = 'Processing' WHERE id = @Id;",
        new { Id = orderId },
        transaction: uow.Transaction,
        cancellationToken: ct));

    await uow.ExecuteInSavepointWithRetryAsync(
        pipeline: pipeline,
        operation: async (innerUow, innerCt) =>
        {
            await connection.ExecuteAsync(new CommandDefinition(
                "INSERT INTO outbox_messages (id, message_type, payload, status, created_at) VALUES (@MsgId, 'Audit', '{}', 'Pending', '2026-08-26');",
                new { MsgId = System.Guid.NewGuid().ToString() },
                transaction: innerUow.Transaction,
                cancellationToken: innerCt));
        },
        savepointName: "SP_AUDIT_LOG",
        cancellationToken: ct);

    await uow.CommitAsync(ct);
}
```

### Explanation
Before each retry attempt, `ExecuteInSavepointWithRetryAsync` validates `savepointName` (`^[a-zA-Z_][a-zA-Z0-9_]*$`), creates a named `ISavepoint` via `DbTransaction.SaveAsync`, invokes the operation, calls `savepoint.RollbackAsync` on failure (within a bounded 5-second cleanup timeout) so the parent transaction remains clean, and calls `savepoint.ReleaseAsync` on success.

### Best Practices
- Pass `innerUow.Transaction` to all commands executed inside the savepoint delegate.
- Use `IResiliencePipeline` factory methods (`ForPostgreSqlPipeline()`, `ForSqlitePipeline()`) per ADR-017.

### Common Pitfalls
- Supplying savepoint names with hyphens, spaces, or punctuation, which triggers an immediate `ArgumentException` SQL-injection guard.
- Passing a mock `IDbTransaction` that does not inherit from `System.Data.Common.DbTransaction` (`NotSupportedException`).

---

## Recipe 9: Zero-Reflection Native AOT Entity Hydration

### Problem
Deploy high-throughput microservices compiled with `<PublishAot>true</PublishAot>` without runtime reflection, `DynamicMethod` IL emit, or trimmer warnings (`IL2026`/`IL3050`).

### Solution
Annotate partial domain entities with `[SqlEntity]` (`EricksonLopez.DapperExtensions.SourceGenerators`), attach `EricksonLopez.DapperExtensions.Analyzers` (`EL_DAP001`), and stream or read directly via `StreamAsync` / `ReadFromDataReader`.

### Complete Code
```csharp
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.DapperExtensions;
using EricksonLopez.DapperExtensions.Streaming;

[SqlEntity(TableName = "customers")]
public sealed partial class CustomerRecord
{
    public long Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public DateOnly RegisteredDate { get; set; }
}

public static class CustomerQueries
{
    public static async Task<List<CustomerRecord>> StreamCustomersAotAsync(
        DbConnection connection,
        CancellationToken ct = default)
    {
        var results = new List<CustomerRecord>();
        const string sql = "SELECT id AS Id, email AS Email, full_name AS FullName, registered_date AS RegisteredDate FROM customers;";

        await foreach (var customer in connection.StreamAsync(sql, CustomerRecord.ReadFromDataReader, cancellationToken: ct))
        {
            results.Add(customer);
        }

        return results;
    }
}
```

### Explanation
`SqlEntityGenerator` emits `IDataReaderMapper<CustomerRecord>`, `ReadFromDataReader(IDataReader)`, and `GetMultiMapReaderFactory()` at compile time with `CultureInfo.InvariantCulture` conversions and `snake_case` column fallback. Meanwhile `NoDynamicDapperAnalyzer` (`EL_DAP001`) fails compilation if any call attempts to materialize `dynamic`.

### Best Practices
- Always declare `[SqlEntity]` classes/structs/records (and any enclosing types) as `partial`.
- Use `StreamAsync<T>(sql, T.ReadFromDataReader)` or `[SqlEntity]` automatic `MultiMapParserCache<T>` lookup for zero-reflection streaming.

### Common Pitfalls
- Omitting `partial` on a `[SqlEntity]` type, which emits compile-time error `EL_DAP002`.
- Calling `QueryAsync<dynamic>` or untyped `QueryAsync(...)`, which triggers compile-time error `EL_DAP001`.

---

## Recipe 10: OpenTelemetry Distributed Tracing & Execution Metrics

### Problem
Export distributed trace spans, duration histograms, and bulk row counters for Dapper operations while redacting raw SQL statements in regulated environments.

### Solution
Configure `AddDapperOpenTelemetry` and execute commands via `QueryWithTelemetryAsync`, `ExecuteWithTelemetryAsync`, `TracedQueryAsync`, and `TraceBulkOperationAsync`.

### Complete Code
```csharp
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.DapperExtensions.OpenTelemetry;
using Microsoft.Extensions.DependencyInjection;

public static void ConfigureTelemetry(IServiceCollection services)
{
    services.AddDapperOpenTelemetry(opts =>
    {
        opts.CaptureSqlStatements = false; // Redact db.statement tag in regulated environments
        opts.EnableMetrics = true;
        opts.MaxStatementLength = 2048;
    });
}

public static async Task<IEnumerable<Product>> QueryActiveProductsTracedAsync(
    DbConnection connection,
    CancellationToken ct = default)
{
    return await connection.TracedQueryAsync<Product>(
        sql: "SELECT id, sku, name, price FROM products WHERE is_active = 1;",
        dbSystem: "mariadb",
        cancellationToken: ct);
}
```

### Explanation
`AddDapperOpenTelemetry` sets `DapperDiagnostics.Options` and registers `DapperOpenTelemetryOptions` as a singleton. `TracedQueryAsync` starts an `ActivityKind.Client` span on `DapperDiagnostics.ActivitySource`, tags `db.system` (allowing explicit `"mariadb"` when using `MySqlConnection`), respects `CaptureSqlStatements`/`MaxStatementLength`, and records duration and execution count on `DapperDiagnostics.Meter`.

### Best Practices
- Supply explicit `dbSystem: "mariadb"` to `TracedQueryAsync` / `TracedExecuteAsync` / `TraceBulkOperationAsync` when sharing `MySqlConnection` against MariaDB.
- Set `CaptureSqlStatements = false` when spans leave trusted security boundaries.

### Common Pitfalls
- Registering an OpenTelemetry `MeterProvider` without `AddMeter(DapperDiagnostics.SourceName)` and expecting metrics to be exported.
- Forgetting to set `MaxStatementLength` to a bounded value when capturing large batch statements.

---

## Recipe 11: Resilient Database Connectivity Health Checks for Kubernetes

### Problem
Expose Kubernetes readiness and liveness probes in ASP.NET Core that measure latency, detect degraded states, enforce strict timeouts, and redact sensitive error details from unauthenticated callers.

### Solution
Use `DapperHealthChecksBuilderExtensions` (`AddPostgreSqlDapperHealthCheck`, `AddSqliteDapperHealthCheck`, etc.) with `DapperHealthCheckOptions`.

### Complete Code
```csharp
using System;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.DapperExtensions.HealthChecks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

public static void ConfigureHealthChecks(
    IServiceCollection services,
    Func<IServiceProvider, CancellationToken, Task<IDbConnection>> connectionFactory)
{
    services.AddHealthChecks()
        .AddPostgreSqlDapperHealthCheck(
            name: "postgres-main",
            connectionFactory: connectionFactory,
            configure: options =>
            {
                options.CommandText = "SELECT 1;";
                options.DegradedThreshold = TimeSpan.FromMilliseconds(250);
                options.Timeout = TimeSpan.FromSeconds(3);
                options.IncludeExceptionDetails = false;
                options.DisposeConnection = true;
            },
            failureStatus: HealthStatus.Unhealthy);
}
```

### Explanation
`DapperHealthCheck` links the caller's `CancellationToken` with a `TimeProvider` timer for `options.Timeout`, executes `options.CommandText`, classifies the result as `Healthy`, `Degraded` (latency >= `DegradedThreshold`), or `failureStatus`, and disposes any `AsyncServiceScope` and owned connection cleanly in `finally`.

### Best Practices
- Set `IncludeExceptionDetails = false` for public `/health` endpoints so connection strings or schema names are never leaked.
- Set `DisposeConnection = false` if a custom factory returns a shared singleton connection.

### Common Pitfalls
- Using `SELECT 1;` instead of `SELECT 1 FROM DUAL` on Oracle without using `AddOracleDapperHealthCheck` (which sets `SELECT 1 FROM DUAL` automatically).
- Resolving a scoped `IDbConnection` from a singleton without letting `DapperHealthCheck` create its `AsyncServiceScope`.

---

## Recipe 12: Custom Value Object Type Handler & Error Detector

### Problem
Persist domain value objects (e.g., `Money`) cleanly and classify provider-specific cloud cluster transient messages using custom resilience extensions.

### Solution
Implement `SqlMapper.TypeHandler<T>` and `ISqlTransientErrorDetector`, and pass the custom detector to `SqlResilienceDefaults.StandardPipeline(...)`.

### Complete Code
```csharp
using System;
using System.Data;
using System.Globalization;
using Dapper;
using EricksonLopez.DapperExtensions.Resilience;
using EricksonLopez.Resilience;

public readonly record struct Money(decimal Amount, string Currency);

public sealed class MoneyTypeHandler : SqlMapper.TypeHandler<Money>
{
    public static readonly MoneyTypeHandler Default = new();

    public override void SetValue(IDbDataParameter parameter, Money value)
    {
        ArgumentNullException.ThrowIfNull(parameter);
        parameter.DbType = DbType.Decimal;
        parameter.Value = value.Amount;
    }

    public override Money Parse(object value)
    {
        var amount = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
        return new Money(amount, "USD");
    }
}

public sealed class CustomClusterDetector : ISqlTransientErrorDetector
{
    public bool IsTransient(Exception exception)
        => exception is not null and not OperationCanceledException &&
           exception.Message.Contains("cluster topology changing", StringComparison.OrdinalIgnoreCase);
}

public static class CustomExtensionsSetup
{
    public static IResiliencePipeline ConfigureCustomExtensions()
    {
        SqlMapper.AddTypeHandler(MoneyTypeHandler.Default);
        return SqlResilienceDefaults.StandardPipeline(new CustomClusterDetector());
    }
}
```

### Explanation
Custom `SqlMapper.TypeHandler<T>` instances integrate directly with `DapperTypeHandlerRegistrar`, while custom `ISqlTransientErrorDetector` implementations plug into every `SqlResilienceDefaults` factory (`StandardPipeline`, `StandardWithCircuitBreakerPipeline`, `AggressivePipeline`, `ConservativePipeline`).

### Best Practices
- Always return `false` for `OperationCanceledException` inside custom `ISqlTransientErrorDetector.IsTransient` implementations.
- Register custom `TypeHandler<T>` singletons once during application startup before executing queries.

### Common Pitfalls
- Classifying `OperationCanceledException` or syntax/constraint errors as transient, causing unnecessary retry delays on non-recoverable failures.
- Using `CultureInfo.CurrentCulture` instead of `CultureInfo.InvariantCulture` when parsing numeric or date values in custom type handlers.

---

## Recipe 13: Choosing the Right `SqlResilienceExtensions` Query Overload

### Problem
`SqlResilienceExtensions` exposes 7 operations across both `IResiliencePipeline` and Polly `ResiliencePipeline` overloads. Choosing the wrong cardinality method causes either silent data loss or unexpected `InvalidOperationException` at runtime.

### Solution
Match the extension method to the **cardinality guarantee** of the SQL query and prefer the canonical `IResiliencePipeline` overloads per ADR-017.

### Complete Code
```csharp
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.DapperExtensions.Resilience;
using EricksonLopez.Resilience;
using EricksonLopez.SqlBuilder.Abstractions;

public static async Task VerifyCardinalityOverloadsAsync(
    IDbConnection connection,
    CancellationToken ct = default)
{
    IResiliencePipeline pipeline = SqlResilienceDefaults.ForSqlitePipeline();

    var allProducts = await connection.QueryWithResilienceAsync<Product>(
        new SqlResult("SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products;", new Dictionary<string, object?>()),
        pipeline,
        cancellationToken: ct);

    var maybeProduct = await connection.QueryFirstOrDefaultWithResilienceAsync<Product>(
        new SqlResult("SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products WHERE id = @id;", new Dictionary<string, object?> { ["id"] = 9999L }),
        pipeline,
        cancellationToken: ct);

    var firstProduct = await connection.QueryFirstWithResilienceAsync<Product>(
        new SqlResult("SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products ORDER BY id DESC;", new Dictionary<string, object?>()),
        pipeline,
        cancellationToken: ct);

    var uniqueOrNull = await connection.QuerySingleOrDefaultWithResilienceAsync<Product>(
        new SqlResult("SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products WHERE sku = @sku;", new Dictionary<string, object?> { ["sku"] = "NONEXISTENT" }),
        pipeline,
        cancellationToken: ct);

    var exactOne = await connection.QuerySingleWithResilienceAsync<Product>(
        new SqlResult("SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products WHERE id = @id;", new Dictionary<string, object?> { ["id"] = 1L }),
        pipeline,
        cancellationToken: ct);

    var totalCount = await connection.ExecuteScalarWithResilienceAsync<int>(
        new SqlResult("SELECT COUNT(*) FROM products;", new Dictionary<string, object?>()),
        pipeline,
        cancellationToken: ct);

    _ = (allProducts, maybeProduct, firstProduct, uniqueOrNull, exactOne, totalCount);
}
```

### Explanation
Each method maps directly to its Dapper cardinality counterpart (`QueryAsync`, `QueryFirstOrDefaultAsync`, `QueryFirstAsync`, `QuerySingleOrDefaultAsync`, `QuerySingleAsync`, `ExecuteScalarAsync`) wrapped with `IResiliencePipeline.ExecuteAsync` and full `CancellationToken` propagation into `CommandDefinition`.

### Best Practices
- Use `QuerySingleWithResilienceAsync` for primary-key lookups so missing or duplicate rows fail fast as invariant violations.
- Prefer `IResiliencePipeline` (`For*Pipeline()`) over raw `Polly.ResiliencePipeline` in new services per ADR-017.

### Common Pitfalls
- Calling `QuerySingleWithResilienceAsync` on non-unique predicates (`InvalidOperationException` when more than 1 row is returned).
- Calling `SqlResilienceExtensions` with an open `uow.Transaction` inside a retry pipeline instead of wrapping the entire `BeginUnitOfWorkAsync` scope (ADR-016).
