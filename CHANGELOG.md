# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [3.0.0] - 2026-12-29
### Breaking Changes
- **BC-010: Pure `.NET 10 LTS` (`net10.0`) Runtime Target Framework Floor**
  - **Component**: All 10 runtime packages (`EricksonLopez.DapperExtensions`, `DependencyInjection`, `HealthChecks`, `OpenTelemetry`, `PostgreSql`, `SqlServer`, `MySql`, `MariaDb`, `Oracle`, `Sqlite`) (`Directory.Build.props:4`)
  - **Previous State**: Runtime packages multi-targeted `net8.0;net9.0;net10.0` (verified in the `2.0.0` NuGet `.nupkg` `lib/` folders).
  - **Current State**: Runtime packages target `net10.0` exclusively with C# 14, dropping `net8.0` and `net9.0` targets while retaining `netstandard2.0` strictly on `EricksonLopez.DapperExtensions.Analyzers` and `EricksonLopez.DapperExtensions.SourceGenerators` for Roslyn compiler host compatibility.
  - **Impact**: Projects targeting `net8.0` or `net9.0` fail NuGet restore (`NU1202`) when upgrading to `3.0.0`.
  - **Migration**: Upgrade consuming runtime applications and libraries to `<TargetFramework>net10.0</TargetFramework>`.
    ```xml
    <!-- Before -->
    <TargetFrameworks>net8.0;net9.0;net10.0</TargetFrameworks>

    <!-- After -->
    <TargetFramework>net10.0</TargetFramework>
    ```

- **BC-011: Upstream Ecosystem `3.0.0` Major Dependency Upgrades (`Resilience`, `SqlBuilder`, `Pagination`)**
  - **Component**: `Directory.Packages.props:20-26`, `EricksonLopez.DapperExtensions`, and all 6 dialect packages (`PostgreSql`, `SqlServer`, `MySql`, `MariaDb`, `Oracle`, `Sqlite`)
  - **Previous State**: Packages referenced `EricksonLopez.Resilience.Abstractions` `2.0.0`, `EricksonLopez.Resilience.Polly` `2.0.0`, `EricksonLopez.SqlBuilder.Abstractions` `2.0.0`, `EricksonLopez.Pagination.Abstractions` `2.0.0`, and `EricksonLopez.Pagination` `2.0.0`.
  - **Current State**: Upgrades all upstream ecosystem references to `3.0.0`. `IResiliencePipeline` (`EricksonLopez.Resilience.Abstractions` `3.0.0`) inherits `IDisposable` and `IAsyncDisposable`, `SqlResult` targets `EricksonLopez.SqlBuilder.Abstractions` `3.0.0`, and `CursorPaginationParameters` (`EricksonLopez.Pagination.Abstractions` `3.0.0`) enforces mutual exclusion between forward (`First`/`After`) and backward (`Last`/`Before`) bounds.
  - **Impact**: Binary and compile-time breaking propagation (`NU1109`, `MissingMethodException`, `CS0535` on custom `IResiliencePipeline` implementations, and `ArgumentException` when mixing `First`/`After` with `Last`/`Before` in cursor queries).
  - **Migration**: Upgrade all `EricksonLopez.*` dependencies to `3.0.0`, implement `Dispose`/`DisposeAsync` on any custom `IResiliencePipeline`, and pass either forward or backward cursor parameters exclusively.
    ```csharp
    // Before (Mixed forward and backward cursor parameters)
    using EricksonLopez.Pagination.Abstractions;

    var parameters = new CursorPaginationParameters { First = 20, Before = "cursor_10" };

    // After (Mutually exclusive forward or backward cursor parameters in 3.0.0)
    using EricksonLopez.Pagination.Abstractions;

    var parameters = new CursorPaginationParameters { Last = 20, Before = "cursor_10" };
    ```

- **BC-012: `CancellationToken` Added to All `PagedQueryExtensions` Overloads and Backward Cursor Ordering Normalized**
  - **Component**: `PagedQueryExtensions` across all 6 dialect packages (`src/EricksonLopez.DapperExtensions.PostgreSql/Pagination/PagedQueryExtensions.cs:40-333`, and symmetric `SqlServer`, `MySql`, `MariaDb`, `Oracle`, `Sqlite` providers)
  - **Previous State**: `QueryPagedAsync`, `QueryPagedMultipleAsync`, and `QueryCursorPagedAsync` omitted a `CancellationToken` parameter, and backward keyset pagination returned rows in `DESC` SQL order rather than natural ascending page order.
  - **Current State**: Appends `CancellationToken cancellationToken = default` to all pagination extension signatures (removing the prior overloads), detects backward mode on `Before` even when `Last` is omitted, reads counts as `long`, and reverses backward cursor pages in-memory before constructing `CursorPagedList<T>`.
  - **Impact**: Binary breaking change (`MissingMethodException`) for precompiled assemblies calling `PagedQueryExtensions` without recompilation, and behavioral change for callers that manually reversed `Before`-cursor results.
  - **Migration**: Recompile consumers against `3.0.0`, forward `CancellationToken`, and remove manual `.Reverse()` workarounds on backward cursor pages.
    ```csharp
    // Before
    using EricksonLopez.DapperExtensions.PostgreSql.Pagination;
    using EricksonLopez.Pagination.Abstractions;

    var page = await connection.QueryCursorPagedAsync<Order>(sql, "id", beforeParams, o => o.Id.ToString());
    var ordered = page.Reverse().ToList();

    // After
    using System.Threading;
    using EricksonLopez.DapperExtensions.PostgreSql.Pagination;
    using EricksonLopez.Pagination.Abstractions;

    var page = await connection.QueryCursorPagedAsync<Order>(sql, "id", beforeParams, o => o.Id.ToString(), cancellationToken: ct);
    var ordered = page;
    ```

- **BC-013: Strict Dialect Cursor Column Grammar and Top-Level `ORDER BY` Rejection in `QueryCursorPagedAsync`**
  - **Component**: `PagedQueryExtensions.QueryCursorPagedAsync` across all 6 dialect packages (`src/EricksonLopez.DapperExtensions.PostgreSql/Pagination/PagedQueryExtensions.cs:157-171`, `335-357`, and symmetric providers)
  - **Previous State**: `QueryCursorPagedAsync` validated `cursorColumn` with the shared permissive pattern `^[a-zA-Z0-9_\[\]\""\.]+$` and did not inspect base SQL for an existing top-level `ORDER BY` clause.
  - **Current State**: Enforces `IsValidColumnName` (1 or 2 dot-separated `[table.]column` segments starting with a letter or underscore, dialect-accurate quoting such as rejecting `[id]` in PostgreSQL, and rejecting `\0`) and rejects base queries containing a top-level `ORDER BY` clause with `ArgumentException`.
  - **Impact**: Queries passing wrong-dialect bracketed/quoted cursor identifiers, 3-part qualifiers, digit-prefixed segments, or base SQL with a top-level `ORDER BY` throw `ArgumentException` at runtime.
  - **Migration**: Pass dialect-valid `[table.]column` identifiers and omit top-level `ORDER BY` clauses from base SQL passed to `QueryCursorPagedAsync`.
    ```csharp
    // Before (Bracketed SQL Server syntax and top-level ORDER BY in PostgreSQL query)
    using EricksonLopez.DapperExtensions.PostgreSql.Pagination;

    var page = await connection.QueryCursorPagedAsync<Order>(
        "SELECT id, total FROM orders ORDER BY id",
        "[id]",
        parameters,
        o => o.Id.ToString());

    // After (Dialect-valid identifier and base SQL without top-level ORDER BY)
    using EricksonLopez.DapperExtensions.PostgreSql.Pagination;

    var page = await connection.QueryCursorPagedAsync<Order>(
        "SELECT id, total FROM orders",
        "id",
        parameters,
        o => o.Id.ToString(),
        cancellationToken: ct);
    ```

- **BC-014: Strict SQL Identifier Validation and Duplicate Column Guard in `BulkBuilder<T>`**
  - **Component**: `BulkBuilder<T>.Table` and `BulkBuilder<T>.Column` across `MySql`, `MariaDb`, `Oracle`, and `Sqlite` (`src/EricksonLopez.DapperExtensions.MySql/Bulk/BulkBuilder.T.cs:39-91`)
  - **Previous State**: `Table(string)` and `Column(string, ...)` only checked for null or whitespace and did not reject `\0`, empty dot segments (`"schema..table"`), >2 dot segments (`"a.b.c"`), trailing whitespace in MySQL/MariaDB identifiers, or duplicate column mappings.
  - **Current State**: Enforces segment validation (rejecting `\0`, empty segments, `> 2` dot parts, and trailing whitespace in MySQL/MariaDB) and rejects duplicate column names (case-insensitive, quote-normalized) with `ArgumentException`.
  - **Impact**: Malformed table or column names and duplicate column registrations throw `ArgumentException` immediately during builder configuration.
  - **Migration**: Supply valid `[schema.]table` identifiers without trailing whitespace and register each target column at most once.
    ```csharp
    // Before
    using EricksonLopez.DapperExtensions.MySql.Bulk;

    var (sql, parameters) = BulkBuilder.From(orders)
        .Table("schema..orders")
        .Column("id", o => o.Id)
        .Column("`ID`", o => o.Id)
        .Build();

    // After
    using EricksonLopez.DapperExtensions.MySql.Bulk;

    int affected = await connection.BulkInsertAsync(
        BulkBuilder.From(orders)
            .Table("app.orders")
            .Column("id", o => o.Id),
        cancellationToken: ct);
    ```

- **BC-015: Fail-Fast UNNEST Guards in PostgreSQL `BulkParameters<T>` and `BulkExtensions`**
  - **Component**: `BulkParameters<T>.Add` and PostgreSQL `BulkExtensions` (`src/EricksonLopez.DapperExtensions.PostgreSql/Bulk/BulkParameters.T.cs:39-73`, `src/EricksonLopez.DapperExtensions.PostgreSql/Bulk/BulkExtensions.cs:46-70`)
  - **Previous State**: `BulkParameters<T>.Add` did not reject `\0` in parameter names, nested/multidimensional array parameters (`NpgsqlDbType.Array` or `TValue[]`), or duplicate parameter names (`@Ids` vs `Ids`), and `BulkExtensions` did not validate uniform UNNEST array lengths or null `NpgsqlParameter` elements.
  - **Current State**: `BulkParameters<T>.Add` throws `ArgumentException` on `\0`, nested arrays (other than `byte[]`), and duplicate normalized parameter names; `BulkExtensions` throws `ArgumentException` when any parameter is `null` or when UNNEST array parameters have mismatched lengths.
  - **Impact**: Invalid parameter names, nested array mappings, null parameter slots, and ragged UNNEST arrays throw `ArgumentException` instead of triggering silent PostgreSQL NULL padding or runtime server errors.
  - **Migration**: Use unique UNNEST parameter names, serialize nested collections as `NpgsqlDbType.Jsonb`, and supply identically sized arrays.
    ```csharp
    // Before (Nested array and mismatched UNNEST array lengths)
    using EricksonLopez.DapperExtensions.PostgreSql.Bulk;
    using NpgsqlTypes;

    var p = BulkParameters.From(items)
        .Add("tags", x => x.TagsArray, NpgsqlDbType.Array | NpgsqlDbType.Text)
        .Build();

    // After (JSONB serialization for nested collections and uniform array lengths)
    using System.Text.Json;
    using EricksonLopez.DapperExtensions.PostgreSql.Bulk;
    using NpgsqlTypes;

    var p = BulkParameters.From(items)
        .Add("tags", x => JsonSerializer.Serialize(x.TagsArray), NpgsqlDbType.Jsonb)
        .Build();
    ```

- **BC-016: SQL Server `BulkExtensions` and `BulkDataTableBuilder<T>` Validation Guards**
  - **Component**: SQL Server `BulkExtensions` and `BulkDataTableBuilder<T>` (`src/EricksonLopez.DapperExtensions.SqlServer/Bulk/BulkExtensions.cs:114-150`, `315-399`, `src/EricksonLopez.DapperExtensions.SqlServer/Bulk/BulkDataTableBuilder.T.cs:35-48`)
  - **Previous State**: Non-`SqlTransaction` `DbTransaction` instances were silently downgraded to `null` (`transaction as SqlTransaction`), `destinationTableName` was not syntax-validated, negative `batchSize`/`bulkCopyTimeout` were passed through, and `BulkDataTableBuilder<T>.Column` accepted `\0` and duplicate columns.
  - **Current State**: Throws `ArgumentException` for non-`SqlTransaction` transactions, invalid T-SQL destination table identifiers (`;`, `--`, `/*`, `\0`, >3 parts), and duplicate or `\0`-containing column names; throws `ArgumentOutOfRangeException` on negative `batchSize` or `bulkCopyTimeout`.
  - **Impact**: Callers passing wrapped or non-`SqlTransaction` transactions, unvalidated table strings, negative timeouts, or duplicate columns receive `ArgumentException` or `ArgumentOutOfRangeException`.
  - **Migration**: Pass genuine `SqlTransaction` instances, valid 1-to-3-part T-SQL identifiers, non-negative batch/timeout values, and unique column names.
    ```csharp
    // Before (Non-SqlTransaction silently ignored)
    using System.Data.Common;
    using EricksonLopez.DapperExtensions.SqlServer.Bulk;

    await sqlConnection.BulkInsertAsync("dbo.Orders", table, customWrappedTransaction);

    // After (Genuine SqlTransaction and validated T-SQL identifier)
    using Microsoft.Data.SqlClient;
    using EricksonLopez.DapperExtensions.SqlServer.Bulk;

    await using SqlTransaction sqlTx = (SqlTransaction)await sqlConnection.BeginTransactionAsync(ct);
    await sqlConnection.BulkInsertAsync("dbo.Orders", table, sqlTx, batchSize: 5000, bulkCopyTimeout: 30, cancellationToken: ct);
    ```

- **BC-017: `[RequiresDynamicCode]` (`IL3050`) Added to Parameterless JSON Type Handlers and Registrars**
  - **Component**: `JsonbTypeHandler<T>` / `NpgsqlTypeHandlerRegistrar` (`PostgreSql`) and `JsonTypeHandler<T>` / `*TypeHandlerRegistrar` across `SqlServer`, `MySql`, `MariaDb`, `Oracle`, and `Sqlite` (`src/EricksonLopez.DapperExtensions.PostgreSql/TypeHandlers/JsonbTypeHandler.cs:36-43`)
  - **Previous State**: `JsonTypeHandler<T>` and `JsonbTypeHandler<T>` carried `[RequiresUnreferencedCode]` only (and `Directory.Build.props` suppressed `IL3050` globally), without `[RequiresDynamicCode]`.
  - **Current State**: Parameterless constructors and `RegisterJson*Handler<T>()` overloads carry both `[RequiresUnreferencedCode]` and `[RequiresDynamicCode]` (while the global `IL3050` suppression was removed from `Directory.Build.props`).
  - **Impact**: Projects built with `<PublishAot>true</PublishAot>` and `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` fail compilation with `IL3050` when invoking parameterless JSON handlers or registrars.
  - **Migration**: Supply source-generated `JsonTypeInfo<T>` metadata from a `JsonSerializerContext` to the new AOT-safe constructors and registrar overloads.
    ```csharp
    // Before (Triggers IL2026 and IL3050 under PublishAot=true)
    using EricksonLopez.DapperExtensions.PostgreSql.TypeHandlers;

    NpgsqlTypeHandlerRegistrar.RegisterJsonbHandler<OrderMetadata>();

    // After (Zero-reflection Native AOT registration)
    using EricksonLopez.DapperExtensions.PostgreSql.TypeHandlers;

    NpgsqlTypeHandlerRegistrar.RegisterJsonbHandler(AppJsonContext.Default.OrderMetadata);
    ```

- **BC-018: `[DynamicallyAccessedMembers]` Constraints Enforced on `MultiMapBuilder` and `DapperStreamingExtensions`**
  - **Component**: `MultiMapBuilder<TReturn>`, `MultiMapBuilder<TReturn>.Map<T>`, and `DapperStreamingExtensions.StreamAsync<T>` (`src/EricksonLopez.DapperExtensions/MultiMap/MultiMapBuilder.cs:19-31`, `84-127`, `src/EricksonLopez.DapperExtensions/Streaming/DapperStreamingExtensions.cs:34-170`)
  - **Previous State**: Generic entity parameters `TReturn` and `T` had no `[DynamicallyAccessedMembers]` annotations, and `StreamAsync<T>` carried no `[OverloadResolutionPriority(1)]`.
  - **Current State**: Applies `[DynamicallyAccessedMembers]` (`PublicMethods | PublicParameterlessConstructor | PublicProperties | PublicConstructors`, plus `PublicFields` on `StreamAsync<T>`) to generic parameters and `[OverloadResolutionPriority(1)]` to `StreamAsync` string-SQL overloads.
  - **Impact**: Unannotated generic wrapper methods forwarding `TReturn` or `T` into `MultiMapBuilder` or `StreamAsync` emit trimming warnings (`IL2091`) under `EnableTrimAnalyzer=true` and `TreatWarningsAsErrors=true`.
  - **Migration**: Propagate matching `[DynamicallyAccessedMembers]` annotations onto generic repository wrapper type parameters.
    ```csharp
    // Before (Triggers IL2091 in trimmed/AOT builds)
    using System.Collections.Generic;
    using System.Data;
    using EricksonLopez.DapperExtensions.Streaming;

    public static IAsyncEnumerable<T> StreamRows<T>(IDbConnection conn, string sql) =>
        conn.StreamAsync<T>(sql);

    // After (Propagate DynamicallyAccessedMembers to generic wrapper)
    using System.Collections.Generic;
    using System.Data;
    using System.Diagnostics.CodeAnalysis;
    using EricksonLopez.DapperExtensions.Streaming;

    public static IAsyncEnumerable<T> StreamRows<
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicMethods |
            DynamicallyAccessedMemberTypes.PublicProperties |
            DynamicallyAccessedMemberTypes.PublicFields |
            DynamicallyAccessedMemberTypes.PublicConstructors |
            DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] T>(
        IDbConnection conn,
        string sql) =>
        conn.StreamAsync<T>(sql);
    ```

- **BC-019: `UnitOfWork` and `SavepointResilienceExtensions` Savepoint Regex, State Guards, and Owned Connection Disposal**
  - **Component**: `UnitOfWork`, `UnitOfWorkExtensions`, and `SavepointResilienceExtensions` (`src/EricksonLopez.DapperExtensions/UnitOfWork/UnitOfWork.cs:45-218`, `src/EricksonLopez.DapperExtensions/Resilience/SavepointResilienceExtensions.cs:159-172`)
  - **Previous State**: Savepoint names were not validated against SQL injection characters, `CommitAsync` after `RollbackAsync` and operations on completed savepoints were not blocked, and connections opened by `BeginUnitOfWorkAsync` remained open after `UnitOfWork.DisposeAsync()`.
  - **Current State**: Enforces `\A[a-zA-Z_][a-zA-Z0-9_]*\z` on savepoint names (`ArgumentException`), throws `InvalidOperationException` on post-rollback `CommitAsync` or post-completion savepoint operations, and closes connections opened by `BeginUnitOfWorkAsync` on disposal.
  - **Impact**: Savepoint names containing hyphens, spaces, quotes, or semicolons throw `ArgumentException`; invalid transaction state transitions throw `InvalidOperationException`; and connections opened implicitly by `BeginUnitOfWorkAsync` are closed on disposal.
  - **Migration**: Use valid `[a-zA-Z_][a-zA-Z0-9_]*` savepoint names, never commit a rolled-back unit of work, and open connections explicitly before `BeginUnitOfWorkAsync` when connection reuse is needed.
    ```csharp
    // Before
    using EricksonLopez.DapperExtensions.UnitOfWork;

    await using var uow = await connection.BeginUnitOfWorkAsync(cancellationToken: ct);
    await uow.CreateSavepointAsync("sp-1; DROP TABLE users;", ct);
    await uow.RollbackAsync(ct);
    await uow.CommitAsync(ct);

    // After
    using EricksonLopez.DapperExtensions.UnitOfWork;

    await connection.OpenAsync(ct);
    await using var uow = await connection.BeginUnitOfWorkAsync(cancellationToken: ct);
    await uow.CreateSavepointAsync("sp_step1", ct);
    await uow.RollbackAsync(ct);
    ```

- **BC-020: Strict Type Handler Parsing in `DateOnlyTypeHandler`, `TimeOnlyTypeHandler`, and `StringEnumTypeHandler<TEnum>`**
  - **Component**: `DateOnlyTypeHandler`, `TimeOnlyTypeHandler`, and `StringEnumTypeHandler<TEnum>` (`src/EricksonLopez.DapperExtensions/TypeHandlers/StringEnumTypeHandler.cs:42-117`, `DateOnlyTypeHandler.cs:39-56`, `TimeOnlyTypeHandler.cs:39-57`)
  - **Previous State**: `DateOnlyTypeHandler.Parse` and `TimeOnlyTypeHandler.Parse` did not explicitly reject `DBNull` with `ArgumentException`, and `StringEnumTypeHandler<TEnum>.Parse` accepted arbitrary undefined numeric strings or integer values (e.g., `"999"` or `999`) via `Enum.TryParse` / `Enum.ToObject`.
  - **Current State**: `DateOnlyTypeHandler` and `TimeOnlyTypeHandler` throw `ArgumentNullException` on `null` and `ArgumentException` on `DBNull`; `StringEnumTypeHandler<TEnum>` throws `ArgumentException` for any string or numeric value not corresponding to a defined enum member or valid named `[Flags]` combination.
  - **Impact**: Queries projecting `NULL` into non-nullable `DateOnly`/`TimeOnly` properties via direct `Parse` or mapping unmapped enum codes throw `ArgumentException`.
  - **Migration**: Project nullable columns into `DateOnly?`/`TimeOnly?` and ensure persisted enum values match defined members or valid `[Flags]` combinations.
    ```csharp
    // Before (Undefined numeric value silently accepted by StringEnumTypeHandler)
    using EricksonLopez.DapperExtensions.TypeHandlers;

    var handler = new StringEnumTypeHandler<OrderStatus>();
    OrderStatus status = handler.Parse("999");

    // After (Only defined enum members or valid named [Flags] combinations are accepted)
    using EricksonLopez.DapperExtensions.TypeHandlers;

    var handler = new StringEnumTypeHandler<OrderStatus>();
    OrderStatus status = handler.Parse("Pending");
    ```

- **BC-021: Strict `DbException` and `OperationCanceledException` Filtering in `ISqlTransientErrorDetector` Implementations**
  - **Component**: `PostgreSqlTransientErrorDetector`, `SqlServerTransientErrorDetector`, `MySqlTransientErrorDetector`, `OracleTransientErrorDetector`, and `SqliteTransientErrorDetector` (`src/EricksonLopez.DapperExtensions/Resilience/PostgreSqlTransientErrorDetector.cs:54-125`)
  - **Previous State**: `IsTransient(Exception)` ended with a blanket `IsTransientMessage(exception.Message)` fallback across all exception types, classified `"database disk image is malformed"` as transient in SQLite, and fell back to message matching even when a `DbException` carried an authoritative non-transient provider error code.
  - **Current State**: Unconditionally returns `false` for `OperationCanceledException`, skips message fallback when a `DbException` carries a non-transient authoritative error code/`SqlState`, removes `"database disk image is malformed"` from SQLite transient messages, and limits non-`DbException` message matching to exact `System.Exception`, `TimeoutException`, `TimeoutRejectedException`, and `AggregateException` with all-transient inner exceptions.
  - **Impact**: Custom `InvalidOperationException` or `OperationCanceledException` instances containing words like `"timeout"` or `"connection"` are no longer retried as transient faults.
  - **Migration**: Throw or simulate `DbException` subclasses (with transient provider codes/`SqlState`) or `TimeoutException` when testing or propagating transient database failures.
    ```csharp
    // Before (InvalidOperationException matched message fallback)
    using System;
    using EricksonLopez.DapperExtensions.Resilience;

    bool retry = PostgreSqlTransientErrorDetector.Default.IsTransient(new InvalidOperationException("connection timeout")); // Previously true

    // After (Use TimeoutException or DbException with transient SqlState)
    using System;
    using EricksonLopez.DapperExtensions.Resilience;

    bool retry = PostgreSqlTransientErrorDetector.Default.IsTransient(new TimeoutException("connection timeout")); // true
    ```

- **BC-022: `OpenTelemetryDbConnectionExtensions` Honors `CaptureSqlStatements` / `MaxStatementLength` and `DapperDiagnostics.Version` Updated to `"3.0.0"`**
  - **Component**: `OpenTelemetryDbConnectionExtensions`, `DapperOpenTelemetryOptions`, and `DapperDiagnostics` (`src/EricksonLopez.DapperExtensions.OpenTelemetry/OpenTelemetryDbConnectionExtensions.cs:345-397`, `DapperDiagnostics.cs:19`)
  - **Previous State**: `OpenTelemetryDbConnectionExtensions.StartActivity` unconditionally tagged `db.statement` with the full raw SQL regardless of `DapperOpenTelemetryOptions.CaptureSqlStatements` or `MaxStatementLength`, started activities even without listeners, and exposed `DapperDiagnostics.Version = "2.0.0"`.
  - **Current State**: Consults `DapperDiagnostics.Options.CaptureSqlStatements` (default `true`) and truncates captured statements at `MaxStatementLength` (`4096` default), checks `ActivitySource.HasListeners()`, honors `Options.EnableMetrics`, and updates `public const string DapperDiagnostics.Version` to `"3.0.0"`.
  - **Impact**: SQL statements longer than `MaxStatementLength` are truncated, `db.statement` is omitted when `CaptureSqlStatements = false`, and precompiled callers reading `DapperDiagnostics.Version` retain the compile-time `"2.0.0"` constant until recompiled.
  - **Migration**: Set `CaptureSqlStatements = false` or raise `MaxStatementLength` via `AddDapperOpenTelemetry` as needed, and recompile consumers referencing `DapperDiagnostics.Version`.
    ```csharp
    // Before (Unbounded raw SQL emitted unconditionally regardless of options)
    using EricksonLopez.DapperExtensions.OpenTelemetry;

    services.AddDapperOpenTelemetry(); // Options were ignored by StartActivity

    // After (Options actively control SQL capture and truncation)
    using EricksonLopez.DapperExtensions.OpenTelemetry;

    services.AddDapperOpenTelemetry(opts =>
    {
        opts.CaptureSqlStatements = false;
        opts.MaxStatementLength = 2048;
    });
    ```

- **BC-023: `EricksonLopez.DapperExtensions.SourceGenerators` `PKV006` Packaging Layout and `EL_DAP002` Error**
  - **Component**: `EricksonLopez.DapperExtensions.SourceGenerators` (`src/EricksonLopez.DapperExtensions.SourceGenerators/EricksonLopez.DapperExtensions.SourceGenerators.csproj:20-38`, `SqlEntityGenerator.cs:25-33`)
  - **Previous State**: Packed the generator assembly under `lib/netstandard2.0/` with `IncludeBuildOutput=true`, referenced `Microsoft.CodeAnalysis.CSharp` `4.x`, and silently skipped non-partial or non-instantiable `[SqlEntity]` types.
  - **Current State**: Sets `<IncludeBuildOutput>false</IncludeBuildOutput>` and packs strictly under `analyzers/dotnet/cs/` (`PKV006`), upgrades `Microsoft.CodeAnalysis.CSharp` to `5.9.0`, and reports `EL_DAP002` (`DiagnosticSeverity.Error`) when `[SqlEntity]` decorates a non-partial, abstract, or static type (or nested type with a non-partial enclosing type).
  - **Impact**: Builds with non-partial `[SqlEntity]` declarations fail compilation with `EL_DAP002`, and consumers on older Roslyn compiler toolsets must use `.NET 10 SDK` / Roslyn `5.9.0+`.
  - **Migration**: Declare every `[SqlEntity]` type and any enclosing types as `partial` (non-abstract, non-static), and build with `.NET 10 SDK`.
    ```csharp
    // Before (Silently skipped by generator; now fails with EL_DAP002)
    using EricksonLopez.DapperExtensions;

    [SqlEntity]
    public sealed class CustomerEntity { public long Id { get; set; } }

    // After
    using EricksonLopez.DapperExtensions;

    [SqlEntity]
    public sealed partial class CustomerEntity { public long Id { get; set; } }
    ```

- **BC-024: `DapperHealthCheckOptions` Eager Validation Guards**
  - **Component**: `DapperHealthCheckOptions`, `DapperHealthCheck`, and `DapperHealthChecksBuilderExtensions` (`src/EricksonLopez.DapperExtensions.HealthChecks/DapperHealthCheckOptions.cs:42-58`)
  - **Previous State**: `DapperHealthCheckOptions` did not validate `CommandText`, `DegradedThreshold`, or `Timeout` at health check registration or `DapperHealthCheck` construction.
  - **Current State**: Validates options eagerly via `Validate()`, throwing `ArgumentException` for null/whitespace `CommandText` and `ArgumentOutOfRangeException` for `DegradedThreshold < TimeSpan.Zero` or `Timeout <= TimeSpan.Zero` (when not `Timeout.InfiniteTimeSpan`).
  - **Impact**: Misconfigured health check registrations fail immediately during startup or `DapperHealthCheck` instantiation rather than deferring to the first probe execution.
  - **Migration**: Ensure `CommandText` is non-whitespace, `DegradedThreshold >= TimeSpan.Zero`, and `Timeout > TimeSpan.Zero` (or `Timeout.InfiniteTimeSpan`).
    ```csharp
    // Before (Timeout.Zero accepted at registration time)
    using System;
    using EricksonLopez.DapperExtensions.HealthChecks;

    services.AddHealthChecks().AddDapperHealthCheck("db", opts => opts.Timeout = TimeSpan.Zero);

    // After
    using System;
    using System.Threading;
    using EricksonLopez.DapperExtensions.HealthChecks;

    services.AddHealthChecks().AddDapperHealthCheck("db", opts => opts.Timeout = Timeout.InfiniteTimeSpan);
    ```

### Added
- **Roslyn Diagnostic Analyzer (`EricksonLopez.DapperExtensions.Analyzers`, `EL_DAP001`)**: Debuting package enforcing compile-time prohibition of `dynamic` query materialization across `Dapper.SqlMapper`, `SqlMapper.GridReader`, and `EricksonLopez.DapperExtensions` execution wrappers for full Native AOT and refactoring safety.
- **Native AOT JSON Type Handler, Multi-Map, and Streaming Overloads**: Added `JsonTypeInfo<T>` constructors and `*TypeHandlerRegistrar.RegisterJson*Handler<T>(JsonTypeInfo<T>)` across all 6 dialect packages, `StreamAsync<T>(IDbConnection, SqlResult, ...)`, `MultiMapBuilder<TReturn>.FromCompiled(SqlResult)` with `QueryCompiled*` methods, `QueryCursorPagedAsync<T, TCursor>` strongly-typed cursor overloads across all 6 dialects, `ExecuteInTransactionAsync(..., IsolationLevel, ...)` overloads across all 6 dialects, and `BulkExtensions.BulkInsertAsync(..., SqlBulkCopyOptions)` in SQL Server.
- **PostgreSQL Connection Security & MariaDB Parity**: Added `PostgreSqlConnectionOptions` (`RejectSuperuserUsername = true` by default to prevent Row-Level Security bypass via `postgres` superuser accounts), `DapperServiceKeys`, `AddDapperResiliencePipelines()`, `ForMariaDb*` presets in `SqlResilienceDefaults`, and `AddMariaDbDapperHealthCheck` plus parameterless DI-resolved `Add*DapperHealthCheck` overloads.
- **OpenTelemetry Instrumentation Enhancements**: Added `TraceBulkOperationAsync(..., string? dbSystem, ...)`, `TracedExecuteAsync`, `TracedQueryAsync`, `DapperDiagnostics.RecordResilienceRetry`, and `DapperHealthCheckOptions.IncludeExceptionDetails` / `DisposeConnection` with `AsyncServiceScope` lifecycle management.
- **Multi-Batch Automatic Chunking**: Added `BulkBuilder<T>.BatchSize(int)` and `BuildBatches()` across MySQL, MariaDB, Oracle (`DefaultMaxRowsPerBatch = 500`), and SQLite with atomic multi-batch transaction execution and `BulkUpsertAsync` SQL rewrite propagation.

### Changed
- **Roslyn Incremental Generator Modernization**: Migrated `SqlEntityGenerator` to `ForAttributeWithMetadataName`, supporting nested types, generic arities, inheritance hierarchies, `init`/`required` properties, primary constructors, `DateTimeOffset` UTC normalization, invariant `decimal` parsing, strict enum parsing, and `snake_case` ordinal matching.
- **Native AOT & Trimming Enforcement**: Added `ILLink.Descriptors.xml` across dialect packages, `buildTransitive/EricksonLopez.DapperExtensions.targets` + `rd.xml` in core, `SlicedDataReader` for reflection-free `MultiMapBuilder` `splitOn` column slicing with `LEFT JOIN` `DBNull` parity, and `PublicSign` strong-name signing with `EricksonLopez.snk`.

### Fixed
- **SQL Lexer & Pagination Hardening**: Fixed backslash escape strings (`E'...'`), dollar-quoted strings (`$$...$$`), Oracle `q'[...]'` quoting, `#` MySQL comments, trailing `--` comments, trailing `;` stripping, and Oracle 12c+ `DBMS_SQL.RETURN_RESULT` PL/SQL multi-result wrapping (`BindByName = true`).
- **Connection Ownership & Exception Preservation**: Fixed `ConnectionState.Broken` recovery across `UnitOfWorkExtensions`, `DapperStreamingExtensions`, `DapperHealthCheck`, `PostgreSql.BulkExtensions`, `SqlServer.BulkExtensions`, and dialect `TransactionExtensions`; ensured `SavepointResilienceExtensions` and `TransactionExtensions` never mask primary transient exceptions during rollback.

## [2.0.0] - 2026-09-25

### Breaking Changes
- **BC-001: `IUnitOfWork.CreateSavepointAsync` Strict `DbTransaction` Enforcement**
  - **Component**: `UnitOfWork.CreateSavepointAsync` (`src/EricksonLopez.DapperExtensions/UnitOfWork/UnitOfWork.cs:122-128`)
  - **Previous State**: Returned a silent `NoOpSavepoint` when the underlying transaction did not inherit from `System.Data.Common.DbTransaction`.
  - **Current State**: Removed `NoOpSavepoint`; throws `NotSupportedException` when the underlying transaction does not inherit from `DbTransaction`.
  - **Impact**: Any custom test double or non-ADO.NET provider implementing `IDbTransaction` directly without inheriting `DbTransaction` fails at runtime with `NotSupportedException`.
  - **Migration**: Inherit from `System.Data.Common.DbTransaction` in custom test doubles (e.g., `TestAdoTransaction` from `EricksonLopez.DapperExtensions.Testing.Common`).
    ```csharp
    // Before
    using System.Data;

    public class MockTransaction : IDbTransaction
    {
        // Custom mock implementing only raw IDbTransaction interface
    }

    // After
    using System.Data.Common;

    public class TestDbTransaction : DbTransaction
    {
        // Custom mock inheriting from DbTransaction base class
    }
    ```

- **BC-002: PostgreSQL `BulkExtensions` Method Signatures Added `CancellationToken`**
  - **Component**: `EricksonLopez.DapperExtensions.PostgreSql.Bulk.BulkExtensions` (`src/EricksonLopez.DapperExtensions.PostgreSql/Bulk/BulkExtensions.cs:29-35`)
  - **Previous State**: `BulkInsertAsync` and `BulkUpsertAsync` in `EricksonLopez.DapperExtensions.PostgreSQL` (`1.0.1`) accepted 4 parameters without a `CancellationToken`.
  - **Current State**: Added `CancellationToken cancellationToken = default` across PostgreSQL bulk extension methods (`BulkInsertAsync`, `BulkUpsertAsync`, `BulkDeleteAsync`, `BulkUpdateAsync`).
  - **Impact**: Binary breaking change (`MissingMethodException`) for precompiled consumers referencing prior `1.0.1` signatures without recompilation.
  - **Migration**: Recompile consuming projects against `2.0.0` and update any explicit delegate signatures to include `CancellationToken`.
    ```csharp
    // Before
    using EricksonLopez.DapperExtensions.PostgreSql.Bulk;

    await connection.BulkInsertAsync(unnestSql, parameters, transaction, timeout);

    // After
    using EricksonLopez.DapperExtensions.PostgreSql.Bulk;

    await connection.BulkInsertAsync(unnestSql, parameters, transaction, timeout, cancellationToken);
    ```

- **BC-003: Strict Keyset Cursor Identifier Regex Validation (`QueryCursorPagedAsync`)**
  - **Component**: `PagedQueryExtensions.QueryCursorPagedAsync<T>` (`src/EricksonLopez.DapperExtensions.PostgreSql/Pagination/PagedQueryExtensions.cs:143-160`)
  - **Previous State**: Cursor column expressions were not validated for identifier safety in `1.0.x` pagination queries.
  - **Current State**: Enforces `^[a-zA-Z0-9_\[\]\""\.]+$` on `cursorColumn`, throwing `ArgumentException` on invalid characters.
  - **Impact**: Column expressions utilizing backticks, SQL functions, spaces, or arbitrary expressions throw `ArgumentException` at runtime.
  - **Migration**: Pass clean column identifiers, double-quoted identifiers (`"id"`), or qualified identifiers (`u.id`).
    ```csharp
    // Before
    await connection.QueryCursorPagedAsync<User>(sql, "COALESCE(id, 0)", parameters, u => u.Id.ToString());

    // After
    using EricksonLopez.DapperExtensions.PostgreSql.Pagination;

    await connection.QueryCursorPagedAsync<User>(sql, "id", parameters, u => u.Id.ToString());
    ```

- **BC-004: Deterministic Connection Lifecycle Management in PostgreSQL and SQL Server Bulk Operations**
  - **Component**: `BulkExtensions` in `EricksonLopez.DapperExtensions.PostgreSql` and `EricksonLopez.DapperExtensions.SqlServer` (`src/EricksonLopez.DapperExtensions.PostgreSql/Bulk/BulkExtensions.cs:93-121`)
  - **Previous State**: Passing a closed `DbConnection` to bulk extension methods opened the connection and left it open after the operation completed.
  - **Current State**: Detects whether the connection was closed upon entry and deterministically closes it in a `finally` block upon completion.
  - **Impact**: Callers passing a closed connection and assuming it remained `Open` after the bulk call encounter `InvalidOperationException` on subsequent commands.
  - **Migration**: Explicitly open the connection (`await connection.OpenAsync(cancellationToken)`) before invoking bulk operations when reusing it across multiple commands.
    ```csharp
    // Before
    using Npgsql;
    using EricksonLopez.DapperExtensions.PostgreSql.Bulk;

    var conn = new NpgsqlConnection(connStr);
    await conn.BulkInsertAsync(unnestSql, bulkParameters);
    using var cmd = conn.CreateCommand(); // Assumed conn stayed open

    // After
    using Npgsql;
    using EricksonLopez.DapperExtensions.PostgreSql.Bulk;

    var conn = new NpgsqlConnection(connStr);
    await conn.OpenAsync(cancellationToken);
    await conn.BulkInsertAsync(unnestSql, bulkParameters, cancellationToken: cancellationToken);
    using var cmd = conn.CreateCommand(); // Connection remains open explicitly
    ```

- **BC-005: `ISavepoint` Extracted to Standalone Public Interface Contract**
  - **Component**: `ISavepoint` (`src/EricksonLopez.DapperExtensions/UnitOfWork/ISavepoint.cs:1-30`)
  - **Previous State**: Savepoint types were internal to transaction implementations prior to `2.0.0`.
  - **Current State**: Extracted `ISavepoint` into a standalone public interface contract exposing `Name`, `RollbackAsync`, and `ReleaseAsync`.
  - **Impact**: Custom transaction coordinators or test doubles referencing legacy savepoint types must implement `EricksonLopez.DapperExtensions.UnitOfWork.ISavepoint`.
  - **Migration**: Implement `EricksonLopez.DapperExtensions.UnitOfWork.ISavepoint` across custom Unit of Work or savepoint test doubles.
    ```csharp
    // Before
    // Relied on internal savepoint implementation details

    // After
    using EricksonLopez.DapperExtensions.UnitOfWork;

    ISavepoint sp = await uow.CreateSavepointAsync("sp_step1", cancellationToken);
    await sp.RollbackAsync(cancellationToken);
    ```

- **BC-006: `PostgreSQL` Package, Assembly, and Namespace Renamed to `PostgreSql` with Strong-Name Signing**
  - **Component**: `EricksonLopez.DapperExtensions.PostgreSql` (`src/EricksonLopez.DapperExtensions.PostgreSql/EricksonLopez.DapperExtensions.PostgreSql.csproj:1-25`)
  - **Previous State**: NuGet package ID, assembly name, and root namespace in `1.0.1` were `EricksonLopez.DapperExtensions.PostgreSQL` and the assembly was unsigned (`PublicKeyToken=null`).
  - **Current State**: Renamed package ID, assembly name, and namespace to `EricksonLopez.DapperExtensions.PostgreSql` and enabled strong-name signing (`EricksonLopez.snk`).
  - **Impact**: Compile-time (`CS0234`) and binary identity breaking change (`FileLoadException`) for consumers upgrading from `1.0.1`.
  - **Migration**: Update `<PackageReference>` to `EricksonLopez.DapperExtensions.PostgreSql` and update `using` directives to `EricksonLopez.DapperExtensions.PostgreSql.*`.
    ```csharp
    // Before
    using EricksonLopez.DapperExtensions.PostgreSql.Bulk;

    // After
    using EricksonLopez.DapperExtensions.PostgreSql.Bulk;
    ```

- **BC-007: `EricksonLopez.SharedKernel` Dependency Replaced with `EricksonLopez.Pagination` and `EricksonLopez.Pagination.Abstractions`**
  - **Component**: `EricksonLopez.DapperExtensions.PostgreSql` (`src/EricksonLopez.DapperExtensions.PostgreSql/EricksonLopez.DapperExtensions.PostgreSql.csproj:17-20`)
  - **Previous State**: `EricksonLopez.DapperExtensions.PostgreSQL` `1.0.1` depended on `EricksonLopez.SharedKernel` `1.0.0` for `PaginationParameters` and `PagedList<T>`.
  - **Current State**: Replaced `EricksonLopez.SharedKernel` with `EricksonLopez.Pagination` `2.0.0` and `EricksonLopez.Pagination.Abstractions` `2.0.0` (`ICountedPagedList<T>` return type on `QueryPagedAsync` / `QueryPagedMultipleAsync`).
  - **Impact**: Binary and compile-time breaking change (`CS0246`, `TypeLoadException`) for consumers relying on `SharedKernel.PagedList<T>` or transitive `EricksonLopez.SharedKernel`.
  - **Migration**: Import `EricksonLopez.Pagination.Abstractions` and consume `ICountedPagedList<T>` and `PaginationParameters` from `EricksonLopez.Pagination`.
    ```csharp
    // Before
    using EricksonLopez.SharedKernel;
    using EricksonLopez.DapperExtensions.PostgreSQL.Pagination;

    PagedList<User> page = await connection.QueryPagedAsync<User>(sql, countSql, pagination);

    // After
    using EricksonLopez.Pagination.Abstractions;
    using EricksonLopez.DapperExtensions.PostgreSql.Pagination;

    ICountedPagedList<User> page = await connection.QueryPagedAsync<User>(sql, countSql, pagination);
    ```

- **BC-008: Removed `NpgsqlTypeHandlerRegistrar.RegisterJsonbHandlers` Batch Registration Overload**
  - **Component**: `NpgsqlTypeHandlerRegistrar` (`src/EricksonLopez.DapperExtensions.PostgreSql/TypeHandlers/NpgsqlTypeHandlerRegistrar.cs:12-42`)
  - **Previous State**: `EricksonLopez.DapperExtensions.PostgreSQL` `1.0.1` exposed `NpgsqlTypeHandlerRegistrar.RegisterJsonbHandlers(registrations)`.
  - **Current State**: Removed `RegisterJsonbHandlers` in `2.0.0`, retaining explicit generic `RegisterJsonbHandler<T>()` per mapped type.
  - **Impact**: Compile-time breaking change (`CS0117`) for callers invoking `RegisterJsonbHandlers(...)`.
  - **Migration**: Register each JSONB entity type explicitly via `NpgsqlTypeHandlerRegistrar.RegisterJsonbHandler<T>()`.
    ```csharp
    // Before
    using EricksonLopez.DapperExtensions.PostgreSQL.TypeHandlers;

    NpgsqlTypeHandlerRegistrar.RegisterJsonbHandlers(registrations);

    // After
    using EricksonLopez.DapperExtensions.PostgreSql.TypeHandlers;

    NpgsqlTypeHandlerRegistrar.RegisterJsonbHandler<OrderMetadata>();
    ```

- **BC-009: Pagination Guard Clauses Enforce Positive `Page` and `PageSize`**
  - **Component**: `PagedQueryExtensions.QueryPagedAsync` and `QueryPagedMultipleAsync` (`src/EricksonLopez.DapperExtensions.PostgreSql/Pagination/PagedQueryExtensions.cs:40-81`)
  - **Previous State**: Non-positive `Page` or `PageSize` values were forwarded directly into SQL `OFFSET`/`LIMIT` calculations in `1.0.x`.
  - **Current State**: Enforces `Page >= 1` and `PageSize >= 1` via `PaginationParameters` validation, throwing `ArgumentOutOfRangeException` on invalid values.
  - **Impact**: Passing `0` or negative values for `Page` or `PageSize` throws `ArgumentOutOfRangeException` immediately.
  - **Migration**: Ensure `Page >= 1` and `PageSize >= 1` before calling pagination extensions.
    ```csharp
    // Before
    var pagination = new PaginationParameters(0, -1);
    await connection.QueryPagedAsync<User>(sql, countSql, pagination);

    // After
    using EricksonLopez.Pagination.Abstractions;

    var pagination = PaginationParameters.Create(1, 20);
    await connection.QueryPagedAsync<User>(sql, countSql, pagination);
    ```

### Added
- **Multi-Package Ecosystem Expansion (10 Debut Packages on NuGet.org)**: Published `EricksonLopez.DapperExtensions`, `DependencyInjection`, `HealthChecks`, `OpenTelemetry`, `SourceGenerators`, `SqlServer`, `MySql`, `MariaDb`, `Oracle`, and `Sqlite` alongside `PostgreSql` at `2.0.0`.
- **Unbuffered Async Streaming (ADR-019)**: Added `DapperStreamingExtensions.StreamAsync<T>` providing unbuffered `IAsyncEnumerable<T>` streaming.
- **Ecosystem Resilience Integration (ADR-017)**: Added `SqlResilienceExtensions`, `SavepointResilienceExtensions`, and `SqlResilienceDefaults` presets for both `EricksonLopez.Resilience.IResiliencePipeline` and Polly v8 `ResiliencePipeline`.
- **HealthChecks, OpenTelemetry, and SourceGenerators**: Added `DapperHealthCheck`, `OpenTelemetryDbConnectionExtensions`, `SqlEntityGenerator` (`[SqlEntity]`), `DateOnlyTypeHandler`, `TimeOnlyTypeHandler`, `StringEnumTypeHandler<TEnum>`, and `MultiMapBuilder<TReturn>.QueryGroupedAsync`.
- **Bulk Operations & Cursor Pagination**: Added `BulkDeleteAsync` and `BulkUpdateAsync` in PostgreSQL and SQL Server, `BulkBuilder<T>` in MySQL/MariaDB/Oracle/SQLite, `BulkDataTableBuilder<T>` in SQL Server, and `QueryCursorPagedAsync<T>` across all 6 dialects.
- **Documentation & Showcase**: Added `samples/EricksonLopez.DapperExtensions.Showcase` (Levels 00–11), ADR-001 through ADR-019, and Stryker.NET mutation testing gates.

### Changed
- **Trim Analyzer & Clean Architecture Enforcement**: Enabled `EnableTrimAnalyzer=true` and `TreatWarningsAsErrors=true` across all packages, organized single-type-per-file compilation units, and standardized MIT license headers.
- **Transaction Extensions Coexistence (ADR-005 & ADR-017)**: Retained both `TransactionExtensions.ExecuteInTransactionAsync` and `UnitOfWorkExtensions.WithUnitOfWorkAsync` as active APIs alongside Polly `ResiliencePipeline` compatibility overloads without `[Obsolete]`.

### Fixed
- **Dead Reflection Removal**: Removed unused `FindPostgreSqlException` reflection helper in `PostgreSqlTransientErrorDetector` in favor of `DbException.SqlState`.

## [1.0.1] - 2026-07-21

### Fixed
- **PostgreSQL Package Patch**: Published `EricksonLopez.DapperExtensions.PostgreSQL` `1.0.1` (`337c942`) with packaging and stability fixes preserving 100% binary compatibility with `1.0.0`.

## [1.0.0] - 2026-07-16

### Added
- Initial NuGet.org release of `EricksonLopez.DapperExtensions.PostgreSQL` (`26376ba`).
- `BulkParameters<T>` fluent builder for PostgreSQL `UNNEST` array parameters.
- `BulkExtensions.BulkInsertAsync` and `BulkExtensions.BulkUpsertAsync` single-round-trip bulk operations via `UNNEST`.
- `PagedQueryExtensions.QueryPagedAsync` and `PagedQueryExtensions.QueryPagedMultipleAsync` offset pagination helpers.
- `TransactionExtensions.ExecuteInTransactionAsync` with automatic commit/rollback lifecycle.
- `JsonbTypeHandler<T>` and `NpgsqlTypeHandlerRegistrar` for PostgreSQL JSONB columns.

[Unreleased]: https://github.com/ericksonlopezf/dotnet-dapper-extensions/compare/v3.0.0...HEAD
[3.0.0]: https://github.com/ericksonlopezf/dotnet-dapper-extensions/compare/v2.0.0...v3.0.0
[2.0.0]: https://github.com/ericksonlopezf/dotnet-dapper-extensions/compare/v1.0.1...v2.0.0
[1.0.1]: https://github.com/ericksonlopezf/dotnet-dapper-extensions/compare/v1.0.0...v1.0.1
[1.0.0]: https://github.com/ericksonlopezf/dotnet-dapper-extensions/releases/tag/v1.0.0
