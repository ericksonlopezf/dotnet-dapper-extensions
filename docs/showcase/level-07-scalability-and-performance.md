# Level 07: Scalability & Native AOT (Zero-Reflection)

## 1. Goal
Achieve maximum throughput and 100% Native AOT trimming compatibility using compile-time source-generated row mappers (`SqlEntityGenerator` & `[SqlEntity]`).

---

## 2. Compilation Architecture (Roslyn Incremental Generator)

```mermaid
graph LR
    Code["[SqlEntity] public partial class Customer"] --> Generator["SqlEntityGenerator"]
    Generator --> Output["Customer_SqlEntityMapper.g.cs"]
    Output --> Method1["ReadFromDataReader(IDataReader)"]
    Output --> Method2["IDataReaderMapper&lt;T&gt;.Map(IDataReader)"]
    Output --> Method3["GetMultiMapReaderFactory()"]
    Method1 --> AOT["Native AOT Compilation (Zero Reflection / Zero Emit)"]
    Method2 --> AOT
    Method3 --> AOT
```

---

## 3. Entity Decoration
Annotate domain entities with `[SqlEntity]` and declare them as `partial`:

```csharp
using EricksonLopez.DapperExtensions;

[SqlEntity(TableName = "customers")]
public sealed partial class Customer
{
    public long Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public CustomerTier Tier { get; set; }
    public DateOnly RegisteredDate { get; set; }
}
```

---

## 4. Source-Generated Hydration

### Direct Reading from `IDataReader`
```csharp
using var command = connection.CreateCommand();
command.CommandText = "SELECT id, email, full_name AS FullName FROM customers WHERE id = 1;";
using var reader = await command.ExecuteReaderAsync();

if (reader.Read())
{
    // Generated at compile time: zero reflection, zero boxing, zero runtime IL emit
    var customer = Customer.ReadFromDataReader(reader);
    IDataReaderMapper<Customer> generatedMapper = customer;
    var viaInterface = generatedMapper.Map(reader);
    Console.WriteLine($"Hydrated: {viaInterface.FullName} ({customer.Email})");
}
```

### MultiMap Factory, AOT JSON & `StreamAsync<T>` Overloads
```csharp
using EricksonLopez.DapperExtensions.MultiMap;
using EricksonLopez.DapperExtensions.Showcase.Support;
using EricksonLopez.DapperExtensions.Sqlite.TypeHandlers;
using EricksonLopez.DapperExtensions.Streaming;

// Generated static factory method
var factory = Customer.GetMultiMapReaderFactory();

var descriptor = new MultiMapDescriptor(
    entityType: typeof(Customer),
    tableName: "customers",
    columnNames: ["Id", "Email", "FullName", "Tier", "RegisteredDate"],
    readerFactory: factory);

// Native AOT JSON serialization via JsonTypeInfo<T>
var aotHandler = new JsonTypeHandler<ProductMetadata>(ShowcaseJsonContext.Default.ProductMetadata);

// O(1) Unbuffered Streaming — all 4 overloads (SQL, SqlResult, custom rowParser, CommandDefinition)
await foreach (var item in connection.StreamAsync<Product>("SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products"))
{
    _ = item.Sku;
}

await foreach (var c in connection.StreamAsync<Customer>(
    "SELECT id AS Id, email AS Email, full_name AS FullName, tier AS Tier, registered_date AS RegisteredDate FROM customers",
    rowParser: Customer.ReadFromDataReader))
{
    _ = c.Email;
}
```

---

## 5. Performance Characteristics & Compile-Time Guards
- **Zero Reflection Overhead**: Directly reads columns by ordinal from the ADO.NET reader.
- **Zero IL Emission**: No `DynamicMethod` or `Reflection.Emit` calls, guaranteeing full Native AOT safety.
- **Microsecond Materialization**: In-memory throughput of 10,000+ objects in under 1ms.
- **Roslyn Compile-Time Guards**: `EL_DAP001` (`NoDynamicDapperAnalyzer`) forbids un-typed `dynamic` Dapper queries; `EL_DAP002` (`SqlEntityGenerator`) requires `[SqlEntity]` classes to be `partial`.

---

## 6. Source Code Reference
- Executable Showcase: [`samples/EricksonLopez.DapperExtensions.Showcase/Levels/Level07_ScalabilityAndPerformance/NativeAotAndPerformanceDemo.cs`](../../samples/EricksonLopez.DapperExtensions.Showcase/Levels/Level07_ScalabilityAndPerformance/NativeAotAndPerformanceDemo.cs)
