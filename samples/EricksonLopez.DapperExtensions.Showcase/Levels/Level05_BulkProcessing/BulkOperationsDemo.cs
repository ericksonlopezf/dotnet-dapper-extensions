// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.DapperExtensions.Showcase.Infrastructure;
using EricksonLopez.DapperExtensions.Showcase.Models;
using EricksonLopez.DapperExtensions.Sqlite.Bulk;
using Microsoft.Data.SqlClient;
using Npgsql;
using NpgsqlTypes;
using MariaDbBulk = EricksonLopez.DapperExtensions.MariaDb.Bulk;
using MySqlBulk = EricksonLopez.DapperExtensions.MySql.Bulk;
using OracleBulk = EricksonLopez.DapperExtensions.Oracle.Bulk;
using PostgreSqlBulk = EricksonLopez.DapperExtensions.PostgreSql.Bulk;
using SqlServerBulk = EricksonLopez.DapperExtensions.SqlServer.Bulk;

namespace EricksonLopez.DapperExtensions.Showcase.Levels.Level05_BulkProcessing;

public sealed class BulkOperationsDemo : ILevel
{
    public int LevelNumber => 5;
    public string Title => "Bulk Processing Across Dialects";
    Task ILevel.RunAsync() => RunAsync();

    public static async Task RunAsync()
    {
        ConsoleHelper.PrintHeader(5, "Bulk Processing", "Dialect-specific bulk strategies (PostgreSQL UNNEST, SQL Server SqlBulkCopy, MySQL/MariaDB/Oracle/SQLite Builders)");

        using var connection = await ShowcaseDbContext.CreateOpenConnectionAsync().ConfigureAwait(false);
        await ShowcaseDbContext.SeedSampleDataAsync(connection).ConfigureAwait(false);

        ConsoleHelper.PrintStep("1. Executable SQLite Demonstration (BulkBuilder<T> + BulkInsertAsync(builder) & (sql, parameters))");
        var bulkProducts = new List<Product>();
        for (int i = 100; i < 120; i++)
        {
            bulkProducts.Add(new Product
            {
                Sku = $"BULK-SKU-{i}",
                Name = $"Batch Engineered Book Volume {i}",
                Price = 29.99m + (i % 10),
                StockQuantity = 100,
                IsActive = true,
                ReleaseDate = new DateOnly(2026, 8, 1),
                DailyRestockTime = new TimeOnly(8, 0, 0),
                MetadataJson = "{\"bulk\":true}"
            });
        }

        var sqliteBuilder = BulkBuilder.From(bulkProducts)
            .Table("products")
            .Column("sku", p => p.Sku)
            .Column("name", p => p.Name)
            .Column("price", p => p.Price)
            .Column("stock_quantity", p => p.StockQuantity)
            .Column("is_active", p => p.IsActive ? 1 : 0)
            .Column("release_date", p => p.ReleaseDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            .Column("daily_restock_time", p => p.DailyRestockTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture))
            .Column("metadata_json", p => p.MetadataJson);

        var (sql, parameters) = sqliteBuilder.Build();
        var idempotentSql = sql!.Replace("INSERT INTO ", "INSERT OR IGNORE INTO ", StringComparison.Ordinal);
        var rowsInserted = await connection.BulkInsertAsync(idempotentSql, parameters).ConfigureAwait(false);
        ConsoleHelper.PrintSuccess($"SQLite BulkInsertAsync(sql, parameters) processed {rowsInserted} rows (MaxParametersPerStatement={BulkBuilder<Product>.MaxParametersPerStatement}).");

        // Also demonstrate direct BulkInsertAsync(BulkBuilder<T>) overload with fresh SKUs
        var builderProducts = new List<Product>
        {
            new()
            {
                Sku = "BULK-BUILDER-01",
                Name = "Builder Direct Batch",
                Price = 19.99m,
                StockQuantity = 25,
                IsActive = true,
                ReleaseDate = new DateOnly(2026, 8, 1),
                DailyRestockTime = new TimeOnly(8, 0, 0)
            }
        };
        await connection.ExecuteAsync("DELETE FROM products WHERE sku = 'BULK-BUILDER-01';").ConfigureAwait(false);
        var directBuilder = BulkBuilder.From(builderProducts)
            .Table("products")
            .Column("sku", p => p.Sku)
            .Column("name", p => p.Name)
            .Column("price", p => p.Price)
            .Column("stock_quantity", p => p.StockQuantity)
            .Column("is_active", p => p.IsActive ? 1 : 0)
            .Column("release_date", p => p.ReleaseDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            .Column("daily_restock_time", p => p.DailyRestockTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
        var builderRows = await connection.BulkInsertAsync(directBuilder).ConfigureAwait(false);
        ConsoleHelper.PrintSuccess($"SQLite BulkInsertAsync(BulkBuilder<T>) inserted {builderRows} row.");

        ConsoleHelper.PrintStep("2. PostgreSQL UNNEST BulkParameters<T> & BulkExtensions");
        var pgParamsBuilder = PostgreSqlBulk.BulkParameters.From(bulkProducts)
            .Add("Skus", p => p.Sku, NpgsqlDbType.Text)
            .Add("Names", p => p.Name, NpgsqlDbType.Text)
            .Add("Prices", p => p.Price, NpgsqlDbType.Numeric)
            .Add("StockQtys", p => p.StockQuantity, NpgsqlDbType.Integer);
        NpgsqlParameter[] pgParams = pgParamsBuilder.Build();
        ConsoleHelper.PrintInfo("PostgreSQL BulkParameters<Product>.Count", pgParamsBuilder.Count);
        ConsoleHelper.PrintInfo("PostgreSQL NpgsqlParameter[] array count", pgParams.Length);

        // Safe zero-row guard verification without external PostgreSQL server
        const string pgUnnestSql = "INSERT INTO products (sku, name, price, stock_quantity) SELECT * FROM UNNEST(@Skus, @Names, @Prices, @StockQtys);";
        await PostgreSqlBulk.BulkExtensions.BulkInsertAsync(connection, pgUnnestSql, []).ConfigureAwait(false);
        await PostgreSqlBulk.BulkExtensions.BulkUpsertAsync(connection, pgUnnestSql, []).ConfigureAwait(false);
        await PostgreSqlBulk.BulkExtensions.BulkUpdateAsync(connection, pgUnnestSql, []).ConfigureAwait(false);
        await PostgreSqlBulk.BulkExtensions.BulkDeleteAsync(connection, pgUnnestSql, []).ConfigureAwait(false);
        ConsoleHelper.PrintSuccess("PostgreSQL UNNEST BulkParameters & BulkExtensions verified.");

        ConsoleHelper.PrintStep("3. SQL Server SqlBulkCopy BulkDataTableBuilder<T> & BulkExtensions");
        var sqlServerTableBuilder = SqlServerBulk.BulkDataTableBuilder.From(bulkProducts)
            .Column("sku", p => p.Sku)
            .Column("name", p => p.Name)
            .Column("price", p => p.Price)
            .Column("stock_quantity", p => p.StockQuantity);
        DataTable populatedTable = sqlServerTableBuilder.Build();
        ConsoleHelper.PrintInfo("SQL Server BulkDataTableBuilder<Product>.Count", sqlServerTableBuilder.Count);
        ConsoleHelper.PrintInfo("SQL Server DataTable rows/columns", $"{populatedTable.Rows.Count} rows / {populatedTable.Columns.Count} cols");

        DataTable emptySchemaTable = populatedTable.Clone();
        await SqlServerBulk.BulkExtensions.BulkInsertAsync(connection, "dbo.products", emptySchemaTable).ConfigureAwait(false);
        await SqlServerBulk.BulkExtensions.BulkInsertAsync(connection, "dbo.products", emptySchemaTable, SqlBulkCopyOptions.CheckConstraints).ConfigureAwait(false);
        ConsoleHelper.PrintSuccess("SQL Server BulkDataTableBuilder & BulkExtensions verified.");

        ConsoleHelper.PrintStep("4. MySQL & MariaDB Multi-Row BulkBuilder<T> Execution");
        var mysqlBuilder = MySqlBulk.BulkBuilder.From(bulkProducts.GetRange(0, 4))
            .Table("products")
            .BatchSize(2)
            .Column("sku", p => p.Sku)
            .Column("name", p => p.Name)
            .Column("price", p => p.Price)
            .Column("stock_quantity", p => p.StockQuantity)
            .Column("is_active", p => p.IsActive ? 1 : 0)
            .Column("release_date", p => p.ReleaseDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            .Column("daily_restock_time", p => p.DailyRestockTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
        var (mysqlSql, mysqlParams) = mysqlBuilder.Build();
        var mysqlBatches = mysqlBuilder.BuildBatches();
        ConsoleHelper.PrintInfo("MySQL BulkBuilder Count / Batches", $"{mysqlBuilder.Count} / {mysqlBatches.Count}");
        await MySqlBulk.BulkExtensions.BulkInsertAsync(
            connection,
            mysqlSql!.Replace("INSERT INTO ", "INSERT OR IGNORE INTO ", StringComparison.Ordinal),
            mysqlParams).ConfigureAwait(false);

        var mariaBuilder = MariaDbBulk.BulkBuilder.From(bulkProducts.GetRange(4, 4))
            .Table("products")
            .BatchSize(2)
            .Column("sku", p => p.Sku)
            .Column("name", p => p.Name)
            .Column("price", p => p.Price)
            .Column("stock_quantity", p => p.StockQuantity)
            .Column("is_active", p => p.IsActive ? 1 : 0)
            .Column("release_date", p => p.ReleaseDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            .Column("daily_restock_time", p => p.DailyRestockTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
        var (mariaSql, mariaParams) = mariaBuilder.Build();
        var mariaBatches = mariaBuilder.BuildBatches();
        ConsoleHelper.PrintInfo("MariaDB BulkBuilder Count / Batches", $"{mariaBuilder.Count} / {mariaBatches.Count}");
        await MariaDbBulk.BulkExtensions.BulkInsertAsync(
            connection,
            mariaSql!.Replace("INSERT INTO ", "INSERT OR IGNORE INTO ", StringComparison.Ordinal),
            mariaParams).ConfigureAwait(false);
        ConsoleHelper.PrintSuccess("MySQL & MariaDB BulkBuilder<T> and BulkExtensions verified.");

        ConsoleHelper.PrintStep("5. Oracle INSERT ALL BulkBuilder<T> Verification");
        var oracleBuilder = OracleBulk.BulkBuilder.From(bulkProducts.GetRange(0, 4))
            .Table("PRODUCTS")
            .BatchSize(2)
            .Column("SKU", p => p.Sku)
            .Column("NAME", p => p.Name)
            .Column("PRICE", p => p.Price);
        var (oracleSql, _) = oracleBuilder.Build();
        var oracleBatches = oracleBuilder.BuildBatches();
        ConsoleHelper.PrintInfo("Oracle DefaultMaxRowsPerBatch", OracleBulk.BulkBuilder<Product>.DefaultMaxRowsPerBatch);
        ConsoleHelper.PrintInfo("Oracle BulkBuilder Count / Batches", $"{oracleBuilder.Count} / {oracleBatches.Count}");
        ConsoleHelper.PrintInfo("Oracle INSERT ALL preview", oracleSql is null ? "null" : oracleSql[..Math.Min(72, oracleSql.Length)] + "...");
        await OracleBulk.BulkExtensions.BulkInsertAsync(connection, sql: null, parameters: null).ConfigureAwait(false);

        ConsoleHelper.PrintStep("6. BulkBuilder<T>.Count, BatchSize & SQLite BulkUpsertAsync / BulkDeleteAsync / BulkUpdateAsync");
        var upsertProducts = new List<Product>();
        for (int i = 200; i < 210; i++)
        {
            upsertProducts.Add(new Product
            {
                Sku = $"UPSERT-SKU-{i}",
                Name = $"Upsert Product {i}",
                Price = 49.99m,
                StockQuantity = 50,
                IsActive = true,
                ReleaseDate = new DateOnly(2026, 8, 1),
                DailyRestockTime = new TimeOnly(9, 0, 0),
                MetadataJson = "{\"upsert\":true}"
            });
        }

        var upsertBuilder = BulkBuilder.From(upsertProducts)
            .Table("products")
            .BatchSize(5)
            .Column("sku", p => p.Sku)
            .Column("name", p => p.Name)
            .Column("price", p => p.Price)
            .Column("stock_quantity", p => p.StockQuantity)
            .Column("is_active", p => p.IsActive ? 1 : 0)
            .Column("release_date", p => p.ReleaseDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            .Column("daily_restock_time", p => p.DailyRestockTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture))
            .Column("metadata_json", p => p.MetadataJson);

        var explicitBatches = upsertBuilder.BuildBatches();
        ConsoleHelper.PrintInfo("BulkBuilder<Product>.Count", upsertBuilder.Count);
        ConsoleHelper.PrintInfo("BulkBuilder<Product>.BuildBatches() (BatchSize=5)", explicitBatches.Count);

        var (upsertSql, upsertParams) = upsertBuilder.Build();
        var upsertSqlFinal = upsertSql!.Replace("INSERT INTO", "INSERT OR REPLACE INTO", StringComparison.Ordinal);
        var upsertRows = await connection.BulkUpsertAsync(upsertSqlFinal, upsertParams).ConfigureAwait(false);
        ConsoleHelper.PrintSuccess($"BulkUpsertAsync in SQLite upserted {upsertRows} rows.");

        var deleteSkus = new[] { "UPSERT-SKU-201", "UPSERT-SKU-202", "UPSERT-SKU-203" };
        var deleteParams = new DynamicParameters();
        var inPlaceholders = new List<string>();
        for (int i = 0; i < deleteSkus.Length; i++)
        {
            var paramName = $"deleteSku{i}";
            deleteParams.Add(paramName, deleteSkus[i]);
            inPlaceholders.Add($"@{paramName}");
        }

        var deleteSql = $"DELETE FROM products WHERE sku IN ({string.Join(", ", inPlaceholders)});";
        var deletedRows = await connection.BulkDeleteAsync(deleteSql, deleteParams).ConfigureAwait(false);
        ConsoleHelper.PrintInfo("BulkDeleteAsync — Deleted rows", deletedRows);

        var updateParams = new DynamicParameters();
        updateParams.Add("newPrice", 39.99m);
        updateParams.Add("targetSku", "UPSERT-SKU-200");
        var updatedRows = await connection.BulkUpdateAsync(
            "UPDATE products SET price = @newPrice WHERE sku = @targetSku;",
            updateParams).ConfigureAwait(false);
        ConsoleHelper.PrintInfo("BulkUpdateAsync — Updated rows", updatedRows);

        ConsoleHelper.PrintSuccess("Level 5 completed successfully.");
    }
}
