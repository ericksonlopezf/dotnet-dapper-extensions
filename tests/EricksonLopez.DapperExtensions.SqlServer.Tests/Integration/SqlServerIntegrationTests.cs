// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.SqlServer.Bulk;
using EricksonLopez.DapperExtensions.SqlServer.Pagination;
using EricksonLopez.DapperExtensions.SqlServer.Transactions;
using EricksonLopez.DapperExtensions.Testing.Common;
using EricksonLopez.DapperExtensions.UnitOfWork;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;
using Xunit;

namespace EricksonLopez.DapperExtensions.SqlServer.Tests.Integration;

public sealed class MsSqlFixture : IAsyncLifetime
{
    private readonly MsSqlContainer _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest")
        .Build();

    public string ConnectionString => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();
        await connection.ExecuteAsync(BulkTestProduct.Ddl.SqlServerProductsTable);
    }

    public async Task DisposeAsync()
    {
        await _container.DisposeAsync();
    }
}

[Trait("Category", "Integration")]
public sealed class SqlServerIntegrationTests : IClassFixture<MsSqlFixture>, IAsyncLifetime
{
    private readonly MsSqlFixture _fixture;
    private SqlConnection _connection = null!;

    public SqlServerIntegrationTests(MsSqlFixture fixture)
    {
        _fixture = fixture;
    }

    public async Task InitializeAsync()
    {
        _connection = new SqlConnection(_fixture.ConnectionString);
        await _connection.OpenAsync();
        await _connection.ExecuteAsync("DELETE FROM products;");
    }

    public async Task DisposeAsync()
    {
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task BulkInsertAsync_WithSqlBulkCopy_InsertsAllRows()
    {
        var products = BulkTestProduct.GenerateProducts(50);
        using var table = BulkTestProduct.CreateProductDataTable(products, "products");

        var rowsInserted = await _connection.BulkInsertAsync("products", table);
        rowsInserted.Should().Be(50);

        var count = await _connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products;");
        count.Should().Be(50);

        await _connection.ExecuteAsync("DELETE FROM products;");
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_Success_CommitsChanges()
    {
        var productId = Guid.NewGuid();

        await _connection.ExecuteInTransactionAsync(async trx =>
        {
            await _connection.ExecuteAsync(
                "INSERT INTO products (id, name, price, is_active) VALUES (@Id, @Name, @Price, @IsActive);",
                new { Id = productId, Name = "TxProduct", Price = 49.99m, IsActive = true },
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
        var productId = Guid.NewGuid();

        var act = async () => await _connection.ExecuteInTransactionAsync(async trx =>
        {
            await _connection.ExecuteAsync(
                "INSERT INTO products (id, name, price, is_active) VALUES (@Id, @Name, @Price, @IsActive);",
                new { Id = productId, Name = "RollbackProduct", Price = 19.99m, IsActive = true },
                trx);

            throw new InvalidOperationException("Simulated failure inside transaction");
        });

        await act.Should().ThrowAsync<InvalidOperationException>();

        var count = await _connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM products WHERE id = @Id;",
            new { Id = productId });
        count.Should().Be(0);
    }

    [Fact]
    public async Task BulkInsertAsync_CheckConstraintsOption_And_FinancialDecimalScalePreserved()
    {
        await _connection.ExecuteAsync("""
            IF OBJECT_ID('dbo.mssql_ledger', 'U') IS NOT NULL DROP TABLE dbo.mssql_ledger;
            CREATE TABLE dbo.mssql_ledger (
                id     INT            NOT NULL PRIMARY KEY,
                amount DECIMAL(18, 6) NOT NULL CONSTRAINT CK_mssql_ledger_positive CHECK (amount > 0)
            );
            """);

        using var invalidTable = BulkDataTableBuilder.From(new[] { (Id: 1, Amount: -5.25m) })
            .Column("id", x => x.Id)
            .Column("amount", x => x.Amount)
            .Build();

        var checkAct = async () => await _connection.BulkInsertAsync(
            "dbo.mssql_ledger",
            invalidTable,
            SqlBulkCopyOptions.CheckConstraints);

        await checkAct.Should().ThrowAsync<SqlException>();

        using var validTable = BulkDataTableBuilder.From(new[] { (Id: 1, Amount: 123456789012.345678m) })
            .Column("id", x => x.Id)
            .Column("amount", x => x.Amount)
            .Build();

        var copied = await _connection.BulkInsertAsync(
            "dbo.mssql_ledger",
            validTable,
            SqlBulkCopyOptions.CheckConstraints);

        copied.Should().Be(1);
        var persisted = await _connection.ExecuteScalarAsync<decimal>("SELECT amount FROM dbo.mssql_ledger WHERE id = 1;");
        persisted.Should().Be(123456789012.345678m);
    }

    [Fact]
    public async Task Pagination_Offset_Multiple_TypedCursor_And_SavepointReleaseNoOp_WorkOnSqlServer()
    {
        await _connection.ExecuteAsync("""
            IF OBJECT_ID('dbo.mssql_items', 'U') IS NOT NULL DROP TABLE dbo.mssql_items;
            CREATE TABLE dbo.mssql_items (
                seq_id INT          NOT NULL PRIMARY KEY,
                label  NVARCHAR(50) NOT NULL
            );
            """);

        using var table = BulkDataTableBuilder.From(Enumerable.Range(1, 20).Select(i => (SeqId: i, Label: $"Item-{i:D2}")))
            .Column("seq_id", x => x.SeqId)
            .Column("label", x => x.Label)
            .Build();
        await _connection.BulkInsertAsync("dbo.mssql_items", table);

        var paged = await _connection.QueryPagedAsync<int>(
            sql: "SELECT seq_id FROM dbo.mssql_items ORDER BY seq_id ASC",
            countSql: "SELECT COUNT(*) FROM dbo.mssql_items",
            pagination: PaginationParameters.Create(page: 2, pageSize: 5));
        paged.TotalCount.Should().Be(20);
        paged.Should().Equal(6, 7, 8, 9, 10);

        var multiPaged = await _connection.QueryPagedMultipleAsync<int>(
            sql: """
                 SELECT seq_id FROM dbo.mssql_items ORDER BY seq_id ASC OFFSET 0 ROWS FETCH NEXT 5 ROWS ONLY;
                 SELECT COUNT(*) FROM dbo.mssql_items;
                 """,
            pagination: PaginationParameters.Create(page: 1, pageSize: 5));
        multiPaged.TotalCount.Should().Be(20);
        multiPaged.Should().Equal(1, 2, 3, 4, 5);

        var cursor1 = await _connection.QueryCursorPagedAsync<int, int>(
            sql: "SELECT seq_id FROM dbo.mssql_items",
            cursorColumn: "seq_id",
            parameters: new CursorPaginationParameters { First = 5 },
            cursorSelector: id => id,
            cursorParser: int.Parse);
        cursor1.Should().Equal(1, 2, 3, 4, 5);

        var cursor2 = await _connection.QueryCursorPagedAsync<int, int>(
            sql: "SELECT seq_id FROM dbo.mssql_items",
            cursorColumn: "seq_id",
            parameters: new CursorPaginationParameters { First = 5, After = cursor1.EndCursor },
            cursorSelector: id => id,
            cursorParser: int.Parse);
        cursor2.Should().Equal(6, 7, 8, 9, 10);

        // Verify SAVE TRANSACTION + rollback + ReleaseAsync graceful no-op on SQL Server
        await using (var uow = await _connection.BeginUnitOfWorkAsync())
        {
            await _connection.ExecuteAsync("INSERT INTO dbo.mssql_items (seq_id, label) VALUES (101, 'Outer');", transaction: uow.Transaction);
            var sp1 = await uow.CreateSavepointAsync("sp_mssql_1");
            await _connection.ExecuteAsync("INSERT INTO dbo.mssql_items (seq_id, label) VALUES (102, 'RolledBack');", transaction: uow.Transaction);
            await sp1.RollbackAsync();

            var sp2 = await uow.CreateSavepointAsync("sp_mssql_2");
            await _connection.ExecuteAsync("INSERT INTO dbo.mssql_items (seq_id, label) VALUES (103, 'Released');", transaction: uow.Transaction);
            await sp2.ReleaseAsync();

            await uow.CommitAsync();
        }

        (await _connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.mssql_items WHERE seq_id = 101;")).Should().Be(1);
        (await _connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.mssql_items WHERE seq_id = 102;")).Should().Be(0);
        (await _connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.mssql_items WHERE seq_id = 103;")).Should().Be(1);
    }
}
