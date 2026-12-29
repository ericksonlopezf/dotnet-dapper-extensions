// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.MySql.Bulk;
using EricksonLopez.DapperExtensions.MySql.Pagination;
using EricksonLopez.DapperExtensions.MySql.Transactions;
using EricksonLopez.DapperExtensions.Testing.Common;
using EricksonLopez.DapperExtensions.UnitOfWork;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using MySqlConnector;
using Testcontainers.MySql;
using Xunit;

namespace EricksonLopez.DapperExtensions.MySql.Tests.Integration;

public sealed class MySqlFixture : IAsyncLifetime
{
    private readonly MySqlContainer _container = new MySqlBuilder("mysql:8.0")
        .WithDatabase("testdb")
        .WithUsername("test")
        .WithPassword("test")
        .Build();

    public string ConnectionString => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        await using var connection = new MySqlConnection(ConnectionString);
        await connection.OpenAsync();
        await connection.ExecuteAsync(BulkTestProduct.Ddl.MySqlProductsTable);
    }

    public async Task DisposeAsync()
    {
        await _container.DisposeAsync();
    }
}

[Trait("Category", "Integration")]
public sealed class MySqlIntegrationTests : IClassFixture<MySqlFixture>, IAsyncLifetime
{
    private readonly MySqlFixture _fixture;
    private MySqlConnection _connection = null!;

    public MySqlIntegrationTests(MySqlFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync()
    {
        _connection = new MySqlConnection(_fixture.ConnectionString);
        await _connection.OpenAsync();
        await _connection.ExecuteAsync("DELETE FROM products;");
    }

    public async Task DisposeAsync()
    {
        await _connection.DisposeAsync();
    }

    private sealed record ProductRow(string Id, string Name, decimal Price, bool IsActive);

    private static IEnumerable<ProductRow> GenerateProducts(int count)
        => Enumerable.Range(1, count).Select(i =>
            new ProductRow(Guid.NewGuid().ToString(), $"Product {i}", i * 9.99m, i % 2 == 0));

    [Fact]
    public async Task BulkInsertAsync_MultiRowValues_InsertsAllRows()
    {
        var products = GenerateProducts(50).ToList();

        var (sql, parameters) = BulkBuilder.From(products)
            .Table("products")
            .Column("id", p => p.Id)
            .Column("name", p => p.Name)
            .Column("price", p => p.Price)
            .Column("is_active", p => p.IsActive ? 1 : 0)
            .Build();

        var rowsAffected = await _connection.BulkInsertAsync(sql, parameters);
        rowsAffected.Should().Be(50);

        var count = await _connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products;");
        count.Should().Be(50);

        await _connection.ExecuteAsync("DELETE FROM products;");
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_Success_CommitsChanges()
    {
        var productId = Guid.NewGuid().ToString();

        await _connection.ExecuteInTransactionAsync(async trx =>
        {
            await _connection.ExecuteAsync(
                "INSERT INTO products (id, name, price, is_active) VALUES (@Id, @Name, @Price, @IsActive);",
                new { Id = productId, Name = "TxProduct", Price = 39.99m, IsActive = 1 },
                trx);
        });

        var count = await _connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM products WHERE id = @Id;",
            new { Id = productId });
        count.Should().Be(1);

        await _connection.ExecuteAsync("DELETE FROM products WHERE id = @Id;", new { Id = productId });
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_OnException_RollsBackChanges()
    {
        var productId = Guid.NewGuid().ToString();

        var act = async () => await _connection.ExecuteInTransactionAsync(async trx =>
        {
            await _connection.ExecuteAsync(
                "INSERT INTO products (id, name, price, is_active) VALUES (@Id, @Name, @Price, @IsActive);",
                new { Id = productId, Name = "RollbackProduct", Price = 19.99m, IsActive = 1 },
                trx);

            throw new InvalidOperationException("Simulated error inside MySQL transaction");
        });

        await act.Should().ThrowAsync<InvalidOperationException>();

        var count = await _connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM products WHERE id = @Id;",
            new { Id = productId });
        count.Should().Be(0);
    }

    [Fact]
    public async Task BulkUpsertAsync_MultiBatchOnDuplicateKeyUpdate_UpdatesAcrossAllBatches()
    {
        var initial = Enumerable.Range(1, 25)
            .Select(i => new ProductRow($"MYSQL-{i:D4}", $"Initial {i}", 10.00m, true))
            .ToList();

        await _connection.BulkInsertAsync(
            BulkBuilder.From(initial)
                .Table("products")
                .BatchSize(10)
                .Column("id", p => p.Id)
                .Column("name", p => p.Name)
                .Column("price", p => p.Price)
                .Column("is_active", p => p.IsActive ? 1 : 0));

        var updated = Enumerable.Range(1, 25)
            .Select(i => new ProductRow($"MYSQL-{i:D4}", $"Updated {i}", 99.95m, true))
            .ToList();

        var (sql, parameters) = BulkBuilder.From(updated)
            .Table("products")
            .BatchSize(10)
            .Column("id", p => p.Id)
            .Column("name", p => p.Name)
            .Column("price", p => p.Price)
            .Column("is_active", p => p.IsActive ? 1 : 0)
            .Build();

        var upsertSql = sql + " ON DUPLICATE KEY UPDATE `name` = VALUES(`name`), `price` = VALUES(`price`)";
        await _connection.BulkUpsertAsync(upsertSql, parameters);

        var updatedPrices = await _connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM products WHERE price = 99.95;");
        updatedPrices.Should().Be(25);
    }

    [Fact]
    public async Task Pagination_WithHashComment_KeysetCursor_And_UnitOfWorkSavepoint_WorkOnMySql()
    {
        var rows = Enumerable.Range(1, 15)
            .Select(i => new ProductRow($"00000000-0000-0000-0000-{i:D12}", $"CUR-{i:D4}", i * 5.00m, true))
            .ToList();

        await _connection.BulkInsertAsync(
            BulkBuilder.From(rows)
                .Table("products")
                .Column("id", p => p.Id)
                .Column("name", p => p.Name)
                .Column("price", p => p.Price)
                .Column("is_active", p => p.IsActive ? 1 : 0));

        var paged = await _connection.QueryPagedAsync<string>(
            sql: "SELECT name FROM products WHERE is_active = 1 ORDER BY name ASC",
            countSql: "SELECT COUNT(*) FROM products WHERE is_active = 1",
            pagination: PaginationParameters.Create(page: 2, pageSize: 5));
        paged.TotalCount.Should().Be(15);
        paged.Should().Equal("CUR-0006", "CUR-0007", "CUR-0008", "CUR-0009", "CUR-0010");

        var cursorPage = await _connection.QueryCursorPagedAsync<string>(
            sql: """
                 SELECT name FROM products
                 # MySQL hash comment containing an 'unbalanced quote and WHERE fake = 1
                 WHERE is_active = 1
                 """,
            cursorColumn: "name",
            parameters: new CursorPaginationParameters { First = 5, After = "CUR-0005" },
            cursorSelector: name => name);

        cursorPage.Should().Equal("CUR-0006", "CUR-0007", "CUR-0008", "CUR-0009", "CUR-0010");

        var outerId = "11111111-1111-1111-1111-000000000001";
        var innerId = "11111111-1111-1111-1111-000000000002";
        await using (var uow = await _connection.BeginUnitOfWorkAsync())
        {
            await _connection.ExecuteAsync(
                "INSERT INTO products (id, name, price, is_active) VALUES (@Id, 'Outer', 12.00, 1);",
                new { Id = outerId },
                transaction: uow.Transaction);

            var sp = await uow.CreateSavepointAsync("sp_mysql_1");
            await _connection.ExecuteAsync(
                "INSERT INTO products (id, name, price, is_active) VALUES (@Id, 'Inner', 15.00, 1);",
                new { Id = innerId },
                transaction: uow.Transaction);
            await sp.RollbackAsync();

            await uow.CommitAsync();
        }

        (await _connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products WHERE id = @Id;", new { Id = outerId })).Should().Be(1);
        (await _connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products WHERE id = @Id;", new { Id = innerId })).Should().Be(0);
    }
}
