// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.DapperExtensions;
using EricksonLopez.DapperExtensions.DependencyInjection;
using EricksonLopez.DapperExtensions.HealthChecks;
using EricksonLopez.DapperExtensions.MultiMap;
using EricksonLopez.DapperExtensions.OpenTelemetry;
using EricksonLopez.DapperExtensions.Resilience;
using EricksonLopez.DapperExtensions.Sqlite.Bulk;
using EricksonLopez.DapperExtensions.Sqlite.Transactions;
using EricksonLopez.DapperExtensions.Sqlite.TypeHandlers;
using EricksonLopez.DapperExtensions.Streaming;
using EricksonLopez.DapperExtensions.TypeHandlers;
using EricksonLopez.DapperExtensions.UnitOfWork;
using EricksonLopez.SqlBuilder.Abstractions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

#pragma warning disable CA1050
#pragma warning disable CA1303

namespace EricksonLopez.DapperExtensions.AotSmokeTest;

[SqlEntity(TableName = "aot_orders")]
public sealed partial class AotOrder
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public DateOnly OrderDate { get; set; }
    public TestStatus Status { get; set; }
    public List<AotOrderItem> Items { get; } = [];
}

[SqlEntity(TableName = "aot_order_items")]
public sealed partial class AotOrderItem
{
    public int ItemId { get; set; }
    public int OrderId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public decimal UnitPrice { get; set; }
}

public sealed record AotJsonMeta(string Source, int Revision);

[JsonSerializable(typeof(AotJsonMeta))]
internal sealed partial class AotJsonContext : JsonSerializerContext
{
}

internal static class Program
{
    private static int _passedTests;

    private static void Assert([DoesNotReturnIf(false)] bool condition, string testName)
    {
        if (!condition)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"[FAIL] {testName}");
            Console.ResetColor();
            Environment.Exit(1);
        }

        _passedTests++;
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"[PASS] {testName}");
        Console.ResetColor();
    }

    public static async Task Main()
    {
        Console.WriteLine("=================================================");
        Console.WriteLine(" EricksonLopez.DapperExtensions NativeAOT Suite ");
        Console.WriteLine("=================================================");

        var attr = new SqlEntityAttribute { TableName = "users_table" };
        Assert(attr.TableName == "users_table", "SqlEntityAttribute.TableName matches");

        DapperTypeHandlerRegistrar.RegisterStandardHandlers();
        DapperTypeHandlerRegistrar.RegisterStringEnumHandler<TestStatus>();
        SqliteTypeHandlerRegistrar.RegisterJsonHandler(AotJsonContext.Default.AotJsonMeta);
        Assert(SqlMapper.HasTypeHandler(typeof(TestStatus)), "SqlMapper.HasTypeHandler confirms TestStatus is registered");
        Assert(DateOnlyTypeHandler.Default.Parse("2026-09-03") == new DateOnly(2026, 9, 3), "DateOnlyTypeHandler parses ISO string");
        Assert(TimeOnlyTypeHandler.Default.Parse("14:30:15") == new TimeOnly(14, 30, 15), "TimeOnlyTypeHandler parses ISO time");
        Assert(StringEnumTypeHandler<TestStatus>.Default.Parse("inactive") == TestStatus.Inactive, "StringEnumTypeHandler parses case-insensitively");

        var jsonHandler = new JsonTypeHandler<AotJsonMeta>(AotJsonContext.Default.AotJsonMeta);
        var sqliteParam = new SqliteParameter();
        jsonHandler.SetValue(sqliteParam, new AotJsonMeta("aot-binary", 3));
        var roundTrippedJson = jsonHandler.Parse(sqliteParam.Value!);
        Assert(roundTrippedJson == new AotJsonMeta("aot-binary", 3), "Sqlite JsonTypeHandler(JsonTypeInfo<T>) round-trips under Native AOT");

        var pgJsonHandler = new EricksonLopez.DapperExtensions.PostgreSql.TypeHandlers.JsonbTypeHandler<AotJsonMeta>(AotJsonContext.Default.AotJsonMeta);
        var sqlServerJsonHandler = new EricksonLopez.DapperExtensions.SqlServer.TypeHandlers.JsonTypeHandler<AotJsonMeta>(AotJsonContext.Default.AotJsonMeta);
        var mySqlJsonHandler = new EricksonLopez.DapperExtensions.MySql.TypeHandlers.JsonTypeHandler<AotJsonMeta>(AotJsonContext.Default.AotJsonMeta);
        var mariaDbJsonHandler = new EricksonLopez.DapperExtensions.MariaDb.TypeHandlers.JsonTypeHandler<AotJsonMeta>(AotJsonContext.Default.AotJsonMeta);
        var oracleJsonHandler = new EricksonLopez.DapperExtensions.Oracle.TypeHandlers.JsonTypeHandler<AotJsonMeta>(AotJsonContext.Default.AotJsonMeta);
        Assert(
            pgJsonHandler.Parse("{\"Source\":\"pg\",\"Revision\":1}")?.Source == "pg" &&
            sqlServerJsonHandler.Parse("{\"Source\":\"mssql\",\"Revision\":1}")?.Source == "mssql" &&
            mySqlJsonHandler.Parse("{\"Source\":\"mysql\",\"Revision\":1}")?.Source == "mysql" &&
            mariaDbJsonHandler.Parse("{\"Source\":\"mariadb\",\"Revision\":1}")?.Source == "mariadb" &&
            oracleJsonHandler.Parse("{\"Source\":\"oracle\",\"Revision\":1}")?.Source == "oracle",
            "All 6 dialect Json/JsonbTypeHandler(JsonTypeInfo<T>) instances execute zero-reflection under Native AOT");

        var pgOpts = new EricksonLopez.DapperExtensions.PostgreSql.Configuration.PostgreSqlConnectionOptions
        {
            ConnectionString = "Host=127.0.0.1;Database=erp;Username=app_user;Password=secret",
            RejectSuperuserUsername = true
        };
        pgOpts.ValidateOrThrow();
        Assert(true, "PostgreSqlConnectionOptions.ValidateOrThrow executes cleanly under Native AOT");

        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var services = new ServiceCollection();
        services.AddSingleton<IDbConnection>(connection);
        services.AddDapperExtensions(opt =>
        {
            opt.RegisterResiliencePipelines = true;
            opt.DefaultProviderKey = DapperServiceKeys.Sqlite;
        });
        services.AddDapperOpenTelemetry();
        services.AddHealthChecks().AddSqliteDapperHealthCheck("sqlite_aot");

        await using (var sp = services.BuildServiceProvider())
        {
            var detector = sp.GetRequiredKeyedService<ISqlTransientErrorDetector>(DapperServiceKeys.Sqlite);
            var pipeline = sp.GetRequiredKeyedService<EricksonLopez.Resilience.IResiliencePipeline>(DapperServiceKeys.Sqlite);
            Assert(detector is SqliteTransientErrorDetector, "Keyed SqliteTransientErrorDetector resolved under Native AOT");
            Assert(pipeline is not null, "Keyed Sqlite IResiliencePipeline resolved under Native AOT");

            var hcReg = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<HealthCheckServiceOptions>>()
                .Value.Registrations.Single(r => r.Name == "sqlite_aot");
            var report = await hcReg.Factory(sp).CheckHealthAsync(new HealthCheckContext { Registration = hcReg });
            Assert(report.Status == HealthStatus.Healthy, "DapperHealthCheck Healthy under Native AOT without disposing Singleton connection");
            Assert(connection.State == ConnectionState.Open, "Singleton SQLite :memory: connection remains Open after HealthCheck");
        }

        using (var ddlCmd = connection.CreateCommand())
        {
            ddlCmd.CommandText = """
                CREATE TABLE aot_orders (Id INTEGER PRIMARY KEY, Code TEXT NOT NULL, OrderDate TEXT NOT NULL, Status TEXT NOT NULL);
                CREATE TABLE aot_order_items (ItemId INTEGER PRIMARY KEY, OrderId INTEGER NOT NULL, Sku TEXT NOT NULL, UnitPrice TEXT NOT NULL);
                """;
            await ddlCmd.ExecuteNonQueryAsync();
        }

        int tracedSpans = 0;
        using var activityListener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == DapperDiagnostics.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStarted = _ => Interlocked.Increment(ref tracedSpans)
        };
        ActivitySource.AddActivityListener(activityListener);

        var seedOrders = new[]
        {
            new AotOrder { Id = 1, Code = "ORD-AOT-1", OrderDate = new DateOnly(2026, 9, 4), Status = TestStatus.Active },
            new AotOrder { Id = 2, Code = "ORD-AOT-EMPTY", OrderDate = new DateOnly(2026, 9, 5), Status = TestStatus.Inactive }
        };

        int insertedOrders = await connection.TraceBulkOperationAsync(
            "BulkInsert",
            "aot_orders",
            ct => connection.BulkInsertAsync(
                BulkBuilder.From(seedOrders)
                    .Table("aot_orders")
                    .Column("Id", o => o.Id)
                    .Column("Code", o => o.Code)
                    .Column("OrderDate", o => o.OrderDate.ToString("yyyy-MM-dd"))
                    .Column("Status", o => o.Status.ToString()),
                cancellationToken: ct));
        Assert(insertedOrders == 2 && tracedSpans == 1, "BulkBuilder + OpenTelemetry TraceBulkOperationAsync succeeded under Native AOT");

        await using (var uow = await connection.BeginUnitOfWorkAsync())
        {
            int attempts = 0;
            await uow.ExecuteInSavepointWithRetryAsync(
                SqlResilienceDefaults.ForSqlitePipeline(),
                async (activeUow, ct) =>
                {
                    attempts++;
                    var items = new[]
                    {
                        new AotOrderItem { ItemId = 101, OrderId = 1, Sku = "SKU-1", UnitPrice = 125.50m },
                        new AotOrderItem { ItemId = 102, OrderId = 1, Sku = "SKU-2", UnitPrice = 49.95m }
                    };
                    await connection.BulkInsertAsync(
                        BulkBuilder.From(items)
                            .Table("aot_order_items")
                            .Column("ItemId", i => i.ItemId)
                            .Column("OrderId", i => i.OrderId)
                            .Column("Sku", i => i.Sku)
                            .Column("UnitPrice", i => i.UnitPrice.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                        activeUow.Transaction,
                        cancellationToken: ct);

                    if (attempts == 1)
                    {
                        throw new SqliteException("database is locked", 5);
                    }
                });

            await uow.CommitAsync();
            Assert(attempts == 2, "UnitOfWork + ExecuteInSavepointWithRetryAsync rolled back savepoint and retried cleanly under Native AOT");
        }

        var streamed = new List<AotOrder>();
        await foreach (var order in connection.StreamAsync<AotOrder>("SELECT Id, Code, OrderDate, Status FROM aot_orders ORDER BY Id"))
        {
            streamed.Add(order);
        }
        Assert(streamed.Count == 2 && streamed[0].OrderDate == new DateOnly(2026, 9, 4) && streamed[1].Status == TestStatus.Inactive,
            "StreamAsync<T> zero-reflection [SqlEntity] fast path hydrated DateOnly and Enum under Native AOT");

        var joinResult = new SqlResult(
            """
            SELECT o.Id, o.Code, o.OrderDate, o.Status,
                   i.ItemId, i.OrderId, i.Sku, i.UnitPrice
            FROM aot_orders o
            LEFT JOIN aot_order_items i ON i.OrderId = o.Id
            ORDER BY o.Id, i.ItemId
            """,
            new Dictionary<string, object?>());

        var grouped = (await MultiMapBuilder<AotOrder>
            .FromCompiled(joinResult)
            .Map<AotOrderItem>("ItemId", (o, item) => o.Items.Add(item))
            .QueryCompiledGroupedAsync(connection, o => o.Id))
            .ToList();

        Assert(grouped.Count == 2 && grouped[0].Items.Count == 2 && grouped[0].Items[0].UnitPrice == 125.50m && grouped[1].Items.Count == 0,
            "MultiMapBuilder [SqlEntity] AOT 1:N grouping hydrated decimals and skipped LEFT JOIN null child under Native AOT");

        await connection.ExecuteInTransactionAsync(async trx =>
        {
            using var insertCmd = connection.CreateCommand();
            insertCmd.Transaction = (SqliteTransaction)trx;
            insertCmd.CommandText = "UPDATE aot_orders SET Code = 'ORD-AOT-1-OK' WHERE Id = 1;";
            await insertCmd.ExecuteNonQueryAsync();
        });

        Console.WriteLine("\n=================================================");
        Console.WriteLine($" ALL {_passedTests} NATIVE AOT SUITE TESTS PASSED SUCCESSFULLY! ");
        Console.WriteLine("=== AOT Validator: OK ===");
        Console.WriteLine("=================================================");
    }
}

public enum TestStatus
{
    Active = 1,
    Inactive = 2
}
