# API Reference — EricksonLopez.DapperExtensions

Formal Microsoft Learn-style technical specification for all public types, interfaces, extension methods, options, and Roslyn components across all 12 packages in **EricksonLopez.DapperExtensions**.

> Complete symbol-level inventory: [`docs/showcase/api-inventory.md`](showcase/api-inventory.md).

---

## `EricksonLopez.DapperExtensions.UnitOfWork.UnitOfWorkExtensions` (`BeginUnitOfWorkAsync` / `WithUnitOfWorkAsync`)

### 1. Signature
```csharp
namespace EricksonLopez.DapperExtensions.UnitOfWork;

public static class UnitOfWorkExtensions
{
    public static Task<IUnitOfWork> BeginUnitOfWorkAsync(
        this IDbConnection connection,
        IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
        CancellationToken cancellationToken = default);

    public static Task<IUnitOfWork> BeginUnitOfWorkAsync(
        this DbConnection connection,
        IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
        CancellationToken cancellationToken = default);

    public static Task WithUnitOfWorkAsync(
        this IDbConnection connection,
        Func<IUnitOfWork, CancellationToken, Task> action,
        IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
        CancellationToken cancellationToken = default);

    public static Task<TResult> WithUnitOfWorkAsync<TResult>(
        this IDbConnection connection,
        Func<IUnitOfWork, CancellationToken, Task<TResult>> action,
        IsolationLevel isolationLevel = IsolationLevel.ReadCommitted,
        CancellationToken cancellationToken = default);
}
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `connection` | `IDbConnection` / `DbConnection` | Target database connection (closed or `Broken` connections are opened automatically and closed on disposal). | Non-null (`ArgumentNullException`). | Required |
| `action` | `Func<IUnitOfWork, CancellationToken, Task>` / `Task<TResult>` | Asynchronous transactional delegate executed inside the `IUnitOfWork`. | Non-null (`ArgumentNullException`). | Required |
| `isolationLevel` | `IsolationLevel` | Transaction isolation level. | Valid `System.Data.IsolationLevel` value. | `IsolationLevel.ReadCommitted` |
| `cancellationToken` | `CancellationToken` | Cooperative cancellation token forwarded to open, begin, action, and commit operations. | Throws `OperationCanceledException` when canceled. | `default` |

### 3. Returns
`BeginUnitOfWorkAsync` returns `Task<IUnitOfWork>` managing the transaction lifecycle. `WithUnitOfWorkAsync` returns `Task` or `Task<TResult>` after automatic commit on success.

### 4. Exceptions & Failure Contracts
- `ArgumentNullException`: Thrown when `connection` or `action` is `null`.
- `OperationCanceledException`: Propagated immediately when `cancellationToken` is canceled before or during transaction operations.
- Provider `DbException`: Propagated after `DisposeAsync` deterministically rolls back any uncommitted transaction and closes owned connections.

### 5. Remarks
Tracks connection ownership (`ownsConnection`): if the connection was already `Open`, `IUnitOfWork.DisposeAsync` leaves it open; if `BeginUnitOfWorkAsync` opened it, `DisposeAsync` closes it. Compatible with Native AOT and zero-reflection trimming.

### 6. Basic Example
```csharp
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.DapperExtensions.UnitOfWork;

public static async Task UpdateBalanceAsync(IDbConnection connection, long accountId, decimal delta, CancellationToken ct)
{
    await connection.WithUnitOfWorkAsync(async (uow, token) =>
    {
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE accounts SET balance = balance + @Delta WHERE id = @Id;",
            new { Id = accountId, Delta = delta },
            transaction: uow.Transaction,
            cancellationToken: token));
    }, IsolationLevel.ReadCommitted, ct);
}
```

### 7. Advanced Example
```csharp
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.DapperExtensions.UnitOfWork;

public static async Task<long> CreateOrderWithSavepointAsync(DbConnection connection, long customerId, CancellationToken ct)
{
    await using var uow = await connection.BeginUnitOfWorkAsync(IsolationLevel.ReadCommitted, ct);

    var orderId = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
        "INSERT INTO orders (customer_id, status) VALUES (@CustomerId, 'Draft') RETURNING id;",
        new { CustomerId = customerId },
        transaction: uow.Transaction,
        cancellationToken: ct));

    var savepoint = await uow.CreateSavepointAsync("SP_BONUS", ct);
    try
    {
        await connection.ExecuteAsync(new CommandDefinition(
            "INSERT INTO bonus_ledger (order_id, points) VALUES (@OrderId, 10);",
            new { OrderId = orderId },
            transaction: uow.Transaction,
            cancellationToken: ct));
        await savepoint.ReleaseAsync(ct);
    }
    catch
    {
        await savepoint.RollbackAsync(ct);
    }

    await uow.CommitAsync(ct);
    return orderId;
}
```

### 8. Best Practices
- Always wrap outer `BeginUnitOfWorkAsync` scopes inside `IResiliencePipeline.ExecuteAsync` (ADR-016) rather than retrying commands inside an active transaction.
- Always pass `uow.Transaction` into every `CommandDefinition` executed within the scope.

### 9. Performance Profile
Zero reflection; single lightweight `UnitOfWork` heap allocation per transaction scope. Async `DbTransaction` calls avoid sync-over-async thread-pool starvation.

### 10. Common Errors
- Calling `CommitAsync()` after `RollbackAsync()` throws `InvalidOperationException`.
- Forgetting `transaction: uow.Transaction` on a Dapper query causes deadlocks or writes outside the transaction boundary.

### 11. When to Use
Use whenever multiple SQL operations require atomic commit/rollback semantics, explicit isolation levels, or nested `ISavepoint` partial rollbacks.

### 12. When NOT to Use
For single-statement auto-committed reads/writes or when ambient `AsyncLocal` distributed transaction orchestration from `EricksonLopez.Transaction` is required across unrelated services.

---

## `EricksonLopez.DapperExtensions.UnitOfWork.IUnitOfWork` & `ISavepoint`

### 1. Signature
```csharp
namespace EricksonLopez.DapperExtensions.UnitOfWork;

public interface IUnitOfWork : IAsyncDisposable
{
    IDbTransaction Transaction { get; }
    IsolationLevel IsolationLevel { get; }

    Task CommitAsync(CancellationToken cancellationToken = default);
    Task RollbackAsync(CancellationToken cancellationToken = default);
    Task<ISavepoint> CreateSavepointAsync(string name, CancellationToken cancellationToken = default);
}

public interface ISavepoint
{
    string Name { get; }
    Task RollbackAsync(CancellationToken cancellationToken = default);
    Task ReleaseAsync(CancellationToken cancellationToken = default);
}
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `name` | `string` | Savepoint SQL identifier. | Non-null, non-whitespace; must match `^[a-zA-Z_][a-zA-Z0-9_]*$` without `\0` (`ArgumentException`). | Required |
| `cancellationToken` | `CancellationToken` | Cooperative cancellation token. | Throws `OperationCanceledException` when canceled. | `default` |

### 3. Returns
`CommitAsync`, `RollbackAsync`, `ISavepoint.RollbackAsync`, and `ISavepoint.ReleaseAsync` return `Task`. `CreateSavepointAsync` returns `Task<ISavepoint>`.

### 4. Exceptions & Failure Contracts
- `ObjectDisposedException`: Thrown if `CommitAsync`, `RollbackAsync`, or `CreateSavepointAsync` is invoked after `DisposeAsync`.
- `InvalidOperationException`: Thrown when committing an already-committed/rolled-back transaction or creating savepoints on a completed transaction.
- `ArgumentException`: Thrown when `name` fails SQL identifier validation.
- `NotSupportedException`: Thrown when `Transaction` does not inherit from `System.Data.Common.DbTransaction`.

### 5. Remarks
`ISavepoint.ReleaseAsync` gracefully handles `NotSupportedException` on engines like SQL Server (`SAVE TRANSACTION`) and Oracle that do not implement `RELEASE SAVEPOINT`.

### 6. Basic Example
```csharp
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.DapperExtensions.UnitOfWork;

public static async Task CommitOrDisposeAsync(IDbConnection connection, CancellationToken ct)
{
    await using var uow = await connection.BeginUnitOfWorkAsync(IsolationLevel.ReadCommitted, ct);
    await uow.CommitAsync(ct);
}
```

### 7. Advanced Example
```csharp
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.DapperExtensions.UnitOfWork;

public static async Task UseSavepointAsync(IUnitOfWork uow, CancellationToken ct)
{
    ISavepoint sp = await uow.CreateSavepointAsync("SP_CHECKPOINT_1", ct);
    await sp.RollbackAsync(ct);
}
```

### 8. Best Practices
- Always dispose `IUnitOfWork` via `await using` so unhandled exceptions trigger deterministic rollback.

### 9. Performance Profile
`Savepoint` is a thin wrapper over `DbTransaction.SaveAsync` / `RollbackAsync` / `ReleaseAsync` with compiled static regex validation (`250ms` match timeout).

### 10. Common Errors
- Passing hyphens or spaces in `CreateSavepointAsync("sp-1")` throws `ArgumentException`.

### 11. When to Use
Use as the application/domain repository port contract for atomic persistence boundaries.

### 12. When NOT to Use
Do not use `CreateSavepointAsync` on custom mock `IDbTransaction` objects that do not inherit `DbTransaction`.

---

## `EricksonLopez.DapperExtensions.MultiMap.MultiMapBuilder<TReturn>`

### 1. Signature
```csharp
namespace EricksonLopez.DapperExtensions.MultiMap;

public sealed class MultiMapBuilder<TReturn> where TReturn : class, new()
{
    public static MultiMapBuilder<TReturn> Query(ISqlQuery query);
    public static MultiMapBuilder<TReturn> FromCompiled(SqlResult compiledQuery);

    public MultiMapBuilder<TReturn> Map<T>(string splitOn, Func<TReturn, T, TReturn> combiner, Func<IDataReader, object>? parser = null);
    public MultiMapBuilder<TReturn> Map<T>(string splitOn, Action<TReturn, T> setter, Func<IDataReader, object>? parser = null);

    public string SplitOn { get; }
    public Type[] Types { get; }

    public Task<IEnumerable<TReturn>> QueryAsync(IDbConnection connection, ISqlCompiler compiler, IDbTransaction? transaction = null, int? commandTimeout = null, CancellationToken cancellationToken = default);
    public Task<IEnumerable<TReturn>> QueryCompiledAsync(IDbConnection connection, IDbTransaction? transaction = null, int? commandTimeout = null, CancellationToken cancellationToken = default);
    public Task<IEnumerable<TReturn>> QueryGroupedAsync<TKey>(IDbConnection connection, ISqlCompiler compiler, Func<TReturn, TKey> keySelector, IDbTransaction? transaction = null, int? commandTimeout = null, CancellationToken cancellationToken = default) where TKey : notnull;
    public Task<IEnumerable<TReturn>> QueryCompiledGroupedAsync<TKey>(IDbConnection connection, Func<TReturn, TKey> keySelector, IDbTransaction? transaction = null, int? commandTimeout = null, CancellationToken cancellationToken = default) where TKey : notnull;
    public Task<TReturn?> QueryFirstOrDefaultAsync(IDbConnection connection, ISqlCompiler compiler, IDbTransaction? transaction = null, int? commandTimeout = null, CancellationToken cancellationToken = default);
    public Task<TReturn?> QueryCompiledFirstOrDefaultAsync(IDbConnection connection, IDbTransaction? transaction = null, int? commandTimeout = null, CancellationToken cancellationToken = default);
    public Task<TReturn?> QueryGroupedFirstOrDefaultAsync<TKey>(IDbConnection connection, ISqlCompiler compiler, Func<TReturn, TKey> keySelector, IDbTransaction? transaction = null, int? commandTimeout = null, CancellationToken cancellationToken = default) where TKey : notnull;
    public Task<TReturn?> QueryCompiledGroupedFirstOrDefaultAsync<TKey>(IDbConnection connection, Func<TReturn, TKey> keySelector, IDbTransaction? transaction = null, int? commandTimeout = null, CancellationToken cancellationToken = default) where TKey : notnull;
}
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `query` / `compiledQuery` | `ISqlQuery` / `SqlResult` | SQL query AST or pre-compiled `SqlResult`. | Non-null (`ArgumentNullException`). | Required |
| `splitOn` | `string` | Column name marking the start of the related entity slice in the result set. | Non-null, non-whitespace (`ArgumentException`); must exist in result columns. | Required |
| `combiner` / `setter` | `Func<TReturn, T, TReturn>` / `Action<TReturn, T>` | Merges related child `T` into root `TReturn`. | Non-null (`ArgumentNullException`). | Required |
| `parser` | `Func<IDataReader, object>?` | Optional explicit zero-reflection parser. | Defaults to `[SqlEntity]` / `IDataReaderMapper<T>` or Dapper row parser when `null`. | `null` |
| `keySelector` | `Func<TReturn, TKey>` | Primary key selector for 1:N root deduplication. | Non-null (`ArgumentNullException`); `TKey : notnull`. | Required |

### 3. Returns
`Query*` methods return `Task<IEnumerable<TReturn>>` or `Task<TReturn?>`. `SplitOn` returns comma-separated split columns; `Types` returns `[typeof(TReturn), ...]`.

### 4. Exceptions & Failure Contracts
- `ArgumentNullException` / `ArgumentException`: Thrown on null arguments or empty `splitOn`.
- `InvalidOperationException`: Thrown when executing without calling `Map<T>()`, calling `QueryCompiled*` on an AST-initialized builder, or missing `GetMultiMapReaderFactory()` when explicit parsers are configured without `[SqlEntity]`.
- `ArgumentException`: Thrown by `SlicedDataReader` if a `splitOn` column is missing from the result set.

### 5. Remarks
Use `FromCompiled(SqlResult)` + `QueryCompiled*` with `[SqlEntity]` models for 100% reflection-free Native AOT execution (`IL2026`/`IL3050` free).

### 6. Basic Example
```csharp
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.DapperExtensions.MultiMap;
using EricksonLopez.SqlBuilder.Abstractions;

public static async Task<IEnumerable<Order>> LoadOrdersAsync(IDbConnection connection, SqlResult compiled, CancellationToken ct)
{
    return await MultiMapBuilder<Order>
        .FromCompiled(compiled)
        .Map<OrderItem>("ItemSplit", (order, item) => order.Items.Add(item))
        .QueryCompiledGroupedAsync(connection, o => o.Id, cancellationToken: ct);
}
```

### 7. Advanced Example
```csharp
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.DapperExtensions.MultiMap;
using EricksonLopez.SqlBuilder.Abstractions;

public static async Task<Order?> LoadSingleOrderAsync(IDbConnection connection, SqlResult compiled, CancellationToken ct)
{
    return await MultiMapBuilder<Order>
        .FromCompiled(compiled)
        .Map<OrderItem>("ItemSplit", (order, item) => { order.Items.Add(item); return order; }, OrderItem.GetMultiMapReaderFactory())
        .QueryCompiledGroupedFirstOrDefaultAsync(connection, o => o.Id, cancellationToken: ct);
}
```

### 8. Best Practices
- Decorate all joined entity classes with `[SqlEntity]` so `MultiMapParserCache<T>` resolves compile-time factories automatically.

### 9. Performance Profile
Dictionary-based root deduplication avoids LINQ `GroupBy` allocations; `SlicedDataReader` exposes contiguous column slices without copying row buffers.

### 10. Common Errors
- Using `QueryCompiledAsync` when `MultiMapBuilder` was created via `Query(ISqlQuery)` throws `InvalidOperationException`.

### 11. When to Use
Use for 1:1 and 1:N relational joins requiring root deduplication and Native AOT safety.

### 12. When NOT to Use
For single-table queries without joins; use `DapperStreamingExtensions.StreamAsync<T>` or `SqlResilienceExtensions.QueryWithResilienceAsync<T>`.

---

## `EricksonLopez.DapperExtensions.MultiMap.IDataReaderMapper<out T>` & `MultiMapDescriptor` & `SqlEntityAttribute`

### 1. Signature
```csharp
namespace EricksonLopez.DapperExtensions
{
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
    public sealed class SqlEntityAttribute : Attribute
    {
        public SqlEntityAttribute();
        public string? TableName { get; set; }
    }
}

namespace EricksonLopez.DapperExtensions.MultiMap
{
    public interface IDataReaderMapper<out T>
    {
        T Map(IDataReader reader);
        static virtual Func<IDataReader, object>? GetMultiMapReaderFactory() => null;
    }

    public sealed class MultiMapDescriptor
    {
        public Type EntityType { get; }
        public string TableName { get; }
        public string[] ColumnNames { get; }
        public Func<IDataReader, object> ReaderFactory { get; }

        public MultiMapDescriptor(Type entityType, string tableName, string[] columnNames, Func<IDataReader, object> readerFactory);
    }
}
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `reader` | `IDataReader` | Open data reader positioned on a valid row. | Non-null (`ArgumentNullException`). | Required |
| `entityType` | `Type` | CLR type of the mapped entity. | Non-null (`ArgumentNullException`). | Required |
| `tableName` | `string` | Table identifier. | Non-null, non-whitespace (`ArgumentException`). | Required |
| `columnNames` | `string[]` | Projected column names. | Non-null (`ArgumentNullException`). | Required |
| `readerFactory` | `Func<IDataReader, object>` | Hydration delegate. | Non-null (`ArgumentNullException`). | Required |

### 3. Returns
`Map` returns `T`; `GetMultiMapReaderFactory` returns `Func<IDataReader, object>?`.

### 4. Exceptions & Failure Contracts
- `ArgumentNullException` / `ArgumentException`: Thrown on null parameters or whitespace `tableName`.

### 5. Remarks
`SqlEntityGenerator` automatically implements `IDataReaderMapper<T>` and emits `ReadFromDataReader` + `GetMultiMapReaderFactory()` for `[SqlEntity]` partial types.

### 6. Basic Example
```csharp
using System.Data;
using EricksonLopez.DapperExtensions;

[SqlEntity(TableName = "customers")]
public sealed partial class CustomerDto
{
    public long Id { get; set; }
    public string Email { get; set; } = string.Empty;
}
```

### 7. Advanced Example
```csharp
using System;
using System.Data;
using EricksonLopez.DapperExtensions.MultiMap;

public sealed class ManualCustomerMapper : IDataReaderMapper<CustomerDto>
{
    public CustomerDto Map(IDataReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return new CustomerDto
        {
            Id = reader.GetInt64(reader.GetOrdinal("id")),
            Email = reader.GetString(reader.GetOrdinal("email"))
        };
    }
}
```

### 8. Best Practices
- Always mark `[SqlEntity]` types and enclosing types `partial` to avoid compile-time error `EL_DAP002`.

### 9. Performance Profile
Zero reflection and zero dynamic IL emit; direct ordinal lookups with `snake_case` normalization fallback.

### 10. Common Errors
- Declaring `[SqlEntity]` on an abstract, static, or non-partial class emits `EL_DAP002`.

### 11. When to Use
Use on all entities hydrated in Native AOT applications, `MultiMapBuilder<T>`, and `StreamAsync<T>`.

### 12. When NOT to Use
Do not apply `[SqlEntity]` to static utility classes or interfaces.

---

## `EricksonLopez.DapperExtensions.Resilience.ISqlTransientErrorDetector` & Provider Detectors

### 1. Signature
```csharp
namespace EricksonLopez.DapperExtensions.Resilience;

public interface ISqlTransientErrorDetector
{
    bool IsTransient(Exception exception);
}

public sealed class PostgreSqlTransientErrorDetector : ISqlTransientErrorDetector { public static PostgreSqlTransientErrorDetector Default { get; } public bool IsTransient(Exception exception); }
public sealed class SqlServerTransientErrorDetector : ISqlTransientErrorDetector { public static SqlServerTransientErrorDetector Default { get; } public bool IsTransient(Exception exception); }
public sealed class MySqlTransientErrorDetector : ISqlTransientErrorDetector { public static MySqlTransientErrorDetector Default { get; } public bool IsTransient(Exception exception); }
public sealed class OracleTransientErrorDetector : ISqlTransientErrorDetector { public static OracleTransientErrorDetector Default { get; } public bool IsTransient(Exception exception); }
public sealed class SqliteTransientErrorDetector : ISqlTransientErrorDetector { public static SqliteTransientErrorDetector Default { get; } public bool IsTransient(Exception exception); }
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `exception` | `Exception` | Exception thrown during database execution. | Nullable-safe guard returns `false` on `null` and `OperationCanceledException`. | Required |

### 3. Returns
`true` if transient and safe for outer retry; `false` for `null`, `OperationCanceledException`, and permanent errors.

### 4. Exceptions & Failure Contracts
Never throws on `null` or unknown exception types. Flattens `AggregateException` and returns `true` only when all inner exceptions are transient.

### 5. Remarks
Inspects `DbException.IsTransient`, native `SqlState` / `Number` / `ErrorCode` / `SqliteErrorCode`, `TimeoutException`, and `TimeoutRejectedException`.

### 6. Basic Example
```csharp
using System;
using EricksonLopez.DapperExtensions.Resilience;

bool shouldRetry = PostgreSqlTransientErrorDetector.Default.IsTransient(new TimeoutException("Timed out"));
```

### 7. Advanced Example
```csharp
using System;
using EricksonLopez.DapperExtensions.Resilience;

public sealed class CustomClusterDetector : ISqlTransientErrorDetector
{
    public bool IsTransient(Exception exception)
        => exception is not null and not OperationCanceledException &&
           exception.Message.Contains("cluster topology changing", StringComparison.OrdinalIgnoreCase);
}
```

### 8. Best Practices
- Reuse `*.Default` singletons rather than allocating new detector instances per request.

### 9. Performance Profile
Zero allocations for `TimeoutException`, `OperationCanceledException`, and `SqlState` checks; `ConcurrentDictionary<Type, PropertyInfo?>` caches provider property lookups.

### 10. Common Errors
- Returning `true` for `OperationCanceledException` in custom detectors, which causes canceled requests to retry instead of aborting.

### 11. When to Use
Use when configuring `SqlResilienceDefaults` pipelines or resolving keyed detectors from DI.

### 12. When NOT to Use
Do not use to classify domain validation errors; model domain failures with `EricksonLopez.Result`.

---

## `EricksonLopez.DapperExtensions.Resilience.SqlResilienceDefaults`

### 1. Signature
```csharp
namespace EricksonLopez.DapperExtensions.Resilience;

public static class SqlResilienceDefaults
{
    // Polly ResiliencePipeline family (18 methods)
    public static ResiliencePipeline Standard(ISqlTransientErrorDetector detector, TimeProvider? timeProvider = null);
    public static ResiliencePipeline<T> Standard<T>(ISqlTransientErrorDetector detector, TimeProvider? timeProvider = null);
    public static ResiliencePipeline StandardWithCircuitBreaker(ISqlTransientErrorDetector detector, double failureRatio = 0.5, TimeSpan? samplingDuration = null, int minimumThroughput = 10, TimeSpan? breakDuration = null, TimeProvider? timeProvider = null);
    public static ResiliencePipeline<T> StandardWithCircuitBreaker<T>(ISqlTransientErrorDetector detector, double failureRatio = 0.5, TimeSpan? samplingDuration = null, int minimumThroughput = 10, TimeSpan? breakDuration = null, TimeProvider? timeProvider = null);
    public static ResiliencePipeline Aggressive(ISqlTransientErrorDetector detector, TimeProvider? timeProvider = null);
    public static ResiliencePipeline Conservative(ISqlTransientErrorDetector detector, TimeProvider? timeProvider = null);
    public static ResiliencePipeline ForSqlServer(TimeProvider? timeProvider = null);
    public static ResiliencePipeline ForSqlServerWithCircuitBreaker(TimeProvider? timeProvider = null);
    public static ResiliencePipeline ForPostgreSql(TimeProvider? timeProvider = null);
    public static ResiliencePipeline ForPostgreSqlWithCircuitBreaker(TimeProvider? timeProvider = null);
    public static ResiliencePipeline ForMySql(TimeProvider? timeProvider = null);
    public static ResiliencePipeline ForMySqlWithCircuitBreaker(TimeProvider? timeProvider = null);
    public static ResiliencePipeline ForMariaDb(TimeProvider? timeProvider = null);
    public static ResiliencePipeline ForMariaDbWithCircuitBreaker(TimeProvider? timeProvider = null);
    public static ResiliencePipeline ForSqlite(TimeProvider? timeProvider = null);
    public static ResiliencePipeline ForSqliteWithCircuitBreaker(TimeProvider? timeProvider = null);
    public static ResiliencePipeline ForOracle(TimeProvider? timeProvider = null);
    public static ResiliencePipeline ForOracleWithCircuitBreaker(TimeProvider? timeProvider = null);

    // Canonical IResiliencePipeline family (ADR-017, 16 methods)
    public static IResiliencePipeline StandardPipeline(ISqlTransientErrorDetector detector, string pipelineName = "sql-standard", TimeProvider? timeProvider = null);
    public static IResiliencePipeline StandardWithCircuitBreakerPipeline(ISqlTransientErrorDetector detector, string pipelineName = "sql-standard-cb", double failureRatio = 0.5, TimeSpan? samplingDuration = null, int minimumThroughput = 10, TimeSpan? breakDuration = null, TimeProvider? timeProvider = null);
    public static IResiliencePipeline AggressivePipeline(ISqlTransientErrorDetector detector, string pipelineName = "sql-aggressive", TimeProvider? timeProvider = null);
    public static IResiliencePipeline ConservativePipeline(ISqlTransientErrorDetector detector, string pipelineName = "sql-conservative", TimeProvider? timeProvider = null);
    public static IResiliencePipeline ForSqlServerPipeline(TimeProvider? timeProvider = null);
    public static IResiliencePipeline ForSqlServerWithCircuitBreakerPipeline(TimeProvider? timeProvider = null);
    public static IResiliencePipeline ForPostgreSqlPipeline(TimeProvider? timeProvider = null);
    public static IResiliencePipeline ForPostgreSqlWithCircuitBreakerPipeline(TimeProvider? timeProvider = null);
    public static IResiliencePipeline ForMySqlPipeline(TimeProvider? timeProvider = null);
    public static IResiliencePipeline ForMySqlWithCircuitBreakerPipeline(TimeProvider? timeProvider = null);
    public static IResiliencePipeline ForMariaDbPipeline(TimeProvider? timeProvider = null);
    public static IResiliencePipeline ForMariaDbWithCircuitBreakerPipeline(TimeProvider? timeProvider = null);
    public static IResiliencePipeline ForSqlitePipeline(TimeProvider? timeProvider = null);
    public static IResiliencePipeline ForSqliteWithCircuitBreakerPipeline(TimeProvider? timeProvider = null);
    public static IResiliencePipeline ForOraclePipeline(TimeProvider? timeProvider = null);
    public static IResiliencePipeline ForOracleWithCircuitBreakerPipeline(TimeProvider? timeProvider = null);
}
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `detector` | `ISqlTransientErrorDetector` | Transient error classifier. | Non-null (`ArgumentNullException`). | Required |
| `pipelineName` | `string` | Logical name for `PollyResiliencePipeline` diagnostics. | Non-null, non-whitespace (`ArgumentException`). | `"sql-standard"` / `"sql-standard-cb"` / `"sql-aggressive"` / `"sql-conservative"` |
| `failureRatio` | `double` | Circuit breaker failure threshold. | Valid ratio in `(0.0, 1.0]`. | `0.5` |
| `samplingDuration` | `TimeSpan?` | Rolling sampling window. | Positive duration when specified. | `null` (`10s`) |
| `minimumThroughput` | `int` | Minimum calls before circuit evaluation. | Must be `>= 2`. | `10` |
| `breakDuration` | `TimeSpan?` | Open-circuit duration. | Positive duration when specified. | `null` (`30s`) |
| `timeProvider` | `TimeProvider?` | Optional time virtualization provider. | Falls back to `TimeProvider.System` when `null`. | `null` |

### 3. Returns
`ResiliencePipeline`, `ResiliencePipeline<T>`, or canonical `IResiliencePipeline` (`EricksonLopez.Resilience`).

### 4. Exceptions & Failure Contracts
- `ArgumentNullException`: Thrown when `detector` is `null`.

### 5. Remarks
`Standard`: 3 retries (`1s` exponential + jitter), `30s` timeout. `Aggressive`: 5 retries (`500ms` exponential + jitter), `60s` timeout. `Conservative`: 1 retry (`5s` constant), `120s` timeout. Prefer `*Pipeline()` methods in new code (ADR-017).

### 6. Basic Example
```csharp
using EricksonLopez.DapperExtensions.Resilience;
using EricksonLopez.Resilience;

IResiliencePipeline pipeline = SqlResilienceDefaults.ForPostgreSqlPipeline();
```

### 7. Advanced Example
```csharp
using System;
using EricksonLopez.DapperExtensions.Resilience;
using EricksonLopez.Resilience;

IResiliencePipeline mariaCb = SqlResilienceDefaults.StandardWithCircuitBreakerPipeline(
    MySqlTransientErrorDetector.Default,
    pipelineName: "mariadb-orders-cb",
    failureRatio: 0.4,
    samplingDuration: TimeSpan.FromSeconds(15),
    minimumThroughput: 20,
    breakDuration: TimeSpan.FromSeconds(30));
```

### 8. Best Practices
- Cache `*WithCircuitBreaker*` pipelines as singletons (e.g., via `AddDapperResiliencePipelines()`) so failure-rate windows accumulate across requests.

### 9. Performance Profile
Pipeline construction allocates strategy state once; per-execution overhead is minimal when pipelines are reused as singletons.

### 10. Common Errors
- Calling `ForPostgreSqlWithCircuitBreakerPipeline()` per HTTP request, which creates isolated circuit breakers that never open.

### 11. When to Use
Use to obtain tested, dialect-accurate retry, timeout, and circuit-breaker pipelines across all 6 engines.

### 12. When NOT to Use
Do not instantiate circuit-breaker pipelines inside transient scoped services or per-query methods.

---

## `EricksonLopez.DapperExtensions.Resilience.SqlResilienceExtensions` & `SavepointResilienceExtensions`

### 1. Signature
```csharp
namespace EricksonLopez.DapperExtensions.Resilience;

public static class SqlResilienceExtensions
{
    public static Task<int> ExecuteWithResilienceAsync(this IDbConnection connection, SqlResult query, IResiliencePipeline pipeline, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    public static Task<int> ExecuteWithResilienceAsync(this IDbConnection connection, SqlResult query, ResiliencePipeline pipeline, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    public static Task<IEnumerable<T>> QueryWithResilienceAsync<T>(this IDbConnection connection, SqlResult query, IResiliencePipeline pipeline, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    public static Task<IEnumerable<T>> QueryWithResilienceAsync<T>(this IDbConnection connection, SqlResult query, ResiliencePipeline pipeline, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    public static Task<T> QuerySingleWithResilienceAsync<T>(this IDbConnection connection, SqlResult query, IResiliencePipeline pipeline, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    public static Task<T> QuerySingleWithResilienceAsync<T>(this IDbConnection connection, SqlResult query, ResiliencePipeline pipeline, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    public static Task<T?> QuerySingleOrDefaultWithResilienceAsync<T>(this IDbConnection connection, SqlResult query, IResiliencePipeline pipeline, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    public static Task<T?> QuerySingleOrDefaultWithResilienceAsync<T>(this IDbConnection connection, SqlResult query, ResiliencePipeline pipeline, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    public static Task<T> QueryFirstWithResilienceAsync<T>(this IDbConnection connection, SqlResult query, IResiliencePipeline pipeline, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    public static Task<T> QueryFirstWithResilienceAsync<T>(this IDbConnection connection, SqlResult query, ResiliencePipeline pipeline, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    public static Task<T?> QueryFirstOrDefaultWithResilienceAsync<T>(this IDbConnection connection, SqlResult query, IResiliencePipeline pipeline, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    public static Task<T?> QueryFirstOrDefaultWithResilienceAsync<T>(this IDbConnection connection, SqlResult query, ResiliencePipeline pipeline, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    public static Task<T?> ExecuteScalarWithResilienceAsync<T>(this IDbConnection connection, SqlResult query, IResiliencePipeline pipeline, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
    public static Task<T?> ExecuteScalarWithResilienceAsync<T>(this IDbConnection connection, SqlResult query, ResiliencePipeline pipeline, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
}

public static class SavepointResilienceExtensions
{
    public static Task ExecuteInSavepointWithRetryAsync(this IUnitOfWork unitOfWork, IResiliencePipeline pipeline, Func<IUnitOfWork, CancellationToken, Task> operation, string? savepointName = null, CancellationToken cancellationToken = default);
    public static Task<TResult> ExecuteInSavepointWithRetryAsync<TResult>(this IUnitOfWork unitOfWork, IResiliencePipeline pipeline, Func<IUnitOfWork, CancellationToken, Task<TResult>> operation, string? savepointName = null, CancellationToken cancellationToken = default);
    public static Task ExecuteInSavepointWithRetryAsync(this IUnitOfWork unitOfWork, ResiliencePipeline pipeline, Func<IUnitOfWork, CancellationToken, Task> operation, string? savepointName = null, CancellationToken cancellationToken = default);
    public static Task<TResult> ExecuteInSavepointWithRetryAsync<TResult>(this IUnitOfWork unitOfWork, ResiliencePipeline pipeline, Func<IUnitOfWork, CancellationToken, Task<TResult>> operation, string? savepointName = null, CancellationToken cancellationToken = default);
}
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `connection` | `IDbConnection` | Database connection. | Non-null (`ArgumentNullException`). | Required |
| `query` | `SqlResult` | Compiled SQL text and parameter dictionary. | Non-null (`ArgumentNullException`). | Required |
| `pipeline` | `IResiliencePipeline` / `ResiliencePipeline` | Resilience pipeline instance. | Non-null (`ArgumentNullException`). | Required |
| `unitOfWork` | `IUnitOfWork` | Active transaction unit of work. | Non-null (`ArgumentNullException`). | Required |
| `operation` | `Func<IUnitOfWork, CancellationToken, Task>` / `Task<TResult>` | Savepoint-scoped retry delegate. | Non-null (`ArgumentNullException`). | Required |
| `savepointName` | `string?` | Optional valid SQL identifier (`^[a-zA-Z_][a-zA-Z0-9_]*$`). | Auto-generated via `Guid.CreateVersion7()` when `null`; invalid non-null name throws `ArgumentException`. | `null` |
| `cancellationToken` | `CancellationToken` | Cooperative cancellation token. | Propagated to `CommandDefinition` and retry delays (`OperationCanceledException`). | `default` |

### 3. Returns
Returns `Task<int>`, `Task<IEnumerable<T>>`, `Task<T>`, `Task<T?>`, `Task`, or `Task<TResult>` matching Dapper cardinality semantics.

### 4. Exceptions & Failure Contracts
- `ArgumentNullException`: Thrown on null `connection`, `pipeline`, `unitOfWork`, or `operation`.
- `ArgumentException`: Thrown when `savepointName` fails SQL identifier validation.
- `InvalidOperationException`: Thrown by `QuerySingle*` / `QueryFirst*` on cardinality mismatch.

### 5. Remarks
`SqlResilienceExtensions` forwards the attempt `CancellationToken` into `CommandDefinition` (ADR-004). `SavepointResilienceExtensions` rolls back to the savepoint on exception using a bounded 5s cleanup timeout so primary errors are never masked (ADR-014).

### 6. Basic Example
```csharp
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.DapperExtensions.Resilience;
using EricksonLopez.SqlBuilder.Abstractions;

public static Task<int> CountProductsAsync(IDbConnection connection, CancellationToken ct)
{
    var query = new SqlResult("SELECT COUNT(*) FROM products;", new Dictionary<string, object?>());
    return connection.ExecuteScalarWithResilienceAsync<int>(query, SqlResilienceDefaults.ForSqlitePipeline(), cancellationToken: ct);
}
```

### 7. Advanced Example
```csharp
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.DapperExtensions.Resilience;
using EricksonLopez.DapperExtensions.UnitOfWork;

public static Task<int> RetryReserveInsideUoWAsync(IUnitOfWork uow, long productId, CancellationToken ct)
{
    return uow.ExecuteInSavepointWithRetryAsync<int>(
        SqlResilienceDefaults.ForPostgreSqlPipeline(),
        async (innerUow, token) => await innerUow.Transaction.Connection!.ExecuteAsync(
            new CommandDefinition("UPDATE products SET stock_quantity = stock_quantity - 1 WHERE id = @Id;", new { Id = productId }, transaction: innerUow.Transaction, cancellationToken: token)),
        savepointName: "SP_RESERVE_STOCK",
        cancellationToken: ct);
}
```

### 8. Best Practices
- Use `QuerySingleWithResilienceAsync` only when exactly one row is guaranteed by unique key or primary key.
- Prefer `IResiliencePipeline` overloads for new services (ADR-017).

### 9. Performance Profile
Zero reflection in pipeline wrapping; `CommandDefinition` allocates only standard Dapper command state.

### 10. Common Errors
- Passing an open transaction to `SqlResilienceExtensions` inside a retry loop without savepoint isolation (ADR-016 violation).

### 11. When to Use
Use `SqlResilienceExtensions` for standalone resilient `SqlResult` queries and `SavepointResilienceExtensions` for retryable sub-steps inside an active `IUnitOfWork`.

### 12. When NOT to Use
Do not use `SqlResilienceExtensions` with `uow.Transaction` on an already-open transaction; wrap the outer `BeginUnitOfWorkAsync` block instead.

---

## `EricksonLopez.DapperExtensions.Streaming.DapperStreamingExtensions`

### 1. Signature
```csharp
namespace EricksonLopez.DapperExtensions.Streaming;

public static class DapperStreamingExtensions
{
    public static IAsyncEnumerable<T> StreamAsync<T>(this IDbConnection connection, string sql, object? param = null, IDbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null, CancellationToken cancellationToken = default);
    public static IAsyncEnumerable<T> StreamAsync<T>(this IDbConnection connection, SqlResult query, IDbTransaction? transaction = null, int? commandTimeout = null, CancellationToken cancellationToken = default);
    public static IAsyncEnumerable<T> StreamAsync<T>(this IDbConnection connection, string sql, Func<IDataReader, T> rowParser, object? param = null, IDbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null, CancellationToken cancellationToken = default);
    public static IAsyncEnumerable<T> StreamAsync<T>(this IDbConnection connection, CommandDefinition command, CancellationToken cancellationToken = default);
}
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `connection` | `IDbConnection` | Database connection (opened/closed symmetrically if closed or `Broken`). | Non-null (`ArgumentNullException`). | Required |
| `sql` / `query` / `command` | `string` / `SqlResult` / `CommandDefinition` | Parameterized SQL query or compiled command. | Non-null (`ArgumentNullException`); non-whitespace SQL. | Required |
| `rowParser` | `Func<IDataReader, T>` | Explicit zero-reflection hydration delegate (e.g., `Customer.ReadFromDataReader`). | Non-null (`ArgumentNullException`). | Required |
| `cancellationToken` | `CancellationToken` | Cooperative cancellation token. | Linked with `CommandDefinition.CancellationToken` when both can be canceled. | `default` |

### 3. Returns
`IAsyncEnumerable<T>` streaming rows unbuffered one-by-one.

### 4. Exceptions & Failure Contracts
- `ArgumentNullException`: Thrown if `connection`, `sql`, `query`, or `rowParser` is `null`.
- `OperationCanceledException`: Cancels reader iteration cleanly and closes owned connections in `finally`.

### 5. Remarks
Executes with `CommandFlags.None` (unbuffered). Uses `[SqlEntity]` / `IDataReaderMapper<T>` or explicit `rowParser` with zero reflection (ADR-019).

### 6. Basic Example
```csharp
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.DapperExtensions.Streaming;

public static async Task<int> CountStreamedAsync(IDbConnection connection, CancellationToken ct)
{
    int count = 0;
    await foreach (var _ in connection.StreamAsync<CustomerDto>("SELECT id, email FROM customers;", cancellationToken: ct))
    {
        count++;
    }

    return count;
}
```

### 7. Advanced Example
```csharp
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.DapperExtensions.Streaming;

public static async IAsyncEnumerable<CustomerDto> StreamAotAsync(IDbConnection connection, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
{
    await foreach (var item in connection.StreamAsync(
        "SELECT id AS Id, email AS Email FROM customers;",
        static reader => new CustomerDto { Id = reader.GetInt64(0), Email = reader.GetString(1) },
        cancellationToken: ct))
    {
        yield return item;
    }
}
```

### 8. Best Practices
- Supply an explicit `rowParser` (`Entity.ReadFromDataReader`) or `[SqlEntity]` model for Native AOT builds.

### 9. Performance Profile
$O(1)$ streaming memory footprint (no intermediate `List<T>` buffer or LOH spikes on 10K+ row exports).

### 10. Common Errors
- Materializing the stream into `.ToListAsync()` defeats the $O(1)$ streaming memory profile.

### 11. When to Use
Use for large result sets, ETL pipelines, NDJSON HTTP streaming, and memory-constrained services.

### 12. When NOT to Use
Do not use when `Count` or random index access is required upfront; use `QueryPagedAsync` or `QueryWithResilienceAsync`.

---

## `EricksonLopez.DapperExtensions.TypeHandlers` & Dialect JSON Registrars

### 1. Signature
```csharp
namespace EricksonLopez.DapperExtensions.TypeHandlers
{
    public static class DapperTypeHandlerRegistrar
    {
        public static void RegisterStandardHandlers();
        public static void RegisterStringEnumHandler<TEnum>() where TEnum : struct, Enum;
    }

    public sealed class DateOnlyTypeHandler : SqlMapper.TypeHandler<DateOnly> { public static readonly DateOnlyTypeHandler Default; public override void SetValue(IDbDataParameter parameter, DateOnly value); public override DateOnly Parse(object value); }
    public sealed class TimeOnlyTypeHandler : SqlMapper.TypeHandler<TimeOnly> { public static readonly TimeOnlyTypeHandler Default; public override void SetValue(IDbDataParameter parameter, TimeOnly value); public override TimeOnly Parse(object value); }
    public sealed class StringEnumTypeHandler<TEnum> : SqlMapper.TypeHandler<TEnum> where TEnum : struct, Enum { public static readonly StringEnumTypeHandler<TEnum> Default; public override void SetValue(IDbDataParameter parameter, TEnum value); public override TEnum Parse(object value); }
}

// Per-dialect JSON handlers & registrars (PostgreSql JsonbTypeHandler<T> / NpgsqlTypeHandlerRegistrar,
// SqlServer / MySql / MariaDb / Oracle / Sqlite JsonTypeHandler<T> / *TypeHandlerRegistrar):
public sealed class JsonTypeHandler<T> : SqlMapper.TypeHandler<T>
{
    [RequiresUnreferencedCode("Uses reflection when no JsonTypeInfo<T> is provided.")] [RequiresDynamicCode("Uses reflection when no JsonTypeInfo<T> is provided.")] public JsonTypeHandler();
    public JsonTypeHandler(JsonTypeInfo<T> jsonTypeInfo);
    public override void SetValue(IDbDataParameter parameter, T? value);
    public override T? Parse(object value);
}
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `jsonTypeInfo` | `JsonTypeInfo<T>` | Source-generated JSON metadata from `JsonSerializerContext`. | Non-null (`ArgumentNullException`). | Required |
| `parameter` | `IDbDataParameter` | Target ADO.NET command parameter. | Non-null (`ArgumentNullException`). | Required |
| `value` | `DateOnly` / `TimeOnly` / `TEnum` / `object` | Value to bind or parse. | Non-null for `DateOnlyTypeHandler`/`TimeOnlyTypeHandler`; `StringEnumTypeHandler<TEnum>` rejects undefined enum values (`ArgumentException`). | Required |

### 3. Returns
`Parse` returns hydrated `DateOnly`, `TimeOnly`, `TEnum`, or `T?` (`default` on `DBNull` for JSON and `StringEnumTypeHandler`).

### 4. Exceptions & Failure Contracts
- `ArgumentNullException`: Thrown when `jsonTypeInfo` or `parameter` is `null` (or `value` is `null` in `DateOnlyTypeHandler` / `TimeOnlyTypeHandler`).
- `ArgumentException`: Thrown when `StringEnumTypeHandler<TEnum>.Parse` receives an undefined enum string/number, or `DateOnlyTypeHandler`/`TimeOnlyTypeHandler` receives `DBNull`.

### 5. Remarks
Always use the `JsonTypeInfo<T>` constructor/registrar overloads (`RegisterJsonHandler(MyJsonContext.Default.MyType)`) in Native AOT applications. `Oracle.TypeHandlers.JsonTypeHandler<T>` automatically sets `OracleDbType.Clob` when serialized JSON exceeds 2000 characters.

### 6. Basic Example
```csharp
using EricksonLopez.DapperExtensions.TypeHandlers;

DapperTypeHandlerRegistrar.RegisterStandardHandlers();
```

### 7. Advanced Example
```csharp
using System.Text.Json.Serialization;
using EricksonLopez.DapperExtensions.PostgreSql.TypeHandlers;

public sealed record AuditMetadata(string Source, int Version);

[JsonSerializable(typeof(AuditMetadata))]
internal sealed partial class AuditJsonContext : JsonSerializerContext { }

public static class StartupTypeHandlers
{
    public static void Register()
        => NpgsqlTypeHandlerRegistrar.RegisterJsonbHandler(AuditJsonContext.Default.AuditMetadata);
}
```

### 8. Best Practices
- Register handlers once at application startup because `Dapper.SqlMapper` maintains a process-global registry.

### 9. Performance Profile
Zero reflection when using `DateOnlyTypeHandler`, `TimeOnlyTypeHandler`, `StringEnumTypeHandler<TEnum>`, and `JsonTypeInfo<T>` overloads.

### 10. Common Errors
- Calling parameterless `RegisterJsonHandler<T>()` in a `<PublishAot>true</PublishAot>` build triggers `IL2026`/`IL3050`.

### 11. When to Use
Use for `DateOnly`, `TimeOnly`, string-stored enums, and JSON/JSONB columns across all 6 engines.

### 12. When NOT to Use
Do not re-register handlers inside hot per-request query loops.

---

## `EricksonLopez.DapperExtensions.DependencyInjection` (`DapperExtensionsServiceCollectionExtensions`, `DapperExtensionsOptions`, `DapperServiceKeys`)

### 1. Signature
```csharp
namespace EricksonLopez.DapperExtensions.DependencyInjection;

public static class DapperServiceKeys
{
    public const string PostgreSql = "postgresql";
    public const string SqlServer = "sqlserver";
    public const string MySql = "mysql";
    public const string MariaDb = "mariadb";
    public const string Sqlite = "sqlite";
    public const string Oracle = "oracle";
}

public sealed class DapperExtensionsOptions
{
    public bool RegisterStandardTypeHandlers { get; set; } = true;
    public bool RegisterTransientErrorDetectors { get; set; } = true;
    public bool RegisterResiliencePipelines { get; set; }
    public string? DefaultProviderKey { get; set; }
}

public static class DapperExtensionsServiceCollectionExtensions
{
    public static IServiceCollection AddDapperExtensions(this IServiceCollection services, Action<DapperExtensionsOptions>? configure = null);
    public static IServiceCollection AddDapperTypeHandlers(this IServiceCollection services);
    public static IServiceCollection AddDapperTransientErrorDetectors(this IServiceCollection services);
    public static IServiceCollection AddDapperResiliencePipelines(this IServiceCollection services);
}
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `services` | `IServiceCollection` | Dependency injection container builder. | Non-null (`ArgumentNullException`). | Required |
| `configure` | `Action<DapperExtensionsOptions>?` | Optional options configuration callback. | `DefaultProviderKey`, when non-whitespace, must match `DapperServiceKeys.*` (`ArgumentException`). | `null` |

### 3. Returns
The configured `IServiceCollection` for fluent chaining.

### 4. Exceptions & Failure Contracts
- `ArgumentNullException`: Thrown when `services` is `null`.
- `ArgumentException`: Thrown when `DefaultProviderKey` is non-whitespace and not one of `DapperServiceKeys`.

### 5. Remarks
`AddDapperResiliencePipelines` registers 6 keyed singleton `IResiliencePipeline` instances (with circuit breakers) keyed by `DapperServiceKeys`.

### 6. Basic Example
```csharp
using EricksonLopez.DapperExtensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();
services.AddDapperExtensions();
```

### 7. Advanced Example
```csharp
using EricksonLopez.DapperExtensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();
services.AddDapperExtensions(options =>
{
    options.RegisterStandardTypeHandlers = true;
    options.RegisterTransientErrorDetectors = true;
    options.RegisterResiliencePipelines = true;
    options.DefaultProviderKey = DapperServiceKeys.PostgreSql;
});
```

### 8. Best Practices
- Use `DapperServiceKeys` constants with `[FromKeyedServices(...)]` in multi-database applications.

### 9. Performance Profile
All detectors and pipelines are registered as singletons (`TryAddSingleton` / `TryAddKeyedSingleton`).

### 10. Common Errors
- Passing an arbitrary string to `DefaultProviderKey` instead of `DapperServiceKeys.*` throws `ArgumentException`.

### 11. When to Use
Use during Host/ASP.NET Core startup (`Program.cs`) to wire handlers, detectors, and shared resilience singletons.

### 12. When NOT to Use
Do not invoke `AddDapperExtensions` inside scoped request factories.

---

## `EricksonLopez.DapperExtensions.HealthChecks` (`DapperHealthCheck`, `DapperHealthCheckOptions`, `DapperHealthChecksBuilderExtensions`)

### 1. Signature
```csharp
namespace EricksonLopez.DapperExtensions.HealthChecks;

public sealed class DapperHealthCheckOptions
{
    public string CommandText { get; set; } = "SELECT 1;";
    public TimeSpan DegradedThreshold { get; set; } = TimeSpan.FromMilliseconds(500);
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(5);
    public bool IncludeExceptionDetails { get; set; } = true;
    public bool DisposeConnection { get; set; } = true;
}

public sealed class DapperHealthCheck : IHealthCheck
{
    public DapperHealthCheck(Func<CancellationToken, Task<IDbConnection>> connectionFactory, DapperHealthCheckOptions? options = null, TimeProvider? timeProvider = null);
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default);
}

// DapperHealthChecksBuilderExtensions provides factory and DI-resolving overloads for:
// AddDapperHealthCheck, AddPostgreSqlDapperHealthCheck, AddSqlServerDapperHealthCheck,
// AddOracleDapperHealthCheck, AddMySqlDapperHealthCheck, AddMariaDbDapperHealthCheck, AddSqliteDapperHealthCheck.
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `connectionFactory` | `Func<CancellationToken, Task<IDbConnection>>` / `Func<IServiceProvider, CancellationToken, Task<IDbConnection>>` | Asynchronous connection factory. | Non-null (`ArgumentNullException`). | Required |
| `options` / `configure` | `DapperHealthCheckOptions?` / `Action<DapperHealthCheckOptions>?` | Probe SQL, latency threshold, timeout, redaction, and disposal flags. | `CommandText` non-whitespace; `DegradedThreshold >= 0`; `Timeout > 0` or `InfiniteTimeSpan`. | `null` (defaults) |
| `name` | `string` | Unique health check registration name. | Non-null, non-whitespace (`ArgumentException`). | Required |
| `failureStatus` | `HealthStatus?` | Status reported on probe failure. | Falls back to `HealthStatus.Unhealthy` when `null`. | `null` (`Unhealthy`) |
| `tags` | `IEnumerable<string>?` | Filter tags for ASP.NET Core health check filtering. | Defaults to `["db", "<dialect>", "sql"]` when `null`. | `null` |

### 3. Returns
`CheckHealthAsync` returns `Task<HealthCheckResult>` (`Healthy`, `Degraded`, or `failureStatus`) with `latency_ms` and `database` data.

### 4. Exceptions & Failure Contracts
- `ArgumentNullException` / `ArgumentException` / `ArgumentOutOfRangeException`: Thrown on invalid options (`CommandText`, negative `DegradedThreshold`, invalid `Timeout`) or null factory.
- Runtime probe timeouts and `DbException` failures are caught and converted into `HealthCheckResult` rather than crashing the probe endpoint.

### 5. Remarks
`AddOracleDapperHealthCheck` automatically sets `CommandText = "SELECT 1 FROM DUAL"`. Scoped DI registrations create and dispose an `AsyncServiceScope` per probe.

### 6. Basic Example
```csharp
using System.Data;
using EricksonLopez.DapperExtensions.HealthChecks;
using Microsoft.Extensions.DependencyInjection;

public static void AddSqliteProbe(IServiceCollection services)
{
    services.AddHealthChecks()
        .AddSqliteDapperHealthCheck("sqlite-db");
}
```

### 7. Advanced Example
```csharp
using System;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.DapperExtensions.HealthChecks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

public static void AddHardenedPostgresProbe(
    IServiceCollection services,
    Func<IServiceProvider, CancellationToken, Task<IDbConnection>> factory)
{
    services.AddHealthChecks()
        .AddPostgreSqlDapperHealthCheck(
            name: "pg-readiness",
            connectionFactory: factory,
            configure: opt =>
            {
                opt.DegradedThreshold = TimeSpan.FromMilliseconds(200);
                opt.Timeout = TimeSpan.FromSeconds(3);
                opt.IncludeExceptionDetails = false;
            },
            failureStatus: HealthStatus.Unhealthy);
}
```

### 8. Best Practices
- Set `IncludeExceptionDetails = false` on unauthenticated readiness endpoints.
- Set `DisposeConnection = false` when supplying a shared connection factory.

### 9. Performance Profile
Executes a single lightweight scalar ping (`SELECT 1;`) with `TimeProvider` timer cancellation and zero reflection.

### 10. Common Errors
- Leaving `DisposeConnection = true` with a shared singleton connection closes/disposes the shared connection after the first health check.

### 11. When to Use
Use for Kubernetes readiness/liveness checks and ASP.NET Core `/health` endpoints across all 6 engines.

### 12. When NOT to Use
Do not run heavy analytical queries inside `CommandText`; keep probes lightweight.

---

## `EricksonLopez.DapperExtensions.OpenTelemetry` (`DapperDiagnostics`, `DapperOpenTelemetryOptions`, `OpenTelemetryDbConnectionExtensions`)

### 1. Signature
```csharp
namespace EricksonLopez.DapperExtensions.OpenTelemetry;

public sealed class DapperOpenTelemetryOptions
{
    public bool CaptureSqlStatements { get; set; } = true;
    public bool EnableMetrics { get; set; } = true;
    public int MaxStatementLength { get; set; } = 4096;
}

public static class DapperDiagnostics
{
    public const string SourceName = "EricksonLopez.DapperExtensions";
    public const string Version = "3.0.0";
    public static readonly ActivitySource ActivitySource;
    public static readonly Meter Meter;
    public static readonly Histogram<double> CommandDurationHistogram;
    public static readonly Counter<long> CommandExecutionsCounter;
    public static readonly Counter<long> BulkRowsCounter;
    public static readonly Counter<long> ResilienceRetriesCounter;
    public static DapperOpenTelemetryOptions Options { get; set; }
    public const string TagDbSystem = "db.system";
    public const string TagDbName = "db.name";
    public const string TagDbStatement = "db.statement";
    public const string TagDbOperation = "db.operation";
    public const string TagDbRowsAffected = "db.rows_affected";
    public const string TagServerAddress = "server.address";
    public const string TagErrorType = "error.type";
    public static void RecordResilienceRetry(string? dbSystem = null, long retryCount = 1);
}

public static class DapperOpenTelemetryServiceCollectionExtensions
{
    public static IServiceCollection AddDapperOpenTelemetry(this IServiceCollection services, Action<DapperOpenTelemetryOptions>? configure = null);
}

public static class OpenTelemetryDbConnectionExtensions
{
    public static Task<int> ExecuteWithTelemetryAsync(this IDbConnection connection, string sql, object? param = null, IDbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null, CancellationToken cancellationToken = default);
    public static Task<IEnumerable<T>> QueryWithTelemetryAsync<T>(this IDbConnection connection, string sql, object? param = null, IDbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null, CancellationToken cancellationToken = default);
    public static Task<int> TraceBulkOperationAsync(this IDbConnection connection, string operationName, string targetTable, Func<CancellationToken, Task<int>> bulkAction, CancellationToken cancellationToken = default);
    public static Task<int> TraceBulkOperationAsync(this IDbConnection connection, string operationName, string targetTable, Func<CancellationToken, Task<int>> bulkAction, string? dbSystem, CancellationToken cancellationToken = default);
    public static Task<int> TracedExecuteAsync(this DbConnection connection, string sql, object? param = null, string? dbSystem = null, IDbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null, CancellationToken cancellationToken = default);
    public static Task<IEnumerable<T>> TracedQueryAsync<T>(this DbConnection connection, string sql, object? param = null, string? dbSystem = null, IDbTransaction? transaction = null, int? commandTimeout = null, CommandType? commandType = null, CancellationToken cancellationToken = default);
}
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `connection` | `IDbConnection` / `DbConnection` | Active database connection. | Non-null (`ArgumentNullException`). | Required |
| `sql` | `string` | SQL statement to execute. | Non-null, non-whitespace (`ArgumentException`). | Required |
| `dbSystem` | `string?` | Explicit OpenTelemetry `db.system` tag (e.g., `"mariadb"`). | Overrides automatic connection-type detection when specified. | `null` |
| `operationName` / `targetTable` | `string` | Bulk operation name and destination table for `TraceBulkOperationAsync`. | Non-null, non-whitespace (`ArgumentException`). | Required |
| `bulkAction` | `Func<CancellationToken, Task<int>>` | Async bulk delegate returning affected row count. | Non-null (`ArgumentNullException`). | Required |

### 3. Returns
Returns `Task<int>` or `Task<IEnumerable<T>>` after recording `Activity` spans and `Meter` instruments.

### 4. Exceptions & Failure Contracts
- `ArgumentNullException` / `ArgumentException` / `ArgumentOutOfRangeException`: Thrown on invalid inputs or negative `retryCount`.
- Underlying database exceptions are tagged on the `Activity` (`ActivityStatusCode.Error`, `error.type`, `AddException`) and rethrown.

### 5. Remarks
When `DapperDiagnostics.ActivitySource.HasListeners()` is `false`, span creation is skipped completely. `Options` uses `Volatile.Read`/`Volatile.Write` with defensive cloning.

### 6. Basic Example
```csharp
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.DapperExtensions.OpenTelemetry;

public static Task<int> ExecuteTracedAsync(IDbConnection connection, CancellationToken ct)
    => connection.ExecuteWithTelemetryAsync("UPDATE products SET is_active = 1 WHERE id = @Id;", new { Id = 1L }, cancellationToken: ct);
```

### 7. Advanced Example
```csharp
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.DapperExtensions.OpenTelemetry;

public static Task<int> ExecuteMariaDbTracedAsync(DbConnection connection, CancellationToken ct)
    => connection.TracedExecuteAsync("UPDATE orders SET status = 'Shipped' WHERE id = @Id;", new { Id = 1L }, dbSystem: "mariadb", cancellationToken: ct);
```

### 8. Best Practices
- Register `DapperDiagnostics.SourceName` in both `.AddSource(...)` and `.AddMeter(...)`.
- Truncate or disable SQL statement capture (`CaptureSqlStatements = false`) when queries carry sensitive literals.

### 9. Performance Profile
Zero `Activity` allocation when no listener is attached; metrics check `.Enabled` before recording.

### 10. Common Errors
- Using `ExecuteWithTelemetryAsync` on a `MySqlConnection` connected to MariaDB without `TracedExecuteAsync(..., dbSystem: "mariadb")` tags `db.system` as `"mysql"`.

### 11. When to Use
Use for multi-dialect distributed tracing and Prometheus/OTLP database metrics.

### 12. When NOT to Use
Do not duplicate tracing when a provider-native OpenTelemetry package (e.g., `Npgsql.OpenTelemetry`) is already emitting spans for the exact same `DbCommand`.

---

## Dialect Packages (`PostgreSql`, `SqlServer`, `MySql`, `MariaDb`, `Oracle`, `Sqlite`) & Roslyn Packages

### 1. Signature
```csharp
// PostgreSQL RLS Security Options:
namespace EricksonLopez.DapperExtensions.PostgreSql.Configuration
{
    public sealed class PostgreSqlConnectionOptions
    {
        public string ConnectionString { get; set; } = string.Empty;
        public bool RejectSuperuserUsername { get; set; } = true;
        public void ValidateOrThrow();
    }
}

// Bulk Factories & Builders (PostgreSql BulkParameters, SqlServer BulkDataTableBuilder, MySql/MariaDb/Oracle/Sqlite BulkBuilder):
// Pagination (QueryPagedAsync, QueryPagedMultipleAsync, QueryCursorPagedAsync<T>, QueryCursorPagedAsync<T, TCursor>)
// Transactions (ExecuteInTransactionAsync x 4 overloads per dialect)

// Roslyn Components (netstandard2.0):
namespace EricksonLopez.DapperExtensions.Analyzers
{
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class NoDynamicDapperAnalyzer : DiagnosticAnalyzer
    {
        public const string DiagnosticId = "EL_DAP001";
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; }
        public override void Initialize(AnalysisContext context);
    }
}

namespace EricksonLopez.DapperExtensions.SourceGenerators
{
    [Generator]
    public class SqlEntityGenerator : IIncrementalGenerator
    {
        public const string NonPartialDiagnosticId = "EL_DAP002";
        public static bool IsSyntaxTargetForGeneration(SyntaxNode node);
        public void Initialize(IncrementalGeneratorInitializationContext context);
    }
}
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `items` | `IEnumerable<T>` | Entities passed to `BulkParameters.From<T>`, `BulkDataTableBuilder.From<T>`, or `BulkBuilder.From<T>`. | Non-null (`ArgumentNullException`). | Required |
| `pagination` / `parameters` | `PaginationParameters` / `CursorPaginationParameters` | Offset or keyset cursor pagination parameters. | Non-null (`ArgumentNullException`); valid page/limit bounds. | Required |
| `cursorColumn` | `string` | Validated column identifier (`[table.]column`). | Non-whitespace valid SQL identifier (`ArgumentException`); base SQL must not have top-level `ORDER BY`. | Required |
| `operation` | `Func<DbTransaction, Task>` / `Func<DbTransaction, CancellationToken, Task>` | Transactional delegate for `ExecuteInTransactionAsync`. | Non-null (`ArgumentNullException`). | Required |

### 3. Returns
Dialect bulk methods return `Task<int>`. Pagination methods return `Task<ICountedPagedList<T>>` or `Task<ICursorPagedList<T>>`. `ValidateOrThrow()` returns `void`.

### 4. Exceptions & Failure Contracts
- `InvalidOperationException`: Thrown by `PostgreSqlConnectionOptions.ValidateOrThrow()` when `ConnectionString` is malformed, missing Host/Database, or authenticates as a superuser (`postgres`, `root`, `rdsadmin`, `rds_superuser`, `cloudsqlsuperuser`, `azure_pg_admin`).
- `ArgumentException`: Thrown on invalid identifiers, nested `UNNEST` arrays, mismatched `UNNEST` array lengths, or base SQL containing top-level `ORDER BY` in `QueryCursorPagedAsync`.
- `EL_DAP001` (`Error`): Emitted at compile time for `dynamic` Dapper queries.
- `EL_DAP002` (`Error`): Emitted at compile time for non-partial or abstract `[SqlEntity]` types.

### 5. Remarks
All 6 dialect packages isolate engine-specific dependencies (`Npgsql`, `Microsoft.Data.SqlClient`, `MySqlConnector`, `Oracle.ManagedDataAccess.Core`, `Microsoft.Data.Sqlite`) so consumers only install the driver they run in production (ADR-001).

### 6. Basic Example
```csharp
using EricksonLopez.DapperExtensions.PostgreSql.Configuration;

var pgOptions = new PostgreSqlConnectionOptions
{
    ConnectionString = "Host=localhost;Database=app_db;Username=app_user",
    RejectSuperuserUsername = true
};
pgOptions.ValidateOrThrow();
```

### 7. Advanced Example
```csharp
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.DapperExtensions.Sqlite.Transactions;

public static Task<int> RunAtomicSqliteCountAsync(System.Data.Common.DbConnection conn, CancellationToken ct)
{
    return conn.ExecuteInTransactionAsync(
        async (tx, token) => await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM products;", transaction: tx, cancellationToken: token)),
        IsolationLevel.Serializable,
        ct);
}
```

### 8. Best Practices
- Call `PostgreSqlConnectionOptions.ValidateOrThrow()` at application startup before building data sources when enforcing PostgreSQL Row-Level Security (`FORCE ROW LEVEL SECURITY`).
- Reference `EricksonLopez.DapperExtensions.Analyzers` and `EricksonLopez.DapperExtensions.SourceGenerators` in every consuming assembly.

### 9. Performance Profile
`UNNEST` achieves 10x-33x speedup over row-by-row inserts; `SqlBulkCopy` streams binary TDS; `BulkBuilder<T>` caps batch sizes cleanly to respect driver parameter limits.

### 10. Common Errors
- Connecting to PostgreSQL as `postgres` silently bypasses RLS policies unless `PostgreSqlConnectionOptions.ValidateOrThrow()` guards startup.
- Passing `dynamic` to `connection.QueryAsync(...)` fails compilation with `EL_DAP001`.

### 11. When to Use
Use the dialect package matching your database engine alongside `EricksonLopez.DapperExtensions`, `Analyzers`, and `SourceGenerators`.

### 12. When NOT to Use
Do not install all 6 dialect packages in a single-database microservice; install only your target engine package per ADR-001.
