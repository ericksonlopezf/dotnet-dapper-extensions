// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.Oracle.Bulk;
using EricksonLopez.DapperExtensions.Oracle.Pagination;
using EricksonLopez.DapperExtensions.Oracle.Transactions;
using EricksonLopez.DapperExtensions.Oracle.TypeHandlers;
using EricksonLopez.DapperExtensions.Testing.Common;
using EricksonLopez.DapperExtensions.UnitOfWork;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Oracle.ManagedDataAccess.Client;
using Testcontainers.Oracle;
using Xunit;

namespace EricksonLopez.DapperExtensions.Oracle.Tests.Integration;

public sealed class OracleFixture : IAsyncLifetime
{
    private readonly OracleContainer _container = new OracleBuilder("gvenzl/oracle-free:23-slim-faststart")
        .Build();

    public string ConnectionString => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        await using var connection = new OracleConnection(ConnectionString);
        await connection.OpenAsync();
        await connection.ExecuteAsync(BulkTestProduct.Ddl.OracleProductsTable);
    }

    public async Task DisposeAsync()
    {
        await _container.DisposeAsync();
    }
}

[Trait("Category", "Integration")]
public sealed class OracleIntegrationTests : IClassFixture<OracleFixture>, IAsyncLifetime
{
    private readonly OracleFixture _fixture;
    private OracleConnection _connection = null!;

    public OracleIntegrationTests(OracleFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync()
    {
        _connection = new OracleConnection(_fixture.ConnectionString);
        await _connection.OpenAsync();
        await _connection.ExecuteAsync("DELETE FROM products");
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
    public async Task BulkInsertAsync_InsertAll_InsertsAllRows()
    {
        var products = GenerateProducts(20).ToList();

        var (sql, parameters) = BulkBuilder.From(products)
            .Table("products")
            .Column("id", p => p.Id)
            .Column("name", p => p.Name)
            .Column("price", p => p.Price)
            .Column("is_active", p => p.IsActive ? 1 : 0)
            .Build();

        var rowsAffected = await _connection.BulkInsertAsync(sql, parameters);
        rowsAffected.Should().Be(20);

        var count = await _connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products");
        count.Should().Be(20);

        await _connection.ExecuteAsync("DELETE FROM products");
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_Success_CommitsChanges()
    {
        var productId = Guid.NewGuid().ToString();

        await _connection.ExecuteInTransactionAsync(async trx =>
        {
            await _connection.ExecuteAsync(
                "INSERT INTO products (id, name, price, is_active) VALUES (:Id, :Name, :Price, :IsActive)",
                new { Id = productId, Name = "TxProduct", Price = 79.99m, IsActive = 1 },
                trx);
        });

        var count = await _connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM products WHERE id = :Id",
            new { Id = productId });
        count.Should().Be(1);

        await _connection.ExecuteAsync("DELETE FROM products WHERE id = :Id", new { Id = productId });
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_OnException_RollsBackChanges()
    {
        var productId = Guid.NewGuid().ToString();

        var act = async () => await _connection.ExecuteInTransactionAsync(async trx =>
        {
            await _connection.ExecuteAsync(
                "INSERT INTO products (id, name, price, is_active) VALUES (:Id, :Name, :Price, :IsActive)",
                new { Id = productId, Name = "RollbackProduct", Price = 19.99m, IsActive = 1 },
                trx);

            throw new InvalidOperationException("Simulated error inside Oracle transaction");
        });

        await act.Should().ThrowAsync<InvalidOperationException>();

        var count = await _connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM products WHERE id = :Id",
            new { Id = productId });
        count.Should().Be(0);
    }

    [Fact]
    public async Task BulkInsertAsync_1200Rows_ChunksAcrossThreeAtomicBatches()
    {
        var products = GenerateProducts(1_200).ToList();

        var builder = BulkBuilder.From(products)
            .Table("products")
            .Column("id", p => p.Id)
            .Column("name", p => p.Name)
            .Column("price", p => p.Price)
            .Column("is_active", p => p.IsActive ? 1 : 0);

        builder.BuildBatches().Should().HaveCount(3);

        var rowsAffected = await _connection.BulkInsertAsync(builder);
        rowsAffected.Should().Be(1_200);

        var count = await _connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products");
        count.Should().Be(1_200);
    }

    [Fact]
    public async Task Pagination_Offset_MultiplePlSql_And_KeysetCursor_WorkOnRealOracle()
    {
        var products = Enumerable.Range(1, 15)
            .Select(i => new ProductRow($"ID-{i:D4}", $"Item {i:D2}", i * 10.25m, true))
            .ToList();

        var builder = BulkBuilder.From(products)
            .Table("products")
            .Column("id", p => p.Id)
            .Column("name", p => p.Name)
            .Column("price", p => p.Price)
            .Column("is_active", p => p.IsActive ? 1 : 0);

        await _connection.BulkInsertAsync(builder);

        var pagination = PaginationParameters.Create(page: 2, pageSize: 5);

        var paged = await _connection.QueryPagedAsync<string>(
            sql: "SELECT id FROM products WHERE is_active = :Active ORDER BY id ASC",
            countSql: "SELECT COUNT(*) FROM products WHERE is_active = :Active",
            pagination: pagination,
            param: new { Active = 1 });

        paged.TotalCount.Should().Be(15);
        paged.Should().Equal("ID-0006", "ID-0007", "ID-0008", "ID-0009", "ID-0010");

        var multiPaged = await _connection.QueryPagedMultipleAsync<string>(
            sql: """
                 SELECT id FROM products WHERE is_active = :Active ORDER BY id ASC OFFSET 0 ROWS FETCH NEXT 5 ROWS ONLY;
                 SELECT COUNT(*) FROM products WHERE is_active = :Active;
                 """,
            pagination: PaginationParameters.Create(page: 1, pageSize: 5),
            param: new { Active = 1 });

        multiPaged.TotalCount.Should().Be(15);
        multiPaged.Should().HaveCount(5);

        var firstCursorPage = await _connection.QueryCursorPagedAsync<string>(
            sql: "SELECT id FROM products WHERE is_active = :Active",
            cursorColumn: "id",
            parameters: new CursorPaginationParameters { First = 5 },
            cursorSelector: id => id,
            param: new { Active = 1 });

        firstCursorPage.Should().Equal("ID-0001", "ID-0002", "ID-0003", "ID-0004", "ID-0005");
        firstCursorPage.HasNextPage.Should().BeTrue();

        var secondCursorPage = await _connection.QueryCursorPagedAsync<string>(
            sql: "SELECT id FROM products WHERE is_active = :Active",
            cursorColumn: "id",
            parameters: new CursorPaginationParameters { First = 5, After = firstCursorPage.EndCursor },
            cursorSelector: id => id,
            param: new { Active = 1 });

        secondCursorPage.Should().Equal("ID-0006", "ID-0007", "ID-0008", "ID-0009", "ID-0010");
    }

    [Fact]
    public async Task UnitOfWork_Savepoint_And_JsonClobOver2000Chars_WorkOnRealOracle()
    {
        await using (var uow = await _connection.BeginUnitOfWorkAsync())
        {
            await _connection.ExecuteAsync(
                "INSERT INTO products (id, name, price, is_active) VALUES (:Id, :Name, :Price, 1)",
                new { Id = "OUTER-1", Name = "Outer", Price = 123.45m },
                uow.Transaction);

            var sp = await uow.CreateSavepointAsync("sp_oracle_inner");
            await _connection.ExecuteAsync(
                "INSERT INTO products (id, name, price, is_active) VALUES (:Id, :Name, :Price, 1)",
                new { Id = "INNER-ROLLEDBACK", Name = "Inner", Price = 999.99m },
                uow.Transaction);

            await sp.RollbackAsync();
            await uow.CommitAsync();
        }

        (await _connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products WHERE id = 'OUTER-1'")).Should().Be(1);
        (await _connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products WHERE id = 'INNER-ROLLEDBACK'")).Should().Be(0);

        await _connection.ExecuteAsync("""
            BEGIN
                EXECUTE IMMEDIATE 'CREATE TABLE oracle_json_docs (id VARCHAR2(36) PRIMARY KEY, payload CLOB NOT NULL)';
            EXCEPTION
                WHEN OTHERS THEN
                    IF SQLCODE != -955 THEN RAISE; END IF;
            END;
            """);
        await _connection.ExecuteAsync("DELETE FROM oracle_json_docs");

        OracleTypeHandlerRegistrar.RegisterJsonHandler<Dictionary<string, string>>();
        var largeDoc = new Dictionary<string, string>
        {
            ["blob"] = new string('X', 3_500)
        };

        await _connection.ExecuteAsync(
            "INSERT INTO oracle_json_docs (id, payload) VALUES (:Id, :Payload)",
            new { Id = "DOC-1", Payload = largeDoc });

        var roundTripped = await _connection.QuerySingleAsync<Dictionary<string, string>>(
            "SELECT payload FROM oracle_json_docs WHERE id = 'DOC-1'");
        roundTripped["blob"].Length.Should().Be(3_500);
    }
}
