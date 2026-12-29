# Level 05: High-Throughput Bulk Processing

## 1. Goal
Execute high-performance bulk operations (`INSERT`, `UPSERT`, `UPDATE`, `DELETE`) tailored to each database engine's native capabilities.

---

## 2. Dialect Execution Matrix

```mermaid
graph TD
    Data["IReadOnlyList&lt;TEntity&gt;"] --> Target{"Target Provider"}
    Target -->|PostgreSQL| Pg["BulkParameters.From + UNNEST"]
    Target -->|SQL Server| Ms["BulkDataTableBuilder.From + SqlBulkCopy"]
    Target -->|"SQLite / MySQL / MariaDB"| Batch["BulkBuilder.From + Parameterized Batch"]
    Target -->|Oracle| Ora["BulkBuilder.From + INSERT ALL"]
    Pg --> Execution["BulkInsertAsync / BulkUpsertAsync / BulkUpdateAsync / BulkDeleteAsync"]
    Ms --> Execution
    Batch --> Execution
    Ora --> Execution
```

---

## 3. SQLite, MySQL & MariaDB Multi-Row Parameterized Batching

```csharp
using EricksonLopez.DapperExtensions.Sqlite.Bulk;

var builder = BulkBuilder.From(bulkProducts)
    .Table("products")
    .Column("sku", p => p.Sku)
    .Column("name", p => p.Name)
    .Column("price", p => p.Price)
    .Column("stock_quantity", p => p.StockQuantity)
    .Column("is_active", p => p.IsActive ? 1 : 0)
    .Column("release_date", p => p.ReleaseDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
    .Column("daily_restock_time", p => p.DailyRestockTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture))
    .Column("metadata_json", p => p.MetadataJson);

var (sql, parameters) = builder.Build();
var rowsInserted = await connection.BulkInsertAsync(sql!, parameters);
// Or directly: await connection.BulkInsertAsync(builder);
```

### Upsert (`INSERT OR REPLACE`), Update & Delete
```csharp
var (upsertSql, upsertParams) = upsertBuilder.Build();
var sqlFinal = upsertSql!.Replace("INSERT INTO", "INSERT OR REPLACE INTO", StringComparison.Ordinal);

var upsertRows = await connection.BulkUpsertAsync(sqlFinal, upsertParams);
var deletedRows = await connection.BulkDeleteAsync(deleteSql, deleteParams);
var updatedRows = await connection.BulkUpdateAsync(
    "UPDATE products SET price = @newPrice WHERE sku = @targetSku;",
    updateParams);
```

### MySQL & MariaDB Multi-Row Batching
```csharp
using MariaDbBulk = EricksonLopez.DapperExtensions.MariaDb.Bulk;

var mariaBuilder = MariaDbBulk.BulkBuilder.From(bulkProducts.GetRange(4, 4))
    .Table("products")
    .BatchSize(2)
    .Column("sku", p => p.Sku)
    .Column("name", p => p.Name)
    .Column("price", p => p.Price)
    .Column("stock_quantity", p => p.StockQuantity);

var (mariaSql, mariaParams) = mariaBuilder.Build();
var mariaBatches = mariaBuilder.BuildBatches();
await MariaDbBulk.BulkExtensions.BulkInsertAsync(connection, mariaSql!, mariaParams);
```

---

## 4. PostgreSQL UNNEST Bulk Array Ingestion
PostgreSQL `UNNEST` provides 10–30x faster ingestion than standard multi-row inserts:

```csharp
using EricksonLopez.DapperExtensions.PostgreSql.Bulk;
using NpgsqlTypes;

var pgParams = BulkParameters.From(bulkProducts)
    .Add("Skus",      p => p.Sku,           NpgsqlDbType.Text)
    .Add("Names",     p => p.Name,          NpgsqlDbType.Text)
    .Add("Prices",    p => p.Price,         NpgsqlDbType.Numeric)
    .Add("StockQtys", p => p.StockQuantity, NpgsqlDbType.Integer)
    .Build();

const string pgInsertSql = """
    INSERT INTO products (sku, name, price, stock_quantity)
    SELECT * FROM UNNEST(@Skus, @Names, @Prices, @StockQtys);
    """;

await pgConnection.BulkInsertAsync(pgInsertSql, pgParams);
```

---

## 5. SQL Server `SqlBulkCopy` Streaming
```csharp
using EricksonLopez.DapperExtensions.SqlServer.Bulk;

var dataTable = BulkDataTableBuilder.From(bulkProducts)
    .Column("sku",            p => p.Sku)
    .Column("name",           p => p.Name)
    .Column("price",          p => p.Price)
    .Column("stock_quantity", p => p.StockQuantity)
    .Build();

await sqlServerConnection.BulkInsertAsync("dbo.products", dataTable, batchSize: 5000);
```

---

## 6. Oracle `INSERT ALL` Bulk Builder
```csharp
using OracleBulk = EricksonLopez.DapperExtensions.Oracle.Bulk;

var oracleBuilder = OracleBulk.BulkBuilder.From(bulkProducts.GetRange(0, 4))
    .Table("PRODUCTS")
    .BatchSize(2)
    .Column("SKU", p => p.Sku)
    .Column("NAME", p => p.Name)
    .Column("PRICE", p => p.Price);

var (oracleSql, oracleParams) = oracleBuilder.Build();
int maxBatchRows = OracleBulk.BulkBuilder<Product>.DefaultMaxRowsPerBatch; // 500
await OracleBulk.BulkExtensions.BulkInsertAsync(oracleConnection, oracleSql, oracleParams);
```

---

## 7. Source Code Reference
- Executable Showcase: [`samples/EricksonLopez.DapperExtensions.Showcase/Levels/Level05_BulkProcessing/BulkOperationsDemo.cs`](../../samples/EricksonLopez.DapperExtensions.Showcase/Levels/Level05_BulkProcessing/BulkOperationsDemo.cs)
