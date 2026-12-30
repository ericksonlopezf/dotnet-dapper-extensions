# EricksonLopez.DapperExtensions

High-performance, Native AOT-ready infrastructure extensions for Dapper across PostgreSQL, SQL Server, MySQL, MariaDB, Oracle, and SQLite.

[![CI](https://img.shields.io/github/actions/workflow/status/ericksonlopezf/dotnet-dapper-extensions/ci.yml?branch=main&style=for-the-badge&logo=githubactions&logoColor=white&label=CI)](https://github.com/ericksonlopezf/dotnet-dapper-extensions/actions)
[![Coverage](https://img.shields.io/codecov/c/github/ericksonlopezf/dotnet-dapper-extensions?style=for-the-badge&logo=codecov&logoColor=white)](https://codecov.io/gh/ericksonlopezf/dotnet-dapper-extensions)
[![Quality Gate](https://img.shields.io/sonar/quality_gate/ericksonlopezf_dotnet-dapper-extensions?server=https%3A%2F%2Fsonarcloud.io&style=for-the-badge&logo=sonarcloud&logoColor=white)](https://sonarcloud.io/summary/new_code?id=ericksonlopezf_dotnet-dapper-extensions)
[![Mutation Score](https://img.shields.io/badge/Mutation_Score-100%25-brightgreen?style=for-the-badge&logo=stryker&logoColor=white)](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/ci-cd-and-quality.md#4-mutation-testingyml--strykernet-mutation-testing-matrix)
[![NuGet](https://img.shields.io/nuget/v/EricksonLopez.DapperExtensions?style=for-the-badge&logo=nuget&logoColor=white&color=512BD4)](https://www.nuget.org/packages/EricksonLopez.DapperExtensions)
[![NuGet Downloads](https://img.shields.io/nuget/dt/EricksonLopez.DapperExtensions?style=for-the-badge&logo=nuget&logoColor=white&color=004880)](https://www.nuget.org/packages/EricksonLopez.DapperExtensions)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg?style=for-the-badge)](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/LICENSE)
[![.NET](https://img.shields.io/badge/.NET_10_LTS-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)](https://dotnet.microsoft.com)
[![NativeAOT](https://img.shields.io/badge/NativeAOT-Compatible-brightgreen?style=for-the-badge)](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot)

**EricksonLopez.DapperExtensions** is a Native AOT-ready infrastructure library suite for **Dapper** on `.NET 10 LTS`. Built on the core philosophy of **"Raw SQL, Managed Infrastructure"**, it eliminates the boilerplate and failure modes of raw ADO.NET while retaining 100% developer control over SQL text, query semantics, and execution plans. It provides async Unit of Work transaction lifecycles, nested savepoint rollbacks, dialect-aware Polly v8 transient fault resilience, single-round-trip bulk operations, keyset pagination, zero-reflection Roslyn source-generated hydration (when using `[SqlEntity]` and `EricksonLopez.DapperExtensions.SourceGenerators`), and full OpenTelemetry distributed tracing and metrics.

---

## Table of Contents

- [What Problem It Solves](#-what-problem-it-solves)
- [Key Features](#-key-features)
- [Ecosystem](#-ecosystem)
- [Documentation](#-documentation)
  - [Step-by-Step Interactive Showcase (Levels 00 to 11)](#-step-by-step-interactive-showcase-levels-00-to-11)
  - [Technical Reference & Architecture Guides](#-technical-reference--architecture-guides)
- [Installation](#-installation)
- [Quick Start](#-quick-start)
- [Core Use Cases](#-core-use-cases)
- [Configuration & Integrations](#-configuration--integrations)
- [Testing & Quality](#-testing--quality)
- [Performance Benchmarks](#-performance-benchmarks)
- [Compatibility & Technical Matrix](#-compatibility--technical-matrix)
- [Architecture & Design Principles](#-architecture--design-principles)
- [Best Practices & Anti-Patterns](#-best-practices--anti-patterns)
- [Troubleshooting & Common Pitfalls](#-troubleshooting--common-pitfalls)
- [Part of the EricksonLopez Ecosystem](#-part-of-the-ericksonlopez-ecosystem)
- [Contributing](#-contributing)
- [License](#-license)

---

## 🎯 What Problem It Solves

### The Architectural Challenges in Relational Data Access

1. **Transaction State Poisoning Under Retries**: When individual SQL commands fail transiently inside an open transaction (e.g. deadlocks or lock timeouts), databases like PostgreSQL mark the entire transaction block as aborted (`SQLSTATE 25P02`). Retrying the command naively inside the poisoned transaction results in cascading application failures.
2. **$O(N)$ Scanning Degradation in Offset Pagination**: Traditional `OFFSET...LIMIT` pagination forces relational engines to read and discard all preceding records. At deep offsets (e.g., page 5,000), query latency spikes dramatically and consumes excessive database I/O.
3. **Network Round-Trip Latency in High-Volume Ingestion**: Ingesting thousands of entities using row-by-row `INSERT` statements generates $N$ network round-trips, saturates database connection pools, and inflates GC allocations.
4. **Reflection & IL Emit Failures in Native AOT**: Traditional micro-ORMs rely heavily on runtime reflection and `DynamicMethod` IL emission to hydrate objects from `IDataReader`. In Native AOT and trimmed environments, this causes runtime trimming crashes (`IL2026`, `IL3050`).
5. **Relational 1:N Join Root Duplication**: Querying one-to-many parent-child relationships via SQL joins returns repeated parent rows, requiring error-prone manual dictionary grouping code in application services.

### How EricksonLopez.DapperExtensions Solves This

- **Resilient Unit of Work & Savepoint-Aware Retry (ADR-014, ADR-016)**: Enforces transactional integrity by wrapping entire units of work within Polly v8 resilience pipelines, or isolating partial sub-operations inside named `ISavepoint` blocks with deterministic rollbacks.
- **Keyset (Cursor-Based) Pagination**: Provides $O(\log N)$ index seek pagination (`QueryCursorPagedAsync`) that maintains sub-millisecond execution times regardless of dataset depth.
- **Dialect-Native Bulk Streaming**: Achieves multi-order-of-magnitude higher throughput and **~94–95% lower GC allocations** via PostgreSQL `UNNEST` array streaming, SQL Server streaming `SqlBulkCopy`, and parameterized multi-row builders.
- **Zero-Reflection Roslyn Source Generators (ADR-013)**: Automatically emits compile-time static mapping methods (`ReadFromDataReader`, `GetMultiMapReaderFactory`) for classes annotated with `[SqlEntity]`, delivering 100% Native AOT compliance without reflection or IL emit.
- **High-Efficiency Multi-Map Grouping (ADR-007)**: Hydrates complex 1:N and N:M object graphs with automatic root deduplication without allocating intermediary LINQ groupings.
- **Full Observability & Health Probes (ADR-010, ADR-011)**: Native `ActivitySource` tracing, BCL `Meter` latency metrics, and ASP.NET Core database health check probes out of the box.

---

## ⚡ Key Features

- 🛡️ **Async Unit of Work & Savepoints**: Strict transactional boundary lifecycle with deterministic disposal, automatic commit, and nested `ISavepoint` isolation.
- 🔄 **Polly v8 Resilience Integration**: Pre-configured resilience pipelines (`Standard`, `CircuitBreaker`, `Aggressive`, `Conservative`) powered by dialect-specific `ISqlTransientErrorDetector` singletons.
- ⚡ **Dialect-Native Bulk Operations**: Native bulk ingestion optimized per database engine (PostgreSQL `UNNEST`, SQL Server `SqlBulkCopy`, MySQL/MariaDB batch builders, SQLite parameter batching; Oracle native bulk copy deferred).
- 📜 **Keyset & Counted Pagination**: Unified pagination models (`ICountedPagedList<T>`, `ICursorPagedList<T>`) supporting single-round-trip multi-grid execution.
- 🧩 **Zero-Reflection Multi-Map**: Fluid API (`MultiMapBuilder<T>`) for mapping relational joins into rich domain aggregates with root deduplication.
- ⚙️ **Roslyn Incremental Source Generator**: Compile-time code generation for `[SqlEntity]` classes, eliminating reflection in Native AOT.
- 🏷️ **Modern Type Handlers**: Built-in, zero-overhead handlers for `DateOnly`, `TimeOnly`, JSON/JSONB (`JsonSerializerContext` AOT-safe), and string-mapped enums.
- 📊 **Enterprise Observability**: Distributed tracing via OpenTelemetry `ActivitySource` ("`EricksonLopez.DapperExtensions`") and execution latency `Meter` metrics.
- 🏥 **Database Health Checks**: ASP.NET Core `IHealthCheck` providers with dialect-specific ping probes for Kubernetes readiness and liveness endpoints.
- 🌊 **Async Streaming**: `DapperStreamingExtensions.StreamAsync<T>` provides unbuffered `IAsyncEnumerable<T>` streaming with O(1) memory profile for the streaming operation itself (10K+ rows). Note: if the caller accumulates results, overall memory is O(N). Zero-reflection Native AOT streaming is automatically used when `T` is decorated with `[SqlEntity]`; unannotated POJOs use Dapper's reflection row parser.

---

## 📦 Ecosystem

All 12 packages in the **EricksonLopez.DapperExtensions** ecosystem are versioned, built, signed, and published together with Central Package Management (CPM):

| Package | Version | Description |
|---|---|---|
| [`EricksonLopez.DapperExtensions`](https://www.nuget.org/packages/EricksonLopez.DapperExtensions) | [![NuGet](https://img.shields.io/nuget/v/EricksonLopez.DapperExtensions?style=flat-square)](https://www.nuget.org/packages/EricksonLopez.DapperExtensions) | Core abstractions, `IUnitOfWork`, Savepoints, Polly resilience pipelines, TypeHandlers, and Keyset/Cursor models. |
| [`EricksonLopez.DapperExtensions.DependencyInjection`](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.DependencyInjection) | [![NuGet](https://img.shields.io/nuget/v/EricksonLopez.DapperExtensions.DependencyInjection?style=flat-square)](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.DependencyInjection) | `IServiceCollection` extensions (`AddDapperExtensions`) for ASP.NET Core and .NET Generic Host. |
| [`EricksonLopez.DapperExtensions.HealthChecks`](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.HealthChecks) | [![NuGet](https://img.shields.io/nuget/v/EricksonLopez.DapperExtensions.HealthChecks?style=flat-square)](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.HealthChecks) | ASP.NET Core `IHealthCheck` database probes with latency telemetry. |
| [`EricksonLopez.DapperExtensions.OpenTelemetry`](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.OpenTelemetry) | [![NuGet](https://img.shields.io/nuget/v/EricksonLopez.DapperExtensions.OpenTelemetry?style=flat-square)](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.OpenTelemetry) | OpenTelemetry distributed tracing (`ActivitySource`) and execution latency metrics (`Meter`). |
| [`EricksonLopez.DapperExtensions.SourceGenerators`](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.SourceGenerators) | [![NuGet](https://img.shields.io/nuget/v/EricksonLopez.DapperExtensions.SourceGenerators?style=flat-square)](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.SourceGenerators) | Roslyn Incremental Generator for compile-time zero-reflection Native AOT `[SqlEntity]` mapping (`EL_DAP002`). |
| [`EricksonLopez.DapperExtensions.Analyzers`](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.Analyzers) | [![NuGet](https://img.shields.io/nuget/v/EricksonLopez.DapperExtensions.Analyzers?style=flat-square)](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.Analyzers) | Roslyn Diagnostic Analyzer (`NoDynamicDapperAnalyzer`, `EL_DAP001`) prohibiting `dynamic` Dapper materialization. |
| [`EricksonLopez.DapperExtensions.PostgreSql`](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.PostgreSql) | [![NuGet](https://img.shields.io/nuget/v/EricksonLopez.DapperExtensions.PostgreSql?style=flat-square)](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.PostgreSql) | PostgreSQL `UNNEST` array bulk streaming, JSONB handler, and dialect keyset/offset pagination. |
| [`EricksonLopez.DapperExtensions.SqlServer`](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.SqlServer) | [![NuGet](https://img.shields.io/nuget/v/EricksonLopez.DapperExtensions.SqlServer?style=flat-square)](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.SqlServer) | SQL Server `SqlBulkCopy` integration, JSON type handler, and `OFFSET...FETCH` / keyset pagination. |
| [`EricksonLopez.DapperExtensions.MySql`](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.MySql) | [![NuGet](https://img.shields.io/nuget/v/EricksonLopez.DapperExtensions.MySql?style=flat-square)](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.MySql) | MySQL multi-row batch insert/upsert/delete, JSON handler, and `LIMIT...OFFSET` / keyset pagination. |
| [`EricksonLopez.DapperExtensions.MariaDb`](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.MariaDb) | [![NuGet](https://img.shields.io/nuget/v/EricksonLopez.DapperExtensions.MariaDb?style=flat-square)](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.MariaDb) | MariaDB multi-row batch insert/upsert/delete, JSON handler, and `LIMIT...OFFSET` / keyset pagination. |
| [`EricksonLopez.DapperExtensions.Oracle`](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.Oracle) | [![NuGet](https://img.shields.io/nuget/v/EricksonLopez.DapperExtensions.Oracle?style=flat-square)](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.Oracle) | Oracle `INSERT ALL` bulk builder, JSON handler, and `OFFSET...FETCH` / keyset pagination. |
| [`EricksonLopez.DapperExtensions.Sqlite`](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.Sqlite) | [![NuGet](https://img.shields.io/nuget/v/EricksonLopez.DapperExtensions.Sqlite?style=flat-square)](https://www.nuget.org/packages/EricksonLopez.DapperExtensions.Sqlite) | SQLite parameter-bounded batch insert/update/delete, JSON handler, and keyset / offset pagination. |

---

## 📚 Documentation

> 🌐 **Official Portal & Landing:** [ericksonlopez.dev/libraries/dapper-extensions/](https://ericksonlopez.dev/libraries/dapper-extensions/) · [Conceptual Docs](https://ericksonlopez.dev/docs/dapper-extensions/) · [API Reference](https://ericksonlopez.dev/api-reference/dapper-extensions/)  
> 📚 **Repository Documentation Hub:** [https://github.com/ericksonlopezf/dotnet-dapper-extensions/tree/main/docs](https://github.com/ericksonlopezf/dotnet-dapper-extensions/tree/main/docs)

### 🎓 Step-by-Step Interactive Showcase (Levels 00 to 11)

The living, executable showcase project is available at [`samples/EricksonLopez.DapperExtensions.Showcase`](https://github.com/ericksonlopezf/dotnet-dapper-extensions/tree/main/samples/EricksonLopez.DapperExtensions.Showcase):

| Level | Topic | Description | Executable Reference |
|---|---|---|---|
| [**Level 00**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/showcase/level-00-conceptual.md) | **Conceptual Architecture** | Philosophy ("Raw SQL, Managed Infrastructure"), comparison with Dapper & EF Core, tradeoffs | [ConceptualOverview.cs](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/samples/EricksonLopez.DapperExtensions.Showcase/Levels/Level00_Conceptual/ConceptualOverview.cs) |
| [**Level 01**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/showcase/level-01-quickstart.md) | **Quick Start** | Minimal setup, `AddDapperExtensions`, `DateOnly`/`TimeOnly` handlers, first query | [QuickStartDemo.cs](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/samples/EricksonLopez.DapperExtensions.Showcase/Levels/Level01_QuickStart/QuickStartDemo.cs) |
| [**Level 02**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/showcase/level-02-configuration.md) | **Full Configuration** | `DapperExtensionsOptions`, string enums, dialect-specific JSON type handlers, DI options | [ConfigurationDemo.cs](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/samples/EricksonLopez.DapperExtensions.Showcase/Levels/Level02_Configuration/ConfigurationDemo.cs) |
| [**Level 03**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/showcase/level-03-real-world-use-cases.md) | **Real-World CRUD & Pagination** | Offset pagination (`QueryPagedAsync`), single round-trip (`QueryPagedMultipleAsync`), Keyset (`QueryCursorPagedAsync`) | [PaginationAndCrudDemo.cs](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/samples/EricksonLopez.DapperExtensions.Showcase/Levels/Level03_RealWorldUseCases/PaginationAndCrudDemo.cs) |
| [**Level 04**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/showcase/level-04-advanced-integration.md) | **Unit of Work & Multi-Map** | `IUnitOfWork`, `WithUnitOfWorkAsync<TResult>`, nested `ISavepoint`, `MultiMapBuilder<TReturn>` | [UnitOfWorkAndMultiMapDemo.cs](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/samples/EricksonLopez.DapperExtensions.Showcase/Levels/Level04_AdvancedIntegration/UnitOfWorkAndMultiMapDemo.cs) |
| [**Level 05**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/showcase/level-05-bulk-processing.md) | **Bulk Processing** | PostgreSQL `UNNEST`, SQL Server `SqlBulkCopy`, Oracle `INSERT ALL` batch builder, SQLite/MySQL batch builders | [BulkOperationsDemo.cs](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/samples/EricksonLopez.DapperExtensions.Showcase/Levels/Level05_BulkProcessing/BulkOperationsDemo.cs) |
| [**Level 06**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/showcase/level-06-error-handling-and-resilience.md) | **Error Handling & Resilience** | Polly v8 pipelines (`Standard`, `CircuitBreaker`, `Aggressive`, `Conservative`), ADR-016, savepoint retry (ADR-014) | [ResilienceAndSavepointDemo.cs](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/samples/EricksonLopez.DapperExtensions.Showcase/Levels/Level06_ErrorHandlingAndResilience/ResilienceAndSavepointDemo.cs) |
| [**Level 07**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/showcase/level-07-scalability-and-performance.md) | **Scalability & Native AOT** | Strict Native AOT, `[SqlEntity]` Roslyn Source Generator, zero-reflection `IDataReaderMapper<T>` | [NativeAotAndPerformanceDemo.cs](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/samples/EricksonLopez.DapperExtensions.Showcase/Levels/Level07_ScalabilityAndPerformance/NativeAotAndPerformanceDemo.cs) |
| [**Level 08**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/showcase/level-08-customization.md) | **Customization** | Custom `ISqlTransientErrorDetector`, custom `MoneyTypeHandler`, custom AOT mappers | [CustomDetectorAndHandlerDemo.cs](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/samples/EricksonLopez.DapperExtensions.Showcase/Levels/Level08_Customization/CustomDetectorAndHandlerDemo.cs) |
| [**Level 09**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/showcase/level-09-observability-and-health.md) | **Observability & Health Checks** | OpenTelemetry distributed tracing (`ActivitySource`), metrics (`Meter`), database probes (`DapperHealthCheck`) | [OpenTelemetryAndHealthChecksDemo.cs](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/samples/EricksonLopez.DapperExtensions.Showcase/Levels/Level09_ObservabilityAndHealth/OpenTelemetryAndHealthChecksDemo.cs) |
| [**Level 10**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/showcase/level-10-enterprise-architecture.md) | **Enterprise Architecture** | Transactional Outbox pattern, domain repositories with `IUnitOfWork`, resilient sagas with savepoints | [EnterprisePatternsDemo.cs](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/samples/EricksonLopez.DapperExtensions.Showcase/Levels/Level10_EnterpriseArchitecture/EnterprisePatternsDemo.cs) |
| [**Level 11**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/showcase/level-11-comprehensive-api-coverage.md) | **Comprehensive API Coverage** | Living verification of all 12 `src/` packages across 34 resilience pipelines, 6 AOT dialect registrars, 4 streaming overloads, and 8 MultiMap modes | [Level11_ComprehensiveApiCoverageDemo.cs](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/samples/EricksonLopez.DapperExtensions.Showcase/Levels/Level11_ComprehensiveApiCoverage/Level11_ComprehensiveApiCoverageDemo.cs) |

### 📖 Technical Reference & Architecture Guides

- [**Quick Start Guide**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/quickstart.md) — Get up and running in under 5 minutes.
- [**Getting Started Guide**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/getting-started.md) — Comprehensive guide to foundational concepts, DI setup, and type mapping.
- [**Architecture & Functional Map**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/architecture.md) — Complete architectural blueprint, layer transitions, and Mermaid diagrams.
- [**Competitive Analysis & Capability Matrix**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/competitive-analysis.md) — Comparative benchmark and capability audit vs vanilla Dapper, Dapper.Contrib, RepoDb, and EF Core.
- [**API Reference (Microsoft Learn Style)**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/api-reference.md) — Detailed specifications of all public interfaces, extension methods, and configuration options.
- [**Best Practices & Architectural Guidelines**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/best-practices.md) — Mandatory design rules, ADR-016 / ADR-014 scoping mandates, and anti-patterns.
- [**Cookbook (Production Recipes)**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/cookbook.md) — 13 ready-to-use recipes for Outbox, Sagas, Bulk streaming, and Keyset pagination.
- [**Performance & Tuning Guide**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/performance.md) — BenchmarkDotNet results, zero-allocation memory guidelines, and Native AOT benchmarks.
- [**Troubleshooting Guide**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/troubleshooting.md) — Diagnosing SQLSTATE codes (25P02, 1205, SQLite locks) and Native AOT trimmer warnings.
- [**Migration Guide**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/migration-guide.md) — Migrating incrementally from vanilla Dapper and Entity Framework Core.
- [**Migration Guide (v2 → v3)**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/migration-v3.md) — Breaking changes and upgrade guide for v3.0.0.
- [**Testing Architecture & Roadmap**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/testing-roadmap.md) — Shared in-memory test doubles, FIRST principles, and mutation testing coverage.
- [**CI/CD & Quality Engineering**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/ci-cd-and-quality.md) — DevSecOps pipelines, Stryker.NET mutation testing matrix, and PR benchmark regression gates.
- [**CI/CD Pipelines & Automation**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/ci-cd-pipelines.md) — Continuous delivery workflow, verification gates, and Sigstore attestation.
- [**Frequently Asked Questions (FAQ)**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/faq.md) — Technical justifications, concurrency questions, and architectural design choices.
- [**NuGet Packages & Compatibility**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/nuget-packages.md) — Complete package inventory, Central Package Management (CPM), and compatibility matrices.
- [**Architectural Decision Records (ADRs)**](https://github.com/ericksonlopezf/dotnet-dapper-extensions/tree/main/docs/adr) — ADRs documenting design rationale:
  - [ADR-001](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-001-multi-provider-architecture-and-dialect-isolation.md) · Multi-Provider Architecture and Dialect Isolation
  - [ADR-002](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-002-unnest-bulk-strategy-postgresql.md) · PostgreSQL UNNEST Bulk Strategy
  - [ADR-003](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-003-decoupled-pagination-abstractions-and-counted-contract.md) · Decoupled Pagination Abstractions
  - [ADR-004](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-004-cancellation-token-propagation-in-resilience-pipelines.md) · CancellationToken Propagation in Resilience Pipelines
  - [ADR-005](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-005-coexistence-of-provider-transaction-extensions-and-unit-of-work.md) · Coexistence of Provider TransactionExtensions and Core UnitOfWork
  - [ADR-006](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-006-native-aot-and-trimming-compliance-enforcement.md) · Native AOT and Trimming Compliance
  - [ADR-007](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-007-multi-map-root-deduplication-and-1-to-n-grouping.md) · Multi-Map Root Deduplication and 1-to-N Grouping
  - [ADR-008](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-008-standard-type-handlers-and-di-boundary.md) · Standard Type Handlers and DI Boundary
  - [ADR-009](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-009-multi-provider-bulk-strategy.md) · Multi-Provider Bulk Strategy
  - [ADR-010](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-010-opentelemetry-observability-package.md) · OpenTelemetry Observability Package
  - [ADR-011](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-011-healthchecks-package-and-probe-architecture.md) · HealthChecks Package and Probe Architecture
  - [ADR-012](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-012-cursor-based-pagination-strategy.md) · Cursor-Based Pagination Strategy
  - [ADR-013](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-013-source-generator-for-aot-datareader-mapper.md) · Source Generator for Native AOT IDataReaderMapper
  - [ADR-014](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-014-savepoint-aware-resilience-retry.md) · Savepoint-Aware Resilience Retry
  - [ADR-015](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-015-withdrawn-dynamic-pipeline-preset-caching.md) · **[WITHDRAWN]** Dynamic Pipeline Preset Caching
  - [ADR-016](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-016-resilience-pipeline-scope-wrap-unit-of-work.md) · Resilience Pipeline Scope Wrap Unit of Work
  - [ADR-017](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-017-ecosystem-convergence-resilience-and-uow-transaction-boundary.md) · Ecosystem Convergence Resilience and UoW Boundary
  - [ADR-018](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-018-architectural-boundary-and-coexistence-with-sql-builder.md) · Ecosystem Demarcation DapperExtensions vs SqlBuilder
  - [ADR-019](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-019-async-streaming-dapper-streaming-extensions.md) · Async Streaming via DapperStreamingExtensions
  - [REJECT-011](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/reject-011-custom-expression-tree-interpreters-in-dapper.md) · REJECT: Custom Expression Tree Interpreters in Dapper

---

## 📥 Installation

Install the required core abstractions, dependency injection support, and your specific database dialect provider via the .NET CLI:

### 1. Core & Dependency Injection Packages (Required)
```bash
dotnet add package EricksonLopez.DapperExtensions
dotnet add package EricksonLopez.DapperExtensions.DependencyInjection
```

### 2. Database Dialect Providers (Install your target database)
```bash
# PostgreSQL (UNNEST bulk, JSONB handler, Keyset pagination)
dotnet add package EricksonLopez.DapperExtensions.PostgreSql

# SQL Server (SqlBulkCopy streaming, JSON handler, Keyset pagination)
dotnet add package EricksonLopez.DapperExtensions.SqlServer

# MySQL (Multi-row VALUES batching, JSON handler, Keyset pagination)
dotnet add package EricksonLopez.DapperExtensions.MySql

# MariaDB (Multi-row VALUES batching, JSON handler, Keyset pagination)
dotnet add package EricksonLopez.DapperExtensions.MariaDb

# Oracle (INSERT ALL batch builder, JSON handler, Keyset pagination)
dotnet add package EricksonLopez.DapperExtensions.Oracle

# SQLite (Bounded batch builder, JSON handler, Keyset pagination)
dotnet add package EricksonLopez.DapperExtensions.Sqlite
```

### 3. Observability, Health Checks, Source Generators & Analyzers (Optional)
```bash
# OpenTelemetry Tracing and Metrics
dotnet add package EricksonLopez.DapperExtensions.OpenTelemetry

# ASP.NET Core Database Health Checks
dotnet add package EricksonLopez.DapperExtensions.HealthChecks

# Compile-time Roslyn Incremental Generator for Native AOT ([SqlEntity])
dotnet add package EricksonLopez.DapperExtensions.SourceGenerators

# Compile-time Roslyn Diagnostic Analyzer prohibiting dynamic Dapper queries (EL_DAP001)
dotnet add package EricksonLopez.DapperExtensions.Analyzers
```

---

## 🚀 Quick Start

### 1. Dependency Injection Setup

Register Dapper extensions, standard type handlers (`DateOnly`, `TimeOnly`), and transient error detectors in `Program.cs`:

```csharp
using EricksonLopez.DapperExtensions.DependencyInjection;

var builder = WebApplication.CreateBuilder(args);

// Register DapperExtensions infrastructure
builder.Services.AddDapperExtensions(options =>
{
    options.RegisterStandardTypeHandlers = true;      // DateOnly & TimeOnly handlers
    options.RegisterTransientErrorDetectors = true;    // Provider singletons (PostgreSQL, SQL Server, etc.)
});
```

### 2. Async Unit of Work & Transactional Lifetime

Execute transactional operations with automatic commit on success and deterministic rollback on exceptions or disposal:

```csharp
using System.Data;
using Dapper;
using EricksonLopez.DapperExtensions.UnitOfWork;

// Fluent execution with automatic commit and rollback
await connection.WithUnitOfWorkAsync(async (uow, ct) =>
{
    await connection.ExecuteAsync(new CommandDefinition(
        "INSERT INTO orders (id, total) VALUES (@Id, @Total);",
        new { Id = 101L, Total = 250.00m },
        transaction: uow.Transaction,
        cancellationToken: ct));

    await connection.ExecuteAsync(new CommandDefinition(
        "INSERT INTO order_audit (order_id, action) VALUES (@Id, 'CREATED');",
        new { Id = 101L },
        transaction: uow.Transaction,
        cancellationToken: ct));
}, cancellationToken: cancellationToken);
```

### 3. Dialect-Aware Transient Resilience (Polly v8)

Integrate compiled SQL queries with resilience pipelines configured specifically for your database dialect:

```csharp
using EricksonLopez.DapperExtensions.Resilience;
using EricksonLopez.SqlBuilder;             // ISqlCompiler, compiler factory
using EricksonLopez.SqlBuilder.Abstractions; // SqlResult, ISqlQuery

// Build or compile your SQL query
SqlResult query = compiler.Compile(selectActiveProductsQuery);

// Resolve dialect pipeline (e.g., PostgreSQL retry + circuit breaker)
// Use IResiliencePipeline canonical API (ADR-017): ForPostgreSqlPipeline() returns IResiliencePipeline
var pipeline = SqlResilienceDefaults.ForPostgreSqlPipeline();

// Execute resilient query with end-to-end cancellation token flow
var products = await connection.QueryWithResilienceAsync<ProductDto>(
    query: query,
    pipeline: pipeline,
    cancellationToken: cancellationToken);
```

### 4. 1:N Aggregate Hydration with Root Deduplication

Map relational joins into rich parent-child domain models without root entity duplication:

```csharp
using EricksonLopez.DapperExtensions.MultiMap;

// Hydrate Orders and deduplicate roots by Id while populating 1:N Items
var orders = await MultiMapBuilder<Order>
    .Query(orderWithItemsQuery)
    .Map<OrderItem>("item_id", (order, item) =>
    {
        order.Items.Add(item);
        return order;
    })
    .QueryGroupedAsync(connection, compiler, o => o.Id, cancellationToken: cancellationToken);
```

### 5. High-Throughput Bulk Operations (PostgreSQL UNNEST)

Ingest thousands of entities in a single round-trip using PostgreSQL typed arrays:

```csharp
using EricksonLopez.DapperExtensions.PostgreSql.Bulk;
using Npgsql;
using NpgsqlTypes;

var pgConnection = (NpgsqlConnection)connection;

var parameters = BulkParameters.From(products)
    .Add("Ids",    p => p.Id,    NpgsqlDbType.Bigint)
    .Add("Names",  p => p.Name,  NpgsqlDbType.Text)
    .Add("Prices", p => p.Price, NpgsqlDbType.Numeric)
    .Build();

var rowsInserted = await pgConnection.BulkInsertAsync(
    """
    INSERT INTO products (id, name, price)
    SELECT * FROM UNNEST(@Ids, @Names, @Prices);
    """,
    parameters);
```

### 6. Keyset (Cursor-Based) High-Volume Pagination

Execute $O(\log N)$ cursor pagination for massive tables without performance degradation:

```csharp
using EricksonLopez.DapperExtensions.PostgreSql.Pagination;
using EricksonLopez.Pagination;

var parameters = new CursorPaginationParameters
{
    First = 50,
    After = lastCursorToken
};

var page = await connection.QueryCursorPagedAsync<AuditEvent>(
    sql: "SELECT id, payload, created_at FROM audit_events",
    cursorColumn: "id",
    parameters: parameters,
    cursorSelector: e => e.Id.ToString());

// Access metadata: page.Count, page[0], page.HasNextPage, page.EndCursor
```

---

## 💡 Core Use Cases

### 1. Transactional Outbox Pattern with Resilience (ADR-016)

Atomically persist a domain entity change and enqueue its outbox event in a single database transaction, wrapped entirely within a Polly resilience pipeline to prevent transaction state poisoning:

```csharp
using System.Data;
using System.Data.Common;
using System.Text.Json;
using Dapper;
using EricksonLopez.DapperExtensions.Resilience;
using EricksonLopez.DapperExtensions.UnitOfWork;
using EricksonLopez.Resilience;

public sealed class OrderCommandHandler
{
    private readonly Func<CancellationToken, ValueTask<DbConnection>> _connectionFactory;
    private readonly IResiliencePipeline _pipeline;

    // Inject a connection factory (e.g., NpgsqlDataSource.OpenConnectionAsync) and a singleton
    // IResiliencePipeline (registered via AddDapperResiliencePipelines) so each retry attempt
    // acquires a clean pooled connection and shares circuit-breaker state across requests.
    public OrderCommandHandler(
        Func<CancellationToken, ValueTask<DbConnection>> connectionFactory,
        IResiliencePipeline? pipeline = null)
    {
        _connectionFactory = connectionFactory;
        _pipeline = pipeline ?? SqlResilienceDefaults.ForPostgreSqlPipeline();
    }

    public async Task HandlePlaceOrderAsync(Order order, CancellationToken cancellationToken)
    {
        // ADR-016: Wrap connection acquisition and the complete Unit of Work inside the resilience pipeline
        await _pipeline.ExecuteAsync(async ct =>
        {
            await using var connection = await _connectionFactory(ct);
            await using var uow = await connection.BeginUnitOfWorkAsync(IsolationLevel.ReadCommitted, ct);

            // 1. Persist Domain Entity
            const string insertOrderSql = """
                INSERT INTO orders (id, customer_id, total, created_at)
                VALUES (@Id, @CustomerId, @Total, @CreatedAt);
                """;

            await connection.ExecuteAsync(new CommandDefinition(
                insertOrderSql,
                new { order.Id, order.CustomerId, order.Total, CreatedAt = DateTime.UtcNow },
                transaction: uow.Transaction,
                cancellationToken: ct));

            // 2. Persist Atomic Outbox Integration Message
            const string insertOutboxSql = """
                INSERT INTO outbox_messages (id, event_type, payload, created_at)
                VALUES (@Id, @EventType, @Payload, @CreatedAt);
                """;

            var outboxMessage = new
            {
                Id = Guid.NewGuid(),
                EventType = "OrderPlacedDomainEvent",
                Payload = JsonSerializer.Serialize(new { order.Id, order.Total }),
                CreatedAt = DateTime.UtcNow
            };

            await connection.ExecuteAsync(new CommandDefinition(
                insertOutboxSql,
                outboxMessage,
                transaction: uow.Transaction,
                cancellationToken: ct));

            await uow.CommitAsync(ct);
        }, cancellationToken);
    }
}
```

### 2. High-Volume Keyset (Cursor-Based) Pagination

Avoid $O(N)$ table scans on high page numbers by seeking directly on indexed primary keys or compound cursors:

```csharp
using EricksonLopez.DapperExtensions.PostgreSql.Pagination;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;

public async Task<ICursorPagedList<OrderEntity>> GetOrdersCursorAsync(
    string? cursor, 
    int pageSize, 
    CancellationToken ct)
{
    var parameters = new CursorPaginationParameters
    {
        First = pageSize,
        After = cursor
    };

    return await connection.QueryCursorPagedAsync<OrderEntity>(
        sql: "SELECT id, customer_id, total, created_at FROM orders",
        cursorColumn: "id",
        parameters: parameters,
        cursorSelector: o => o.Id.ToString(),
        cancellationToken: ct);
}
```

### 3. PostgreSQL UNNEST Single-Round-Trip Bulk Streaming

Stream batches of 10,000+ entities into PostgreSQL in a single network round-trip using typed arrays:

```csharp
using EricksonLopez.DapperExtensions.PostgreSql.Bulk;
using Npgsql;
using NpgsqlTypes;

public async Task<int> BulkImportCatalogAsync(IReadOnlyList<Product> products, CancellationToken ct)
{
    var pgConn = (NpgsqlConnection)connection;

    var bulkParams = BulkParameters.From(products)
        .Add("Ids",    p => p.Id,    NpgsqlDbType.Bigint)
        .Add("Skus",   p => p.Sku,   NpgsqlDbType.Varchar)
        .Add("Prices", p => p.Price, NpgsqlDbType.Numeric)
        .Build();

    return await pgConn.BulkInsertAsync(
        """
        INSERT INTO products (id, sku, price)
        SELECT * FROM UNNEST(@Ids, @Skus, @Prices)
        ON CONFLICT (id) DO UPDATE SET price = EXCLUDED.price;
        """,
        bulkParams,
        cancellationToken: ct);
}
```

### 4. Partial Transaction Retries with Savepoints (ADR-014)

Execute multi-step distributed sagas where sub-operations can fail and retry transiently without rolling back preceding transactional work:

```csharp
using Dapper;
using EricksonLopez.DapperExtensions.Resilience;
using EricksonLopez.DapperExtensions.UnitOfWork;

await using var uow = await connection.BeginUnitOfWorkAsync(cancellationToken: cancellationToken);

// Step 1: Mandatory root transaction step
await connection.ExecuteAsync(new CommandDefinition(
    "INSERT INTO orders (id, status) VALUES (@Id, 'Pending');",
    new { Id = orderId },
    transaction: uow.Transaction,
    cancellationToken: cancellationToken));

// Step 2: Transient-prone sub-operation isolated in a Savepoint (ADR-014)
await uow.ExecuteInSavepointWithRetryAsync(
    // Use IResiliencePipeline canonical API (ADR-017)
    pipeline: SqlResilienceDefaults.ForPostgreSqlPipeline(),
    operation: async (unitOfWork, ct) =>
    {
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE inventory SET reserved = reserved + 1 WHERE product_id = @ProductId;",
            new { ProductId = productId },
            transaction: unitOfWork.Transaction,
            cancellationToken: ct));
    },
    savepointName: "SP_INVENTORY_RESERVE",
    cancellationToken: cancellationToken);

await uow.CommitAsync(cancellationToken);
```

### 5. Zero-Reflection Native AOT Microservice with `[SqlEntity]`

Decorate entity classes with `[SqlEntity]` to trigger compile-time mapping method generation (`ReadFromDataReader`, `GetMultiMapReaderFactory`), achieving 100% Native AOT compliance:

```csharp
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.DapperExtensions; // [SqlEntity] attribute is in the core package
// Note: also install EricksonLopez.DapperExtensions.SourceGenerators (NuGet package)
// to activate the Roslyn source generator that processes [SqlEntity] at compile time.

[SqlEntity(TableName = "customers")]
public sealed partial class CustomerEntity
{
    public long Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public DateOnly JoinDate { get; init; }
}

public sealed class CustomerRepository
{
    public async Task<List<CustomerEntity>> GetAllCustomersAsync(IDbConnection conn, CancellationToken ct)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id AS Id, name AS Name, join_date AS JoinDate FROM customers;";

        using var reader = await ((System.Data.Common.DbCommand)cmd).ExecuteReaderAsync(ct);

        var results = new List<CustomerEntity>();
        while (await reader.ReadAsync(ct))
        {
            // Generated compile-time mapper with ZERO reflection
            // The source generator adds static ReadFromDataReader() to the CustomerEntity partial class
            results.Add(CustomerEntity.ReadFromDataReader(reader));
        }
        return results;
    }
}
```

### 6. Single Round-Trip Multi-Query Pagination with Total Count

Execute the paginated dataset and total record count in a single database round-trip via multiple result grids:

> **Note:** This example uses `EricksonLopez.Pagination` (`3.0.0`). See [EricksonLopez.Pagination](https://github.com/ericksonlopezf/dotnet-pagination).

```csharp
using EricksonLopez.DapperExtensions.PostgreSql.Pagination;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;

public async Task<ICountedPagedList<ProductDto>> GetCatalogPageAsync(
    int pageIndex, 
    int pageSize, 
    CancellationToken ct)
{
    // Combined SQL executing data query and total count in one network trip
    const string combinedSql = """
        SELECT id, name, price FROM products ORDER BY id LIMIT @PageSize OFFSET @Offset;
        SELECT COUNT(*) FROM products;
        """;

    var pagination = PaginationParameters.Create(pageIndex, pageSize);

    return await connection.QueryPagedMultipleAsync<ProductDto>(
        sql: combinedSql,
        pagination: pagination,
        param: new { PageSize = pagination.PageSize, Offset = pagination.Offset },
        cancellationToken: ct);
}
```

---

## 🔌 Configuration & Integrations

### Dependency Injection (`IServiceCollection`)

Configure global behaviors, type handlers, and transient detectors at application startup:

```csharp
using EricksonLopez.DapperExtensions.DependencyInjection;

builder.Services.AddDapperExtensions(options =>
{
    // Automatically register DateOnly & TimeOnly type handlers globally
    options.RegisterStandardTypeHandlers = true;

    // Register dialect-specific transient error detectors (PostgreSQL, SQL Server, etc.)
    options.RegisterTransientErrorDetectors = true;
});
```

#### String-Mapped Enum Type Handler

To map database `VARCHAR`/`TEXT` columns to C# enums as their string names (instead of integer codes), register `StringEnumTypeHandler<TEnum>` manually:

```csharp
using Dapper;
using EricksonLopez.DapperExtensions.TypeHandlers;

// Register during application startup (e.g., in Program.cs before first query)
SqlMapper.AddTypeHandler(new StringEnumTypeHandler<OrderStatus>());

// Or use the centralized registrar helper:
DapperTypeHandlerRegistrar.RegisterStringEnumHandler<OrderStatus>();
// DapperTypeHandlerRegistrar.RegisterStringEnumHandler<PaymentMethod>();
```

The handler uses case-insensitive string comparison by default, mapping `"Pending"`, `"PENDING"`, and `"pending"` to `OrderStatus.Pending`.

### ASP.NET Core & Database Health Checks

Integrate resilient database connectivity probes with Kubernetes readiness and liveness endpoints:

```csharp
using EricksonLopez.DapperExtensions.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

builder.Services.AddHealthChecks()
    .AddDapperHealthCheck(
        name: "postgres-db",
        connectionFactory: (sp, ct) => Task.FromResult<IDbConnection>(
            new NpgsqlConnection(builder.Configuration.GetConnectionString("PostgreSql"))),
        configure: o =>
        {
            o.CommandText = "SELECT 1;";
            o.Timeout = TimeSpan.FromSeconds(2);
        },
        failureStatus: HealthStatus.Unhealthy,
        tags: ["ready", "db"]);
```

> [!NOTE]
> **ADR-060 Ecosystem Seniority Policy**: When integrating with PostgreSQL / Npgsql, prefer Npgsql's native OpenTelemetry (`Npgsql.OpenTelemetry`) and `AspNetCore.HealthChecks.NpgSql` (`NpgSqlHealthCheck`) adapters where native wire-level telemetry is required; `EricksonLopez.DapperExtensions.HealthChecks` and `EricksonLopez.DapperExtensions.OpenTelemetry` remain supported as cross-dialect abstractions across PostgreSQL, SQL Server, MySQL, MariaDB, Oracle, and SQLite.

### OpenTelemetry Distributed Tracing & Execution Metrics

Capture automatic distributed traces and command execution latency metrics:

```csharp
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

builder.Services.AddOpenTelemetry()
    .WithTracing(tracing =>
    {
        tracing.AddSource("EricksonLopez.DapperExtensions")
               .AddAspNetCoreInstrumentation()
               .AddOtlpExporter();
    })
    .WithMetrics(metrics =>
    {
        metrics.AddMeter("EricksonLopez.DapperExtensions")
               .AddAspNetCoreInstrumentation()
               .AddOtlpExporter();
    });
```

### Native AOT & JSON Type Handlers

Enable reflection-free JSON and JSONB column deserialization by providing a compile-time `JsonSerializerContext`:

```csharp
using System.Text.Json.Serialization;
using Dapper;
using EricksonLopez.DapperExtensions.PostgreSql.TypeHandlers;

// Register JSONB type handler with compile-time metadata
SqlMapper.AddTypeHandler(new JsonbTypeHandler<UserMetadata>(AppJsonContext.Default.UserMetadata));

// Define System.Text.Json Source Generator Context
[JsonSerializable(typeof(UserMetadata))]
public partial class AppJsonContext : JsonSerializerContext { }
```

---

### Async Streaming with `IAsyncEnumerable<T>`

Stream large result sets with O(1) memory profile *for the streaming operation itself* using `DapperStreamingExtensions`. Unlike buffered `QueryAsync<T>`, rows are yielded one-by-one off the wire. If results are accumulated in a collection by the caller, overall memory becomes O(N):

```csharp
using EricksonLopez.DapperExtensions.Streaming;

// Stream 100K+ rows without loading them all into memory
await foreach (var order in connection.StreamAsync<OrderDto>(
    "SELECT id, customer_id, status, total FROM orders WHERE status = 'Pending'",
    cancellationToken: cancellationToken))
{
    await processor.HandleAsync(order, cancellationToken);
}
```

> ⚠️ **Native AOT note:** `StreamAsync<T>` uses Dapper's `GetRowParser<T>()` internally (reflection-based).
> For fully AOT-safe streaming, use `MultiMapBuilder<T>` with `[SqlEntity]` source-generated parsers instead.
> See [ADR-006](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-006-native-aot-and-trimming-compliance-enforcement.md) for details.

### Roslyn Incremental Source Generator for Native AOT

Eliminate runtime reflection (`DynamicMethod` / IL Emit) and trimming warnings (`IL2026`, `IL3050`) by decorating entities with `[SqlEntity]`. The incremental generator automatically adds compile-time static `ReadFromDataReader(IDataReader)` and `GetMultiMapReaderFactory()` methods to partial classes:

```csharp
using EricksonLopez.DapperExtensions;

[SqlEntity(TableName = "products")]
public sealed partial class ProductEntity
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public DateOnly CreatedAt { get; set; }
}
```

### Minimal APIs & Ecosystem Coexistence

Compose `EricksonLopez.DapperExtensions` with `EricksonLopez.SqlBuilder`, `EricksonLopez.Pagination`, and ASP.NET Core Minimal APIs:

```csharp
app.MapGet("/api/v1/orders", async (
    int? pageIndex,
    int? pageSize,
    IDbConnection db,
    CancellationToken ct) =>
{
    var pagination = PaginationParameters.Create(pageIndex ?? 1, pageSize ?? 20);

    var orders = await db.QueryPagedAsync<OrderDto>(
        sql: "SELECT id, total, created_at FROM orders ORDER BY id",
        countSql: "SELECT COUNT(*) FROM orders",
        pagination: pagination,
        cancellationToken: ct);

    return Results.Ok(orders);
});
```

---

## 🧪 Testing & Quality


The **EricksonLopez.DapperExtensions** repository is maintained under strict DevSecOps and continuous quality gates:

```mermaid
flowchart TD
    subgraph CI ["Continuous Integration (ci.yml)"]
        Restore["dotnet restore"] --> Build["dotnet build -c Release (TreatWarningsAsErrors=true)"]
        Build --> SonarBeg["SonarScanner Begin"]
        SonarBeg --> Test["dotnet test (XPlat OpenCover & Cobertura)"]
        Test --> SonarEnd["SonarScanner End"]
        SonarEnd --> Codecov["Upload to Codecov"]
        Test --> AOTSmoke["NativeAOT Smoke Test (PublishAot=true)"]
    end

    subgraph MutationTesting ["Mutation Quality Gate (mutation-testing.yml)"]
        Cron["Weekly Schedule / Dispatch"] --> Stryker["Stryker.NET (12 Packages Matrix)"]
        Stryker --> MutGate["Quality Gate Enforcement (Break >= 95%)"]
    end

    subgraph CD ["Continuous Delivery (publish.yml)"]
        Tag["Release Tag v*.*.*"] --> VerifyGate["verify-mutation-gate.js"]
        VerifyGate --> Pack["dotnet pack (12 Packages)"]
        Pack --> Sigstore["Sigstore OIDC Provenance Attestation"]
        Sigstore --> NuGetPush["NuGet Trusted Publishing (OIDC)"]
    end
```

### Quality Metrics & Engineering Guarantees

- **100% Compiler Warnings as Errors**: Built with `TreatWarningsAsErrors=true` and `WarningLevel=5` across all target frameworks.
- **Trimming Analyzer Compliance**: Configured with `EnableTrimAnalyzer=true` to guarantee zero `IL2026` / `IL3050` warnings.
- **Stryker.NET Mutation Score $\ge 95\%$**: All 12 packages are validated against Stryker.NET mutation testing matrices.
- **Native AOT Smoke Testing**: `tests/EricksonLopez.DapperExtensions.AotSmokeTest` is compiled with `PublishAot=true` and executed in Linux CI environments.
- **Deterministic Assembly Signing**: Every published assembly is strong-named (`EricksonLopez.snk`) with a canonical public key.
- **Supply Chain Security**: Sigstore build provenance attestation via `actions/attest-build-provenance@4d101475d8b20a2381f78447822ac1eab6504dd8` (`v4.2.2`) and passwordless OIDC publishing via `NuGet/login@8d196754b4036150537f80ac539e15c2f1028841` (`v1.2.0`).

### Deterministic In-Memory Unit Testing

The test suite validates Unit of Work transactional lifecycles, automatic rollbacks, and Polly v8 resilience pipelines 100% in-memory without requiring external database daemons or network dependencies:

```csharp
using System.Data;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.UnitOfWork;
using Microsoft.Data.Sqlite;
using Xunit;

public sealed class UnitOfWorkLifecycleTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();
        await _connection.ExecuteAsync("CREATE TABLE audit_log (id INTEGER PRIMARY KEY, msg TEXT NOT NULL);");
    }

    public async Task DisposeAsync() => await _connection.DisposeAsync();

    [Fact]
    public async Task WithUnitOfWorkAsync_WhenExceptionThrown_RollsBackAutomatically()
    {
        var act = async () => await _connection.WithUnitOfWorkAsync(async (uow, ct) =>
        {
            await _connection.ExecuteAsync(
                "INSERT INTO audit_log (id, msg) VALUES (1, 'Transacted Message');",
                transaction: uow.Transaction);

            throw new InvalidOperationException("Simulated transient failure triggering abort");
        });

        await act.Should().ThrowAsync<InvalidOperationException>();

        // Verifies deterministic transaction rollback: table remains pristine
        var count = await _connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM audit_log;");
        count.Should().Be(0);
    }
}
```

---

## ⚡ Performance Benchmarks

> **Environment & Verified Run:** BenchmarkDotNet v0.15.8 on `.NET 10.0.14` (`10.0.1426.52326`, SDK `10.0.403`, `X64 RyuJIT x86-64-v4`, AMD Ryzen 7 9800X3D 4.70GHz, Windows 11 `10.0.26300.10251`, live PostgreSQL 16; **`21 / 21` measured entries, `0` `na_error`** in [`BenchmarkDotNet.Artifacts/results/`](https://github.com/ericksonlopezf/dotnet-dapper-extensions/tree/main/BenchmarkDotNet.Artifacts/results) — see [CI regression thresholds `baseline.json`](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/benchmarks/results/baseline.json)).

### Bulk Insertion: PostgreSQL `UNNEST` vs Row-by-Row

| Method | Entity Count | Mean Execution Time | Allocated Memory | Throughput Gain (vs Auto-Commit / Single Tx) | Memory Reduction |
|---|:---:|---:|---:|:---:|:---:|
| Row-by-Row `INSERT` (auto-commit) | 100 | 214.617 ms | 205.18 KB | Baseline (1.0x) | Baseline |
| Row-by-Row `INSERT` (single transaction) | 100 | 53.870 ms | 219.5 KB | 4.0x | — |
| **`UNNEST` BulkInsertAsync** | 100 | **2.485 ms** | **13.76 KB** | **86.4x / 21.7x faster** | **93.3% / 93.7% less** |
| Row-by-Row `INSERT` (auto-commit) | 1,000 | 2,139.216 ms | 1,859.56 KB | Baseline (1.0x) | Baseline |
| Row-by-Row `INSERT` (single transaction) | 1,000 | 485.657 ms | 1,860.25 KB | 4.4x | — |
| **`UNNEST` BulkInsertAsync** | 1,000 | **49.573 ms** | **98.13 KB** | **43.2x / 9.8x faster** | **94.7% less** |
| Row-by-Row `INSERT` (auto-commit) | 10,000 | 21,630.715 ms | 18,594.24 KB | Baseline (1.0x) | Baseline |
| Row-by-Row `INSERT` (single transaction) | 10,000 | 4,867.991 ms | 18,594.8 KB | 4.4x | — |
| **`UNNEST` BulkInsertAsync** | 10,000 | **73.084 ms** | **943.9 KB** | **296.0x / 66.6x faster** | **94.9% less** |

### Keyset (Cursor) vs Offset Pagination

| Pagination Strategy | Target Page / Scope | Mean Latency | Allocated Memory | Execution Plan Complexity |
|---|---|---:|---:|:---:|
| `QueryPagedAsync - 100 rows` | 100 rows (Offset) | 1.23 ms (`1,232.8 μs`) | 14.11 KB | Index / Offset Scan |
| `QueryPagedAsync - 1000 rows` | 1,000 rows (Offset) | 1.41 ms (`1,407.5 μs`) | 112.8 KB | Offset Scan |
| `QueryPagedAsync - Deep Offset (page 90)` | Deep Offset (page 90) | 1.48 ms (`1,479.8 μs`) | 14.1 KB | Scan + Discard ($O(N)$) |
| `QueryPagedMultipleAsync - 100 rows (1 round-trip)` | 100 rows (1 round-trip) | 0.78 ms (`778.3 μs`) | 13.68 KB | Multi-Grid Single Trip |
| **`QueryCursorPagedAsync - Deep Keyset (After 8900)`** | **Deep Keyset (`After 8900`)** | **0.55 ms (`554.6 μs`)** | **14.73 KB** | **Direct B-Tree Index Seek ($O(\log N)$)** |

> **Dataset Coverage Note (`21` total rows = `21` measured + `0` `na_error`):** All `21` benchmark rows across `BulkInsertBenchmarks` (`9`), `PagedQueryBenchmarks` (`5`), `TransactionBenchmarks` (`3`), and `JsonbBenchmarks` (`4`) are empirically measured on `.NET 10.0.14` against a live PostgreSQL 16 instance with zero `NA` failures. Actual numbers vary by hardware, network latency, and database server load.

### Type Handlers & Transaction Micro-Benchmarks

| Benchmark Method | Mean Latency | Allocated Memory | Optimization & Target |
|---|---:|---:|---|
| `WithUnitOfWorkAsync_Performance` | **3.70 ms** (`3.699 ms`) | 3.56 KB | End-to-end Unit of Work commit lifecycle |
| `RawNpgsqlTransaction_Performance` | 3.82 ms (`3.822 ms`) | 2.65 KB | Raw Npgsql transaction baseline |
| `ExecuteInTransactionAsync_Performance` | 4.15 ms (`4.150 ms`) | 3.16 KB | Explicit transaction execution scope |
| `JsonbTypeHandler_AotSerialize_Performance` | **74.17 ns** | 112 B | Reflection-free STJ source generator serialization |
| `JsonbTypeHandler_AotDeserialize_Performance` | **106.27 ns** | 64 B | Reflection-free STJ source generator deserialization |
| `JsonbTypeHandler_Serialize_Performance` | 89.98 ns | 112 B | Standard `JsonSerializer` serialization |
| `JsonbTypeHandler_Deserialize_Performance` | 123.92 ns | 64 B | Standard `JsonSerializer` deserialization |

---

## 🌐 Compatibility & Technical Matrix

### Target Framework & Native AOT Support

| Package | Target Framework | Native AOT | Trimmable | Notes |
|---|:---:|:---:|:---:|---|
| `EricksonLopez.DapperExtensions` | `net10.0` | ⚠️ Partial\* (`EX-AOT-PARTIAL`) | ✅ Trimmable | `[SqlEntity]` + `FromCompiled`/`QueryCompiled*` are AOT-safe; unannotated Dapper reflection fallbacks remain partial |
| `EricksonLopez.DapperExtensions.DependencyInjection` | `net10.0` | ✅ Full | ✅ Trimmable | `IServiceCollection` extensions |
| `EricksonLopez.DapperExtensions.HealthChecks` | `net10.0` | ✅ Full | ✅ Trimmable | ASP.NET Core `IHealthCheck` |
| `EricksonLopez.DapperExtensions.OpenTelemetry` | `net10.0` | ✅ Full | ✅ Trimmable | `ActivitySource` & `Meter` |
| `EricksonLopez.DapperExtensions.SourceGenerators` | `netstandard2.0` | ✅ Build Tool | ✅ Build Tool | Roslyn generator (`netstandard2.0`) |
| `EricksonLopez.DapperExtensions.Analyzers` | `netstandard2.0` | ✅ Build Tool | ✅ Build Tool | Roslyn analyzer `EL_DAP001` (`netstandard2.0`) |
| `EricksonLopez.DapperExtensions.PostgreSql` | `net10.0` | ✅ Full | ✅ Trimmable | Npgsql 10.x (10.0.3), `UNNEST` bulk |
| `EricksonLopez.DapperExtensions.SqlServer` | `net10.0` | ⚠️ Partial\* (`EX-AOT-PARTIAL`) | ✅ Trimmable | Microsoft.Data.SqlClient 7.x (7.1.0); upstream `SqlClient` / Dapper fallbacks |
| `EricksonLopez.DapperExtensions.MySql` | `net10.0` | ✅ Full | ✅ Trimmable | MySqlConnector 2.x (2.6.2) |
| `EricksonLopez.DapperExtensions.MariaDb` | `net10.0` | ✅ Full | ✅ Trimmable | MySqlConnector 2.x (2.6.2) |
| `EricksonLopez.DapperExtensions.Oracle` | `net10.0` | ⚠️ Partial\* (`EX-AOT-PARTIAL`) | ✅ Trimmable | Oracle.ManagedDataAccess.Core 23.x (23.26.401); upstream driver reflection |
| `EricksonLopez.DapperExtensions.Sqlite` | `net10.0` | ✅ Full | ✅ Trimmable | Microsoft.Data.Sqlite 10.x (10.0.15) |

\* *`EX-AOT-PARTIAL`: These assemblies enable `<IsAotCompatible>true</IsAotCompatible>` and `<EnableTrimAnalyzer>true</EnableTrimAnalyzer>`, and their `[SqlEntity]` source-generated `IDataReaderMapper<T>` / `FromCompiled` / `QueryCompiled*` paths are verified in `AotSmokeTest`. However, unannotated Dapper reflection fallbacks (`QueryAsync<T>`, `StreamAsync<T>` without `rowParser`) and upstream `Microsoft.Data.SqlClient` / `Oracle.ManagedDataAccess.Core` drivers contain reflection paths (`ILLink.Descriptors.xml` / `rd.xml` preserved).*

### Dialect Capability Matrix

| Feature | PostgreSQL | SQL Server | MySQL | MariaDB | Oracle | SQLite |
|---|:---:|:---:|:---:|:---:|:---:|:---:|
| **Bulk Strategy** | `UNNEST` Arrays | `SqlBulkCopy` | Multi-Row `VALUES` | Multi-Row `VALUES` | `INSERT ALL` | Parameter-Safe `VALUES` |
| **Optimal Bulk Batch Size** | 5,000 – 20,000 | 10,000 – 50,000 | 1,000 – 2,500 | 1,000 – 2,500 | 500 – 1,000 | 500 – 999 |
| **Savepoints Support** | ✅ `SAVEPOINT` | ✅ `SAVE TRANSACTION` | ✅ `SAVEPOINT` | ✅ `SAVEPOINT` | ✅ `SAVEPOINT` | ✅ `SAVEPOINT` |
| **Keyset (Cursor) Pagination** | ✅ Supported | ✅ Supported | ✅ Supported | ✅ Supported | ✅ Supported | ✅ Supported |
| **JSON/JSONB Type Handler** | ✅ JSONB | ✅ JSON | ✅ JSON | ✅ JSON | ✅ JSON | ✅ JSON |
| **Health Check Dialect Probe** | `SELECT 1;` | `SELECT 1;` | `SELECT 1;` | `SELECT 1;` | `SELECT 1 FROM DUAL;` | `SELECT 1;` |
| **Transient Error Detector** | `NpgsqlException` | `SqlException` | `MySqlException` | `MySqlException` | `OracleException` | `SqliteException` |

---

> **Target Framework & Lifecycle Policy**: Pure `.NET 10` (`net10.0` Modern LTS) runtime floor with zero legacy polyfills and 100% Native AOT & trimming compliance — alongside `.NET Standard 2.0` (`netstandard2.0`) exclusively for Roslyn analyzers and incremental source generators.

## 🏛️ Architecture & Design Principles

```mermaid
flowchart TD
    App["Application / Web API / Worker Service"] --> DI["Dependency Injection Layer (EricksonLopez.DapperExtensions.DependencyInjection)"]
    DI --> Core["Core Library Layer (EricksonLopez.DapperExtensions)"]
    
    subgraph CoreComponents ["Core Abstractions & Runtime"]
        UoW["Unit of Work & Savepoints (IUnitOfWork / ISavepoint)"]
        Resilience["Polly v8 Resilience Pipelines (SqlResilienceDefaults / Extensions)"]
        TypeHandlers["Type Handler Subsystem (DateOnly / TimeOnly / Enums)"]
        MultiMap["Native AOT Multi-Map (MultiMapBuilder / [SqlEntity])"]
    end
    
    Core --> CoreComponents
    
    subgraph Dialects ["Dialect-Native Infrastructure Providers"]
        PG["PostgreSql Provider (UNNEST Bulk / JSONB / Keyset)"]
        MSSQL["SqlServer Provider (SqlBulkCopy / JSON / Keyset)"]
        MySQL["MySql & MariaDb Providers (Multi-Row VALUES / Keyset)"]
        Oracle["Oracle Provider (INSERT ALL / Keyset)"]
        Sqlite["Sqlite Provider (Bounded Batch / Keyset)"]
    end
    
    CoreComponents --> Dialects
    
    subgraph ObservabilityHealth ["Enterprise Cross-Cutting"]
        OTel["OpenTelemetry Instrumentation (ActivitySource & Metrics Meter)"]
        HC["HealthChecks Subsystem (Dialect Probes & Latency Metrics)"]
    end
    
    CoreComponents --> ObservabilityHealth
    Dialects --> DB[("Relational Databases (PostgreSQL / SQL Server / MySQL / MariaDB / Oracle / SQLite)")]
```

### Transactional Execution Lifecycle

```mermaid
sequenceDiagram
    autonumber
    actor Caller as Service / Command Handler
    participant DI as DI Container
    participant Res as Polly v8 Resilience Pipeline
    participant UoW as IUnitOfWork Scope
    participant Interceptor as OpenTelemetry
    participant DB as Database Engine

    Caller->>DI: "Resolve IDbConnection / Detectors"
    Caller->>Res: "ExecuteAsync(action, ct) (ADR-016)"
    activate Res
    Res->>UoW: "connection.BeginUnitOfWorkAsync(ct)"
    activate UoW
    
    UoW->>DB: "Open Connection & BEGIN Transaction"
    
    loop Domain Operations
        Caller->>Interceptor: "ExecuteWithTelemetryAsync / QueryWithTelemetryAsync (optional)"
        Interceptor->>DB: "SQL Command with Transaction & CancellationToken"
        DB-->>Caller: "Result Set / Rows Affected"
    end

    alt Transient Error in Sub-Operation (ADR-014)
        Caller->>UoW: "CreateSavepointAsync(SP_OP)"
        UoW->>DB: "SAVEPOINT SP_OP"
        UoW-->>Caller: "ISavepoint savepoint"
        Caller->>DB: "Attempt Transient-Prone SQL"
        DB-->>Caller: "Transient Failure (Deadlock / Lock Timeout)"
        Caller->>savepoint: "RollbackAsync()"
        savepoint->>DB: "ROLLBACK TO SAVEPOINT SP_OP"
        Caller->>DB: "Retry Operation inside Savepoint"
    end

    Caller->>UoW: "CommitAsync(ct)"
    UoW->>DB: "COMMIT Transaction"
    deactivate UoW
    deactivate Res
    UoW->>DB: "Dispose Transaction & Close Owned Connection"
```

### Unit of Work & Savepoint State Lifecycle

```mermaid
stateDiagram-v2
    [*] --> Active : "connection.BeginUnitOfWorkAsync()"

    state Active {
        [*] --> ExecutingOperations : Open Connection & Transaction
        ExecutingOperations --> ExecutingOperations : ExecuteAsync / QueryAsync / BulkInsertAsync
        ExecutingOperations --> InSavepoint : "CreateSavepointAsync(savepointName)"

        state InSavepoint {
            [*] --> SubOperation : Execute SQL in Savepoint Scope
            SubOperation --> SavepointReleased : "Savepoint.ReleaseAsync()"
            SubOperation --> SavepointRolledBack : "Savepoint.RollbackAsync() (Transient Exception)"
            SavepointRolledBack --> SubOperation : "Retry within Savepoint (ADR-014)"
        }

        SavepointReleased --> ExecutingOperations
    }

    Active --> Committing : "uow.CommitAsync(ct)"
    Committing --> Committed : Database COMMIT OK
    Committed --> Disposed : "await uow.DisposeAsync()"

    Active --> RollingBack : "uow.RollbackAsync() / Exception / Dispose Without Commit"
    RollingBack --> RolledBack : Deterministic ROLLBACK
    RolledBack --> Disposed : "await uow.DisposeAsync()"

    Disposed --> [*]
```

### Core Architectural Invariants

1. **Dialect Segregation ([ADR-001](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-001-multi-provider-architecture-and-dialect-isolation.md))**: Every database driver is isolated in its own package. No unneeded ADO.NET client drivers are forced into consuming applications.
2. **Resilience Boundary Scope ([ADR-016](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-016-resilience-pipeline-scope-wrap-unit-of-work.md))**: Polly resilience pipelines must encapsulate the *entire* Unit of Work, never retrying individual ADO.NET commands inside an active transaction.
3. **Savepoint-Aware Retry ([ADR-014](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-014-savepoint-aware-resilience-retry.md))**: Partial transient failures within active transactions use named `ISavepoint` blocks to prevent database transaction poisoning.
4. **Zero-Reflection in Native AOT ([ADR-006](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-006-native-aot-and-trimming-compliance-enforcement.md), [ADR-013](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-013-source-generator-for-aot-datareader-mapper.md))**: High-throughput entity hydration is generated at compile time via Roslyn Incremental Generators (`[SqlEntity]`).
5. **No Full ORM / Change Tracker Invariant ([REJECT-011](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/reject-011-custom-expression-tree-interpreters-in-dapper.md))**: Strictly avoids in-memory change tracking, dynamic expression tree visitors, or abstraction layers over raw SQL.

### Architectural Boundaries & Non-Goals

- **What `EricksonLopez.DapperExtensions` Guarantees**: Managed raw-SQL infrastructure—async `IUnitOfWork` & `ISavepoint` lifecycles, Polly v8 transient fault resilience, dialect-native bulk ingestion (`UNNEST`, `SqlBulkCopy`, multi-row batching), keyset/counted pagination, `MultiMapBuilder<T>`, `[SqlEntity]` source-generated AOT mappers, and OpenTelemetry/health check probes.
- **Explicit Non-Goals (Delegated Elsewhere)**: Fluent AST SQL query building and LINQ-to-SQL expression transpilation (delegated to `EricksonLopez.SqlBuilder` per [ADR-018](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-018-architectural-boundary-and-coexistence-with-sql-builder.md)), full ORM change tracking ([REJECT-011](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/reject-011-custom-expression-tree-interpreters-in-dapper.md)), and transactional outbox persistence/relay (delegated to `EricksonLopez.Outbox`).

---

## 🛡️ Best Practices & Anti-Patterns

| Scenario | ❌ Anti-Pattern | ✅ Recommended Practice |
|---|---|---|
| **Transaction Resilience** | Retrying individual SQL commands inside an open transaction | Wrap the entire Unit of Work within the Polly resilience pipeline ([ADR-016](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-016-resilience-pipeline-scope-wrap-unit-of-work.md)) |
| **Partial Step Retries** | Catching exceptions inside a transaction without savepoints | Use `uow.ExecuteInSavepointWithRetryAsync` ([ADR-014](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-014-savepoint-aware-resilience-retry.md)) |
| **High-Volume Pagination** | Using `OFFSET 50000` on large tables ($O(N)$ full table scanning) | Use `QueryCursorPagedAsync<T>` keyset pagination ($O(\log N)$ index seek) |
| **Bulk Ingestion** | Iterating with row-by-row `connection.ExecuteAsync` in a loop | Use dialect bulk streaming (`BulkParameters` / `BulkDataTableBuilder`) |
| **Native AOT Hydration** | Relying on runtime reflection mapping in AOT published binaries | Annotate entities with `[SqlEntity]` and use Source Generator mappers |
| **Cancellation Handling** | Omitting `CancellationToken` in async query calls | Forward ambient `CancellationToken` to avoid connection pool exhaustion |
| **Transaction Lifecycle** | Manually managing `IDbTransaction` without try/catch rollback | Use `WithUnitOfWorkAsync` for deterministic async rollback and disposal |

---

## ⚠️ Troubleshooting & Common Pitfalls

> [!CAUTION]
> Always verify database driver connection strings, pooling options, and dialect error detectors during application bootstrapping.

### 1. PostgreSQL: `25P02: current transaction is aborted, commands ignored until end of transaction block`
- **Root Cause:** A previous SQL command threw an error inside the active PostgreSQL transaction. PostgreSQL marks the entire transaction block as aborted; subsequent commands fail immediately with `25P02`.
- **Remedy:** Do not retry commands inside an open transaction block. Wrap the entire Unit of Work inside the Polly resilience pipeline ([ADR-016](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/docs/adr/adr-016-resilience-pipeline-scope-wrap-unit-of-work.md)), or use savepoint-isolated retry:
```csharp
await uow.ExecuteInSavepointWithRetryAsync(
    pipeline: pipeline,
    operation: async (u, ct) => await connection.ExecuteAsync(sql, param, u.Transaction),
    savepointName: "SP_SAFE_STEP");
```

### 2. SQL Server: `Error 1205: Transaction was deadlocked on lock resources with another process`
- **Root Cause:** Concurrency conflict where two transactions hold exclusive locks on resources requested by each other.
- **Remedy:** Register `SqlServerTransientErrorDetector` and execute the Unit of Work through `SqlResilienceDefaults.ForSqlServer()`. The pipeline catches Error 1205 and retries the entire transaction with exponential jitter backoff.

### 3. SQLite: `SQLite Error 5: 'database is locked'` or `SQLite Error 6: 'database table is locked'`
- **Root Cause:** SQLite default journal mode does not permit concurrent write transactions across multiple connection handles.
- **Remedy:** Enable Write-Ahead Logging (WAL) mode (`PRAGMA journal_mode = WAL;`) and register `SqliteTransientErrorDetector`.

### 4. Native AOT Trimming: `Warning IL2026: Using member which has 'RequiresUnreferencedCodeAttribute'`
- **Root Cause:** Un-annotated domain entity classes falling back to Dapper's runtime reflection mapping.
- **Remedy:** Decorate domain classes with `[SqlEntity]` to trigger compile-time source generation of `IDataReaderMapper<T>`, and supply `JsonSerializerContext` to JSON type handlers.

### 5. Missing `DateOnly` / `TimeOnly` Type Handlers (`InvalidCastException`)
- **Root Cause:** Executing queries reading `date` / `time` columns without registering Dapper BCL type handlers.
- **Remedy:** Call `builder.Services.AddDapperExtensions()` in `Program.cs` or invoke `DapperTypeHandlerRegistrar.RegisterStandardHandlers()` explicitly at startup.

---

## 🌐 Part of the EricksonLopez Ecosystem

**EricksonLopez.DapperExtensions** is part of the standardized, high-performance .NET enterprise library suite:

- 🧱 [**EricksonLopez.SharedKernel**](https://github.com/ericksonlopezf/dotnet-shared-kernel) — Domain Primitives, Specifications, and Domain Events.
- ⚡ [**EricksonLopez.Result**](https://github.com/ericksonlopezf/dotnet-result) — High-Performance Struct-Based Result Pattern & Railway-Oriented Programming.
- 🔍 [**EricksonLopez.Specification**](https://github.com/ericksonlopezf/dotnet-specification) — Composable AOT-First Specification Pattern.
- 📜 [**EricksonLopez.Pagination**](https://github.com/ericksonlopezf/dotnet-pagination) — Counted & Keyset (Cursor) Pagination Primitives.
- 🛡️ [**EricksonLopez.Resilience**](https://github.com/ericksonlopezf/dotnet-resilience) — Enterprise Resilience Abstractions & Polly v8 Adapters.
- 🏗️ [**EricksonLopez.SqlBuilder**](https://github.com/ericksonlopezf/dotnet-sql-builder) — Strongly Typed Zero-Allocation SQL Query Builders.
- 📬 [**EricksonLopez.Outbox**](https://github.com/ericksonlopezf/dotnet-outbox) — Guaranteed At-Least-Once Transactional Outbox Pattern.
- 🔑 [**EricksonLopez.Idempotency**](https://github.com/ericksonlopezf/dotnet-idempotency) — Distributed Idempotent Request Execution.
- 💳 [**EricksonLopez.Transaction**](https://github.com/ericksonlopezf/dotnet-transaction) — Managed Database Transaction Coordination.
- 📡 [**EricksonLopez.Mediator**](https://github.com/ericksonlopezf/dotnet-mediator) — Zero-Allocation Struct-Based CQRS Mediator.
- 🔒 [**EricksonLopez.Concurrency**](https://github.com/ericksonlopezf/dotnet-concurrency) — Optimistic Concurrency Control & Checked Transitions.
- 🏢 [**EricksonLopez.MultiTenancy**](https://github.com/ericksonlopezf/dotnet-multitenancy) — Multi-Tenant Isolation & PostgreSQL RLS Integration.

---

## 🤝 Contributing

We welcome community contributions, bug reports, and performance optimizations.

### Local Development Setup

1. **Prerequisites:**
   - [.NET SDK 10.0](https://dotnet.microsoft.com/download/dotnet/10.0)
   - Docker / Podman (for running Testcontainers integration tests)

2. **Clone & Build:**
```bash
git clone https://github.com/ericksonlopezf/dotnet-dapper-extensions.git
cd dotnet-dapper-extensions
dotnet restore
dotnet build --configuration Release
```

3. **Run Unit & Integration Tests:**
```bash
# Run fast deterministic unit tests (default .runsettings filter)
dotnet test --configuration Release

# Run containerized Testcontainers integration suites (requires Docker Engine)
dotnet test --configuration Release -- RunConfiguration.TestCaseFilter="Category=Integration"
```

4. **Run Benchmark Suite:**
```bash
dotnet run --project benchmarks/EricksonLopez.DapperExtensions.PostgreSql.Benchmarks --configuration Release
```

5. **Run Stryker Mutation Testing:**
```bash
dotnet tool restore
dotnet stryker --config-file stryker-config.json
```

For full contributing guidelines, coding conventions, and architectural rules, see [CONTRIBUTING.md](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/CONTRIBUTING.md) and [CODE_OF_CONDUCT.md](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/CODE_OF_CONDUCT.md).

---

## 📄 License

Distributed under the [MIT License](https://github.com/ericksonlopezf/dotnet-dapper-extensions/blob/main/LICENSE). Copyright © 2026 Erickson Lopez.
