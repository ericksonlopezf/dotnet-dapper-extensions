// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.Sqlite.Bulk;
using EricksonLopez.DapperExtensions.Sqlite.Pagination;
using EricksonLopez.DapperExtensions.Sqlite.TypeHandlers;
using EricksonLopez.DapperExtensions.Testing.Common;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.Data.Sqlite;
using Xunit;

namespace EricksonLopez.DapperExtensions.Sqlite.Tests.Unit;

public sealed partial class SqliteForensicRegressionTests
{
    public sealed record SqliteRow(long Id, string Name);
    public sealed record UniqueSqliteRegDto(int X);

    [JsonSerializable(typeof(SqliteRow))]
    [JsonSerializable(typeof(UniqueSqliteRegDto))]
    internal sealed partial class SqliteJsonContext : JsonSerializerContext
    {
    }

    [Fact]
    public async Task MultiBatchOnConflictUpsert_AndTypedInt64CursorOnViewAffinity_SucceedEndToEnd()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("""
            CREATE TABLE products (id INTEGER PRIMARY KEY, name TEXT NOT NULL);
            CREATE VIEW v_products AS SELECT id + 0 AS Id, name AS Name FROM products;
            INSERT INTO products VALUES (1, 'Init-1'), (15, 'Init-15');
            """);

        // 1. Multi-batch ON CONFLICT DO UPDATE suffix propagated to ALL batches!
        var items = Enumerable.Range(1, 20).Select(i => new SqliteRow(i, $"Item-{i}")).ToList();
        var (rawSql, upsertParams) = BulkBuilder.From(items)
            .Table("products")
            .Column("id", x => x.Id)
            .Column("name", x => x.Name)
            .BatchSize(6)
            .Build();

        var upsertSql = rawSql + " ON CONFLICT (\"id\") DO UPDATE SET \"name\" = excluded.\"name\"";
        int affected = await conn.BulkUpsertAsync(upsertSql, upsertParams);
        affected.Should().Be(20);

        // 2. Strongly-typed QueryCursorPagedAsync<SqliteRow, long> on NONE-affinity expression view `id + 0`:
        // Untyped TEXT cursor '2' would fail `100 > '2'` in SQLite storage-class ordering, whereas typed long cursor binds INTEGER!
        var page = await conn.QueryCursorPagedAsync<SqliteRow, long>(
            "SELECT Id, Name FROM v_products",
            "Id",
            new CursorPaginationParameters { First = 5, After = "2" },
            r => r.Id,
            s => long.Parse(s, System.Globalization.CultureInfo.InvariantCulture));

        page.Select(x => x.Id).Should().Equal(3L, 4L, 5L, 6L, 7L);
        page.HasNextPage.Should().BeTrue();
        page.HasPreviousPage.Should().BeTrue();

        var handler = new JsonTypeHandler<SqliteRow>(SqliteJsonContext.Default.SqliteRow);
        SqliteTypeHandlerRegistrar.RegisterJsonHandler(SqliteJsonContext.Default.SqliteRow);
        SqlMapper.HasTypeHandler(typeof(UniqueSqliteRegDto)).Should().BeFalse();
        SqliteTypeHandlerRegistrar.RegisterJsonHandler(SqliteJsonContext.Default.UniqueSqliteRegDto);
        SqlMapper.HasTypeHandler(typeof(UniqueSqliteRegDto)).Should().BeTrue();
        handler.Parse(Encoding.UTF8.GetBytes("{\"Id\":5,\"Name\":\"blob\"}")).Should().Be(new SqliteRow(5, "blob"));

        // Bracketed SQLite [...] identifiers + BulkBuilder empty/1-batch/quoted-table/external-tx/prefix+suffix
        PagedQueryExtensions.IsValidColumnName("[id]").Should().BeTrue();
        PagedQueryExtensions.IsValidColumnName("id\0").Should().BeFalse();
        PagedQueryExtensions.AppendCursorFilter("SELECT [col ORDER BY], [a]] WHERE ]b] FROM c", "id > 1").Should().EndWith("WHERE id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT [a]]b]WHERE active = 1", "id > 1").Should().EndWith("AND id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT ][a WHERE] FROM c", "id > 1").Should().EndWith("WHERE id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT [unclosed", "id > 1").Should().EndWith("WHERE id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT [a]", "id > 1").Should().EndWith("WHERE id > 1");
        int dIdx1 = 0;
        PagedQueryExtensions.TrySkipDollarQuotedString("$a$x$a$", ref dIdx1, out bool dTerm1).Should().BeTrue();
        dTerm1.Should().BeTrue();
        int dIdx2 = 0;
        PagedQueryExtensions.TrySkipDollarQuotedString("$a$open", ref dIdx2, out bool dTerm2).Should().BeTrue();
        dTerm2.Should().BeFalse();
        PagedQueryExtensions.HasTopLevelWhereClause("SELECT 1 WHERE active = 1").Should().BeTrue();
        PagedQueryExtensions.HasTopLevelWhereClause("SELECT 1").Should().BeFalse();
        PagedQueryExtensions.AppendCursorFilter("HAVING COUNT(*) > 0", "a = 1").Should().Be(" WHERE a = 1 HAVING COUNT(*) > 0");
        PagedQueryExtensions.AppendCursorFilter("GROUP BY x", "a = 1").Should().Be(" WHERE a = 1 GROUP BY x");
        PagedQueryExtensions.AppendCursorFilter("ORDER BY id", "a = 1").Should().Be(" WHERE a = 1 ORDER BY id");
        PagedQueryExtensions.AppendCursorFilter("FOR UPDATE", "a = 1").Should().Be(" WHERE a = 1 FOR UPDATE");
        PagedQueryExtensions.AppendCursorFilter("SELECT id FROM c ORDER BY id", "id > 1").Should().Be("SELECT id FROM c WHERE id > 1 ORDER BY id");
        PagedQueryExtensions.AppendCursorFilter("SELECT id FROM c FOR UPDATE ORDER BY id", "id > 1").Should().Be("SELECT id FROM c WHERE id > 1 FOR UPDATE ORDER BY id");
        ((Action)(() => PagedQueryExtensions.AppendCursorFilter(";", "a = 1"))).Should().Throw<ArgumentException>().WithParameterName("sql");
        PagedQueryExtensions.AppendCursorFilter("SELECT 1; [c]", "a = 1").Should().Be("SELECT 1; [c] WHERE a = 1");
        PagedQueryExtensions.AppendCursorFilter("HAVING a > 0 ORDER BY id", "x = 1").Should().Be(" WHERE x = 1 HAVING a > 0 ORDER BY id");
        PagedQueryExtensions.AppendCursorFilter("HAVING a > 0 FOR UPDATE", "x = 1").Should().Be(" WHERE x = 1 HAVING a > 0 FOR UPDATE");
        PagedQueryExtensions.AppendCursorFilter("ORDER BY id GROUP BY x", "x = 1").Should().Be(" WHERE x = 1 ORDER BY id GROUP BY x");
        PagedQueryExtensions.AppendCursorFilter("GROUP BY x HAVING a > 0", "x = 1").Should().Be(" WHERE x = 1 GROUP BY x HAVING a > 0");
        ((Action)(() => PagedQueryExtensions.AppendCursorFilter("SELECT 1", " "))).Should().Throw<ArgumentException>().WithParameterName("predicate");
        PagedQueryExtensions.AppendCursorFilter("/* x */", "id > 1").Should().Be("/* x */ WHERE id > 1");
        PagedQueryExtensions.AppendCursorFilter("-- x", "id > 1").Should().Be("-- x\nWHERE id > 1");

        string? bracketPagedSql = null;
        using var bracketConn = new TestAdoConnection
        {
            ReaderFactory = (s, _) => { bracketPagedSql = s; return new TestAdoDataReader([]); },
            ScalarFactory = (_, _) => 0L
        };
        await bracketConn.QueryPagedAsync<SqliteRow>("SELECT 1 FROM [c]", "SELECT COUNT(*) FROM [c]", PaginationParameters.Create(1, 5));
        bracketPagedSql.Should().Be("SELECT 1 FROM [c] LIMIT 5 OFFSET 0");

        var emptyBuilder = BulkBuilder.From(Array.Empty<SqliteRow>()).Table("products").Column("id", x => x.Id);
        emptyBuilder.BuildBatches().Should().BeEmpty();
        using var spyClosed = new TestAdoConnection(ConnectionState.Closed);
        (await spyClosed.BulkInsertAsync(emptyBuilder)).Should().Be(0);
        spyClosed.Spy.OpenAsyncCount.Should().Be(0);
        await ((Func<Task>)(() => ((IDbConnection)null!).BulkInsertAsync(emptyBuilder))).Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");

        var singleBuilder = BulkBuilder.From(new[] { new SqliteRow(99, "S") }).Table("\"a\"\"b.c\"").Column("\"id\"", x => x.Id);
        singleBuilder.BuildBatches()[0].Sql.Should().Contain("INSERT INTO \"a\"\"b.c\" (\"id\") VALUES");
        using var spySingle = new TestAdoConnection(ConnectionState.Open) { NonQueryFactory = (_, _) => 1 };
        (await spySingle.BulkInsertAsync(singleBuilder)).Should().Be(1);
        spySingle.Spy.BeginTransactionAsyncCount.Should().Be(0);
        spySingle.Spy.BeginTransactionCount.Should().Be(0);

        var actQuoteCol = () => BulkBuilder.From(new[] { new SqliteRow(1, "A") }).Table("products").Column("\"", x => x.Id);
        actQuoteCol.Should().NotThrow();
        var colEdgeBuilder = BulkBuilder.From(new[] { new SqliteRow(1, "A") }).Table("products").Column("a\"", x => x.Id).Column("\"\"", x => x.Name);
        colEdgeBuilder.BuildBatches()[0].Sql.Should().Contain("(\"a\"\"\", \"\")");

        var twoBatch = BulkBuilder.From(new[] { new SqliteRow(1, "A"), new SqliteRow(2, "B") }).Table("products").Column("id", x => x.Id).Column("name", x => x.Name).BatchSize(1);
        using var spyMultiClosed = new TestAdoConnection(ConnectionState.Closed) { NonQueryFactory = (_, _) => 1 };
        (await spyMultiClosed.BulkInsertAsync(twoBatch)).Should().Be(2);
        spyMultiClosed.Spy.LastTransaction.Should().NotBeNull();
        spyMultiClosed.Spy.LastExecutedTransaction.Should().BeSameAs(spyMultiClosed.Spy.LastTransaction);
        spyMultiClosed.State.Should().Be(ConnectionState.Closed);

        using var spyMultiExt = new TestAdoConnection(ConnectionState.Open) { NonQueryFactory = (_, _) => 1 };
        using var spyExtTx = await spyMultiExt.BeginTransactionAsync();
        (await spyMultiExt.BulkInsertAsync(twoBatch, transaction: spyExtTx)).Should().Be(2);
        spyMultiExt.Spy.LastExecutedTransaction.Should().BeSameAs(spyExtTx);

        ((Action)(() => BulkBuilder.From(new[] { new SqliteRow(1, "A") }).Table(".t")))
            .Should().Throw<ArgumentException>().WithParameterName("tableName").WithMessage("Invalid table identifier*");
        BulkBuilder.From(new[] { new SqliteRow(1, "A") }).Table("\"\".b").Column("id", x => x.Id).BuildBatches()[0].Sql.Should().Contain("INSERT INTO \"\".\"b\"");

        var (rawTwo, pTwo) = twoBatch.Build();
        var noVerb = rawTwo!["INSERT INTO ".Length..];
        (await spyMultiClosed.BulkUpsertAsync(noVerb, pTwo)).Should().Be(2);

        var multiBuilder = BulkBuilder.From(new[] { new SqliteRow(101, "X"), new SqliteRow(102, "Y") }).Table("products").Column("id", x => x.Id).Column("name", x => x.Name).BatchSize(1);
        await using (var extTx = await conn.BeginTransactionAsync())
        {
            (await conn.BulkInsertAsync(multiBuilder, transaction: extTx)).Should().Be(2);
            await extTx.RollbackAsync();
        }
        (await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products WHERE id >= 100")).Should().Be(0);

        var (raw, p) = multiBuilder.Build();
        var prefixed = "/* b */ " + raw + " ON CONFLICT(\"id\") DO UPDATE SET \"name\" = excluded.\"name\"";
        (await conn.BulkUpsertAsync(prefixed, p)).Should().Be(2);
        (await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM products WHERE id >= 100")).Should().Be(2);
    }
}
