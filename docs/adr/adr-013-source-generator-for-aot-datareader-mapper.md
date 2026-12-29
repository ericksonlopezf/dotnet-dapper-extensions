# ADR-013: Source Generator for Zero-Reflection Native AOT IDataReaderMapper

## Status
Accepted

## Date
2026-09-04

## Context
High-throughput Native AOT applications avoid reflection and runtime code emission (`Reflection.Emit`). While `MultiMapBuilder<TReturn>` supports manual parsers via `IDataReaderMapper<T>`, hand-writing mapping methods for multiple entities is error-prone and tedious.

## Decision
1. Deliver Roslyn incremental generator `EricksonLopez.DapperExtensions.SourceGenerators`.
2. Inspect types annotated with `[SqlEntity]`.
3. Generate zero-reflection `ReadFromDataReader(IDataReader reader)` and static factory method `GetMultiMapReaderFactory()` mapping properties directly by ordinal index.

## Consequences
- Guaranteed 100% Native AOT compatibility with zero reflection warnings.
- Maximum possible throughput matching hand-written ADO.NET hydration code.

## Implementation Clarification: `IDataReaderMapper<T>` and Static Factory Methods

The Roslyn generator implements `IDataReaderMapper<T>` directly on the annotated `partial` type (`class`, `record`, `struct`, `record struct`) and emits three members:
- `public T Map(IDataReader reader) => ReadFromDataReader(reader);` — instance `IDataReaderMapper<T>` contract.
- `public static T ReadFromDataReader(IDataReader reader)` — maps a single row with ordinal caching and `snake_case` column fallback.
- `public static Func<IDataReader, object> GetMultiMapReaderFactory()` — returns a hoisted-ordinal factory for `MultiMapBuilder<T>` and `DapperStreamingExtensions.StreamAsync<T>`.

Developers may also implement `IDataReaderMapper<T>` manually on dedicated mapper types when custom projection or constructor injection is required.

