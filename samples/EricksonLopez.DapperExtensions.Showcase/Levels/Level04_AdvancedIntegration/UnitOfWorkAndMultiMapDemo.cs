// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.DapperExtensions.MultiMap;
using EricksonLopez.DapperExtensions.Showcase.Infrastructure;
using EricksonLopez.DapperExtensions.Showcase.Models;
using EricksonLopez.DapperExtensions.Sqlite.Transactions;
using EricksonLopez.DapperExtensions.TypeHandlers;
using EricksonLopez.DapperExtensions.UnitOfWork;
using EricksonLopez.SqlBuilder.Abstractions;

namespace EricksonLopez.DapperExtensions.Showcase.Levels.Level04_AdvancedIntegration;

public sealed class UnitOfWorkAndMultiMapDemo : ILevel
{
    public int LevelNumber => 4;
    public string Title => "Advanced Integration (UoW & Multi-Map)";
    Task ILevel.RunAsync() => RunAsync();

    public static async Task RunAsync()
    {
        ConsoleHelper.PrintHeader(4, "Advanced Integration", "Unit of Work with IAsyncDisposable, nested Savepoints, and 1:N Relational Mapping");

        DapperTypeHandlerRegistrar.RegisterStandardHandlers();
        DapperTypeHandlerRegistrar.RegisterStringEnumHandler<OrderStatus>();
        DapperTypeHandlerRegistrar.RegisterStringEnumHandler<PaymentMethod>();

        using var connection = await ShowcaseDbContext.CreateOpenConnectionAsync().ConfigureAwait(false);
        await ShowcaseDbContext.SeedSampleDataAsync(connection).ConfigureAwait(false);

        ConsoleHelper.PrintStep("1. Functional Transactional Scoping with WithUnitOfWorkAsync");
        await connection.WithUnitOfWorkAsync(async (uow, ct) =>
        {
            const string insertOrderSql = """
                INSERT OR IGNORE INTO orders (customer_id, order_number, status, payment_method, total_amount, order_date)
                VALUES (1, 'ORD-UOW-001', 'Processing', 'CreditCard', 120.00, '2026-08-26');
                """;

            await connection.ExecuteAsync(insertOrderSql, transaction: uow.Transaction).ConfigureAwait(false);
            ConsoleHelper.PrintInfo("UoW IsolationLevel", uow.IsolationLevel);

            const string insertItemSql = """
                INSERT INTO order_items (order_id, product_id, product_name, quantity, unit_price)
                VALUES (3, 1, 'Cloud Native Architecture Guide', 2, 60.00);
                """;

            await connection.ExecuteAsync(insertItemSql, transaction: uow.Transaction).ConfigureAwait(false);
            ConsoleHelper.PrintInfo("UoW Transaction", "Order item inserted");
        }).ConfigureAwait(false);

        ConsoleHelper.PrintSuccess("WithUnitOfWorkAsync automatically committed changes (CommitAsync).");

        ConsoleHelper.PrintStep("2. Manual Unit of Work (IDbConnection & DbConnection), Savepoints, RollbackAsync & ReleaseAsync");
        IDbConnection idbConnection = connection;
        await using (var rolledBackUow = await idbConnection.BeginUnitOfWorkAsync(IsolationLevel.ReadCommitted).ConfigureAwait(false))
        {
            await rolledBackUow.RollbackAsync().ConfigureAwait(false);
            ConsoleHelper.PrintInfo("Explicit RollbackAsync()", "Rolled back clean empty scope");
        }

        await using (var uow = await ((DbConnection)connection).BeginUnitOfWorkAsync(IsolationLevel.ReadCommitted).ConfigureAwait(false))
        {
            const string insertHeaderSql = """
                INSERT OR IGNORE INTO orders (customer_id, order_number, status, payment_method, total_amount, order_date)
                VALUES (2, 'ORD-SP-001', 'Draft', 'PayPal', 200.00, '2026-08-26');
                """;
            await connection.ExecuteAsync(insertHeaderSql, transaction: uow.Transaction).ConfigureAwait(false);
            ConsoleHelper.PrintInfo("Savepoint Demo", "Header 'ORD-SP-001' inserted.");

            var savepoint = await uow.CreateSavepointAsync("SP_TENTATIVE_ITEMS").ConfigureAwait(false);
            ConsoleHelper.PrintInfo("Savepoint Created", savepoint.Name);

            try
            {
                const string invalidItemSql = "INSERT INTO order_items (order_id, product_id, product_name, quantity, unit_price) VALUES (9999, 9999, 'Non-existent Product', 1, 50.00);";
                await connection.ExecuteAsync(invalidItemSql, transaction: uow.Transaction).ConfigureAwait(false);
                throw new InvalidOperationException("Insufficient inventory for tentative item.");
            }
            catch (Exception ex)
            {
                ConsoleHelper.PrintWarning($"Tentative block failure: {ex.Message}");
                await savepoint.RollbackAsync().ConfigureAwait(false);
                ConsoleHelper.PrintSuccess("Partial rollback completed. Outer header transaction remains intact.");
            }

            var okSavepoint = await uow.CreateSavepointAsync("SP_RELEASE_CHECK").ConfigureAwait(false);
            await okSavepoint.ReleaseAsync().ConfigureAwait(false);

            await uow.CommitAsync().ConfigureAwait(false);
            ConsoleHelper.PrintSuccess("Unit of Work committed successfully while preserving valid transactional state.");
        }

        ConsoleHelper.PrintStep("3. Provider Transaction Extensions (ExecuteInTransactionAsync — Default & Explicit IsolationLevel)");
        await connection.ExecuteInTransactionAsync(async trx =>
        {
            await connection.ExecuteAsync(
                "UPDATE products SET stock_quantity = stock_quantity WHERE id = 1;",
                transaction: trx).ConfigureAwait(false);
        }).ConfigureAwait(false);

        await connection.ExecuteInTransactionAsync(
            async (trx, ct) =>
            {
                await connection.ExecuteAsync(
                    new CommandDefinition("UPDATE products SET stock_quantity = stock_quantity WHERE id = 2;", transaction: trx, cancellationToken: ct))
                    .ConfigureAwait(false);
            },
            IsolationLevel.Serializable).ConfigureAwait(false);

        var orderCount = await connection.ExecuteInTransactionAsync<int>(
            async (trx, ct) => await connection.ExecuteScalarAsync<int>(
                new CommandDefinition("SELECT COUNT(*) FROM orders;", transaction: trx, cancellationToken: ct)).ConfigureAwait(false),
            IsolationLevel.ReadCommitted).ConfigureAwait(false);

        ConsoleHelper.PrintInfo("Total Committed Orders", orderCount);

        ConsoleHelper.PrintStep("4. WithUnitOfWorkAsync<TResult> — Returning a Typed Result");
        var orderCountInUoW = await connection.WithUnitOfWorkAsync<int>(async (uow, ct) =>
        {
            return await connection.ExecuteScalarAsync<int>(
                new CommandDefinition("SELECT COUNT(*) FROM orders;", transaction: uow.Transaction, cancellationToken: ct))
                .ConfigureAwait(false);
        }).ConfigureAwait(false);

        ConsoleHelper.PrintInfo("Result returned by WithUnitOfWorkAsync<TResult>", orderCountInUoW);

        ConsoleHelper.PrintStep("5. MultiMapBuilder<TReturn> — AST QueryAsync / QueryFirstOrDefaultAsync & FromCompiled Native AOT");
        const string joinSql = """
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
        var astBuilder = MultiMapBuilder<Order>.Query(new RawSqlQuery(joinSql, new Dictionary<string, object?>()))
            .Map<OrderItem>("ItemSplit", (order, item) =>
            {
                if (item != null && item.Id > 0)
                {
                    order.Items.Add(item);
                }

                return order;
            }, parser: OrderItem.GetMultiMapReaderFactory());

        ConsoleHelper.PrintInfo("MultiMapBuilder<Order>.SplitOn", astBuilder.SplitOn);
        ConsoleHelper.PrintInfo("MultiMapBuilder<Order>.Types", string.Join(", ", astBuilder.Types.Select(t => t.Name)));

        var flatJoined = (await astBuilder.QueryAsync(connection, compiler).ConfigureAwait(false)).ToList();
        var firstFlatJoined = await astBuilder.QueryFirstOrDefaultAsync(connection, compiler).ConfigureAwait(false);
        ConsoleHelper.PrintInfo("QueryAsync rows", flatJoined.Count);
        ConsoleHelper.PrintInfo("QueryFirstOrDefaultAsync OrderNumber", firstFlatJoined?.OrderNumber ?? "null");

        // Pre-compiled SqlResult path (100% Native AOT without runtime ISqlCompiler)
        var compiledSql = new SqlResult(joinSql, new Dictionary<string, object?>());
        var compiledBuilder = MultiMapBuilder<Order>.FromCompiled(compiledSql)
            .Map<OrderItem>("ItemSplit", setter: (order, item) =>
            {
                if (item != null && item.Id > 0)
                {
                    order.Items.Add(item);
                }
            });

        var compiledFlat = (await compiledBuilder.QueryCompiledAsync(connection).ConfigureAwait(false)).ToList();
        var compiledFirst = await compiledBuilder.QueryCompiledFirstOrDefaultAsync(connection).ConfigureAwait(false);
        var compiledGrouped = (await compiledBuilder.QueryCompiledGroupedAsync(connection, o => o.Id).ConfigureAwait(false)).ToList();
        var compiledGroupedFirst = await compiledBuilder.QueryCompiledGroupedFirstOrDefaultAsync(connection, o => o.Id).ConfigureAwait(false);

        ConsoleHelper.PrintInfo("QueryCompiledAsync rows", compiledFlat.Count);
        ConsoleHelper.PrintInfo("QueryCompiledFirstOrDefaultAsync OrderNumber", compiledFirst?.OrderNumber ?? "null");
        ConsoleHelper.PrintInfo("QueryCompiledGroupedAsync roots", compiledGrouped.Count);
        ConsoleHelper.PrintInfo("QueryCompiledGroupedFirstOrDefaultAsync items", compiledGroupedFirst?.Items.Count ?? 0);

        ConsoleHelper.PrintSuccess("Level 4 completed successfully.");
    }
}
