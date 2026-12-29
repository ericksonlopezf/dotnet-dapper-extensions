// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.MariaDb.Bulk;
using Microsoft.Data.Sqlite;
using Xunit;

namespace EricksonLopez.DapperExtensions.MariaDb.Tests.Unit;

public sealed class BulkExtensionsTests
{
    private sealed record Item(int Id, string Name);

    [Fact]
    public async Task BulkInsertAsync_WhenConnectionNull_ThrowsArgumentNullException()
    {
        IDbConnection connection = null!;
        var parameters = new DynamicParameters();

        var act = () => connection.BulkInsertAsync("INSERT INTO tbl VALUES (1)", parameters);
        await act.Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task BulkInsertAsync_WhenSqlIsNullOrWhiteSpace_ReturnsZero(string? invalidSql)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var parameters = new DynamicParameters();
        var result = await connection.BulkInsertAsync(invalidSql, parameters);

        result.Should().Be(0);
    }

    [Fact]
    public async Task BulkInsertAsync_WhenParametersNull_ReturnsZero()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var result = await connection.BulkInsertAsync("INSERT INTO tbl VALUES (1)", null);
        result.Should().Be(0);
    }

    [Fact]
    public async Task BulkInsertAsync_WithValidSqlAndParameters_ExecutesSuccessfully()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        await connection.ExecuteAsync("CREATE TABLE items (id INTEGER, name TEXT);");

        var items = new[]
        {
            new Item(1, "Item 1"),
            new Item(2, "Item 2")
        };

        // BulkBuilder generates: INSERT INTO `items` (`id`, `name`) VALUES (@p0_0, @p0_1), (@p1_0, @p1_1)
        // Note: SQLite supports backticks and multi-row VALUES identically!
        var (sql, parameters) = BulkBuilder.From(items)
            .Table("items")
            .Column("id", i => i.Id)
            .Column("name", i => i.Name)
            .Build();

        using var cts = new CancellationTokenSource();
        var rows = await connection.BulkInsertAsync(sql, parameters, cancellationToken: cts.Token);
        rows.Should().Be(2);

        var count = await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM items");
        count.Should().Be(2);
    }

    [Fact]
    public async Task BulkInsertAsync_WithTransactionAndTimeout_ExecutesInsideTransaction()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        await connection.ExecuteAsync("CREATE TABLE items (id INTEGER, name TEXT);");

        using var transaction = connection.BeginTransaction();
        var parameters = new DynamicParameters();
        parameters.Add("id", 10);
        parameters.Add("name", "Transacted Item");

        var rows = await connection.BulkInsertAsync(
            "INSERT INTO items (id, name) VALUES (@id, @name)",
            parameters,
            transaction: transaction,
            commandTimeout: 30);

        rows.Should().Be(1);
        transaction.Commit();

        var count = await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM items");
        count.Should().Be(1);
    }

    [Fact]
    public async Task BulkUpsertAsync_ValidInput_DelegatesToBulkInsertAsync()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        await connection.ExecuteAsync("CREATE TABLE items (id INTEGER, name TEXT);");

        var parameters = new DynamicParameters();
        parameters.Add("id", 42);
        parameters.Add("name", "Upserted");

        var rows = await connection.BulkUpsertAsync("INSERT INTO items (id, name) VALUES (@id, @name)", parameters);
        rows.Should().Be(1);
    }

    [Fact]
    public async Task BulkDeleteAsync_ValidInput_DelegatesToBulkInsertAsync()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        await connection.ExecuteAsync("CREATE TABLE items (id INTEGER, name TEXT);");
        await connection.ExecuteAsync("INSERT INTO items (id, name) VALUES (1, 'To Delete');");

        var parameters = new DynamicParameters();
        parameters.Add("id", 1);

        var rows = await connection.BulkDeleteAsync("DELETE FROM items WHERE id = @id", parameters);
        rows.Should().Be(1);
    }

    [Fact]
    public async Task BulkUpdateAsync_ValidInput_DelegatesToBulkInsertAsync()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        await connection.ExecuteAsync("CREATE TABLE items (id INTEGER, name TEXT);");
        await connection.ExecuteAsync("INSERT INTO items (id, name) VALUES (1, 'Old Name');");

        var parameters = new DynamicParameters();
        parameters.Add("id", 1);
        parameters.Add("name", "New Name");

        var rows = await connection.BulkUpdateAsync("UPDATE items SET name = @name WHERE id = @id", parameters);
        rows.Should().Be(1);
    }

    [Fact]
    public async Task BulkInsertAsync_WhenCancellationTokenCanceled_ThrowsOperationCanceledException()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await connection.ExecuteAsync("CREATE TABLE items (id INTEGER, name TEXT);");

        var parameters = new DynamicParameters();
        parameters.Add("id", 1);
        parameters.Add("name", "Test");

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = async () => await connection.BulkInsertAsync(
            "INSERT INTO items (id, name) VALUES (@id, @name)",
            parameters,
            cancellationToken: cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task BulkInsertAsync_WithBulkBuilderMultiBatchBrokenStateRewritesAndRollback_BehavesAsContracted()
    {
        await ((Func<Task>)(() => ((IDbConnection)new global::EricksonLopez.DapperExtensions.Testing.Common.TestAdoConnection()).BulkInsertAsync((BulkBuilder<Item>)null!)))
            .Should().ThrowAsync<ArgumentNullException>().WithParameterName("builder");

        using var conn = new global::EricksonLopez.DapperExtensions.Testing.Common.TestAdoConnection(ConnectionState.Broken);
        var emptyBuilder = BulkBuilder.From(Array.Empty<Item>()).Table("items").Column("id", x => x.Id);
        (await conn.BulkInsertAsync(emptyBuilder)).Should().Be(0);

        var items = new[] { new Item(1, "A"), new Item(2, "B"), new Item(3, "C") };
        var builder = BulkBuilder.From(items)
            .Table("items")
            .Column("id", x => x.Id)
            .Column("name", x => x.Name)
            .BatchSize(2);

        var total = await conn.BulkInsertAsync(builder);
        total.Should().Be(84);
        conn.Spy.CloseCount.Should().Be(2);
        conn.Spy.LastTransaction!.WasCommitAsyncCalled.Should().BeTrue();

        var (builtSql, builtParams) = builder.Build();
        conn.Spy.ExecutedCommands.Clear();
        await conn.BulkInsertAsync(builtSql + " /*suf*/", builtParams);
        conn.Spy.ExecutedCommands.Should().HaveCount(2);
        conn.Spy.ExecutedCommands[1].Should().StartWith("INSERT INTO ").And.EndWith(" /*suf*/");

        conn.Spy.ExecutedCommands.Clear();
        await conn.BulkInsertAsync("/*pre*/ " + builtSql + " ON DUPLICATE KEY UPDATE name = VALUES(name)", builtParams);
        conn.Spy.ExecutedCommands.Should().HaveCount(2);
        conn.Spy.ExecutedCommands[1].Should().StartWith("/*pre*/ ").And.EndWith(" ON DUPLICATE KEY UPDATE name = VALUES(name)");

        using (var sqliteConn = new SqliteConnection("Data Source=:memory:"))
        {
            await sqliteConn.OpenAsync();
            await sqliteConn.ExecuteAsync("CREATE TABLE items (id INTEGER, name TEXT);");
            using var realTx = sqliteConn.BeginTransaction();
            var unquoted = BulkBuilder.From(items).Table("items").Column("id", x => x.Id).Column("name", x => x.Name).BatchSize(2);
            await sqliteConn.BulkInsertAsync(unquoted, transaction: realTx);
            realTx.Rollback();
            (await sqliteConn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM items")).Should().Be(0);
        }

        conn.Spy.ExecutedCommands.Clear();
        await conn.BulkInsertAsync(builtSql!.Replace("INSERT INTO ", "INSERT IGNORE INTO "), builtParams);
        conn.Spy.ExecutedCommands.Should().HaveCount(2);
        conn.Spy.ExecutedCommands[1].Should().StartWith("INSERT IGNORE INTO ");

        await ((Func<Task>)(() => conn.BulkInsertAsync("DELETE FROM totally_unrelated", builtParams)))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*multi-batch*");

        using var failConn = new global::EricksonLopez.DapperExtensions.Testing.Common.TestAdoConnection(ConnectionState.Open)
        {
            NonQueryFactory = (_, _) => throw new InvalidOperationException("MariaDb exec boom"),
            TransactionFactory = (c, iso) =>
            {
                var tx = new global::EricksonLopez.DapperExtensions.Testing.Common.TestAdoTransaction(c, iso);
                tx.OnRollbackAsync = _ => Task.FromException(new TimeoutException("Rollback err"));
                return tx;
            }
        };
        await ((Func<Task>)(() => failConn.BulkInsertAsync(builder)))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("MariaDb exec boom");
        failConn.Spy.LastTransaction!.WasRollbackAsyncCalled.Should().BeTrue();

        using var failTx = failConn.BeginTransaction();
        await ((Func<Task>)(() => failConn.BulkInsertAsync(builder, transaction: failTx))).Should().ThrowAsync<InvalidOperationException>();
        ((global::EricksonLopez.DapperExtensions.Testing.Common.TestAdoTransaction)failTx).WasRollbackAsyncCalled.Should().BeFalse();
    }
}
