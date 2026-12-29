# Functional Map — EricksonLopez.DapperExtensions (Archetype II)

This document defines the end-to-end invariant-driven execution model of **EricksonLopez.DapperExtensions** (Tier L3, Category A, **Archetype II: Cross-Cutting Data Access, Resilience, Transactional Integrity & Dialect Infrastructure**).

Every transition and component named here maps directly to the verified public AST in [`docs/showcase/api-inventory.md`](api-inventory.md).

---

## 1. End-to-End Archetype II Flow

```mermaid
flowchart LR
    S1["1. Application Entry & Context/Dialect Resolution"] --> S2["2. Pipeline Interception & Security/Options Guard"]
    S2 --> S3["3. Resource Acquisition (IUnitOfWork / ISavepoint / Parameterized SQL)"]
    S3 --> S4["4. Core Execution & High-Throughput Storage (UNNEST / SqlBulkCopy / MultiMap / StreamAsync)"]
    S4 --> S5["5. Structured Telemetry & Health Probes (DapperDiagnostics / DapperHealthCheck)"]
    S5 --> S6["6. Deterministic Release, Rollback & Disposal (IAsyncDisposable)"]
```

---

## 2. Five Formal Invariant Axes

### (a) Caller Preconditions
1. **Non-null, non-empty SQL & valid identifiers**: Every query/command method enforces `ArgumentNullException.ThrowIfNull` on connections, pipelines, delegates, and builders, and `ArgumentException.ThrowIfNullOrWhiteSpace` on SQL text.
2. **SQL injection structural guards**:
   - `UnitOfWork.CreateSavepointAsync` and `SavepointResilienceExtensions` enforce `\A[a-zA-Z_][a-zA-Z0-9_]*\z` on savepoint names (`ArgumentException`).
   - `PagedQueryExtensions.QueryCursorPagedAsync` validates `cursorColumn` against dialect identifier regexes (`\A...\z`, max 2 dot-separated segments) and forbids top-level `ORDER BY` in base SQL.
   - `BulkBuilder<T>` (MySQL, MariaDB, Oracle, SQLite) and `SqlServer.Bulk.BulkExtensions` validate `[schema.]table` / column identifiers, rejecting `\0`, comments (`--`, `/*`), and `;`.
3. **Least-privilege PostgreSQL connection guard**: `PostgreSqlConnectionOptions.ValidateOrThrow()` rejects empty hosts/databases and superuser roles (`postgres`, `root`, `rdsadmin`, `rds_superuser`, `cloudsqlsuperuser`, `azure_pg_admin`, including cloud pooler variants `postgres.<project>` and `postgres@<server>`) when `RejectSuperuserUsername = true` (default) so Row-Level Security (`FORCE ROW LEVEL SECURITY`) is never bypassed.
4. **Compile-time type safety (`EL_DAP001` / `EL_DAP002`)**: `NoDynamicDapperAnalyzer` rejects `dynamic` Dapper queries at compile time (`EL_DAP001`), and `SqlEntityGenerator` rejects non-partial/abstract `[SqlEntity]` types (`EL_DAP002`).

### (b) Atomicity & Consistency Boundary
1. **Outer-Unit-of-Work Resilience (ADR-016)**: `SqlResilienceDefaults` pipelines (`IResiliencePipeline` or Polly `ResiliencePipeline`) MUST wrap connection acquisition + `BeginUnitOfWorkAsync` + commands + `CommitAsync` as one atomic unit. Retrying individual statements inside an open transaction without savepoints causes `SQLSTATE 25P02` poisoning.
2. **Savepoint-Isolated Sub-Retries (ADR-014)**: When retrying a partial step inside an open transaction, `SavepointResilienceExtensions.ExecuteInSavepointWithRetryAsync` creates a named `ISavepoint` before each attempt, rolls back to the savepoint on failure (`SafeRollbackSavepointAsync`), and releases the savepoint on success before returning to the outer `IUnitOfWork`.
3. **Atomic Multi-Batch Bulk Writes**: When `BulkBuilder<T>` (`Sqlite`, `MySql`, `MariaDb`, `Oracle`) spans multiple parameter-bounded batches (`BatchedParametersRegistry`), `BulkExtensions.BulkInsertAsync` opens a local `DbTransaction` automatically (if none is supplied by the caller) so either all batches commit or all batches roll back.
4. **Uniform-Length `UNNEST` Arrays**: `PostgreSql.Bulk.BulkExtensions` validates that every `NpgsqlParameter` array has identical length before execution, preventing silent `NULL` padding in PostgreSQL `UNNEST`.

### (c) Failure Model
1. **Guard Exceptions vs. Transient Fault Classification**:
   - Contract/input violations (`ArgumentNullException`, `ArgumentException`, `ArgumentOutOfRangeException`, `InvalidOperationException`, `NotSupportedException`, `ObjectDisposedException`) fail immediately and are **never** classified as transient.
   - Database exceptions (`DbException`, `TimeoutException`, `TimeoutRejectedException`) are evaluated by `ISqlTransientErrorDetector.IsTransient(Exception)` (`PostgreSqlTransientErrorDetector`, `SqlServerTransientErrorDetector`, `MySqlTransientErrorDetector`, `OracleTransientErrorDetector`, `SqliteTransientErrorDetector`).
   - `OperationCanceledException` is **never** transient (`IsTransient` returns `false`), guaranteeing immediate cooperative abort.
2. **Primary Exception Preservation**: During rollback cleanup in `UnitOfWork.DisposeAsync`, `SavepointResilienceExtensions`, and dialect `TransactionExtensions`, rollback failures never silently mask the primary business/transient exception (`Combined` exception retains primary `InnerException` or cleanup swallows secondary disconnect errors).
3. **Observability & Health Probe Isolation**: `OpenTelemetryDbConnectionExtensions` sets `ActivityStatusCode.Error`, attaches `error.type`, and records exception events before rethrowing. `DapperHealthCheck` converts timeouts and probe failures into `HealthCheckResult` (`Unhealthy` / `failureStatus`) with `IncludeExceptionDetails` redaction control.

### (d) Temporal Semantics
1. **Timeout Propagation**: `SqlResilienceDefaults` enforces total operation timeouts (`30s` Standard, `60s` Aggressive, `120s` Conservative) with injectable `TimeProvider` for deterministic time virtualization.
2. **Exponential Backoff with Jitter & Circuit Breaker Windows**: `Standard` (3 attempts, 1s base exponential + jitter) and `Aggressive` (5 attempts, 500ms base exponential + jitter) prevent thundering-herd retry storms; `StandardWithCircuitBreaker` tracks sliding-window failure ratios (`samplingDuration = 10s`, `minimumThroughput = 10`, `breakDuration = 30s`) across shared singleton pipelines (`AddDapperResiliencePipelines`).
3. **Health Check Latency & Cleanup Deadlines**: `DapperHealthCheck` enforces `_options.Timeout` (default `5s`) via `TimeProvider.CreateTimer` and compares elapsed time against `_options.DegradedThreshold` (default `500ms`). Internal disposal/savepoint rollback cleanup uses a bounded `5s` `CancellationTokenSource` so disposed scopes cannot hang indefinitely.
4. **End-to-End Cancellation**: `CancellationToken` flows into `BeginTransactionAsync`, `CommandDefinition`, `StreamAsync` (linked with `CommandDefinition.CancellationToken`), `ExecuteWithResilienceAsync`, and `QueryPagedAsync`.

### (e) Safety & Liveness Guarantees Under Concurrency
1. **Singleton Circuit Breaker State Safety**: `AddDapperResiliencePipelines` registers keyed `IResiliencePipeline` instances as singletons so circuit-breaker state is shared safely across concurrent requests, while `ISqlTransientErrorDetector.Default` instances are stateless/thread-safe singletons using `ConcurrentDictionary` reflection caches.
2. **Connection Ownership Symmetry**: `UnitOfWorkExtensions.BeginUnitOfWorkAsync`, `DapperStreamingExtensions.StreamAsync<T>`, `DapperHealthCheck`, and dialect `BulkExtensions` / `TransactionExtensions` track `openedByUs`: if the caller supplied a closed/broken connection, the extension opens and deterministically closes it in `finally`/`DisposeAsync`; if the caller supplied an already-open connection, it stays open for the caller.
3. **O(1) Streaming Liveness & Zero-Reflection AOT Safety**: `DapperStreamingExtensions.StreamAsync<T>` yields rows asynchronously with `CommandFlags.None` (unbuffered) using compile-time `IDataReaderMapper<T>` / `ReadFromDataReader` (`[SqlEntity]`) or explicit `Func<IDataReader, T>`, avoiding LOH buffering and runtime IL emit.
4. **Bounded Multi-Batch Memory**: `BulkBuilder<T>` caps parameters per statement (`32,000` SQLite, `60,000` MySQL/MariaDB/Oracle, `DefaultMaxRowsPerBatch = 500` Oracle) so concurrent batch jobs do not exhaust DB parser pools or parameter limits.

---

## 3. Per-Transition Contracts

| Stage | Input Type | Responsible Component | Observable Mutation / Effect | Output Type |
|---|---|---|---|---|
| **1. Entry & Context Resolution** | `IServiceCollection`, `DapperExtensionsOptions` | `DapperExtensionsServiceCollectionExtensions`, `DapperServiceKeys`, `DapperTypeHandlerRegistrar` | Registers `DateOnly`/`TimeOnly`/`StringEnum`/JSON handlers in `SqlMapper`, 5 detectors, and 6 keyed `IResiliencePipeline` singletons | `IServiceProvider`, `IDbConnection` |
| **2. Pipeline & Guard Validation** | `PostgreSqlConnectionOptions`, `DapperHealthCheckOptions`, `DapperOpenTelemetryOptions`, SQL AST | `PostgreSqlConnectionOptions.ValidateOrThrow`, `SqlResilienceDefaults`, `NoDynamicDapperAnalyzer` (`EL_DAP001`) | Rejects superuser roles, invalid timeouts, malformed identifiers, and `dynamic` Dapper calls | Validated `IResiliencePipeline` / `ResiliencePipeline` & options |
| **3. Resource & Scope Acquisition** | `IDbConnection` / `DbConnection`, `IsolationLevel`, `ISqlQuery` / `SqlResult` | `UnitOfWorkExtensions`, `TransactionExtensions`, `MultiMapBuilder<TReturn>`, `BulkParameters` / `BulkBuilder` / `BulkDataTableBuilder` | Opens connection if closed, begins `DbTransaction`, creates `ISavepoint` (regex-guarded), constructs parameterized SQL batches | `IUnitOfWork`, `ISavepoint`, `NpgsqlParameter[]` / `DataTable` / `(Sql, DynamicParameters)` |
| **4. Core Execution & Hydration** | Parameterized `SqlResult` / SQL + `IDataReader` | `SqlResilienceExtensions`, `SavepointResilienceExtensions`, `BulkExtensions`, `PagedQueryExtensions`, `DapperStreamingExtensions`, `SqlEntityGenerator` (`[SqlEntity]`) | Executes `UNNEST` / `SqlBulkCopy` / multi-row batches, keyset/counted queries, O(1) `IAsyncEnumerable<T>`, or zero-reflection `SlicedDataReader` 1:N grouping | `int`, `T`, `ICountedPagedList<T>`, `ICursorPagedList<T>`, `IAsyncEnumerable<T>`, `IEnumerable<TReturn>` |
| **5. Telemetry & Health Probes** | `DbConnection` / `IDbConnection`, `DapperDiagnostics.Options` | `OpenTelemetryDbConnectionExtensions`, `DapperDiagnostics`, `DapperHealthCheck` | Emits `Activity` client spans (`db.system`, `db.statement`), records `Meter` histograms/counters, reports `HealthCheckResult` | `Activity`, `Meter` measurements, `HealthCheckResult` |
| **6. Release, Rollback & Disposal** | Active `IUnitOfWork` / `ISavepoint` / `DbDataReader` | `UnitOfWork.CommitAsync` / `RollbackAsync` / `DisposeAsync`, `ISavepoint.ReleaseAsync` / `RollbackAsync` | Commits or auto-rolls back uncommitted transactions, disposes transactions/readers, closes owned connections | Completed `Task` / `ValueTask` |

---

## 4. Runtime Sequence & State Lifecycle

```mermaid
sequenceDiagram
    autonumber
    actor Caller as Application Service
    participant DI as DapperExtensions DI
    participant Pipe as "IResiliencePipeline (SqlResilienceDefaults)"
    participant UoW as "IUnitOfWork (UnitOfWorkExtensions)"
    participant OTel as OpenTelemetryDbConnectionExtensions
    participant DB as Relational Database

    Caller->>DI: "Resolve keyed IResiliencePipeline & Options"
    Caller->>Pipe: "ExecuteAsync(action, ct)"
    Pipe->>UoW: "BeginUnitOfWorkAsync(IsolationLevel, ct)"
    UoW->>DB: "OpenAsync (if closed) & BeginTransactionAsync"
    Caller->>OTel: "ExecuteWithTelemetryAsync / QueryWithTelemetryAsync"
    OTel->>DB: "Execute parameterized CommandDefinition"
    DB-->>OTel: "IDataReader / Rows Affected"
    OTel-->>Caller: "Hydrated [SqlEntity] / Result"
    Caller->>UoW: "CommitAsync(ct)"
    UoW->>DB: "CommitAsync"
    UoW->>DB: "DisposeAsync (close connection if owned)"
```

```mermaid
stateDiagram-v2
    [*] --> Created: "BeginUnitOfWorkAsync()"
    Created --> Active: "DbTransaction opened"
    Active --> SavepointOpen: "CreateSavepointAsync(name)"
    SavepointOpen --> Active: "savepoint.ReleaseAsync() or RollbackAsync()"
    Active --> Committed: "CommitAsync()"
    Active --> RolledBack: "RollbackAsync() or DisposeAsync() without commit"
    Committed --> Disposed: "DisposeAsync()"
    RolledBack --> Disposed: "DisposeAsync()"
    Disposed --> [*]
```
