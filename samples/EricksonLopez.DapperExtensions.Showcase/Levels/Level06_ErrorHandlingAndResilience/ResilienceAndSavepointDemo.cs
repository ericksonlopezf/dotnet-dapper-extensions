// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.DapperExtensions.Resilience;
using EricksonLopez.DapperExtensions.Showcase.Infrastructure;
using EricksonLopez.DapperExtensions.Showcase.Models;
using EricksonLopez.DapperExtensions.UnitOfWork;
using EricksonLopez.Resilience;
using EricksonLopez.SqlBuilder.Abstractions;
using Microsoft.Data.Sqlite;
using Polly;

namespace EricksonLopez.DapperExtensions.Showcase.Levels.Level06_ErrorHandlingAndResilience;

public sealed class ResilienceAndSavepointDemo : ILevel
{
    public int LevelNumber => 6;
    public string Title => "Error Handling & Resilience (ADR-014 / ADR-016)";
    Task ILevel.RunAsync() => RunAsync();

    // Stateful CircuitBreaker pipelines MUST be shared as singletons so rolling failure-rate windows accumulate across requests.
    private static readonly ResiliencePipeline _sharedSqliteCircuitBreaker = SqlResilienceDefaults.ForSqliteWithCircuitBreaker();
    private static readonly ResiliencePipeline<int> _sharedTypedIntCircuitBreaker = SqlResilienceDefaults.StandardWithCircuitBreaker<int>(SqliteTransientErrorDetector.Default);
    private static readonly IResiliencePipeline _sharedElSqliteCircuitBreaker = SqlResilienceDefaults.ForSqliteWithCircuitBreakerPipeline();

    public static async Task RunAsync()
    {
        ConsoleHelper.PrintHeader(6, "Error Handling & Resilience", "Polly v8 & IResiliencePipeline families, SQLSTATE error detection, and Retry policies with UoW and Savepoints");

        using var connection = await ShowcaseDbContext.CreateOpenConnectionAsync().ConfigureAwait(false);
        await ShowcaseDbContext.SeedSampleDataAsync(connection).ConfigureAwait(false);

        ConsoleHelper.PrintStep("1. Transient Error Detector Evaluation (All 5 Dialect Detectors)");
        var sqliteDetector = SqliteTransientErrorDetector.Default;
        var pgDetector = PostgreSqlTransientErrorDetector.Default;
        var sqlServerDetector = SqlServerTransientErrorDetector.Default;
        var mysqlDetector = MySqlTransientErrorDetector.Default;
        var oracleDetector = OracleTransientErrorDetector.Default;

        var busyException = new SqliteException("database is locked (SQLITE_BUSY)", 5);
        var syntaxException = new SqliteException("near 'SELEC': syntax error", 1);

        ConsoleHelper.PrintInfo("SQLite — Is 'database is locked' transient?", sqliteDetector.IsTransient(busyException));
        ConsoleHelper.PrintInfo("SQLite — Is 'syntax error' transient?", sqliteDetector.IsTransient(syntaxException));
        ConsoleHelper.PrintInfo("PostgreSQL — Is TimeoutException transient?", pgDetector.IsTransient(new TimeoutException("query timeout")));
        ConsoleHelper.PrintInfo("SQL Server — Is OperationCanceledException transient?", sqlServerDetector.IsTransient(new OperationCanceledException()));
        ConsoleHelper.PrintInfo("MySQL/MariaDB — Is error 1969 (ER_STATEMENT_TIMEOUT) transient?", mysqlDetector.IsTransient(new SimulatedProviderDbException("Statement timeout", 1969)));

        ConsoleHelper.PrintStep("2. Creating Pre-Configured Resilience Pipelines (Polly & Canonical IResiliencePipeline)");
        var standardPipeline = SqlResilienceDefaults.ForSqlite();
        var elStandardPipeline = SqlResilienceDefaults.ForSqlitePipeline();
        var circuitBreakerPipeline = _sharedSqliteCircuitBreaker;
        _ = _sharedElSqliteCircuitBreaker;

        ConsoleHelper.PrintSuccess("Standard and singleton CircuitBreaker pipelines ready for both families.");

        ConsoleHelper.PrintStep("3. ADR-016 Invariant: Resilience Wrapping the Entire Unit of Work (Fresh Connection Per Attempt)");
        await circuitBreakerPipeline.ExecuteAsync(async ct =>
        {
            await using var attemptConn = ShowcaseDbContext.CreateClosedConnection();
            await using var uow = await attemptConn.BeginUnitOfWorkAsync(cancellationToken: ct).ConfigureAwait(false);

            const string updateStockSql = "UPDATE products SET stock_quantity = stock_quantity - 0 WHERE id = 1;";
            await attemptConn.ExecuteAsync(updateStockSql, transaction: uow.Transaction).ConfigureAwait(false);

            await uow.CommitAsync(ct).ConfigureAwait(false);
        }).ConfigureAwait(false);

        ConsoleHelper.PrintSuccess("Resilient transaction executed in compliance with ADR-016.");

        ConsoleHelper.PrintStep("4. ADR-014 Invariant: Savepoint Retries (Both Polly & IResiliencePipeline Overloads)");
        await using (var uow = await connection.BeginUnitOfWorkAsync().ConfigureAwait(false))
        {
            int attemptCounter = 0;

            await uow.ExecuteInSavepointWithRetryAsync(
                standardPipeline,
                async (innerUow, ct) =>
                {
                    attemptCounter++;
                    if (attemptCounter == 1)
                    {
                        throw new SqliteException("database is locked", 5);
                    }

                    const string insertAuditSql = """
                        INSERT OR IGNORE INTO outbox_messages (id, message_type, payload, status, created_at)
                        VALUES ('MSG-001', 'OrderCreatedEvent', '{"orderId":1}', 'Pending', '2026-08-26');
                        """;

                    await connection.ExecuteAsync(insertAuditSql, transaction: innerUow.Transaction).ConfigureAwait(false);
                },
                savepointName: "SP_AUDIT_RETRY").ConfigureAwait(false);

            // Canonical IResiliencePipeline void overload
            await uow.ExecuteInSavepointWithRetryAsync(
                elStandardPipeline,
                async (innerUow, ct) =>
                {
                    await connection.ExecuteAsync(
                        new CommandDefinition("UPDATE products SET stock_quantity = stock_quantity WHERE id = 1;", transaction: innerUow.Transaction, cancellationToken: ct))
                        .ConfigureAwait(false);
                },
                savepointName: "SP_EL_AUDIT").ConfigureAwait(false);

            await uow.CommitAsync().ConfigureAwait(false);
            ConsoleHelper.PrintSuccess($"Savepoint retry (Polly + IResiliencePipeline void overloads) recovered on attempt {attemptCounter}.");
        }

        ConsoleHelper.PrintStep("5. ExecuteInSavepointWithRetryAsync<TResult> — Both Polly & IResiliencePipeline Overloads");
        await using (var uow2 = await connection.BeginUnitOfWorkAsync().ConfigureAwait(false))
        {
            int attempt = 0;
            var stockPolly = await uow2.ExecuteInSavepointWithRetryAsync<int>(
                standardPipeline,
                async (innerUow, ct) =>
                {
                    attempt++;
                    if (attempt == 1)
                    {
                        throw new SqliteException("database is locked", 5);
                    }

                    return await connection.ExecuteScalarAsync<int>(
                        "SELECT stock_quantity FROM products WHERE id = 1;",
                        transaction: innerUow.Transaction).ConfigureAwait(false);
                },
                savepointName: "SP_TYPED_RETRY").ConfigureAwait(false);

            var stockEl = await uow2.ExecuteInSavepointWithRetryAsync<int>(
                elStandardPipeline,
                async (innerUow, ct) => await connection.ExecuteScalarAsync<int>(
                    new CommandDefinition("SELECT stock_quantity FROM products WHERE id = 2;", transaction: innerUow.Transaction, cancellationToken: ct))
                    .ConfigureAwait(false),
                savepointName: "SP_EL_TYPED_RETRY").ConfigureAwait(false);

            await uow2.CommitAsync().ConfigureAwait(false);
            ConsoleHelper.PrintInfo("Stock Quantity (Polly / EL savepoint retry)", $"{stockPolly} / {stockEl}");
        }

        ConsoleHelper.PrintStep("6. SqlResilienceExtensions — All 7 Operations Across Polly & IResiliencePipeline Overloads");
        var singleQuery = new SqlResult(
            "SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products WHERE id = @id;",
            new Dictionary<string, object?> { ["id"] = 1L });
        var listQuery = new SqlResult(
            "SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products WHERE is_active = 1;",
            new Dictionary<string, object?>());
        var countQuery = new SqlResult("SELECT COUNT(*) FROM products;", new Dictionary<string, object?>());
        var missingQuery = new SqlResult(
            "SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products WHERE id = @id;",
            new Dictionary<string, object?> { ["id"] = 9999L });
        var orderedQuery = new SqlResult(
            "SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products ORDER BY id ASC;",
            new Dictionary<string, object?>());

        // Polly overloads
        _ = await connection.QueryWithResilienceAsync<Product>(listQuery, standardPipeline).ConfigureAwait(false);
        _ = await connection.QuerySingleWithResilienceAsync<Product>(singleQuery, standardPipeline).ConfigureAwait(false);
        _ = await connection.QuerySingleOrDefaultWithResilienceAsync<Product>(missingQuery, standardPipeline).ConfigureAwait(false);
        _ = await connection.QueryFirstWithResilienceAsync<Product>(orderedQuery, standardPipeline).ConfigureAwait(false);
        _ = await connection.QueryFirstOrDefaultWithResilienceAsync<Product>(singleQuery, standardPipeline).ConfigureAwait(false);
        _ = await connection.ExecuteScalarWithResilienceAsync<int>(countQuery, standardPipeline).ConfigureAwait(false);

        // Canonical IResiliencePipeline overloads
        var elSingle = await connection.QuerySingleWithResilienceAsync<Product>(singleQuery, elStandardPipeline).ConfigureAwait(false);
        var elMissing = await connection.QuerySingleOrDefaultWithResilienceAsync<Product>(missingQuery, elStandardPipeline).ConfigureAwait(false);
        var elFirst = await connection.QueryFirstWithResilienceAsync<Product>(orderedQuery, elStandardPipeline).ConfigureAwait(false);
        ConsoleHelper.PrintInfo("EL Canonical Single / SingleOrDefault / First", $"{elSingle.Sku} / {elMissing?.Sku ?? "null"} / {elFirst.Sku}");

        ConsoleHelper.PrintStep("7. Advanced Pipelines: Aggressive() and Conservative()");
        var aggressivePipeline = SqlResilienceDefaults.Aggressive(SqliteTransientErrorDetector.Default);
        var conservativePipeline = SqlResilienceDefaults.Conservative(SqliteTransientErrorDetector.Default);

        var aggressiveProduct = await aggressivePipeline.ExecuteAsync(async ct =>
            await connection.QueryFirstOrDefaultAsync<Product>(
                "SELECT id, sku, name FROM products WHERE id = 1;").ConfigureAwait(false)
        ).ConfigureAwait(false);

        ConsoleHelper.PrintInfo("Aggressive — Product Name", aggressiveProduct?.Name ?? "null");
        ConsoleHelper.PrintInfo("Conservative Pipeline — Type", conservativePipeline.GetType().Name);

        ConsoleHelper.PrintStep("8. Typed Pipelines: Standard<T>() and StandardWithCircuitBreaker<T>()");
        var typedPipeline = SqlResilienceDefaults.Standard<Product>(SqliteTransientErrorDetector.Default);
        var typedCbPipeline = _sharedTypedIntCircuitBreaker;

        var typedProduct = await typedPipeline.ExecuteAsync(async ct =>
            await connection.QueryFirstOrDefaultAsync<Product>(
                "SELECT id, sku, name, price, stock_quantity AS StockQuantity FROM products WHERE id = 2;")
                .ConfigureAwait(false) ?? new Product { Name = "(not found)" }).ConfigureAwait(false);
        var typedCount = await typedCbPipeline.ExecuteAsync(async ct =>
            await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM orders;").ConfigureAwait(false)).ConfigureAwait(false);

        ConsoleHelper.PrintInfo("ResiliencePipeline<Product> / <int>", $"{typedProduct.Name} / {typedCount} orders");

        ConsoleHelper.PrintStep("9. All 12 Provider Shortcuts (Including MariaDB): ForXxx() & ForXxxWithCircuitBreaker()");
        _ = SqlResilienceDefaults.ForSqlServer();
        _ = SqlResilienceDefaults.ForSqlServerWithCircuitBreaker();
        _ = SqlResilienceDefaults.ForPostgreSql();
        _ = SqlResilienceDefaults.ForPostgreSqlWithCircuitBreaker();
        _ = SqlResilienceDefaults.ForMySql();
        _ = SqlResilienceDefaults.ForMySqlWithCircuitBreaker();
        var mariaPipeline = SqlResilienceDefaults.ForMariaDb();
        var mariaCbPipeline = SqlResilienceDefaults.ForMariaDbWithCircuitBreaker();
        _ = SqlResilienceDefaults.ForOracle();
        _ = SqlResilienceDefaults.ForOracleWithCircuitBreaker();
        _ = SqlResilienceDefaults.ForSqlite();
        _ = SqlResilienceDefaults.ForSqliteWithCircuitBreaker();

        var elMariaPipeline = SqlResilienceDefaults.ForMariaDbPipeline();
        var elMariaCbPipeline = SqlResilienceDefaults.ForMariaDbWithCircuitBreakerPipeline();

        ConsoleHelper.PrintInfo("ForMariaDb() / ForMariaDbWithCircuitBreaker()", $"{mariaPipeline.GetType().Name} / {mariaCbPipeline.GetType().Name}");
        ConsoleHelper.PrintInfo("ForMariaDbPipeline() / ForMariaDbWithCircuitBreakerPipeline()", $"{elMariaPipeline.GetType().Name} / {elMariaCbPipeline.GetType().Name}");

        ConsoleHelper.PrintStep("10. OracleTransientErrorDetector — Transient Error Evaluation");
        var oracleNetworkEx = new SimulatedProviderDbException("ORA-12541: TNS:no listener", 12541);
        var oracleDeadlockEx = new SimulatedProviderDbException("ORA-00060: deadlock detected while waiting for resource", 60);
        var oracleSyntaxEx = new SimulatedProviderDbException("ORA-00942: table or view does not exist", 942);

        ConsoleHelper.PrintInfo("OracleDetector — TNS:no listener / deadlock / ORA-00942",
            $"{oracleDetector.IsTransient(oracleNetworkEx)} / {oracleDetector.IsTransient(oracleDeadlockEx)} / {oracleDetector.IsTransient(oracleSyntaxEx)}");

        ConsoleHelper.PrintSuccess("Level 6 completed successfully.");
    }

    private sealed class SimulatedProviderDbException(string message, int errorCode) : DbException(message)
    {
        public override int ErrorCode => errorCode;
    }
}
