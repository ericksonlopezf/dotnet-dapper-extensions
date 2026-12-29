# Migration Guide: v2.0.0 to v3.0.0

This guide covers breaking changes, dependency alignments, and packaging changes when upgrading **EricksonLopez.DapperExtensions** from **2.0.0** to **3.0.0**.

> **General Dapper / EF Core Onboarding**: See [Migration Guide](migration-guide.md) for incremental adoption patterns from vanilla Dapper or Entity Framework Core.

---

## 1. Dependency Upgrades

Version `3.0.0` aligns all upstream ecosystem contracts on their `3.0.0` major releases:

| Package | Previous (`v2.0.0`) | Updated (`v3.0.0`) |
|---|---|---|
| `EricksonLopez.Pagination` / `.Abstractions` | `2.0.0` | `3.0.0` |
| `EricksonLopez.SqlBuilder` / `.Abstractions` | `2.0.0` | `3.0.0` |
| `EricksonLopez.Resilience` / `.Abstractions` / `.Polly` | `2.0.0` | `3.0.0` |

Recompile consuming applications against `3.0.0` across all referenced `EricksonLopez.*` packages to avoid `NU1109` version conflicts or binary mismatches.

---

## 2. Breaking Changes

### BC-010: Pure `.NET 10 LTS` (`net10.0`) Runtime Baseline
- **Affected**: All 10 runtime packages (`DapperExtensions`, `DependencyInjection`, `HealthChecks`, `OpenTelemetry`, `PostgreSql`, `SqlServer`, `MySql`, `MariaDb`, `Oracle`, `Sqlite`).
- **Change**: Consolidated all runtime packages exclusively onto `.NET 10.0 LTS` (`net10.0`) with C# 14, dropping `net8.0` and `net9.0` target frameworks, while preserving `netstandard2.0` exclusively on `EricksonLopez.DapperExtensions.Analyzers` and `EricksonLopez.DapperExtensions.SourceGenerators` for Roslyn compiler and IDE host compatibility.
- **Migration**: Upgrade consuming runtime applications to `<TargetFramework>net10.0</TargetFramework>`.

### BC-011: Upstream Ecosystem `3.0.0` Major Dependency Upgrades
- **Affected**: `EricksonLopez.DapperExtensions` (`Resilience.Abstractions`, `Resilience.Polly`, `SqlBuilder.Abstractions`, `Pagination.Abstractions`) and all 6 dialect packages (`Pagination`, `Pagination.Abstractions`).
- **Change**: Upgrades upstream ecosystem dependencies from `2.0.0` to `3.0.0`. `IResiliencePipeline` now inherits `IDisposable` and `IAsyncDisposable`, `SqlResult` targets `SqlBuilder.Abstractions` `3.0.0`, and `CursorPaginationParameters` enforces mutual exclusion between forward (`First`/`After`) and backward (`Last`/`Before`) fields.
- **Migration**: Upgrade upstream `EricksonLopez.*` references to `3.0.0`, recompile consumers, and ensure cursor requests supply either forward (`First`/`After`) or backward (`Last`/`Before`) bounds, never both.

### BC-012: `CancellationToken` on `PagedQueryExtensions` and Natural Ascending Backward Cursor Order
- **Affected**: `PagedQueryExtensions` across all six dialect packages (`PostgreSql`, `SqlServer`, `MySql`, `MariaDb`, `Oracle`, `Sqlite`).
- **Change**: Appended `CancellationToken cancellationToken = default` to `QueryPagedAsync`, `QueryPagedMultipleAsync`, and `QueryCursorPagedAsync` (removing the prior parameterless-token signatures, requiring recompilation). Backward keyset pages (`Before` cursor / `Last`) now return items in natural ascending page order rather than descending SQL fetch order.
- **Migration**: Recompile against `3.0.0` and remove any manual `.Reverse()` workarounds applied to backward cursor results.

### BC-013: Strict Dialect Cursor Column Grammar and Top-Level `ORDER BY` Rejection in `QueryCursorPagedAsync`
- **Affected**: `PagedQueryExtensions.QueryCursorPagedAsync` across all six dialect packages.
- **Change**: Replaces the permissive `^[a-zA-Z0-9_\[\]\""\.]+$` regex with dialect-accurate `IsValidColumnName` validation (1 or 2 dot segments `[table.]column`, dialect-specific quoting, no `\0`) and rejects base SQL containing a top-level `ORDER BY` clause with `ArgumentException`.
- **Migration**: Pass valid dialect-quoted or unquoted `[table.]column` identifiers and omit top-level `ORDER BY` clauses from base queries passed to `QueryCursorPagedAsync`.

### BC-014: Strict SQL Identifier Validation and Duplicate Column Guard in `BulkBuilder<T>`
- **Affected**: `BulkBuilder<T>.Table(string)` and `BulkBuilder<T>.Column(string, ...)` across `MySql`, `MariaDb`, `Oracle`, and `Sqlite`.
- **Change**: Enforces segment validation rejecting null characters (`\0`), empty dot segments (`"schema..table"`), identifiers with more than two dot-separated parts (`"a.b.c"`), trailing whitespace in MySQL/MariaDB identifiers, and duplicate column mappings (case-insensitive, quote-normalized). Multi-row `INSERT` batches are automatically chunked within dialect parameter limits.
- **Migration**: Supply clean `[schema.]table` identifiers and unique column mappings.

### BC-015: Fail-Fast UNNEST Guards in PostgreSQL `BulkParameters<T>` and `BulkExtensions`
- **Affected**: `EricksonLopez.DapperExtensions.PostgreSql.Bulk.BulkParameters<T>` and `BulkExtensions`.
- **Change**: `BulkParameters<T>.Add` rejects `\0` in parameter names, multidimensional/nested arrays (`NpgsqlDbType.Array` or non-`byte[]` arrays), and duplicate normalized parameter names (`@Ids` vs `Ids`). `BulkExtensions` rejects `null` `NpgsqlParameter` elements and mismatched UNNEST array lengths with `ArgumentException`.
- **Migration**: Ensure all UNNEST parameter names are unique, serialize nested collections as JSONB, and verify all array columns share identical length.

### BC-016: SQL Server `BulkExtensions` and `BulkDataTableBuilder<T>` Validation Guards
- **Affected**: `EricksonLopez.DapperExtensions.SqlServer.Bulk.BulkExtensions` and `BulkDataTableBuilder<T>`.
- **Change**: Rejects non-`SqlTransaction` `DbTransaction` instances with `ArgumentException` (instead of silently downgrading to `null`), validates 1-to-3-part T-SQL destination table identifiers, rejects negative `batchSize` or `bulkCopyTimeout`, and rejects `\0` or duplicate column names in `BulkDataTableBuilder<T>`.
- **Migration**: Pass genuine `SqlTransaction` instances, valid T-SQL table names, non-negative timeouts/batch sizes, and unique column names.

### BC-017: `[RequiresDynamicCode]` (`IL3050`) Added to Parameterless JSON Type Handlers and Registrars
- **Affected**: `JsonbTypeHandler<T>` / `NpgsqlTypeHandlerRegistrar` (`PostgreSql`) and `JsonTypeHandler<T>` / `*TypeHandlerRegistrar` (`SqlServer`, `MySql`, `MariaDb`, `Oracle`, `Sqlite`).
- **Change**: Parameterless constructors and `RegisterJson*Handler<T>()` methods now declare `[RequiresDynamicCode]` alongside `[RequiresUnreferencedCode]`, emitting `IL3050` in `<PublishAot>true</PublishAot>` builds.
- **Migration**: Pass a source-generated `JsonTypeInfo<T>` from a `JsonSerializerContext` to `new JsonTypeHandler<T>(jsonTypeInfo)` / `RegisterJsonHandler<T>(jsonTypeInfo)` (or `JsonbTypeHandler<T>` / `RegisterJsonbHandler<T>`).

### BC-018: `[DynamicallyAccessedMembers]` Constraints on `MultiMapBuilder` and `DapperStreamingExtensions`
- **Affected**: `MultiMapBuilder<TReturn>`, `MultiMapBuilder<TReturn>.Map<T>`, and `DapperStreamingExtensions.StreamAsync<T>`.
- **Change**: Generic entity type parameters `TReturn` and `T` require `[DynamicallyAccessedMembers]` (`PublicMethods | PublicParameterlessConstructor | PublicProperties | PublicConstructors` and `PublicFields` on streaming), triggering `IL2091` if wrapped in unannotated generic helper methods under `EnableTrimAnalyzer=true`.
- **Migration**: Propagate matching `[DynamicallyAccessedMembers]` attributes onto custom generic repository wrappers calling `MultiMapBuilder<TReturn>` or `StreamAsync<T>`.

### BC-019: `UnitOfWork` and `SavepointResilienceExtensions` Savepoint Regex, State Guards, and Connection Ownership
- **Affected**: `UnitOfWork` and `SavepointResilienceExtensions` (`EricksonLopez.DapperExtensions`).
- **Change**:
  - `CreateSavepointAsync`, `RollbackToSavepointAsync`, `ReleaseSavepointAsync`, and `ExecuteInSavepointWithRetryAsync` require savepoint identifiers matching `\A[a-zA-Z_][a-zA-Z0-9_]*\z`, throwing `ArgumentException` otherwise.
  - Calling `CommitAsync` after `RollbackAsync` (or vice versa, or invoking savepoint methods after completion) throws `InvalidOperationException`.
  - Connections opened internally by `BeginUnitOfWorkAsync` are deterministically closed on `UnitOfWork.DisposeAsync()` (or if `BeginTransactionAsync` fails).
- **Migration**: Use valid alphanumeric/underscore savepoint names starting with a letter or underscore, never reuse completed units of work, and open connections prior to `BeginUnitOfWorkAsync` if they must outlive the unit of work.

### BC-020: Strict Type Handler Parsing in `DateOnlyTypeHandler`, `TimeOnlyTypeHandler`, and `StringEnumTypeHandler<TEnum>`
- **Affected**: `DateOnlyTypeHandler`, `TimeOnlyTypeHandler`, and `StringEnumTypeHandler<TEnum>` (`EricksonLopez.DapperExtensions.TypeHandlers`).
- **Change**: `DateOnlyTypeHandler.Parse` and `TimeOnlyTypeHandler.Parse` throw `ArgumentNullException` on `null` and `ArgumentException` on `DBNull`. `StringEnumTypeHandler<TEnum>.Parse` rejects undefined enum strings/numbers and undefined `[Flags]` numeric values with `ArgumentException`.
- **Migration**: Use nullable `DateOnly?`/`TimeOnly?` properties for nullable database columns and ensure stored enum values correspond to defined members or valid named `[Flags]` combinations.

### BC-021: Strict `DbException` and `OperationCanceledException` Filtering in `ISqlTransientErrorDetector`
- **Affected**: `PostgreSqlTransientErrorDetector`, `SqlServerTransientErrorDetector`, `MySqlTransientErrorDetector`, `OracleTransientErrorDetector`, and `SqliteTransientErrorDetector`.
- **Change**: `IsTransient(Exception)` unconditionally returns `false` for `OperationCanceledException`, skips message fallback when a `DbException` carries an authoritative non-transient provider error code/`SqlState`, removes `"database disk image is malformed"` from SQLite transient patterns, and stops matching arbitrary non-`DbException` subclasses by message text.
- **Migration**: Wrap custom test exceptions in `DbException` (with appropriate provider error codes/`SqlState`) or `TimeoutException` rather than throwing `InvalidOperationException` with transient-looking message text.

### BC-022: `OpenTelemetryDbConnectionExtensions` Honors `CaptureSqlStatements` / `MaxStatementLength` and `DapperDiagnostics.Version = "3.0.0"`
- **Affected**: `EricksonLopez.DapperExtensions.OpenTelemetry` (`OpenTelemetryDbConnectionExtensions`, `DapperDiagnostics`).
- **Change**: `StartActivity` consults `DapperDiagnostics.Options.CaptureSqlStatements` and truncates statements at `MaxStatementLength` (`4096` default), `DapperDiagnostics.Version` constant changed from `"2.0.0"` to `"3.0.0"`, and spans are only allocated when `ActivitySource.HasListeners()` is true.
- **Migration**: Set `opts.CaptureSqlStatements = false` or adjust `opts.MaxStatementLength` via `AddDapperOpenTelemetry` where SQL text redaction or extended truncation limits are required, and recompile consumers reading `DapperDiagnostics.Version`.

### BC-023: `EricksonLopez.DapperExtensions.SourceGenerators` `PKV006` Packaging Layout and `EL_DAP002` Error
- **Affected**: `EricksonLopez.DapperExtensions.SourceGenerators`.
- **Change**: Ships strictly as a Roslyn analyzer/generator package (`analyzers/dotnet/cs`) with `IncludeBuildOutput=false`, eliminating the empty `lib/netstandard2.0` payload (`PKV006`), upgrades `Microsoft.CodeAnalysis.CSharp` to `5.9.0`, and emits `EL_DAP002` (`DiagnosticSeverity.Error`) when `[SqlEntity]` decorates non-partial, abstract, or static types.
- **Migration**: Ensure all `[SqlEntity]` types and their enclosing types are declared `partial`, non-abstract, and non-static, and reference the package with `OutputItemType="Analyzer" ReferenceOutputAssembly="false"` when adding via `PackageReference` if suppressing transitive assembly references.

### BC-024: `DapperHealthCheckOptions` Eager Validation Guards
- **Affected**: `DapperHealthCheck` and `DapperHealthChecksBuilderExtensions` (`EricksonLopez.DapperExtensions.HealthChecks`).
- **Change**: Validates `DapperHealthCheckOptions` eagerly at registration and construction, throwing `ArgumentException` for empty/whitespace `CommandText` and `ArgumentOutOfRangeException` for negative `DegradedThreshold` or non-positive `Timeout` (unless `Timeout.InfiniteTimeSpan`).
- **Migration**: Configure positive `Timeout` (or `Timeout.InfiniteTimeSpan`), non-negative `DegradedThreshold`, and non-whitespace `CommandText`.

---

## 3. New Capabilities in v3.0.0

- **`EricksonLopez.DapperExtensions.Analyzers` (`EL_DAP001`)**: Compile-time analyzer blocking `dynamic` Dapper query materialization for Native AOT safety.
- **Native AOT JSON Handlers & Streaming**: Added `JsonTypeInfo<T>` overloads across all six dialect registrars, `StreamAsync<T>(IDbConnection, SqlResult, ...)`, `MultiMapBuilder<TReturn>.FromCompiled(SqlResult)`, and `QueryCompiled*` execution methods.
- **MariaDB & PostgreSQL Security Parity**: Added `ForMariaDb*` pipelines in `SqlResilienceDefaults`, `DapperServiceKeys`, `AddMariaDbDapperHealthCheck`, `PostgreSqlConnectionOptions` (`RejectSuperuserUsername = true`), and `BulkExtensions.BulkInsertAsync(..., SqlBulkCopyOptions)` in SQL Server.
- **Observability Seniority Note (ADR-060)**: When using PostgreSQL exclusively, native `Npgsql.OpenTelemetry` and `AspNetCore.HealthChecks.NpgSql` adapters are preferred for wire-level Npgsql telemetry; `EricksonLopez.DapperExtensions.OpenTelemetry` and `HealthChecks` remain supported cross-dialect abstractions across all six relational providers.
