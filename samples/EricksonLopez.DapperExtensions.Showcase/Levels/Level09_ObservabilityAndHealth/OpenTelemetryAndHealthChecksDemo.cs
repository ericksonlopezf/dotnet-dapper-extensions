// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.DapperExtensions.HealthChecks;
using EricksonLopez.DapperExtensions.OpenTelemetry;
using EricksonLopez.DapperExtensions.Showcase.Infrastructure;
using EricksonLopez.DapperExtensions.Showcase.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace EricksonLopez.DapperExtensions.Showcase.Levels.Level09_ObservabilityAndHealth;

public sealed class OpenTelemetryAndHealthChecksDemo : ILevel
{
    public int LevelNumber => 9;
    public string Title => "Observability & Health Checks";
    Task ILevel.RunAsync() => RunAsync();

    public static async Task RunAsync()
    {
        ConsoleHelper.PrintHeader(9, "Observability & Health Checks", "OpenTelemetry (ActivitySource, Meter, Semantic Conventions) and Database Health Checks");

        using var connection = await ShowcaseDbContext.CreateOpenConnectionAsync().ConfigureAwait(false);
        await ShowcaseDbContext.SeedSampleDataAsync(connection).ConfigureAwait(false);

        ConsoleHelper.PrintStep("1. OpenTelemetry Diagnostics Constants & Metadata");
        ConsoleHelper.PrintInfo("ActivitySource Name", DapperDiagnostics.SourceName);
        ConsoleHelper.PrintInfo("Diagnostics Version", DapperDiagnostics.Version);
        ConsoleHelper.PrintInfo("Histogram Name", DapperDiagnostics.CommandDurationHistogram.Name);
        ConsoleHelper.PrintInfo("Executions Counter", DapperDiagnostics.CommandExecutionsCounter.Name);
        ConsoleHelper.PrintInfo("Bulk Rows Counter", DapperDiagnostics.BulkRowsCounter.Name);

        ConsoleHelper.PrintStep("2. Execution with Telemetry (Query/Execute & TracedQuery/TracedExecute)");
        using var activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == DapperDiagnostics.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStarted = act => ConsoleHelper.PrintInfo("Activity Started", $"{act.OperationName} [{act.DisplayName}]"),
            ActivityStopped = act => ConsoleHelper.PrintInfo("Activity Stopped", $"{act.OperationName} (Status: {act.Status})")
        };
        ActivitySource.AddActivityListener(activityListener);

        var products = await connection.QueryWithTelemetryAsync<Product>(
            sql: "SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products WHERE is_active = 1;").ConfigureAwait(false);
        ConsoleHelper.PrintSuccess($"QueryWithTelemetryAsync returned {System.Linq.Enumerable.Count(products)} products.");

        var rowsAffected = await connection.ExecuteWithTelemetryAsync(
            sql: "UPDATE products SET price = price WHERE id = 1;").ConfigureAwait(false);
        ConsoleHelper.PrintSuccess($"ExecuteWithTelemetryAsync affected {rowsAffected} row.");

        var tracedProducts = await connection.TracedQueryAsync<Product>(
            sql: "SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products WHERE is_active = 1;",
            dbSystem: "sqlite").ConfigureAwait(false);
        var tracedRows = await connection.TracedExecuteAsync(
            sql: "UPDATE products SET price = price WHERE id = 1;",
            dbSystem: "sqlite").ConfigureAwait(false);
        DapperDiagnostics.RecordResilienceRetry(dbSystem: "sqlite", retryCount: 1);
        ConsoleHelper.PrintSuccess($"TracedQueryAsync ({System.Linq.Enumerable.Count(tracedProducts)} rows), TracedExecuteAsync ({tracedRows} rows), and RecordResilienceRetry verified.");

        ConsoleHelper.PrintStep("3. Database Health Checks (DapperHealthCheck & All 5 DapperHealthCheckOptions)");
        var healthCheckOptions = new DapperHealthCheckOptions
        {
            CommandText = "SELECT 1;",
            DegradedThreshold = TimeSpan.FromMilliseconds(200),
            Timeout = TimeSpan.FromSeconds(2),
            IncludeExceptionDetails = false,
            DisposeConnection = true
        };

        var directHealthCheck = new DapperHealthCheck(
            connectionFactory: async ct => await ShowcaseDbContext.CreateOpenConnectionAsync().ConfigureAwait(false),
            options: healthCheckOptions);

        var healthCheckResult = await directHealthCheck.CheckHealthAsync(new HealthCheckContext()).ConfigureAwait(false);
        ConsoleHelper.PrintInfo("HealthCheck Probe Status", healthCheckResult.Status);
        ConsoleHelper.PrintInfo("Description", healthCheckResult.Description);

        foreach (var (key, val) in healthCheckResult.Data)
        {
            ConsoleHelper.PrintInfo($"  Data [{key}]", val);
        }

        ConsoleHelper.PrintStep("4. DapperDiagnostics.Meter, ResilienceRetriesCounter, and Semantic Tags");
        ConsoleHelper.PrintInfo("Meter Name", DapperDiagnostics.Meter.Name);
        ConsoleHelper.PrintInfo("Meter Version", DapperDiagnostics.Meter.Version);
        ConsoleHelper.PrintInfo("ResilienceRetriesCounter Name", DapperDiagnostics.ResilienceRetriesCounter.Name);
        ConsoleHelper.PrintInfo("Tags", $"{DapperDiagnostics.TagDbSystem}, {DapperDiagnostics.TagDbName}, {DapperDiagnostics.TagDbStatement}, {DapperDiagnostics.TagDbOperation}, {DapperDiagnostics.TagDbRowsAffected}, {DapperDiagnostics.TagServerAddress}, {DapperDiagnostics.TagErrorType}");

        ConsoleHelper.PrintStep("5. AddDapperOpenTelemetry() + DapperOpenTelemetryOptions — DI Configuration");
        var otelServices = new ServiceCollection();
        otelServices.AddDapperOpenTelemetry(opts =>
        {
            opts.CaptureSqlStatements = true;
            opts.EnableMetrics = true;
            opts.MaxStatementLength = 2048;
        });

        await using var otelProvider = otelServices.BuildServiceProvider();
        var otelOptions = otelProvider.GetRequiredService<DapperOpenTelemetryOptions>();
        ConsoleHelper.PrintInfo("DapperOpenTelemetryOptions", $"Capture={otelOptions.CaptureSqlStatements}, Metrics={otelOptions.EnableMetrics}, MaxLen={otelOptions.MaxStatementLength}");

        ConsoleHelper.PrintStep("6. TraceBulkOperationAsync (Default & Explicit dbSystem Overloads)");
        var tracedBulkRows = await connection.TraceBulkOperationAsync(
            operationName: "INSERT",
            targetTable: "products",
            bulkAction: async ct => await connection.ExecuteAsync(
                "INSERT OR IGNORE INTO products (sku, name, price, stock_quantity, is_active, release_date, daily_restock_time) " +
                "VALUES ('TRACE-DEMO', 'TraceBulkOperation Demo Product', 9.99, 1, 1, '2026-08-26', '08:00:00');")
                .ConfigureAwait(false)).ConfigureAwait(false);

        var tracedBulkWithSystem = await connection.TraceBulkOperationAsync(
            operationName: "UPDATE",
            targetTable: "products",
            bulkAction: async ct => await connection.ExecuteAsync(
                "UPDATE products SET stock_quantity = stock_quantity WHERE sku = 'TRACE-DEMO';")
                .ConfigureAwait(false),
            dbSystem: "sqlite").ConfigureAwait(false);

        ConsoleHelper.PrintInfo("TraceBulkOperationAsync rows", $"{tracedBulkRows} / {tracedBulkWithSystem}");

        ConsoleHelper.PrintStep("7. All 14 HealthCheck Builder Overloads (Factory & Scoped DI)");
        var allProvidersHcServices = new ServiceCollection();
        allProvidersHcServices.AddScoped<IDbConnection>(_ => ShowcaseDbContext.CreateClosedConnection());

        allProvidersHcServices.AddHealthChecks()
            .AddDapperHealthCheck(
                name: "generic-probe",
                connectionFactory: async (sp, ct) => await ShowcaseDbContext.CreateOpenConnectionAsync().ConfigureAwait(false),
                configure: opts =>
                {
                    opts.CommandText = "SELECT 1;";
                    opts.DegradedThreshold = TimeSpan.FromMilliseconds(300);
                    opts.Timeout = TimeSpan.FromSeconds(3);
                },
                tags: new List<string> { "db", "generic" })
            .AddDapperHealthCheck(name: "generic-di-probe")
            .AddPostgreSqlDapperHealthCheck(
                name: "postgresql-probe",
                connectionFactory: async (sp, ct) => await ShowcaseDbContext.CreateOpenConnectionAsync().ConfigureAwait(false))
            .AddPostgreSqlDapperHealthCheck(name: "postgresql-di-probe")
            .AddSqlServerDapperHealthCheck(
                name: "sqlserver-probe",
                connectionFactory: async (sp, ct) => await ShowcaseDbContext.CreateOpenConnectionAsync().ConfigureAwait(false))
            .AddSqlServerDapperHealthCheck(name: "sqlserver-di-probe")
            .AddOracleDapperHealthCheck(
                name: "oracle-probe",
                connectionFactory: async (sp, ct) => await ShowcaseDbContext.CreateOpenConnectionAsync().ConfigureAwait(false),
                configure: opts => opts.Timeout = TimeSpan.FromSeconds(5))
            .AddOracleDapperHealthCheck(name: "oracle-di-probe")
            .AddMySqlDapperHealthCheck(
                name: "mysql-probe",
                connectionFactory: async (sp, ct) => await ShowcaseDbContext.CreateOpenConnectionAsync().ConfigureAwait(false))
            .AddMySqlDapperHealthCheck(name: "mysql-di-probe")
            .AddMariaDbDapperHealthCheck(
                name: "mariadb-probe",
                connectionFactory: async (sp, ct) => await ShowcaseDbContext.CreateOpenConnectionAsync().ConfigureAwait(false))
            .AddMariaDbDapperHealthCheck(name: "mariadb-di-probe")
            .AddSqliteDapperHealthCheck(
                name: "sqlite-replica-probe",
                connectionFactory: async (sp, ct) => await ShowcaseDbContext.CreateOpenConnectionAsync().ConfigureAwait(false),
                configure: options =>
                {
                    options.CommandText = "SELECT 1;";
                    options.DegradedThreshold = TimeSpan.FromMilliseconds(150);
                })
            .AddSqliteDapperHealthCheck(name: "sqlite-di-probe");

        await using var hcProvider = allProvidersHcServices.BuildServiceProvider();
        var hcOptions = hcProvider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value;
        await using var scope = hcProvider.CreateAsyncScope();
        foreach (var reg in hcOptions.Registrations)
        {
            if (reg.Name is "sqlite-replica-probe" or "sqlite-di-probe")
            {
                var check = reg.Factory(scope.ServiceProvider);
                var result = await check.CheckHealthAsync(new HealthCheckContext { Registration = reg }).ConfigureAwait(false);
                ConsoleHelper.PrintInfo($"HealthCheck '{reg.Name}'", result.Status);
            }
        }
        ConsoleHelper.PrintSuccess($"All {hcOptions.Registrations.Count} DapperHealthChecksBuilderExtensions registrations verified.");

        ConsoleHelper.PrintSuccess("Level 9 completed successfully.");
    }
}
