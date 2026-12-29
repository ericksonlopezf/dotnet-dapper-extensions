# ADR-019: Async Streaming via DapperStreamingExtensions / IAsyncEnumerable<T>

## Status
Accepted

## Date
2026-09-04

## Context
EricksonLopez.DapperExtensions includes DapperStreamingExtensions, a public static class in the
EricksonLopez.DapperExtensions.Streaming namespace that provides two StreamAsync<T> overloads returning
IAsyncEnumerable<T>. This capability was cited in ADR-018 as a proprietary differentiator over generic
Dapper usage, but was never formally documented in a dedicated ADR.

Standard Dapper QueryAsync<T> buffers the entire result set into an in-memory List<T> before returning.
For large datasets (10K+ rows), this causes high LOH (Large Object Heap) allocations and GC Gen 2 pressure,
which is detrimental to high-throughput microservice workloads.

## Decision

1. Formally document DapperStreamingExtensions as a first-class public API in the
   EricksonLopez.DapperExtensions.Streaming namespace.

2. Provide four overloads covering raw SQL, compiled `SqlResult`, `CommandDefinition`, and explicit zero-reflection AOT mappers:
   - `StreamAsync<T>(IDbConnection, string sql, ...)` -- raw SQL string + parameters.
   - `StreamAsync<T>(IDbConnection, SqlResult query, ...)` -- compiled `EricksonLopez.SqlBuilder.Abstractions.SqlResult`.
   - `StreamAsync<T>(IDbConnection, CommandDefinition command, CancellationToken)` -- pre-built Dapper `CommandDefinition`.
   - `StreamAsync<T>(IDbConnection, string sql, Func<IDataReader, T> rowMapper, ...)` -- explicit zero-reflection Native AOT delegate.

3. Native AOT & Connection Ownership Guarantees:
   - When `T` is decorated with `[SqlEntity]` (via `EricksonLopez.DapperExtensions.SourceGenerators`) or implements `IDataReaderMapper<T>`, `StreamAsync<T>` automatically uses the zero-reflection `MultiMapParserCache<T>` fast path with zero `DynamicMethod` / reflection overhead.
   - When `T` is an unannotated POJO and no explicit `rowMapper` is supplied, `StreamAsync<T>` falls back to Dapper's `IDataReader.GetRowParser<T>()` reflection path.
   - If `StreamAsync<T>` opens a closed `IDbConnection`, it deterministically closes the connection in its `finally` block upon enumeration completion, `break`, exception, or cancellation (`INV-CONN-01`).

4. The API is designed for scenarios where:
   - Result sets are large (10K+ rows).
   - The consumer can process rows incrementally (pipeline/channel/processor pattern).
   - The application targets standard runtime (not Native AOT).

## Consequences

- DapperStreamingExtensions is documented in README.md, api-reference.md, and referenced in ADR-006s Known Exception section.
- Consumers targeting Native AOT receive a clear guidance path: use MultiMapBuilder<T> instead.
- The DapperStreamingExtensions public surface is stable and additive; no breaking changes to existing APIs.
- Future enhancement: consider adding an overload accepting a custom parser delegate to support AOT-safe streaming in a future minor release.
