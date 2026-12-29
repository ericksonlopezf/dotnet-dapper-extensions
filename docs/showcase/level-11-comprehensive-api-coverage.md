# Level 11: Comprehensive Public API Coverage Verification

## 1. Goal

Provide a living, executable verification harness that exercises **every public surface area** of all packages in the EricksonLopez.DapperExtensions ecosystem. This level serves as the canonical API coverage matrix — if an API is listed in the public inventory but does not appear here, it is a gap to be fixed.

**Coverage target (12 packages):**
- All **34 `SqlResilienceDefaults` factory methods** across two distinct pipeline families (18 Polly + 16 canonical `IResiliencePipeline`, including `ForMariaDb*`)
- All **6 dialect JSON/JSONB TypeHandler registrars** using Native AOT `JsonTypeInfo<T>` (`ShowcaseJsonContext`)
- All **3 standard TypeHandlers** (`DateOnly`, `TimeOnly`, `StringEnum`)
- All **4 `DapperStreamingExtensions.StreamAsync<T>` overloads**
- All **14 `SqlResilienceExtensions` overloads** (both Polly and EL canonical `IResiliencePipeline` families)
- All **8 `MultiMapBuilder<TReturn>` query methods** (AST `Query` + `FromCompiled` flat/first/grouped)
- Dialect `TransactionExtensions`, `PagedQueryExtensions`, and `PostgreSqlConnectionOptions.ValidateOrThrow()`
- `DapperDiagnostics` — all Meter instruments and semantic tag constants
- `DapperOpenTelemetryOptions` — all configuration properties
- `AddDapperOpenTelemetry` DI extension

---

## 2. Critical Design Distinction: Two Pipeline Families in `SqlResilienceDefaults`

> [!IMPORTANT]
> `SqlResilienceDefaults` exposes **two distinct families** of factory methods. Mixing them incorrectly causes type errors.

| Family | Suffix Pattern | Return Type | Use With |
|--------|---------------|-------------|----------|
| **Polly family** | No suffix (`ForSqlServer()`, `Standard()`, etc.) | `Polly.ResiliencePipeline` | `pipeline.ExecuteAsync()` or the Polly-overload of `SqlResilienceExtensions` |
| **EL canonical family** | `Pipeline` suffix (`ForSqlServerPipeline()`, `StandardPipeline()`, etc.) | `EricksonLopez.Resilience.IResiliencePipeline` | EL-canonical overloads of `SqlResilienceExtensions` (ADR-017) |

---

## 3. Verification Architecture

```mermaid
sequenceDiagram
    autonumber
    actor Runner as "Level 11 Runner"
    participant Defaults as "SqlResilienceDefaults"
    participant Handlers as "TypeHandler Registrars"
    participant Conn as "IDbConnection (SQLite)"
    participant OTel as "DapperDiagnostics / AddDapperOpenTelemetry"
    participant MM as "MultiMapBuilder"

    Runner->>Defaults: "Section A — ForXxx() x12 -> Polly ResiliencePipeline"
    Defaults-->>Runner: "ResiliencePipeline instances"

    Runner->>Defaults: "Section B — Standard/Aggressive/Conservative() x6 -> Polly ResiliencePipeline"
    Defaults-->>Runner: "ResiliencePipeline instances"

    Runner->>Defaults: "Section C — XxxPipeline() x16 -> IResiliencePipeline (EL canonical)"
    Defaults-->>Runner: "IResiliencePipeline (PollyResiliencePipeline impl)"

    Runner->>Handlers: "Section D — DateOnly, TimeOnly, StringEnum, DapperTypeHandlerRegistrar"
    Runner->>Handlers: "Section E — 6 dialect AOT JSON/JSONB registrars"
    Handlers-->>Runner: "Handlers registered with Dapper SqlMapper"

    Runner->>Conn: "Section F — StreamAsync<Product> (4 overloads)"
    Conn-->>Runner: "IAsyncEnumerable<Product> rows"

    Runner->>Conn: "ExecuteWithResilienceAsync (IResiliencePipeline & Polly overloads)"
    Runner->>Conn: "Query*, QueryFirst*, QuerySingle*, ExecuteScalar* (14 overloads)"
    Runner->>MM: "AST Query* + FromCompiled QueryCompiled* (8 methods on Order)"
    MM-->>Runner: "Hydrated & grouped Order graphs"

    Runner->>OTel: "Section G — DapperDiagnostics constants, Options, AddDapperOpenTelemetry"
    OTel-->>Runner: "All metadata verified"
```

---

## 4. Section A & B: Polly `ResiliencePipeline` Family (18 methods)

```csharp
using EricksonLopez.DapperExtensions.Resilience;
using EricksonLopez.DapperExtensions.Sqlite.TypeHandlers;
using Polly;

// Section A: Provider shortcuts (12 methods)
ResiliencePipeline pollyForSqlServer    = SqlResilienceDefaults.ForSqlServer();
ResiliencePipeline pollyForSqlServerCb  = SqlResilienceDefaults.ForSqlServerWithCircuitBreaker();
ResiliencePipeline pollyForPostgreSql   = SqlResilienceDefaults.ForPostgreSql();
ResiliencePipeline pollyForPostgreSqlCb = SqlResilienceDefaults.ForPostgreSqlWithCircuitBreaker();
ResiliencePipeline pollyForMySql        = SqlResilienceDefaults.ForMySql();
ResiliencePipeline pollyForMySqlCb      = SqlResilienceDefaults.ForMySqlWithCircuitBreaker();
ResiliencePipeline pollyForMariaDb      = SqlResilienceDefaults.ForMariaDb();
ResiliencePipeline pollyForMariaDbCb    = SqlResilienceDefaults.ForMariaDbWithCircuitBreaker();
ResiliencePipeline pollyForSqlite       = SqlResilienceDefaults.ForSqlite();
ResiliencePipeline pollyForSqliteCb     = SqlResilienceDefaults.ForSqliteWithCircuitBreaker();
ResiliencePipeline pollyForOracle       = SqlResilienceDefaults.ForOracle();
ResiliencePipeline pollyForOracleCb     = SqlResilienceDefaults.ForOracleWithCircuitBreaker();

// Section B: Generic factories (6 methods, including generic Standard<T> / StandardWithCircuitBreaker<T>)
var detector                              = SqliteTransientErrorDetector.Default;
ResiliencePipeline pollyStandard          = SqlResilienceDefaults.Standard(detector);
ResiliencePipeline<int> pollyStdTyped     = SqlResilienceDefaults.Standard<int>(detector);
ResiliencePipeline pollyStdCb             = SqlResilienceDefaults.StandardWithCircuitBreaker(detector);
ResiliencePipeline<int> pollyStdCbTyped   = SqlResilienceDefaults.StandardWithCircuitBreaker<int>(detector);
ResiliencePipeline pollyAggressive        = SqlResilienceDefaults.Aggressive(detector);
ResiliencePipeline pollyConserv           = SqlResilienceDefaults.Conservative(detector);
```

---

## 5. Section C: EL Canonical `IResiliencePipeline` Family (16 methods)

These return `EricksonLopez.Resilience.IResiliencePipeline` (ADR-017), which wraps the underlying Polly pipeline.

```csharp
using EricksonLopez.Resilience;

// Generic (4 methods)
IResiliencePipeline elStd   = SqlResilienceDefaults.StandardPipeline(detector);
IResiliencePipeline elStdCb = SqlResilienceDefaults.StandardWithCircuitBreakerPipeline(detector);
IResiliencePipeline elAgg   = SqlResilienceDefaults.AggressivePipeline(detector);
IResiliencePipeline elCons  = SqlResilienceDefaults.ConservativePipeline(detector);

// Provider shortcuts (12 methods)
IResiliencePipeline elSqlServer    = SqlResilienceDefaults.ForSqlServerPipeline();
IResiliencePipeline elSqlServerCb  = SqlResilienceDefaults.ForSqlServerWithCircuitBreakerPipeline();
IResiliencePipeline elPostgreSql   = SqlResilienceDefaults.ForPostgreSqlPipeline();
IResiliencePipeline elPostgreSqlCb = SqlResilienceDefaults.ForPostgreSqlWithCircuitBreakerPipeline();
IResiliencePipeline elMySql        = SqlResilienceDefaults.ForMySqlPipeline();
IResiliencePipeline elMySqlCb      = SqlResilienceDefaults.ForMySqlWithCircuitBreakerPipeline();
IResiliencePipeline elMariaDb      = SqlResilienceDefaults.ForMariaDbPipeline();
IResiliencePipeline elMariaDbCb    = SqlResilienceDefaults.ForMariaDbWithCircuitBreakerPipeline();
IResiliencePipeline elSqlite       = SqlResilienceDefaults.ForSqlitePipeline();
IResiliencePipeline elSqliteCb     = SqlResilienceDefaults.ForSqliteWithCircuitBreakerPipeline();
IResiliencePipeline elOracle       = SqlResilienceDefaults.ForOraclePipeline();
IResiliencePipeline elOracleCb     = SqlResilienceDefaults.ForOracleWithCircuitBreakerPipeline();
```

---

## 6. Section D: TypeHandlers

```csharp
using EricksonLopez.DapperExtensions.TypeHandlers;

// DateOnlyTypeHandler — SetValue and Parse
var param = new SqliteParameter();
DateOnlyTypeHandler.Default.SetValue(param, new DateOnly(2026, 9, 15));
DateOnly parsed = DateOnlyTypeHandler.Default.Parse(new DateTime(2026, 9, 15));

// TimeOnlyTypeHandler — SetValue and Parse
TimeOnlyTypeHandler.Default.SetValue(param, new TimeOnly(8, 30, 0));
TimeOnly parsedTime = TimeOnlyTypeHandler.Default.Parse(new DateTime(2026, 9, 15, 8, 30, 0));

// StringEnumTypeHandler
StringEnumTypeHandler<OrderStatus>.Default.SetValue(param, OrderStatus.Processing);
OrderStatus e = StringEnumTypeHandler<OrderStatus>.Default.Parse("Delivered");

// DapperTypeHandlerRegistrar
DapperTypeHandlerRegistrar.RegisterStandardHandlers();          // DateOnly + TimeOnly
DapperTypeHandlerRegistrar.RegisterStringEnumHandler<OrderStatus>();
DapperTypeHandlerRegistrar.RegisterStringEnumHandler<PaymentMethod>();
```

---

## 7. Section E: Dialect Native AOT JSON/JSONB Registrars

```csharp
var jsonTypeInfo = ShowcaseJsonContext.Default.ShowcaseJsonData;
NpgsqlTypeHandlerRegistrar.RegisterJsonbHandler(jsonTypeInfo);     // PostgreSQL
SqlServerTypeHandlerRegistrar.RegisterJsonHandler(jsonTypeInfo);   // SQL Server
MySqlTypeHandlerRegistrar.RegisterJsonHandler(jsonTypeInfo);       // MySQL
MariaDbTypeHandlerRegistrar.RegisterJsonHandler(jsonTypeInfo);     // MariaDB
OracleTypeHandlerRegistrar.RegisterJsonHandler(jsonTypeInfo);      // Oracle
SqliteTypeHandlerRegistrar.RegisterJsonHandler(jsonTypeInfo);      // SQLite
```

---

## 8. Section F: Streaming, Resilience, MultiMap (`AST` + `FromCompiled`) & Dialects

```csharp
// StreamAsync<T> — all 4 unbuffered IAsyncEnumerable<T> overloads
await foreach (var item in connection.StreamAsync<Product>("SELECT id, sku, name, price FROM products")) { }
await foreach (var item in connection.StreamAsync<Product>(new SqlResult("SELECT id, sku, name, price FROM products", new()))) { }
await foreach (var cust in connection.StreamAsync("SELECT id, email, full_name FROM customers", Customer.ReadFromDataReader)) { }
await foreach (var item in connection.StreamAsync<Product>(new CommandDefinition("SELECT id, sku, name, price FROM products"))) { }

// ExecuteWithResilienceAsync — EL canonical & Polly overloads
var executeResult = new SqlResult("UPDATE products SET is_active = 1", new Dictionary<string, object?>());
int rowsEl = await connection.ExecuteWithResilienceAsync(executeResult, elSqlitePipeline);
int rowsPolly = await connection.ExecuteWithResilienceAsync(executeResult, pollyForSqlite);

// MultiMapBuilder<Order> — AST Query + FromCompiled (all 8 query methods)
var compiler = new ShowcaseSqlCompiler();
var astBuilder = MultiMapBuilder<Order>.Query(new RawSqlQuery(multiMapSql, new()))
    .Map<OrderItem>("ItemSplit", setter: (order, item) => order.Items.Add(item));
IEnumerable<Order> grouped = await astBuilder.QueryGroupedAsync(connection, compiler, o => o.Id);

var compiledBuilder = MultiMapBuilder<Order>.FromCompiled(new SqlResult(multiMapSql, new()))
    .Map<OrderItem>("ItemSplit", (order, item) => { order.Items.Add(item); return order; });
IEnumerable<Order> compiledRows = await compiledBuilder.QueryCompiledAsync(connection);
Order? compiledFirst = await compiledBuilder.QueryCompiledFirstOrDefaultAsync(connection);
IEnumerable<Order> compiledGrouped = await compiledBuilder.QueryCompiledGroupedAsync(connection, o => o.Id);
Order? compiledFirstGrouped = await compiledBuilder.QueryCompiledGroupedFirstOrDefaultAsync(connection, o => o.Id);

// PostgreSqlConnectionOptions.ValidateOrThrow()
var pgConnOpts = new PostgreSqlConnectionOptions
{
    ConnectionString = "Host=db.internal;Database=catalog;Username=app_user",
    RejectSuperuserUsername = true
};
pgConnOpts.ValidateOrThrow();
```

> [!NOTE]
> **Native AOT Reader Support**: `SqlEntityGenerator` natively converts `DateOnly`, `TimeOnly`, `DateTimeOffset`, `Guid`, `decimal` (`CultureInfo.InvariantCulture`), and string/numeric `Enum` columns with `snake_case` ordinal fallback — zero runtime reflection required.

---

## 9. Section G: OpenTelemetry API Surface

```csharp
using EricksonLopez.DapperExtensions.OpenTelemetry;

// DapperDiagnostics — constants and instruments
string source  = DapperDiagnostics.SourceName;    // "EricksonLopez.DapperExtensions"
string version = DapperDiagnostics.Version;        // "3.0.0"
ActivitySource actSource = DapperDiagnostics.ActivitySource;

// Meter instruments
string histName  = DapperDiagnostics.CommandDurationHistogram.Name;    // "db.client.commands.duration"
string execCount = DapperDiagnostics.CommandExecutionsCounter.Name;    // "db.client.commands.count"
string bulkRows  = DapperDiagnostics.BulkRowsCounter.Name;             // "db.client.bulk.rows"
string retries   = DapperDiagnostics.ResilienceRetriesCounter.Name;   // "db.client.resilience.retries"

// Semantic convention tag constants (OpenTelemetry Semantic Conventions)
string tagDbSystem      = DapperDiagnostics.TagDbSystem;        // "db.system"
string tagDbName        = DapperDiagnostics.TagDbName;          // "db.name"
string tagDbStatement   = DapperDiagnostics.TagDbStatement;     // "db.statement"
string tagDbOperation   = DapperDiagnostics.TagDbOperation;     // "db.operation"
string tagRowsAffected  = DapperDiagnostics.TagDbRowsAffected;  // "db.rows_affected"
string tagServerAddress = DapperDiagnostics.TagServerAddress;   // "server.address"
string tagErrorType     = DapperDiagnostics.TagErrorType;       // "error.type"

// DapperOpenTelemetryOptions — all configuration properties
var opts = new DapperOpenTelemetryOptions();
bool captureSQL    = opts.CaptureSqlStatements;  // default: true
bool enableMetrics = opts.EnableMetrics;         // default: true
int maxLen         = opts.MaxStatementLength;    // default: 4096

// AddDapperOpenTelemetry — DI registration
services.AddDapperOpenTelemetry(opt =>
{
    opt.CaptureSqlStatements = true;
    opt.EnableMetrics = true;
    opt.MaxStatementLength = 2048;
});
```

---

## 10. Living Code Reference

See full runnable implementation in [`Level11_ComprehensiveApiCoverageDemo.cs`](../../samples/EricksonLopez.DapperExtensions.Showcase/Levels/Level11_ComprehensiveApiCoverage/Level11_ComprehensiveApiCoverageDemo.cs).
