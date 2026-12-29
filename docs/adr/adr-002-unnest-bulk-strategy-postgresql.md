# ADR-002: PostgreSQL UNNEST Bulk Operation Strategy

## Status
Accepted

## Date
2026-09-04

## Context
High-throughput batch inserting and upserting in PostgreSQL often suffers from row-by-row overhead or complex `COPY` stream setup that is hard to combine with transactions and Dapper parameters.

## Decision
Use PostgreSQL's `UNNEST` function with strongly-typed arrays (`BulkParameters<T>` -> `NpgsqlParameter[]` with `NpgsqlDbType.Array | elementType`) as the primary bulk insert and upsert mechanism (`BulkInsertAsync` / `BulkUpsertAsync`), executing the entire uniform-length array payload in a single network round-trip (callers streaming millions of rows partition input slices at the application boundary, e.g., 5,000–20,000 rows per `BulkParameters.From(chunk)` call).

## Rationale
- Executes the typed column arrays in a single round-trip query without `COPY` binary stream limitations.
- Operates within standard `IDbTransaction` and Dapper connections.
- Benchmarks show orders-of-magnitude throughput improvement over row-by-row execution while remaining fully Native AOT safe.

## Consequences
- Predictable execution plans, bounded parameter buffer allocation, and minimal round-trip latency.
