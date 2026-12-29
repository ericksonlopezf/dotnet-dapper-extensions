<!-- Copyright © Erickson Lopez. MIT License. -->

# Roslyn Analyzers & Source Generators Reference — EricksonLopez.DapperExtensions

Compile-time type safety and Native AOT source generation diagnostics for `EricksonLopez.DapperExtensions.Analyzers` and `EricksonLopez.DapperExtensions.SourceGenerators`.

---

## Rule Summary

| Rule ID | Component | Severity | Category |
|---|---|---|---|
| [`EL_DAP001`](#el_dap001) | `NoDynamicDapperAnalyzer` | Error | TypeSafety |
| [`EL_DAP002`](#el_dap002) | `SqlEntityGenerator` | Error | SourceGeneration |

---

### EL_DAP001

- **Title:** Dynamic Dapper queries are prohibited
- **Severity:** Error
- **Category:** TypeSafety
- **Trigger:** Calling non-generic `Query`, `QueryAsync`, `Read`, or `ExecuteScalar` overloads that materialize `dynamic` rows.
- **Remediation:** Specify an explicit strongly-typed entity, record, or DTO generic argument (for example, `QueryAsync<OrderDto>(...)`).

### EL_DAP002

- **Title:** Types decorated with `[SqlEntity]` must be `partial` and non-abstract
- **Severity:** Error
- **Category:** SourceGeneration
- **Trigger:** Annotating a non-`partial`, `abstract`, or `static` type with `[SqlEntity]`.
- **Remediation:** Declare the `[SqlEntity]` type (and any enclosing types) as `partial` and non-abstract/non-static so `SqlEntityGenerator` can emit `IDataReaderMapper<T>` and `GetMultiMapReaderFactory()`.
