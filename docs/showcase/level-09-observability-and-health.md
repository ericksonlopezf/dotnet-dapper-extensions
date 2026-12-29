# Level 09: Observability & Health Checks

## 1. Goal
Configure OpenTelemetry distributed tracing and metrics and configure database readiness/liveness health checks with latency thresholds.

---

## 2. OpenTelemetry Tracing & Metrics Architecture

```mermaid
graph LR
    Command["Database Command Execution"] --> Trace["ActivitySource: 'EricksonLopez.DapperExtensions'"]
    Command --> Metrics["Meter: 'EricksonLopez.DapperExtensions'"]
    Trace --> Tags["Semantic Tags (db.system, db.name, db.statement, db.operation)"]
    Metrics --> Hist["db.client.commands.duration (ms)"]
    Metrics --> Cnt1["db.client.commands.count"]
    Metrics --> Cnt2["db.client.bulk.rows"]
    Metrics --> Cnt3["db.client.resilience.retries"]
    Tags --> Collector["OpenTelemetry Collector"]
    Hist --> Collector
```

---

## 3. Dependency Injection Configuration
```csharp
using EricksonLopez.DapperExtensions.OpenTelemetry;
using Microsoft.Extensions.DependencyInjection;

var services = new ServiceCollection();

services.AddDapperOpenTelemetry(options =>
{
    options.CaptureSqlStatements = true; // Include raw SQL in Activity tags
    options.EnableMetrics = true;        // Record duration histograms and counters
    options.MaxStatementLength = 2048;   // Truncate large statements to 2048 chars
});
```

---

## 4. Instrumented Execution Extensions

### Traced Query & Command (`WithTelemetry` & `Traced*` Overloads)
```csharp
using EricksonLopez.DapperExtensions.OpenTelemetry;

// Executes query inside an OpenTelemetry Activity with duration histogram recording
var products = await connection.QueryWithTelemetryAsync<Product>(
    sql: "SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products WHERE is_active = 1;");

// Executes command with affected rows tag and execution counter increment
var rowsAffected = await connection.ExecuteWithTelemetryAsync(
    sql: "UPDATE products SET price = price WHERE id = 1;");

// Explicit dbSystem traced wrappers & resilience retry counter
var tracedProducts = await connection.TracedQueryAsync<Product>(
    sql: "SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products WHERE is_active = 1;",
    dbSystem: "sqlite");
var tracedRows = await connection.TracedExecuteAsync(
    sql: "UPDATE products SET price = price WHERE id = 1;",
    dbSystem: "sqlite");
DapperDiagnostics.RecordResilienceRetry(dbSystem: "sqlite", retryCount: 1);
```

### Traced Bulk Operation (Default & Explicit `dbSystem`)
```csharp
var rows = await connection.TraceBulkOperationAsync(
    operationName: "INSERT",
    targetTable: "products",
    bulkAction: async ct =>
    {
        return await connection.ExecuteAsync(new CommandDefinition("INSERT INTO products ...", cancellationToken: ct));
    },
    dbSystem: "sqlite");
```

---

## 5. Database Health Checks

### Direct Health Probe Execution
```csharp
using EricksonLopez.DapperExtensions.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

var probe = new DapperHealthCheck(
    connectionFactory: async ct => await OpenDatabaseConnectionAsync(),
    options: new DapperHealthCheckOptions
    {
        CommandText = "SELECT 1;",
        DegradedThreshold = TimeSpan.FromMilliseconds(200),
        Timeout = TimeSpan.FromSeconds(2),
        IncludeExceptionDetails = false,
        DisposeConnection = true
    });

var result = await probe.CheckHealthAsync(new HealthCheckContext());
Console.WriteLine($"Status: {result.Status} ({result.Description})");
```

### Registration on `IHealthChecksBuilder` (Factory & Scoped DI Overloads)
```csharp
var services = new ServiceCollection();
services.AddScoped<IDbConnection>(_ => OpenDatabaseConnection());

services.AddHealthChecks()
    .AddDapperHealthCheck(name: "generic-di-probe")
    .AddPostgreSqlDapperHealthCheck(
        name: "postgres-main",
        connectionFactory: async (sp, ct) => await ResolvePgConnectionAsync(sp, ct))
    .AddPostgreSqlDapperHealthCheck(name: "postgres-di-probe")
    .AddSqlServerDapperHealthCheck(
        name: "sqlserver-replica",
        connectionFactory: async (sp, ct) => await ResolveSqlServerConnectionAsync(sp, ct))
    .AddSqlServerDapperHealthCheck(name: "sqlserver-di-probe")
    .AddOracleDapperHealthCheck(
        name: "oracle-erp", // Auto-configures 'SELECT 1 FROM DUAL'
        connectionFactory: async (sp, ct) => await ResolveOracleConnectionAsync(sp, ct))
    .AddOracleDapperHealthCheck(name: "oracle-di-probe")
    .AddMySqlDapperHealthCheck(
        name: "mysql-db",
        connectionFactory: async (sp, ct) => await ResolveMySqlConnectionAsync(sp, ct))
    .AddMySqlDapperHealthCheck(name: "mysql-di-probe")
    .AddMariaDbDapperHealthCheck(
        name: "mariadb-db",
        connectionFactory: async (sp, ct) => await ResolveMariaDbConnectionAsync(sp, ct))
    .AddMariaDbDapperHealthCheck(name: "mariadb-di-probe")
    .AddSqliteDapperHealthCheck(
        name: "sqlite-local",
        connectionFactory: async (sp, ct) => await ResolveSqliteConnectionAsync(sp, ct))
    .AddSqliteDapperHealthCheck(name: "sqlite-di-probe");
```

---

## 6. Source Code Reference
- Executable Showcase: [`samples/EricksonLopez.DapperExtensions.Showcase/Levels/Level09_ObservabilityAndHealth/OpenTelemetryAndHealthChecksDemo.cs`](../../samples/EricksonLopez.DapperExtensions.Showcase/Levels/Level09_ObservabilityAndHealth/OpenTelemetryAndHealthChecksDemo.cs)
