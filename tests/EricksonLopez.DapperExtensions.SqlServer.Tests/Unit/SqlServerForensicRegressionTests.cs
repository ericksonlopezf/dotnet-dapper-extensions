// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Data.Common;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.SqlServer.Bulk;
using EricksonLopez.DapperExtensions.SqlServer.Pagination;
using EricksonLopez.DapperExtensions.SqlServer.TypeHandlers;
using EricksonLopez.DapperExtensions.Testing.Common;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using NSubstitute;
using Xunit;

namespace EricksonLopez.DapperExtensions.SqlServer.Tests.Unit;

public sealed partial class SqlServerForensicRegressionTests
{
    public sealed record SqlServerJsonDto(int Code, string Label);
    public sealed record UniqueSqlRegDto(int X);

    [JsonSerializable(typeof(SqlServerJsonDto))]
    [JsonSerializable(typeof(UniqueSqlRegDto))]
    internal sealed partial class SqlServerJsonContext : JsonSerializerContext
    {
    }

    [Fact]
    public async Task BulkInsertAsync_RejectsNonSqlTransaction_SqlInjectionTableNames_NegativeBatchOrTimeout_AndDuplicateColumns()
    {
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Rows.Add(1);

        // Non-SqlTransaction wrapper must NOT silently become null and auto-commit outside transaction!
        using var conn = new Microsoft.Data.SqlClient.SqlConnection("Server=127.0.0.1;Database=TestDb;Integrated Security=True;TrustServerCertificate=True;");
        var fakeTx = Substitute.For<DbTransaction>();
        var actBadTx = async () => await conn.BulkInsertAsync("dbo.Ledger", table, transaction: fakeTx);
        await actBadTx.Should().ThrowAsync<ArgumentException>().WithParameterName("transaction");

        // SQL injection in DestinationTableName blocked before opening connection
        var actInj = async () => await conn.BulkInsertAsync("dbo.Staging; DROP TABLE dbo.AuditLog; --", table);
        await actInj.Should().ThrowAsync<ArgumentException>().WithParameterName("destinationTableName");

        // Valid [schema].[table] and #TempTable pass validation (only failing on connection open or mock executor)
        using var mockConn = new TestAdoConnection(ConnectionState.Open);
        var copied = await mockConn.BulkInsertInternalAsync(
            "[dbo].[Staging_Items]",
            table,
            executor: (_, _, dt, _, _, _, _) => Task.FromResult(dt.Rows.Count));
        copied.Should().Be(1);

        var actNegBatch = async () => await conn.BulkInsertAsync("dbo.Items", table, batchSize: -1);
        await actNegBatch.Should().ThrowAsync<ArgumentOutOfRangeException>();

        var actDupCol = () => BulkDataTableBuilder.From(new[] { (Id: 1, Name: "A") })
            .Column("Id", x => x.Id)
            .Column("id", x => x.Id);
        actDupCol.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void JsonTypeHandler_AotJsonTypeInfo_NullParameterGuard_AndUtf8Bytes_WorkCorrectly()
    {
        var handler = new JsonTypeHandler<SqlServerJsonDto>(SqlServerJsonContext.Default.SqlServerJsonDto);
        SqlServerTypeHandlerRegistrar.RegisterJsonHandler(SqlServerJsonContext.Default.SqlServerJsonDto);
        SqlMapper.HasTypeHandler(typeof(UniqueSqlRegDto)).Should().BeFalse();
        SqlServerTypeHandlerRegistrar.RegisterJsonHandler(SqlServerJsonContext.Default.UniqueSqlRegDto);
        SqlMapper.HasTypeHandler(typeof(UniqueSqlRegDto)).Should().BeTrue();

        var actNullParam = () => handler.SetValue(null!, new SqlServerJsonDto(1, "A"));
        actNullParam.Should().Throw<ArgumentNullException>().WithParameterName("parameter");

        var utf8 = Encoding.UTF8.GetBytes("{\"Code\":42,\"Label\":\"ok\"}");
        handler.Parse(utf8).Should().Be(new SqlServerJsonDto(42, "ok"));
    }

    [Fact]
    public async Task PagedQueryExtensions_BackslashLiteral_DollarIdentifier_TypedCursor_AndPreExistingOrderByGuard()
    {
        var appended = PagedQueryExtensions.AppendCursorFilter(
            "SELECT id FROM logs WHERE folder = 'C:\\' AND tag <> ' GROUP BY x '",
            "id > @__cursorValue");
        appended.Should().EndWith("AND tag <> ' GROUP BY x ' AND id > @__cursorValue");

        var dollarCol = PagedQueryExtensions.AppendCursorFilter(
            "SELECT id, price$usd$ FROM orders WHERE active = 1",
            "id > @__cursorValue");
        dollarCol.Should().Be("SELECT id, price$usd$ FROM orders WHERE active = 1 AND id > @__cursorValue");

        PagedQueryExtensions.IsValidColumnName("id\n").Should().BeFalse();
        PagedQueryExtensions.IsValidColumnName("`id`").Should().BeFalse();
        PagedQueryExtensions.IsValidColumnName("[id]").Should().BeTrue();
        PagedQueryExtensions.IsValidColumnName("id\0").Should().BeFalse();

        // T-SQL [...] bracketed identifiers in SQL lexer + HasTopLevelWhereClause + tailClauseIndex boundaries
        PagedQueryExtensions.AppendCursorFilter("SELECT [col ORDER BY], [a]] WHERE ]b] FROM c", "id > 1").Should().EndWith("WHERE id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT [a]]b]WHERE active = 1", "id > 1").Should().EndWith("AND id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT ][a WHERE] FROM c", "id > 1").Should().EndWith("WHERE id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT [unclosed", "id > 1").Should().EndWith("WHERE id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT [a]", "id > 1").Should().EndWith("WHERE id > 1");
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

        string? bracketPagedSql = null;
        using var bracketConn = new TestAdoConnection
        {
            ReaderFactory = (s, _) => { bracketPagedSql = s; return new TestAdoDataReader([]); },
            ScalarFactory = (_, _) => 0L
        };
        await bracketConn.QueryPagedAsync<PagedQueryExtensionsTestsBase.Customer>("SELECT 1 FROM [c]", "SELECT COUNT(*) FROM [c]", PaginationParameters.Create(1, 5));
        bracketPagedSql.Should().Be("SELECT 1 FROM [c] OFFSET 0 ROWS FETCH NEXT 5 ROWS ONLY");

        // SqlServer BulkExtensions ValidateDestinationTableName edge cases (\0, --, /*, [.].t, ".".t, "a""b.c".t, unclosed [ / ", null tx on SqlConnection)
        using var bulkTable = new DataTable();
        bulkTable.Columns.Add("Id", typeof(int));
        bulkTable.Rows.Add(1);
        using var mockConnBulk = new TestAdoConnection(ConnectionState.Open);
        (await mockConnBulk.BulkInsertInternalAsync("[.].items", bulkTable, executor: (_, _, dt, _, _, _, _) => Task.FromResult(dt.Rows.Count))).Should().Be(1);
        (await mockConnBulk.BulkInsertInternalAsync("\".\".items", bulkTable, executor: (_, _, dt, _, _, _, _) => Task.FromResult(dt.Rows.Count))).Should().Be(1);
        (await mockConnBulk.BulkInsertInternalAsync("\"a\"\"b.c\".items", bulkTable, executor: (_, _, dt, _, _, _, _) => Task.FromResult(dt.Rows.Count))).Should().Be(1);
        (await mockConnBulk.BulkInsertInternalAsync("[a]]b].[c]", bulkTable, executor: (_, _, dt, _, _, _, _) => Task.FromResult(dt.Rows.Count))).Should().Be(1);

        using var sqlConnNoTx = new Microsoft.Data.SqlClient.SqlConnection("Server=127.0.0.1;Database=TestDb;Connect Timeout=1;Encrypt=False;");
        foreach (var badTable in new[] { "[dbo\0].t", "[dbo;x].t", "[dbo--c].t", "[dbo/*c].t", "[dbo", "\"dbo" })
        {
            await ((Func<Task>)(() => sqlConnNoTx.BulkInsertAsync(badTable, bulkTable)))
                .Should().ThrowAsync<ArgumentException>().WithParameterName("destinationTableName")
                .WithMessage("*Invalid SQL Server destination table identifier*");
        }

        // Valid null transaction on real SqlConnection must NOT trigger "Transaction must be a SqlTransaction" or NullReferenceException
        using var canceledCts = new System.Threading.CancellationTokenSource();
        await canceledCts.CancelAsync();
        var actNullTx = async () => await sqlConnNoTx.BulkInsertAsync("dbo.Items", bulkTable, transaction: null, cancellationToken: canceledCts.Token);
        var thrownEx = (await actNullTx.Should().ThrowAsync<OperationCanceledException>()).Which;
        thrownEx.Should().NotBeOfType<ArgumentException>();

        using var conn = new TestAdoConnection
        {
            ReaderFactory = (_, _) => new TestAdoDataReader([new System.Collections.Generic.Dictionary<string, object?> { ["Id"] = 11L, ["Name"] = "C11", ["Email"] = "c@d.e" }])
        };

        // Pre-existing ORDER BY throws descriptive ArgumentException instead of emitting double ORDER BY
        var actOrderBy = async () => await conn.QueryCursorPagedAsync<PagedQueryExtensionsTestsBase.Customer>(
            "SELECT id, name, email FROM customers ORDER BY created_at DESC",
            "id",
            new CursorPaginationParameters { First = 5 },
            c => c.Id.ToString());
        await actOrderBy.Should().ThrowAsync<ArgumentException>().WithParameterName("sql");

        // Typed cursor overload binds native long instead of nvarchar(4000)
        var typedPage = await conn.QueryCursorPagedAsync<PagedQueryExtensionsTestsBase.Customer, long>(
            "SELECT id, name, email FROM customers",
            "id",
            new CursorPaginationParameters { First = 5, After = "10" },
            c => c.Id,
            s => long.Parse(s, System.Globalization.CultureInfo.InvariantCulture),
            cursorDbType: DbType.Int64);
        typedPage.Should().ContainSingle();
        conn.Spy.LastParameters!["__cursorValue"].Value.Should().Be(10L);
    }
}
