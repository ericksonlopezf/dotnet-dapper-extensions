# NuGet Packages & Ecosystem Guide — EricksonLopez.DapperExtensions

A technical reference for all 12 published packages within the **EricksonLopez.DapperExtensions** ecosystem, including Target Frameworks, Central Package Management (CPM) dependencies, compatibility matrices, benchmarks, and sample projects.

---

## 1. Package Inventory & Capabilities

| Package Name | Package ID | Target Framework | Description |
|---|---|---|---|
| **Core** | `EricksonLopez.DapperExtensions` | `net10.0` | Core abstractions, `IUnitOfWork`, Savepoints, MultiMapBuilder, Polly v8 resilience pipelines, TypeHandlers, and Keyset/Cursor models. |
| **Dependency Injection** | `EricksonLopez.DapperExtensions.DependencyInjection` | `net10.0` | `IServiceCollection` extension methods (`AddDapperExtensions`, `DapperServiceKeys`) for ASP.NET Core and .NET Generic Host. |
| **Health Checks** | `EricksonLopez.DapperExtensions.HealthChecks` | `net10.0` | Database connectivity health check probes (`DapperHealthCheck`) for all 6 relational database engines. |
| **OpenTelemetry** | `EricksonLopez.DapperExtensions.OpenTelemetry` | `net10.0` | Distributed tracing (`ActivitySource`) and execution latency metrics (`Meter`) for Dapper operations. |
| **Source Generators** | `EricksonLopez.DapperExtensions.SourceGenerators` | `netstandard2.0` | Roslyn Incremental Generator emitting compile-time `IDataReaderMapper<T>`, `ReadFromDataReader()`, and `GetMultiMapReaderFactory()` implementations on `[SqlEntity]` partial types (`EL_DAP002`). |
| **Analyzers** | `EricksonLopez.DapperExtensions.Analyzers` | `netstandard2.0` | Roslyn Diagnostic Analyzer (`NoDynamicDapperAnalyzer`, `EL_DAP001`) prohibiting `dynamic` query materialization on Dapper and DapperExtensions APIs. |
| **PostgreSQL** | `EricksonLopez.DapperExtensions.PostgreSql` | `net10.0` | High-performance PostgreSQL extensions: UNNEST bulk insert/upsert/delete/update, JSONB handler, keyset/offset pagination. |
| **SQL Server** | `EricksonLopez.DapperExtensions.SqlServer` | `net10.0` | High-performance SQL Server extensions: `SqlBulkCopy` integration, JSON type handler, `OFFSET...FETCH` & keyset pagination. |
| **MySQL** | `EricksonLopez.DapperExtensions.MySql` | `net10.0` | High-performance MySQL extensions: multi-row batch insert/upsert/delete/update, JSON handler, keyset & offset pagination. |
| **MariaDB** | `EricksonLopez.DapperExtensions.MariaDb` | `net10.0` | High-performance MariaDB extensions: multi-row batch insert/upsert/delete/update, JSON handler, keyset & offset pagination. |
| **Oracle** | `EricksonLopez.DapperExtensions.Oracle` | `net10.0` | High-performance Oracle extensions: `INSERT ALL` bulk builder, JSON handler, `OFFSET...FETCH` & keyset pagination. |
| **SQLite** | `EricksonLopez.DapperExtensions.Sqlite` | `net10.0` | High-performance SQLite extensions: parameter-bounded batch insert/update/delete, JSON handler, keyset & offset pagination. |

---

## 2. Ecosystem Dependency Graph

```mermaid
graph TD
    Core["EricksonLopez.DapperExtensions (Core Library)"]
    DI["EricksonLopez.DapperExtensions.DependencyInjection"]
    HC["EricksonLopez.DapperExtensions.HealthChecks"]
    OTel["EricksonLopez.DapperExtensions.OpenTelemetry"]
    SG["EricksonLopez.DapperExtensions.SourceGenerators"]
    ANL["EricksonLopez.DapperExtensions.Analyzers"]
    
    PG["EricksonLopez.DapperExtensions.PostgreSql"]
    MSSQL["EricksonLopez.DapperExtensions.SqlServer"]
    MySQL["EricksonLopez.DapperExtensions.MySql"]
    MariaDB["EricksonLopez.DapperExtensions.MariaDb"]
    Oracle["EricksonLopez.DapperExtensions.Oracle"]
    Sqlite["EricksonLopez.DapperExtensions.Sqlite"]

    DI --> Core
    HC --> Core
    OTel --> Core
    
    PG --> Core
    MSSQL --> Core
    MySQL --> Core
    MariaDB --> Core
    Oracle --> Core
    Sqlite --> Core
```

---

## 3. Central Package Management (CPM) Dependencies

Configured centrally in `Directory.Packages.props`:

| Dependency | Pinned Version | Consumed By |
|---|:---:|---|
| `Dapper` | `2.1.89` | Core, All Dialect Providers, Showcase |
| `Microsoft.SourceLink.GitHub` | `11.0.100` | All Projects (`Directory.Build.props`) |
| `Microsoft.Extensions.Resilience` | `10.10.0` | Core, Showcase |
| `Microsoft.Extensions.DependencyInjection.Abstractions` | `11.0.1` | DI, OpenTelemetry, HealthChecks |
| `Microsoft.Extensions.DependencyInjection` | `11.0.1` | DI/HC/OTel Tests, AotSmokeTest, Showcase |
| `Microsoft.Extensions.Diagnostics.HealthChecks.Abstractions` | `10.0.12` | HealthChecks |
| `Microsoft.Extensions.Diagnostics.HealthChecks` | `10.0.12` | HealthChecks, Showcase, AotSmokeTest |
| `OpenTelemetry.Api` | `1.22.0` | OpenTelemetry, Showcase |
| `Npgsql` | `10.0.3` | PostgreSql |
| `Microsoft.Data.SqlClient` | `7.1.0` | SqlServer |
| `System.Security.Cryptography.Pkcs` | `10.0.16` | Transitive security pin for `Microsoft.Data.SqlClient` |
| `MySqlConnector` | `2.6.2` | MySql, MariaDb |
| `Oracle.ManagedDataAccess.Core` | `23.26.401` | Oracle |
| `Microsoft.Data.Sqlite` | `10.0.15` | Sqlite, AotSmokeTest, Showcase |
| `Microsoft.CodeAnalysis.CSharp` | `5.9.0` | Analyzers, SourceGenerators, SourceGenerators.Tests |
| `Microsoft.CodeAnalysis.Analyzers` | `5.9.0` | Analyzers, SourceGenerators |
| `BenchmarkDotNet` | `0.15.8` | Benchmarks |
| `Microsoft.NET.Test.Sdk` | `18.12.0` | Test Suites |
| `xunit` / `xunit.runner.visualstudio` | `2.9.3` / `4.0.1` | Test Suites |
| `Testcontainers.*` | `4.17.0` | Integration Test Suites (`PostgreSql`, `MsSql`, `MySql`, `MariaDb`, `Oracle`) |
| `AwesomeAssertions` | `9.6.0` | Test Suites |
| `NSubstitute` | `6.2.0` | Unit Test Suites |
| `coverlet.collector` | `10.1.1` | Test Suites |

---

## 4. Cross-Repository (Sibling) Dependencies

The following packages are produced by upstream sibling repositories and consumed exclusively as **NuGet packages** (`PackageReference`) with Central Package Management:

| External Package | Source Repository | Consumers | Purpose |
|---|---|---|---|
| `EricksonLopez.Pagination.Abstractions` (`3.0.0`) | `dotnet-pagination` | Core, PostgreSql, SqlServer, MySql, MariaDb, Oracle, Sqlite | `ICountedPagedList<T>`, `ICursorPagedList<T>`, `PaginationParameters`, `CursorPaginationParameters` contracts |
| `EricksonLopez.Pagination` (`3.0.0`) | `dotnet-pagination` | PostgreSql, SqlServer, MySql, MariaDb, Oracle, Sqlite | Default `PagedList<T>` and `CursorPagedList<T>` implementations |
| `EricksonLopez.Resilience.Abstractions` (`3.0.0`) | `dotnet-resilience` | Core | `IResiliencePipeline` resilience pipeline abstractions |
| `EricksonLopez.Resilience.Polly` (`3.0.0`) | `dotnet-resilience` | Core | Polly v8 `PollyResiliencePipeline` adapter implementation |
| `EricksonLopez.SqlBuilder.Abstractions` (`3.0.0`) | `dotnet-sql-builder` | Core | `ISqlQuery`, `ISqlCompiler`, and `SqlResult` contracts |

---

## 5. Framework Compatibility Matrix

| Package | Target Framework | .NET 10.0 LTS | Native AOT |
|---|:---:|:---:|:---:|
| `EricksonLopez.DapperExtensions` | `net10.0` | ✅ Supported | ⚠️ Partial\* (`EX-AOT-PARTIAL`) |
| `EricksonLopez.DapperExtensions.DependencyInjection` | `net10.0` | ✅ Supported | ✅ Full |
| `EricksonLopez.DapperExtensions.HealthChecks` | `net10.0` | ✅ Supported | ✅ Full |
| `EricksonLopez.DapperExtensions.OpenTelemetry` | `net10.0` | ✅ Supported | ✅ Full |
| `EricksonLopez.DapperExtensions.SourceGenerators` | `netstandard2.0` | ✅ Supported | ✅ Native (Analyzer Host) |
| `EricksonLopez.DapperExtensions.Analyzers` | `netstandard2.0` | ✅ Supported | ✅ Native (Analyzer Host) |
| `EricksonLopez.DapperExtensions.PostgreSql` | `net10.0` | ✅ Supported | ✅ Full\* |
| `EricksonLopez.DapperExtensions.SqlServer` | `net10.0` | ✅ Supported | ⚠️ Partial\* (`EX-AOT-PARTIAL`) |
| `EricksonLopez.DapperExtensions.MySql` | `net10.0` | ✅ Supported | ✅ Full\* |
| `EricksonLopez.DapperExtensions.MariaDb` | `net10.0` | ✅ Supported | ✅ Full\* |
| `EricksonLopez.DapperExtensions.Oracle` | `net10.0` | ✅ Supported | ⚠️ Partial\* (`EX-AOT-PARTIAL`) |
| `EricksonLopez.DapperExtensions.Sqlite` | `net10.0` | ✅ Supported | ✅ Full\* |

\* **`EX-AOT-PARTIAL` and Conditional JSON Handler Notes:** Full AOT safety requires decorating entities with `[SqlEntity]` and referencing `EricksonLopez.DapperExtensions.SourceGenerators` (which implements `IDataReaderMapper<T>`, `ReadFromDataReader()`, and `GetMultiMapReaderFactory()`), and supplying `JsonTypeInfo<T>` when registering JSON/JSONB type handlers. `Core`, `SqlServer`, and `Oracle` carry `EX-AOT-PARTIAL` classification due to unannotated Dapper reflection fallbacks (`MultiMapBuilder<TReturn>`, `DapperStreamingExtensions.StreamAsync<T>`) and upstream `Microsoft.Data.SqlClient` / `Oracle.ManagedDataAccess.Core` reflection paths. See ADR-006 for the full analysis.

---

## 6. Benchmarks Suite

The benchmark project is located in `benchmarks/EricksonLopez.DapperExtensions.PostgreSql.Benchmarks`.

### How to Run:
```bash
dotnet run --project benchmarks/EricksonLopez.DapperExtensions.PostgreSql.Benchmarks --configuration Release
```

Included benchmark suites:
- `BulkInsertBenchmarks`: Compares transactional row-by-row `INSERT` vs PostgreSQL `UNNEST` array batching across 100, 1,000, and 10,000 entities.
- `JsonbBenchmarks`: Measures `JsonbTypeHandler<T>` (`JsonTypeInfo<T>`) serialization and deserialization latency.
- `PagedQueryBenchmarks`: Measures `QueryPagedAsync`, single round-trip `QueryPagedMultipleAsync`, and keyset `QueryCursorPagedAsync`.
- `TransactionBenchmarks`: Evaluates `ExecuteInTransactionAsync` and `WithUnitOfWorkAsync` scoping overhead vs raw ADO.NET transactions.

---

## 7. Official Executable Showcase Reference

The project `samples/EricksonLopez.DapperExtensions.Showcase` demonstrates progressive implementations across 12 levels (Level 00 to Level 11):

| Level | Topic | Description |
|---|---|---|
| **Level 00** | Conceptual Overview | Foundational introduction to "Raw SQL, Managed Infrastructure". |
| **Level 01** | Quick Start Demo | Rapid setup, DI injection, and basic entity mapping. |
| **Level 02** | Full Configuration | Custom type handlers (`DateOnly`, `TimeOnly`, enums) and transient detectors. |
| **Level 03** | Real-World CRUD & Pagination | Keyset and offset pagination patterns with counted metadata. |
| **Level 04** | Unit of Work & Multi-Map | Async transactional lifetimes, nested savepoints, and 1:N deduplication. |
| **Level 05** | Bulk Processing | PostgreSQL `UNNEST`, SQL Server `SqlBulkCopy`, and multi-row batching. |
| **Level 06** | Error Handling & Resilience | Polly v8 pipelines, circuit breakers, and ADR-014 savepoint-aware retries. |
| **Level 07** | Scalability & Native AOT | Zero-reflection hydration using `[SqlEntity]` and source generators. |
| **Level 08** | Customization | Implementing custom `ISqlTransientErrorDetector` and specialized type handlers. |
| **Level 09** | Observability & Health | OpenTelemetry tracing/metrics and ASP.NET Core database health probes. |
| **Level 10** | Enterprise Architecture | Transactional Outbox pattern and distributed Saga compensation. |
| **Level 11** | Comprehensive API Coverage | Living verification of 20+ methods across all 14 resilience pipelines, 6 dialect registrars, streaming, and grouped multimap. |

### How to Run the Showcase:
```bash
dotnet run --project samples/EricksonLopez.DapperExtensions.Showcase
```
