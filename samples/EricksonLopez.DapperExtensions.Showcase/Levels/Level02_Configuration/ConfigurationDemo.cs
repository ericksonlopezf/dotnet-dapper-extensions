// Copyright © Erickson Lopez. MIT License.
using System;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.DapperExtensions.DependencyInjection;
using EricksonLopez.DapperExtensions.PostgreSql.Configuration;
using EricksonLopez.DapperExtensions.Resilience;
using EricksonLopez.DapperExtensions.Showcase.Infrastructure;
using EricksonLopez.DapperExtensions.Showcase.Models;
using EricksonLopez.DapperExtensions.Showcase.Support;
using EricksonLopez.DapperExtensions.Sqlite.TypeHandlers;
using EricksonLopez.DapperExtensions.TypeHandlers;
using Microsoft.Extensions.DependencyInjection;

namespace EricksonLopez.DapperExtensions.Showcase.Levels.Level02_Configuration;

public sealed class ConfigurationDemo : ILevel
{
    public int LevelNumber => 2;
    public string Title => "Full Configuration & Type Handlers";
    Task ILevel.RunAsync() => RunAsync();

    public static async Task RunAsync()
    {
        ConsoleHelper.PrintHeader(2, "Full Configuration", "Configuration options, standard TypeHandlers, Enum Handlers, AOT JSON Handlers, and PostgreSQL RLS guard");

        ConsoleHelper.PrintStep("1. Manual Global Registration of TypeHandlers (Native AOT Safe)");
        DapperTypeHandlerRegistrar.RegisterStandardHandlers();
        ConsoleHelper.PrintSuccess("DateOnlyTypeHandler and TimeOnlyTypeHandler registered globally.");

        DapperTypeHandlerRegistrar.RegisterStringEnumHandler<OrderStatus>();
        DapperTypeHandlerRegistrar.RegisterStringEnumHandler<PaymentMethod>();
        DapperTypeHandlerRegistrar.RegisterStringEnumHandler<CustomerTier>();
        ConsoleHelper.PrintSuccess("StringEnumTypeHandler registered for OrderStatus, PaymentMethod, and CustomerTier.");

        // Native AOT zero-reflection JSON registration using ShowcaseJsonContext
        SqliteTypeHandlerRegistrar.RegisterJsonHandler(ShowcaseJsonContext.Default.ProductMetadata);
        ConsoleHelper.PrintSuccess("JsonTypeHandler<ProductMetadata> registered with AOT JsonTypeInfo<T> for SQLite.");

        ConsoleHelper.PrintStep("2. Advanced Configuration via IServiceCollection & All DapperExtensionsOptions");
        var services = new ServiceCollection();
        services.AddDapperExtensions(options =>
        {
            options.RegisterStandardTypeHandlers = true;
            options.RegisterTransientErrorDetectors = true;
            options.RegisterResiliencePipelines = true;
            options.DefaultProviderKey = DapperServiceKeys.Sqlite;
        });

        await using var provider = services.BuildServiceProvider();
        var defaultDetector = provider.GetRequiredService<ISqlTransientErrorDetector>();
        var pgDetector = provider.GetService<PostgreSqlTransientErrorDetector>();
        var sqlServerDetector = provider.GetService<SqlServerTransientErrorDetector>();
        var sqliteDetector = provider.GetService<SqliteTransientErrorDetector>();

        ConsoleHelper.PrintInfo("Default unkeyed ISqlTransientErrorDetector", defaultDetector.GetType().Name);
        ConsoleHelper.PrintInfo("PostgreSQL Detector in DI", pgDetector != null ? "Registered (Singleton)" : "Not registered");
        ConsoleHelper.PrintInfo("SQL Server Detector in DI", sqlServerDetector != null ? "Registered (Singleton)" : "Not registered");
        ConsoleHelper.PrintInfo("SQLite Detector in DI", sqliteDetector != null ? "Registered (Singleton)" : "Not registered");

        ConsoleHelper.PrintStep("3. Runtime Verification of TypeHandlers & Native AOT JSON Round-Trip");
        using var connection = await ShowcaseDbContext.CreateOpenConnectionAsync().ConfigureAwait(false);
        await ShowcaseDbContext.SeedSampleDataAsync(connection).ConfigureAwait(false);

        const string orderSql = "SELECT id, customer_id AS CustomerId, order_number AS OrderNumber, status AS Status, payment_method AS PaymentMethod, total_amount AS TotalAmount, order_date AS OrderDate FROM orders WHERE id = 1;";
        var order = await connection.QuerySingleAsync<Order>(orderSql).ConfigureAwait(false);

        ConsoleHelper.PrintInfo("Order Number", order.OrderNumber);
        ConsoleHelper.PrintInfo("Order Status (Enum)", order.Status);
        ConsoleHelper.PrintInfo("Payment Method (Enum)", order.PaymentMethod);
        ConsoleHelper.PrintInfo("Order Date (DateOnly)", order.OrderDate);

        var parsedMeta = await connection.QuerySingleAsync<ProductMetadata>(
            "SELECT metadata_json FROM products WHERE id = 1;").ConfigureAwait(false);
        ConsoleHelper.PrintInfo("AOT ProductMetadata.Format", parsedMeta.Format);

        var newProduct = new Product
        {
            Sku = "PROD-CFG-01",
            Name = "Domain-Driven Design with .NET",
            Price = 79.99m,
            StockQuantity = 40,
            IsActive = true,
            ReleaseDate = new DateOnly(2026, 8, 20),
            DailyRestockTime = new TimeOnly(14, 30, 0),
            MetadataJson = "{\"format\":\"hardcover\",\"weight_g\":720}"
        };

        const string insertSql = """
            INSERT OR IGNORE INTO products (sku, name, price, stock_quantity, is_active, release_date, daily_restock_time, metadata_json)
            VALUES (@Sku, @Name, @Price, @StockQuantity, @IsActive, @ReleaseDate, @DailyRestockTime, @MetadataJson);
            """;

        await connection.ExecuteAsync(insertSql, newProduct).ConfigureAwait(false);
        ConsoleHelper.PrintSuccess("Insert with DateOnly, TimeOnly, and JSON executed successfully.");

        ConsoleHelper.PrintStep("4. AddDapperTypeHandlers() — Standalone TypeHandler Registration");
        var servicesTypeOnly = new ServiceCollection();
        servicesTypeOnly.AddDapperTypeHandlers();
        ConsoleHelper.PrintSuccess("AddDapperTypeHandlers() executed. DateOnly and TimeOnly handlers registered in Dapper.");
        ConsoleHelper.PrintInfo("ServiceCollection Count (TypeHandlers only)", servicesTypeOnly.Count);

        ConsoleHelper.PrintStep("5. AddDapperTransientErrorDetectors() — Standalone Error Detector Registration");
        var servicesDetectorsOnly = new ServiceCollection();
        servicesDetectorsOnly.AddDapperTransientErrorDetectors();
        await using var detectorsProvider = servicesDetectorsOnly.BuildServiceProvider();

        var pgDet = detectorsProvider.GetService<PostgreSqlTransientErrorDetector>();
        var sqlDet = detectorsProvider.GetService<SqlServerTransientErrorDetector>();
        var mysDet = detectorsProvider.GetService<MySqlTransientErrorDetector>();
        var sqliteDet = detectorsProvider.GetService<SqliteTransientErrorDetector>();
        var oracleDet = detectorsProvider.GetService<OracleTransientErrorDetector>();

        ConsoleHelper.PrintInfo("PostgreSqlTransientErrorDetector (DI)", pgDet != null ? "Registered" : "Not registered");
        ConsoleHelper.PrintInfo("SqlServerTransientErrorDetector (DI)", sqlDet != null ? "Registered" : "Not registered");
        ConsoleHelper.PrintInfo("MySqlTransientErrorDetector (DI)", mysDet != null ? "Registered" : "Not registered");
        ConsoleHelper.PrintInfo("SqliteTransientErrorDetector (DI)", sqliteDet != null ? "Registered" : "Not registered");
        ConsoleHelper.PrintInfo("OracleTransientErrorDetector (DI)", oracleDet != null ? "Registered" : "Not registered");
        ConsoleHelper.PrintSuccess("AddDapperTransientErrorDetectors() registered all 5 provider detectors as Singleton.");

        ConsoleHelper.PrintStep("6. AddDapperResiliencePipelines() & DapperServiceKeys");
        var servicesPipelines = new ServiceCollection();
        servicesPipelines.AddDapperResiliencePipelines();
        await using var pipelinesProvider = servicesPipelines.BuildServiceProvider();

        string[] allKeys =
        [
            DapperServiceKeys.PostgreSql,
            DapperServiceKeys.SqlServer,
            DapperServiceKeys.MySql,
            DapperServiceKeys.MariaDb,
            DapperServiceKeys.Sqlite,
            DapperServiceKeys.Oracle
        ];

        foreach (var key in allKeys)
        {
            var pipeline = pipelinesProvider.GetKeyedService<EricksonLopez.Resilience.IResiliencePipeline>(key);
            ConsoleHelper.PrintInfo($"Keyed '{key}' IResiliencePipeline", pipeline != null ? "Registered" : "Missing");
        }

        ConsoleHelper.PrintStep("7. PostgreSqlConnectionOptions — Least-Privilege RLS Guard");
        var validPgOptions = new PostgreSqlConnectionOptions
        {
            ConnectionString = "Host=localhost;Port=5432;Database=app_db;Username=app_user;Password=ephemeral",
            RejectSuperuserUsername = true
        };
        validPgOptions.ValidateOrThrow();
        ConsoleHelper.PrintSuccess("PostgreSqlConnectionOptions.ValidateOrThrow() accepted least-privilege 'app_user'.");

        var unsafePgOptions = new PostgreSqlConnectionOptions
        {
            ConnectionString = "Host=localhost;Port=5432;Database=app_db;Username=postgres;Password=ephemeral",
            RejectSuperuserUsername = true
        };

        try
        {
            unsafePgOptions.ValidateOrThrow();
        }
        catch (InvalidOperationException ex)
        {
            ConsoleHelper.PrintSuccess($"PostgreSqlConnectionOptions.ValidateOrThrow() rejected superuser role: {ex.Message}");
        }

        ConsoleHelper.PrintSuccess("Level 2 completed successfully.");
    }
}
