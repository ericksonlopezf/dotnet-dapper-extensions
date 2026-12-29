// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.DapperExtensions.MultiMap;
using EricksonLopez.DapperExtensions.Showcase.Infrastructure;
using EricksonLopez.DapperExtensions.Showcase.Models;
using EricksonLopez.DapperExtensions.Showcase.Support;
using EricksonLopez.DapperExtensions.Sqlite.TypeHandlers;
using EricksonLopez.DapperExtensions.Streaming;
using EricksonLopez.SqlBuilder.Abstractions;

namespace EricksonLopez.DapperExtensions.Showcase.Levels.Level07_ScalabilityAndPerformance;

public sealed class NativeAotAndPerformanceDemo : ILevel
{
    public int LevelNumber => 7;
    public string Title => "Scalability, Native AOT & Streaming";
    Task ILevel.RunAsync() => RunAsync();

    public static async Task RunAsync()
    {
        ConsoleHelper.PrintHeader(7, "Scalability & Performance", "Native AOT, [SqlEntity] Source Generators, EL_DAP001 Analyzer, JsonSerializerContext, and StreamAsync<T>");

        using var connection = await ShowcaseDbContext.CreateOpenConnectionAsync().ConfigureAwait(false);
        await ShowcaseDbContext.SeedSampleDataAsync(connection).ConfigureAwait(false);

        ConsoleHelper.PrintStep("1. Direct AOT Hydration with Source-Generated ReadFromDataReader & IDataReaderMapper<T>");
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT id AS Id, email AS Email, full_name AS FullName, tier AS Tier, registered_date AS RegisteredDate FROM customers WHERE id = 1;";
            using var reader = await command.ExecuteReaderAsync().ConfigureAwait(false);

            if (reader.Read())
            {
                var customer = Customer.ReadFromDataReader(reader);
                IDataReaderMapper<Customer> generatedMapper = customer;
                var viaInterface = generatedMapper.Map(reader);

                ConsoleHelper.PrintInfo("Generated ID / Email", $"{customer.Id} / {customer.Email}");
                ConsoleHelper.PrintInfo("IDataReaderMapper<Customer>.Map()", viaInterface.FullName);
                ConsoleHelper.PrintInfo("Tier / RegisteredDate", $"{customer.Tier} / {customer.RegisteredDate}");
                ConsoleHelper.PrintSuccess("Entity hydrated directly from IDataReader without reflection or dynamic IL emit.");
            }
        }

        ConsoleHelper.PrintStep("2. MultiMap Descriptor & Factory AOT Integration");
        var factory = Customer.GetMultiMapReaderFactory();
        var attr = (SqlEntityAttribute?)Attribute.GetCustomAttribute(typeof(Customer), typeof(SqlEntityAttribute));
        ConsoleHelper.PrintInfo("[SqlEntity(TableName=...)]", attr?.TableName);
        ConsoleHelper.PrintInfo("MultiMap Reader Factory", factory.Method.Name);

        var descriptor = new MultiMapDescriptor(
            entityType: typeof(Customer),
            tableName: "customers",
            columnNames: ["Id", "Email", "FullName", "Tier", "RegisteredDate"],
            readerFactory: factory);

        ConsoleHelper.PrintInfo("Descriptor", $"{descriptor.TableName} ({descriptor.EntityType.Name}, {descriptor.ColumnNames.Length} columns)");

        ConsoleHelper.PrintStep("3. Native AOT JSON Serialization via ShowcaseJsonContext & JsonTypeInfo<T>");
        var aotHandler = new Sqlite.TypeHandlers.JsonTypeHandler<ProductMetadata>(ShowcaseJsonContext.Default.ProductMetadata);
        var jsonParam = new Microsoft.Data.Sqlite.SqliteParameter();
        aotHandler.SetValue(jsonParam, new ProductMetadata { Format = "hardcover", WeightG = 510 });
        var parsedMetadata = aotHandler.Parse(jsonParam.Value!);
        ConsoleHelper.PrintInfo("AOT JsonTypeHandler<ProductMetadata>.Parse()", $"{parsedMetadata?.Format} ({parsedMetadata?.WeightG}g)");

        ConsoleHelper.PrintStep("4. DapperStreamingExtensions.StreamAsync<T> — All 4 Overloads (O(1) Unbuffered)");
        int overload1Count = 0;
        await foreach (var _ in connection.StreamAsync<Product>(
            "SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products",
            cancellationToken: CancellationToken.None).ConfigureAwait(false))
        {
            overload1Count++;
        }

        var compiledStreamQuery = new SqlResult(
            "SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products WHERE is_active = @active",
            new Dictionary<string, object?> { ["active"] = 1 });
        int overload2Count = 0;
        await foreach (var _ in connection.StreamAsync<Product>(compiledStreamQuery).ConfigureAwait(false))
        {
            overload2Count++;
        }

        int overload3Count = 0;
        await foreach (var _ in connection.StreamAsync<Customer>(
            "SELECT id AS Id, email AS Email, full_name AS FullName, tier AS Tier, registered_date AS RegisteredDate FROM customers",
            rowParser: Customer.ReadFromDataReader).ConfigureAwait(false))
        {
            overload3Count++;
        }

        var cmdDef = new CommandDefinition("SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products");
        int overload4Count = 0;
        await foreach (var _ in connection.StreamAsync<Product>(cmdDef).ConfigureAwait(false))
        {
            overload4Count++;
        }

        ConsoleHelper.PrintInfo("StreamAsync<T> counts (sql / SqlResult / rowParser / CommandDefinition)",
            $"{overload1Count} / {overload2Count} / {overload3Count} / {overload4Count}");

        ConsoleHelper.PrintStep("5. Performance & Throughput Verification (ReadFromDataReader)");
        const int iterations = 10_000;
        using var perfTable = new DataTable();
        perfTable.Columns.Add("Id", typeof(long));
        perfTable.Columns.Add("Email", typeof(string));
        perfTable.Columns.Add("FullName", typeof(string));
        perfTable.Columns.Add("Tier", typeof(string));
        perfTable.Columns.Add("RegisteredDate", typeof(string));
        perfTable.Rows.Add(1L, "perf@example.com", "Perf User", "Platinum", "2026-01-01");

        var sw = Stopwatch.StartNew();
        for (int i = 0; i < iterations; i++)
        {
            using var reader = perfTable.CreateDataReader();
            reader.Read();
            var hydrated = Customer.ReadFromDataReader(reader);
            _ = hydrated.Id;
        }

        sw.Stop();
        ConsoleHelper.PrintSuccess($"Hydrated {iterations:N0} [SqlEntity] Customer rows via ReadFromDataReader in {sw.ElapsedMilliseconds}ms.");
        ConsoleHelper.PrintInfo("Roslyn Compile-Time Guards Active", "EL_DAP001 (NoDynamicDapperAnalyzer) & EL_DAP002 (SqlEntityGenerator)");

        ConsoleHelper.PrintSuccess("Level 7 completed successfully.");
    }
}
