# Performance & Tuning Guide — EricksonLopez.DapperExtensions

A technical reference for optimizing memory allocations, query throughput, and Native AOT performance using **EricksonLopez.DapperExtensions**.

---

## 1. BenchmarkDotNet Performance Results

Benchmarks conducted on `.NET 10.0.14` (`10.0.1426.52326`, SDK `10.0.403`, `net10.0`, `X64 RyuJIT x86-64-v4`, BenchmarkDotNet v0.15.8, AMD Ryzen 7 9800X3D 4.70GHz, Windows 11 `10.0.26300.10251`) using `EricksonLopez.DapperExtensions.PostgreSql.Benchmarks` against live PostgreSQL 16 (**`21` measured rows + `0` `na_error` rows = `21` synced entries** in [`BenchmarkDotNet.Artifacts/results/`](../BenchmarkDotNet.Artifacts/results/); CI regression gate thresholds are tracked separately in [`benchmarks/results/baseline.json`](../benchmarks/results/baseline.json)):

### Bulk Operations Benchmark (PostgreSQL UNNEST vs Row-by-Row)

| Operation | Row Count | Mean Execution Time | Allocated Memory | Speedup (vs Auto-Commit / Single Tx) |
|---|:---:|---:|---:|:---:|
| **Row-by-Row INSERT (auto-commit)** | 100 | 214.617 ms | 205.18 KB | Baseline (1x) |
| **Row-by-Row INSERT (single transaction)** | 100 | 53.870 ms | 219.5 KB | 4.0x |
| **UNNEST BulkInsertAsync** | 100 | **2.485 ms** | **13.76 KB** | **86.4x / 21.7x faster** |
| **Row-by-Row INSERT (auto-commit)** | 1,000 | 2,139.216 ms | 1,859.56 KB | Baseline (1x) |
| **Row-by-Row INSERT (single transaction)** | 1,000 | 485.657 ms | 1,860.25 KB | 4.4x |
| **UNNEST BulkInsertAsync** | 1,000 | **49.573 ms** | **98.13 KB** | **43.2x / 9.8x faster** |
| **Row-by-Row INSERT (auto-commit)** | 10,000 | 21,630.715 ms | 18,594.24 KB | Baseline (1x) |
| **Row-by-Row INSERT (single transaction)** | 10,000 | 4,867.991 ms | 18,594.8 KB | 4.4x |
| **UNNEST BulkInsertAsync** | 10,000 | **73.084 ms** | **943.9 KB** | **296.0x / 66.6x faster** |

### Pagination, JSONB & Transaction Micro-Benchmarks

| Method | Mean Latency | Allocated Memory | Notes |
|---|---:|---:|---|
| `QueryCursorPagedAsync - Deep Keyset (After 8900)` | **0.55 ms** (`554.6 μs`) | 14.73 KB | Keyset B-Tree seek ($O(\log N)$) |
| `QueryPagedAsync - Deep Offset (page 90)` | 1.48 ms (`1,479.8 μs`) | 14.1 KB | Offset scan (page 90) |
| `QueryPagedAsync - 100 rows` | 1.23 ms (`1,232.8 μs`) | 14.11 KB | Standard offset pagination |
| `QueryPagedAsync - 1000 rows` | 1.41 ms (`1,407.5 μs`) | 112.8 KB | Standard offset pagination |
| `QueryPagedMultipleAsync - 100 rows (1 round-trip)` | 0.78 ms (`778.3 μs`) | 13.68 KB | Single round-trip multi-grid |
| `JsonbTypeHandler_AotSerialize_Performance` | **74.17 ns** | 112 B | Source-generated `JsonTypeInfo<T>` |
| `JsonbTypeHandler_AotDeserialize_Performance` | **106.27 ns** | 64 B | Source-generated `JsonTypeInfo<T>` |
| `JsonbTypeHandler_Serialize_Performance` | 89.98 ns | 112 B | Standard `JsonSerializer` |
| `JsonbTypeHandler_Deserialize_Performance` | 123.92 ns | 64 B | Standard `JsonSerializer` |
| `WithUnitOfWorkAsync_Performance` | **3.70 ms** (`3.699 ms`) | 3.56 KB | End-to-end UoW transaction scope |
| `RawNpgsqlTransaction_Performance` | 3.82 ms (`3.822 ms`) | 2.65 KB | Raw Npgsql transaction baseline |
| `ExecuteInTransactionAsync_Performance` | 4.15 ms (`4.150 ms`) | 3.16 KB | Explicit transaction helper |

> [!NOTE]
> The synchronized benchmark catalog holds `21` total PostgreSQL 16 entries (`21` measured `.NET 10.0.14` Ryzen 7 9800X3D rows above and `0` `na_error` rows) across `BulkInsertBenchmarks` (`9`), `PagedQueryBenchmarks` (`5`), `TransactionBenchmarks` (`3`), and `JsonbBenchmarks` (`4`).

> [!TIP]
> Using PostgreSQL `UNNEST` array parameters reduces network latency from $N$ round-trips to a **single round-trip**, delivering multi-order-of-magnitude speedup and **~94–95% lower GC allocations**.

---

## 2. Memory & Zero-Allocation Best Practices

### 1. Keyset Pagination vs `OFFSET`
- **Offset Pagination (`LIMIT x OFFSET y`)**: Reads and discards $Y$ records before returning $X$. At high offsets (e.g. Page 1,000), performance degrades linearly ($O(N)$ scanning).
- **Keyset Pagination (`WHERE id > @CursorId ORDER BY id ASC LIMIT x`)**: Uses index seeks directly to the target record ($O(\log N)$).

```csharp
// Keyset query executes with index seeks
var parameters = new CursorPaginationParameters
{
    First = 50,
    After = cursorToken
};

var page = await connection.QueryCursorPagedAsync<AuditEvent>(
    sql: "SELECT id, payload, created_at FROM audit_events",
    cursorColumn: "id",
    parameters: parameters,
    cursorSelector: a => a.Id.ToString());
```

### 2. MultiMapBuilder Grouping Allocation
`MultiMapBuilder.QueryGroupedAsync` uses an internal dictionary to deduplicate root entities by key selector, eliminating intermediate LINQ `GroupBy` object allocations. Strongly-typed 2-entity through 7-entity mappings invoke direct compiled combiner delegates without intermediate `object[]` boxing arrays.

### 3. Roslyn Source Generated Mappers (Native AOT)
By annotating partial types with `[SqlEntity]`, `EricksonLopez.DapperExtensions.SourceGenerators` implements `IDataReaderMapper<T>` (`T Map(IDataReader)`), static `ReadFromDataReader(IDataReader)`, and `GetMultiMapReaderFactory()` at compile time, completely eliminating runtime reflection, dynamic IL emission, and boxing overhead across `MultiMapBuilder<T>` and `DapperStreamingExtensions.StreamAsync<T>`:

```csharp
[SqlEntity(TableName = "orders")]
public sealed partial class OrderEntity
{
    public long Id { get; set; }
    public decimal Total { get; set; }
    public DateOnly OrderDate { get; set; }
}
```

---

## 3. Running Benchmarks Locally

Execute the PostgreSQL benchmark suite:

```bash
dotnet run --project benchmarks/EricksonLopez.DapperExtensions.PostgreSql.Benchmarks --configuration Release
```
