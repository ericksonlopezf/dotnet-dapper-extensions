// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.Resilience;
using EricksonLopez.DapperExtensions.Sqlite.Bulk;
using EricksonLopez.DapperExtensions.Sqlite.Pagination;
using EricksonLopez.DapperExtensions.Sqlite.Transactions;
using EricksonLopez.DapperExtensions.Streaming;
using EricksonLopez.DapperExtensions.Testing.Common;
using EricksonLopez.DapperExtensions.UnitOfWork;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.Data.Sqlite;
using Xunit;

namespace EricksonLopez.DapperExtensions.Sqlite.Tests.Integration;

[Trait("Category", "SqliteIntegration")]
public sealed class SqliteIntegrationTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();
        await _connection.ExecuteAsync(BulkTestProduct.Ddl.SqliteProductsTable);
    }

    public async Task DisposeAsync()
    {
        await _connection.DisposeAsync();
    }

    private sealed class ProductRow
    {
        public long Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public double Price { get; set; }
        public bool Active { get; set; }

        public ProductRow() { }

        public ProductRow(long id, string name, double price, bool active)
        {
            Id = id;
            Name = name;
            Price = price;
            Active = active;
        }
    }

    private static IEnumerable<ProductRow> GenerateProducts(int count)
        => Enumerable.Range(1, count).Select(i =>
            new ProductRow(i, $"Product {i}", i * 9.99, i % 2 == 0));

    [Fact]
    public async Task BulkInsertAsync_ValidEntities_InsertsAllRows()
    {
        var products = GenerateProducts(20).ToList();

        var (sql, parameters) = BulkBuilder.From(products)
            .Table("products")
            .Column("id", p => p.Id)
            .Column("name", p => p.Name)
            .Column("price", p => p.Price)
            .Column("active", p => p.Active ? 1 : 0)
            .Build();

        var rowsAffected = await _connection.BulkInsertAsync(sql, parameters);

        rowsAffected.Should().Be(20);

        var count = await _connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products");
        count.Should().Be(20);

        await _connection.ExecuteAsync("DELETE FROM products");
    }

    [Fact]
    public async Task BulkUpsertAsync_ConflictingRows_InsertsOrReplacesRows()
    {
        // Insert initial
        await _connection.ExecuteAsync(
            "INSERT INTO products (id, name, price) VALUES (1, 'Original', 10.0)");

        // Upsert with OR REPLACE
        var products = new[] { new ProductRow(1, "Updated", 99.0, true) };

        var (sql, parameters) = BulkBuilder.From(products)
            .Table("products")
            .Column("id", p => p.Id)
            .Column("name", p => p.Name)
            .Column("price", p => p.Price)
            .Build();

        // SQLite uses INSERT OR REPLACE
        var upsertSql = sql!.Replace("INSERT INTO", "INSERT OR REPLACE INTO");

        await _connection.BulkUpsertAsync(upsertSql, parameters);

        var updated = await _connection.QuerySingleAsync<ProductRow>(
            "SELECT id, name, price, active FROM products WHERE id = 1");

        updated.Name.Should().Be("Updated");
        updated.Price.Should().Be(99.0);

        await _connection.ExecuteAsync("DELETE FROM products");
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_ValidCallback_CommitsChanges()
    {
        await _connection.ExecuteInTransactionAsync(async trx =>
        {
            await _connection.ExecuteAsync(
                "INSERT INTO products (id, name, price) VALUES (100, 'TxProduct', 1.0)",
                transaction: trx);
        });

        var count = await _connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM products WHERE id = 100");

        count.Should().Be(1);
        await _connection.ExecuteAsync("DELETE FROM products");
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_FaultingCallback_RollsBackChanges()
    {
        var act = async () => await _connection.ExecuteInTransactionAsync(async trx =>
        {
            await _connection.ExecuteAsync(
                "INSERT INTO products (id, name, price) VALUES (200, 'WillRollback', 1.0)",
                transaction: trx);

            throw new InvalidOperationException("Simulated failure");
        });

        await act.Should().ThrowAsync<InvalidOperationException>();

        var count = await _connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM products WHERE id = 200");

        count.Should().Be(0); // Rolled back
    }

    [Fact]
    public async Task BulkUpsertAsync_MultiBatchInsertOrReplace_PropagatesAcrossAllBatches()
    {
        var initial = Enumerable.Range(1, 25)
            .Select(i => new ProductRow(i, $"Initial {i}", 10.0, true))
            .ToList();

        await _connection.BulkInsertAsync(
            BulkBuilder.From(initial)
                .Table("products")
                .BatchSize(8)
                .Column("id", p => p.Id)
                .Column("name", p => p.Name)
                .Column("price", p => p.Price)
                .Column("active", p => p.Active ? 1 : 0));

        var updated = Enumerable.Range(1, 25)
            .Select(i => new ProductRow(i, $"Replaced {i}", 77.5, true))
            .ToList();

        var (sql, parameters) = BulkBuilder.From(updated)
            .Table("products")
            .BatchSize(8)
            .Column("id", p => p.Id)
            .Column("name", p => p.Name)
            .Column("price", p => p.Price)
            .Column("active", p => p.Active ? 1 : 0)
            .Build();

        var upsertSql = sql!.Replace("INSERT INTO", "INSERT OR REPLACE INTO", StringComparison.Ordinal);
        await _connection.BulkUpsertAsync(upsertSql, parameters);

        (await _connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products WHERE price = 77.5;")).Should().Be(25);
    }

    [Fact]
    public async Task StreamAsync_ClosedConnectionSymmetry_Pagination_And_SavepointRetry_WorkOnSqlite()
    {
        var tempDbPath = Path.Combine(Path.GetTempPath(), $"dapper_ext_audit_{Guid.NewGuid():N}.db");
        try
        {
            var connString = $"Data Source={tempDbPath};Pooling=False";
            await using (var setupConn = new SqliteConnection(connString))
            {
                await setupConn.OpenAsync();
                await setupConn.ExecuteAsync(BulkTestProduct.Ddl.SqliteProductsTable);
                await setupConn.BulkInsertAsync(
                    BulkBuilder.From(GenerateProducts(20))
                        .Table("products")
                        .Column("id", p => p.Id)
                        .Column("name", p => p.Name)
                        .Column("price", p => p.Price)
                        .Column("active", p => p.Active ? 1 : 0));
            }

            // Verify INV-CONN-01: StreamAsync on a CLOSED connection restores Closed state after full iteration AND after break
            await using (var closedConn = new SqliteConnection(connString))
            {
                closedConn.State.Should().Be(ConnectionState.Closed);

                var count = 0;
                await foreach (var item in closedConn.StreamAsync<ProductRow>("SELECT id, name, price, active FROM products ORDER BY id;"))
                {
                    closedConn.State.Should().Be(ConnectionState.Open);
                    count++;
                }

                count.Should().Be(20);
                closedConn.State.Should().Be(ConnectionState.Closed);

                await foreach (var item in closedConn.StreamAsync<ProductRow>("SELECT id, name, price, active FROM products ORDER BY id;"))
                {
                    break;
                }

                closedConn.State.Should().Be(ConnectionState.Closed);
            }

            await using (var activeConn = new SqliteConnection(connString))
            {
                await activeConn.OpenAsync();

                var cursorPage = await activeConn.QueryCursorPagedAsync<long, long>(
                    sql: "SELECT id FROM products -- trailing comment without newline",
                    cursorColumn: "id",
                    parameters: new CursorPaginationParameters { First = 5, After = "5" },
                    cursorSelector: id => id,
                    cursorParser: long.Parse);
                cursorPage.Should().Equal(6L, 7L, 8L, 9L, 10L);

                var attempts = 0;
                await using var uow = await activeConn.BeginUnitOfWorkAsync();
                await activeConn.ExecuteAsync("INSERT INTO products (id, name, price, active) VALUES (501, 'Outer', 1.0, 1);", transaction: uow.Transaction);

                await uow.ExecuteInSavepointWithRetryAsync(
                    SqlResilienceDefaults.ForSqlitePipeline(),
                    async (innerUow, ct) =>
                    {
                        attempts++;
                        await activeConn.ExecuteAsync(new CommandDefinition(
                            "INSERT INTO products (id, name, price, active) VALUES (502, 'Inner', 2.0, 1);",
                            transaction: innerUow.Transaction,
                            cancellationToken: ct));

                        if (attempts == 1)
                        {
                            throw new SqliteException("database is locked", 5);
                        }
                    },
                    savepointName: "sp_sqlite_retry");

                await uow.CommitAsync();
                attempts.Should().Be(2);
                (await activeConn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products WHERE id IN (501, 502);")).Should().Be(2);
            }
        }
        finally
        {
            if (File.Exists(tempDbPath))
            {
                File.Delete(tempDbPath);
            }
        }
    }
}
