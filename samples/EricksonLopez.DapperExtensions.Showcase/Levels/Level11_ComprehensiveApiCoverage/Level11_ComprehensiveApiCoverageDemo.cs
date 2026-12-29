// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.DapperExtensions.MariaDb.TypeHandlers;
using EricksonLopez.DapperExtensions.MultiMap;
using EricksonLopez.DapperExtensions.MySql.TypeHandlers;
using EricksonLopez.DapperExtensions.OpenTelemetry;
using EricksonLopez.DapperExtensions.Oracle.TypeHandlers;
using EricksonLopez.DapperExtensions.PostgreSql.Configuration;
using EricksonLopez.DapperExtensions.PostgreSql.TypeHandlers;
using EricksonLopez.DapperExtensions.Resilience;
using EricksonLopez.DapperExtensions.Showcase.Infrastructure;
using EricksonLopez.DapperExtensions.Showcase.Models;
using EricksonLopez.DapperExtensions.Showcase.Support;
using EricksonLopez.DapperExtensions.Sqlite.TypeHandlers;
using EricksonLopez.DapperExtensions.SqlServer.TypeHandlers;
using EricksonLopez.DapperExtensions.Streaming;
using EricksonLopez.DapperExtensions.TypeHandlers;
using EricksonLopez.Pagination.Abstractions;
using EricksonLopez.Resilience;
using EricksonLopez.SqlBuilder.Abstractions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Polly;
using MariaDbPagination = EricksonLopez.DapperExtensions.MariaDb.Pagination.PagedQueryExtensions;
using MariaDbTx = EricksonLopez.DapperExtensions.MariaDb.Transactions.TransactionExtensions;
using MySqlPagination = EricksonLopez.DapperExtensions.MySql.Pagination.PagedQueryExtensions;
using MySqlTx = EricksonLopez.DapperExtensions.MySql.Transactions.TransactionExtensions;
using OracleTx = EricksonLopez.DapperExtensions.Oracle.Transactions.TransactionExtensions;
using PostgreSqlPagination = EricksonLopez.DapperExtensions.PostgreSql.Pagination.PagedQueryExtensions;
using PostgreSqlTx = EricksonLopez.DapperExtensions.PostgreSql.Transactions.TransactionExtensions;
using SqlServerTx = EricksonLopez.DapperExtensions.SqlServer.Transactions.TransactionExtensions;

namespace EricksonLopez.DapperExtensions.Showcase.Levels.Level11_ComprehensiveApiCoverage;

public sealed class ShowcaseJsonData
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}
public sealed class Level11_ComprehensiveApiCoverageDemo : ILevel
{
    public int LevelNumber => 11;
    public string Title => "Comprehensive Public API Coverage Gate";
    Task ILevel.RunAsync() => RunAsync();

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("AOT", "IL3050")]
    public static async Task RunAsync()
    {
        ConsoleHelper.PrintHeader(
            11,
            "Comprehensive API Coverage",
            "Living verification of all 12 packages: Resilience (34 methods), TypeHandlers (AOT), Streaming (4 overloads), MultiMapBuilder (AST + FromCompiled), Dialects, and OpenTelemetry.");

        // SqlResilienceDefaults — Polly ResiliencePipeline family (18 methods)
        ConsoleHelper.PrintStep("A-B. SqlResilienceDefaults — Polly ResiliencePipeline Family (18 methods)");

        var pollyForSqlServer = SqlResilienceDefaults.ForSqlServer();
        var pollyForSqlServerCb = SqlResilienceDefaults.ForSqlServerWithCircuitBreaker();
        var pollyForPostgreSql = SqlResilienceDefaults.ForPostgreSql();
        var pollyForPostgreSqlCb = SqlResilienceDefaults.ForPostgreSqlWithCircuitBreaker();
        var pollyForMySql = SqlResilienceDefaults.ForMySql();
        var pollyForMySqlCb = SqlResilienceDefaults.ForMySqlWithCircuitBreaker();
        var pollyForMariaDb = SqlResilienceDefaults.ForMariaDb();
        var pollyForMariaDbCb = SqlResilienceDefaults.ForMariaDbWithCircuitBreaker();
        var pollyForSqlite = SqlResilienceDefaults.ForSqlite();
        var pollyForSqliteCb = SqlResilienceDefaults.ForSqliteWithCircuitBreaker();
        var pollyForOracle = SqlResilienceDefaults.ForOracle();
        var pollyForOracleCb = SqlResilienceDefaults.ForOracleWithCircuitBreaker();

        var sqliteDetector = SqliteTransientErrorDetector.Default;
        var pollyStandard = SqlResilienceDefaults.Standard(sqliteDetector);
        var pollyStandardTyped = SqlResilienceDefaults.Standard<int>(sqliteDetector);
        var pollyStandardCb = SqlResilienceDefaults.StandardWithCircuitBreaker(sqliteDetector);
        var pollyStandardCbTyped = SqlResilienceDefaults.StandardWithCircuitBreaker<int>(sqliteDetector);
        var pollyAggressive = SqlResilienceDefaults.Aggressive(sqliteDetector);
        var pollyConservative = SqlResilienceDefaults.Conservative(sqliteDetector);

        _ = (pollyForSqlServer, pollyForSqlServerCb, pollyForPostgreSql, pollyForPostgreSqlCb,
            pollyForMySql, pollyForMySqlCb, pollyForMariaDb, pollyForMariaDbCb,
            pollyForSqliteCb, pollyForOracle, pollyForOracleCb,
            pollyStandard, pollyStandardTyped, pollyStandardCb, pollyStandardCbTyped,
            pollyAggressive, pollyConservative);
        ConsoleHelper.PrintSuccess("All 18 Polly ResiliencePipeline factory methods instantiated (including ForMariaDb & ForMariaDbWithCircuitBreaker).");

        // SqlResilienceDefaults — EricksonLopez canonical IResiliencePipeline family (16 methods)
        ConsoleHelper.PrintStep("C. SqlResilienceDefaults — EL IResiliencePipeline Family (16 methods)");

        IResiliencePipeline elStdPipeline = SqlResilienceDefaults.StandardPipeline(sqliteDetector);
        IResiliencePipeline elStdCbPipeline = SqlResilienceDefaults.StandardWithCircuitBreakerPipeline(sqliteDetector);
        IResiliencePipeline elAggPipeline = SqlResilienceDefaults.AggressivePipeline(sqliteDetector);
        IResiliencePipeline elConsPipeline = SqlResilienceDefaults.ConservativePipeline(sqliteDetector);

        IResiliencePipeline elSqlServerPipeline = SqlResilienceDefaults.ForSqlServerPipeline();
        IResiliencePipeline elSqlServerCbPipeline = SqlResilienceDefaults.ForSqlServerWithCircuitBreakerPipeline();
        IResiliencePipeline elPostgreSqlPipeline = SqlResilienceDefaults.ForPostgreSqlPipeline();
        IResiliencePipeline elPostgreSqlCbPipe = SqlResilienceDefaults.ForPostgreSqlWithCircuitBreakerPipeline();
        IResiliencePipeline elMySqlPipeline = SqlResilienceDefaults.ForMySqlPipeline();
        IResiliencePipeline elMySqlCbPipeline = SqlResilienceDefaults.ForMySqlWithCircuitBreakerPipeline();
        IResiliencePipeline elMariaDbPipeline = SqlResilienceDefaults.ForMariaDbPipeline();
        IResiliencePipeline elMariaDbCbPipeline = SqlResilienceDefaults.ForMariaDbWithCircuitBreakerPipeline();
        IResiliencePipeline elSqlitePipeline = SqlResilienceDefaults.ForSqlitePipeline();
        IResiliencePipeline elSqliteCbPipeline = SqlResilienceDefaults.ForSqliteWithCircuitBreakerPipeline();
        IResiliencePipeline elOraclePipeline = SqlResilienceDefaults.ForOraclePipeline();
        IResiliencePipeline elOracleCbPipeline = SqlResilienceDefaults.ForOracleWithCircuitBreakerPipeline();

        _ = (elStdPipeline, elStdCbPipeline, elAggPipeline, elConsPipeline,
            elSqlServerPipeline, elSqlServerCbPipeline, elPostgreSqlPipeline, elPostgreSqlCbPipe,
            elMySqlPipeline, elMySqlCbPipeline, elMariaDbPipeline, elMariaDbCbPipeline,
            elSqliteCbPipeline, elOraclePipeline, elOracleCbPipeline);
        ConsoleHelper.PrintSuccess("All 16 EL IResiliencePipeline factory methods instantiated (including ForMariaDbPipeline & ForMariaDbWithCircuitBreakerPipeline).");

        // Standard TypeHandlers & Native AOT Dialect JSON/JSONB Registrars
        ConsoleHelper.PrintStep("D-E. TypeHandlers & All 6 Native AOT Dialect JSON/JSONB Registrars");

        var sqliteParamDate = new SqliteParameter();
        DateOnlyTypeHandler.Default.SetValue(sqliteParamDate, new DateOnly(2026, 9, 15));
        _ = DateOnlyTypeHandler.Default.Parse(new DateTime(2026, 9, 15));

        var sqliteParamTime = new SqliteParameter();
        TimeOnlyTypeHandler.Default.SetValue(sqliteParamTime, new TimeOnly(8, 30, 0));
        _ = TimeOnlyTypeHandler.Default.Parse(new DateTime(2026, 9, 15, 8, 30, 0));

        var sqliteParamEnum = new SqliteParameter();
        StringEnumTypeHandler<OrderStatus>.Default.SetValue(sqliteParamEnum, OrderStatus.Processing);
        _ = StringEnumTypeHandler<OrderStatus>.Default.Parse("Delivered");

        DapperTypeHandlerRegistrar.RegisterStandardHandlers();
        DapperTypeHandlerRegistrar.RegisterStringEnumHandler<OrderStatus>();
        DapperTypeHandlerRegistrar.RegisterStringEnumHandler<PaymentMethod>();

        // Native AOT JsonTypeInfo<ShowcaseJsonData> registration across all 6 dialects
        var jsonTypeInfo = ShowcaseJsonContext.Default.ShowcaseJsonData;
        NpgsqlTypeHandlerRegistrar.RegisterJsonbHandler(jsonTypeInfo);
        SqlServerTypeHandlerRegistrar.RegisterJsonHandler(jsonTypeInfo);
        MySqlTypeHandlerRegistrar.RegisterJsonHandler(jsonTypeInfo);
        MariaDbTypeHandlerRegistrar.RegisterJsonHandler(jsonTypeInfo);
        OracleTypeHandlerRegistrar.RegisterJsonHandler(jsonTypeInfo);
        SqliteTypeHandlerRegistrar.RegisterJsonHandler(jsonTypeInfo);

        // Verify direct AOT JsonbTypeHandler / JsonTypeHandler instances
        var samplePayload = new ShowcaseJsonData { Key = "tier", Value = "aot" };
        var pgJsonHandler = new JsonbTypeHandler<ShowcaseJsonData>(jsonTypeInfo);
        var pgParam = new Npgsql.NpgsqlParameter();
        pgJsonHandler.SetValue(pgParam, samplePayload);
        _ = pgJsonHandler.Parse(pgParam.Value!);
        ConsoleHelper.PrintSuccess("Standard TypeHandlers and all 6 dialect AOT JsonTypeHandler/JsonbTypeHandler registrars verified.");

        // Streaming, Resilience Overloads, MultiMapBuilder (AST + FromCompiled), Dialects
        ConsoleHelper.PrintStep("F. Streaming (4 overloads), SqlResilienceExtensions, MultiMapBuilder (AST + FromCompiled), & Dialects");

        using var connection = await ShowcaseDbContext.CreateOpenConnectionAsync().ConfigureAwait(false);
        await ShowcaseDbContext.SeedSampleDataAsync(connection).ConfigureAwait(false);

        int s1 = 0;
        await foreach (var _ in connection.StreamAsync<Product>("SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products").ConfigureAwait(false)) s1++;
        int s2 = 0;
        await foreach (var _ in connection.StreamAsync<Product>(new SqlResult("SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products", new Dictionary<string, object?>())).ConfigureAwait(false)) s2++;
        int s3 = 0;
        await foreach (var _ in connection.StreamAsync("SELECT id AS Id, email AS Email, full_name AS FullName, tier AS Tier, registered_date AS RegisteredDate FROM customers", Customer.ReadFromDataReader).ConfigureAwait(false)) s3++;
        int s4 = 0;
        await foreach (var _ in connection.StreamAsync<Product>(new CommandDefinition("SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products")).ConfigureAwait(false)) s4++;
        ConsoleHelper.PrintInfo("StreamAsync 4 overloads row counts", $"{s1} / {s2} / {s3} / {s4}");

        var executeResult = new SqlResult("UPDATE products SET stock_quantity = stock_quantity + 0 WHERE id = 1", new Dictionary<string, object?>());
        _ = await connection.ExecuteWithResilienceAsync(executeResult, elSqlitePipeline).ConfigureAwait(false);
        _ = await connection.ExecuteWithResilienceAsync(executeResult, pollyForSqlite).ConfigureAwait(false);

        var productsResult = new SqlResult("SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products WHERE is_active = 1", new Dictionary<string, object?>());
        _ = await connection.QueryWithResilienceAsync<Product>(productsResult, elSqlitePipeline).ConfigureAwait(false);
        _ = await connection.QueryWithResilienceAsync<Product>(productsResult, pollyForSqlite).ConfigureAwait(false);

        var oneProductResult = new SqlResult("SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products WHERE id = @id", new Dictionary<string, object?> { ["id"] = 1L });
        _ = await connection.QuerySingleWithResilienceAsync<Product>(oneProductResult, elSqlitePipeline).ConfigureAwait(false);
        _ = await connection.QuerySingleWithResilienceAsync<Product>(oneProductResult, pollyForSqlite).ConfigureAwait(false);
        _ = await connection.QuerySingleOrDefaultWithResilienceAsync<Product>(oneProductResult, elSqlitePipeline).ConfigureAwait(false);
        _ = await connection.QuerySingleOrDefaultWithResilienceAsync<Product>(oneProductResult, pollyForSqlite).ConfigureAwait(false);
        _ = await connection.QueryFirstWithResilienceAsync<Product>(productsResult, elSqlitePipeline).ConfigureAwait(false);
        _ = await connection.QueryFirstWithResilienceAsync<Product>(productsResult, pollyForSqlite).ConfigureAwait(false);
        _ = await connection.QueryFirstOrDefaultWithResilienceAsync<Product>(oneProductResult, elSqlitePipeline).ConfigureAwait(false);
        _ = await connection.QueryFirstOrDefaultWithResilienceAsync<Product>(oneProductResult, pollyForSqlite).ConfigureAwait(false);

        var countResult = new SqlResult("SELECT COUNT(*) FROM products", new Dictionary<string, object?>());
        _ = await connection.ExecuteScalarWithResilienceAsync<int>(countResult, elSqlitePipeline).ConfigureAwait(false);
        _ = await connection.ExecuteScalarWithResilienceAsync<int>(countResult, pollyForSqlite).ConfigureAwait(false);
        ConsoleHelper.PrintSuccess("All 14 SqlResilienceExtensions overloads (EL + Polly) verified.");

        // MultiMapBuilder<Order> — AST + FromCompiled (all 8 query methods)
        const string multiMapSql = """
            SELECT o.id AS Id, o.customer_id AS CustomerId, o.order_number AS OrderNumber,
                   o.status AS Status, o.payment_method AS PaymentMethod,
                   o.total_amount AS TotalAmount, o.order_date AS OrderDate,
                   i.id AS ItemSplit, i.id AS Id, i.order_id AS OrderId,
                   i.product_id AS ProductId, i.product_name AS ProductName,
                   i.quantity AS Quantity, i.unit_price AS UnitPrice
            FROM orders o
            LEFT JOIN order_items i ON i.order_id = o.id
            ORDER BY o.id, i.id
            """;

        var compiler = new ShowcaseSqlCompiler();
        var astBuilder = MultiMapBuilder<Order>.Query(new RawSqlQuery(multiMapSql, new Dictionary<string, object?>()))
            .Map<OrderItem>("ItemSplit", setter: (order, item) => order.Items.Add(item));

        _ = (await astBuilder.QueryAsync(connection, compiler).ConfigureAwait(false)).ToList();
        _ = await astBuilder.QueryFirstOrDefaultAsync(connection, compiler).ConfigureAwait(false);
        var groupedList = (await astBuilder.QueryGroupedAsync(connection, compiler, o => o.Id).ConfigureAwait(false)).ToList();
        var firstGrouped = await astBuilder.QueryGroupedFirstOrDefaultAsync(connection, compiler, o => o.Id).ConfigureAwait(false);

        var compiledBuilder = MultiMapBuilder<Order>.FromCompiled(new SqlResult(multiMapSql, new Dictionary<string, object?>()))
            .Map<OrderItem>("ItemSplit", (order, item) => { order.Items.Add(item); return order; });

        var compiledRows = (await compiledBuilder.QueryCompiledAsync(connection).ConfigureAwait(false)).ToList();
        var compiledFirst = await compiledBuilder.QueryCompiledFirstOrDefaultAsync(connection).ConfigureAwait(false);
        var compiledGrouped = (await compiledBuilder.QueryCompiledGroupedAsync(connection, o => o.Id).ConfigureAwait(false)).ToList();
        var compiledFirstGrouped = await compiledBuilder.QueryCompiledGroupedFirstOrDefaultAsync(connection, o => o.Id).ConfigureAwait(false);

        ConsoleHelper.PrintInfo("MultiMap AST (Grouped / First)", $"{groupedList.Count} / {firstGrouped?.OrderNumber}");
        ConsoleHelper.PrintInfo("MultiMap FromCompiled (Flat / First / Grouped / FirstGrouped)",
            $"{compiledRows.Count} / {compiledFirst?.OrderNumber} / {compiledGrouped.Count} / {compiledFirstGrouped?.OrderNumber}");

        // Dialect TransactionExtensions & PagedQueryExtensions verification on DbConnection
        DbConnection dbConn = connection;
        _ = await PostgreSqlTx.ExecuteInTransactionAsync(dbConn, tx => dbConn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products;", transaction: tx)).ConfigureAwait(false);
        _ = await SqlServerTx.ExecuteInTransactionAsync(dbConn, tx => dbConn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products;", transaction: tx)).ConfigureAwait(false);
        _ = await MySqlTx.ExecuteInTransactionAsync(dbConn, tx => dbConn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products;", transaction: tx)).ConfigureAwait(false);
        _ = await MariaDbTx.ExecuteInTransactionAsync(dbConn, tx => dbConn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products;", transaction: tx)).ConfigureAwait(false);
        _ = await OracleTx.ExecuteInTransactionAsync(dbConn, tx => dbConn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products;", transaction: tx)).ConfigureAwait(false);

        var pParams = PaginationParameters.Create(1, 2);
        var cParams = new CursorPaginationParameters { First = 2 };
        _ = await PostgreSqlPagination.QueryPagedAsync<Product>(dbConn, "SELECT id, sku, name FROM products", "SELECT COUNT(*) FROM products", pParams).ConfigureAwait(false);
        _ = await MySqlPagination.QueryPagedAsync<Product>(dbConn, "SELECT id, sku, name FROM products", "SELECT COUNT(*) FROM products", pParams).ConfigureAwait(false);
        _ = await MariaDbPagination.QueryCursorPagedAsync<Product>(dbConn, "SELECT id, sku, name FROM products", "id", cParams, p => p.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)).ConfigureAwait(false);

        // PostgreSqlConnectionOptions.ValidateOrThrow()
        var pgConnOpts = new PostgreSqlConnectionOptions
        {
            ConnectionString = "Host=db.internal;Database=catalog;Username=app_user",
            RejectSuperuserUsername = true
        };
        pgConnOpts.ValidateOrThrow();
        ConsoleHelper.PrintSuccess("Dialect TransactionExtensions, PagedQueryExtensions, and PostgreSqlConnectionOptions.ValidateOrThrow() verified.");

        // OpenTelemetry: DapperDiagnostics + DapperOpenTelemetryOptions + AddDapperOpenTelemetry
        ConsoleHelper.PrintStep("G. OpenTelemetry: DapperDiagnostics, Options & DI");

        ConsoleHelper.PrintInfo("DapperDiagnostics", $"{DapperDiagnostics.SourceName} v{DapperDiagnostics.Version} (ActivitySource={DapperDiagnostics.ActivitySource.Name})");
        ConsoleHelper.PrintInfo("Instruments", $"{DapperDiagnostics.CommandDurationHistogram.Name}, {DapperDiagnostics.CommandExecutionsCounter.Name}, {DapperDiagnostics.BulkRowsCounter.Name}, {DapperDiagnostics.ResilienceRetriesCounter.Name}");
        ConsoleHelper.PrintInfo("Tags", $"{DapperDiagnostics.TagDbSystem}, {DapperDiagnostics.TagDbName}, {DapperDiagnostics.TagDbStatement}, {DapperDiagnostics.TagDbOperation}, {DapperDiagnostics.TagDbRowsAffected}, {DapperDiagnostics.TagServerAddress}, {DapperDiagnostics.TagErrorType}");

        var otelOptions = new DapperOpenTelemetryOptions();
        var services = new ServiceCollection();
        services.AddDapperOpenTelemetry(opt =>
        {
            opt.CaptureSqlStatements = otelOptions.CaptureSqlStatements;
            opt.EnableMetrics = otelOptions.EnableMetrics;
            opt.MaxStatementLength = 2048;
        });
        await using var sp = services.BuildServiceProvider();
        var registeredOtelOptions = sp.GetRequiredService<DapperOpenTelemetryOptions>();
        ConsoleHelper.PrintInfo("AddDapperOpenTelemetry — MaxStatementLength", registeredOtelOptions.MaxStatementLength);

        ConsoleHelper.PrintSuccess("Level 11 — Comprehensive API Coverage completed successfully.");
    }
}
