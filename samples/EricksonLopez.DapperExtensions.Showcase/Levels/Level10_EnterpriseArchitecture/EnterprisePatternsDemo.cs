// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Globalization;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.DapperExtensions.Resilience;
using EricksonLopez.DapperExtensions.Showcase.Infrastructure;
using EricksonLopez.DapperExtensions.Showcase.Models;
using EricksonLopez.DapperExtensions.UnitOfWork;
using Microsoft.Data.Sqlite;

namespace EricksonLopez.DapperExtensions.Showcase.Levels.Level10_EnterpriseArchitecture;

public sealed class EnterprisePatternsDemo : ILevel
{
    public int LevelNumber => 10;
    public string Title => "Enterprise Architecture (Outbox & Sagas)";
    Task ILevel.RunAsync() => RunAsync();

    public static async Task RunAsync()
    {
        ConsoleHelper.PrintHeader(10, "Enterprise Architecture", "Transactional Outbox Pattern, Unit of Work Repositories, and Sagas with Savepoints");

        using var connection = await ShowcaseDbContext.CreateOpenConnectionAsync().ConfigureAwait(false);
        await ShowcaseDbContext.SeedSampleDataAsync(connection).ConfigureAwait(false);
        await connection.ExecuteAsync("DELETE FROM orders WHERE order_number = 'ORD-ENT-999';").ConfigureAwait(false);

        var pipeline = SqlResilienceDefaults.ForSqlite();
        var orderRepo = new DapperOrderRepository();

        ConsoleHelper.PrintStep("1. Transactional Outbox Pattern with Unit of Work and Resilience (ADR-016)");

        var newOrder = new Order
        {
            CustomerId = 1,
            OrderNumber = "ORD-ENT-999",
            Status = OrderStatus.PendingPayment,
            PaymentMethod = PaymentMethod.CreditCard,
            TotalAmount = 249.99m,
            OrderDate = new DateOnly(2026, 8, 26)
        };

        // Wrap entire transactional scope in resilience pipeline (acquiring a fresh connection per attempt per ADR-016)
        await pipeline.ExecuteAsync(async ct =>
        {
            await using var attemptConn = ShowcaseDbContext.CreateClosedConnection();
            await using var uow = await attemptConn.BeginUnitOfWorkAsync(IsolationLevel.ReadCommitted, ct).ConfigureAwait(false);

            // 1. Domain Mutation
            await orderRepo.CreateOrderAsync(newOrder, uow, ct).ConfigureAwait(false);
            ConsoleHelper.PrintInfo("Domain", "Order ORD-ENT-999 persisted");

            // 2. Outbox Event in the same atomic transaction
            const string outboxSql = """
                INSERT INTO outbox_messages (id, message_type, payload, status, created_at)
                VALUES (@Id, @MessageType, @Payload, 'Pending', @CreatedAt);
                """;

            var outboxMessage = new
            {
                Id = Guid.NewGuid().ToString(),
                MessageType = "OrderPlacedDomainEvent",
                Payload = "{\"orderNumber\":\"ORD-ENT-999\",\"amount\":249.99}",
                CreatedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)
            };

            await attemptConn.ExecuteAsync(new CommandDefinition(
                outboxSql,
                outboxMessage,
                transaction: uow.Transaction,
                cancellationToken: ct)).ConfigureAwait(false);

            ConsoleHelper.PrintInfo("Outbox", "Event OrderPlacedDomainEvent enqueued atomically");

            // 3. Saga Sub-Step with Savepoint Isolation & Automatic Retry (ADR-014)
            int loyaltyAttempt = 0;
            await uow.ExecuteInSavepointWithRetryAsync(
                pipeline,
                async (sagaUow, sagaCt) =>
                {
                    loyaltyAttempt++;
                    if (loyaltyAttempt == 1)
                    {
                        throw new SqliteException("database is locked", 5);
                    }

                    await attemptConn.ExecuteAsync(new CommandDefinition(
                        outboxSql,
                        new
                        {
                            Id = Guid.NewGuid().ToString(),
                            MessageType = "LoyaltyPointsAccruedEvent",
                            Payload = "{\"customerId\":1,\"points\":25}",
                            CreatedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)
                        },
                        transaction: sagaUow.Transaction,
                        cancellationToken: sagaCt)).ConfigureAwait(false);
                },
                savepointName: "SP_LOYALTY_SAGA",
                cancellationToken: ct).ConfigureAwait(false);

            ConsoleHelper.PrintInfo("Saga Savepoint", $"LoyaltyPointsAccruedEvent succeeded on attempt {loyaltyAttempt} without aborting outer UoW");

            // Commit atomic unit of work
            await uow.CommitAsync(ct).ConfigureAwait(false);
        }).ConfigureAwait(false);

        ConsoleHelper.PrintSuccess("Order and Outbox message committed atomically.");

        ConsoleHelper.PrintStep("2. Outbox Dispatcher Simulation");
        const string pendingMessagesSql = "SELECT id AS Id, message_type AS MessageType, payload AS Payload, status AS Status FROM outbox_messages WHERE status = 'Pending';";
        var pendingMessages = await connection.QueryAsync<OutboxRecord>(pendingMessagesSql).ConfigureAwait(false);

        foreach (var msg in pendingMessages)
        {
            ConsoleHelper.PrintInfo("Dispatching Message", $"{msg.Id} [{msg.MessageType}]");

            await connection.ExecuteAsync(
                "UPDATE outbox_messages SET status = 'Processed', processed_at = @ProcessedAt WHERE id = @Id;",
                new { Id = msg.Id, ProcessedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) }).ConfigureAwait(false);
        }

        ConsoleHelper.PrintSuccess("Dispatcher processed and marked all Outbox events.");

        ConsoleHelper.PrintSuccess("Level 10 completed successfully.");
    }

    private sealed class OutboxRecord
    {
        public string Id { get; set; } = string.Empty;
        public string MessageType { get; set; } = string.Empty;
        public string Payload { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
    }
}
