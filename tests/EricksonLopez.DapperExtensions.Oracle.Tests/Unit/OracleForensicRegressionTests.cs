// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.Oracle.Bulk;
using EricksonLopez.DapperExtensions.Oracle.Pagination;
using EricksonLopez.DapperExtensions.Oracle.TypeHandlers;
using EricksonLopez.DapperExtensions.Testing.Common;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Oracle.ManagedDataAccess.Client;
using Oracle.ManagedDataAccess.Types;
using Xunit;

namespace EricksonLopez.DapperExtensions.Oracle.Tests.Unit;

public sealed partial class OracleForensicRegressionTests
{
    public sealed record OracleJsonDoc(int Id, string Body);
    public sealed record UniqueOracleRegDto(int X);

    [JsonSerializable(typeof(OracleJsonDoc))]
    [JsonSerializable(typeof(UniqueOracleRegDto))]
    internal sealed partial class OracleJsonContext : JsonSerializerContext
    {
    }

    [Fact]
    public void WrapMultiSelectForOraclePlSql_TwoSelects_WrapsInDbmsSqlReturnResultBlock()
    {
        const string multiSql = """
            SELECT id, name FROM PRODUCTS ORDER BY id OFFSET 0 ROWS FETCH NEXT 5 ROWS ONLY;
            SELECT COUNT(*) FROM PRODUCTS;
            """;

        var wrapped = PagedQueryExtensions.WrapMultiSelectForOraclePlSql(multiSql);
        wrapped.Should().StartWith("DECLARE el_rc1 SYS_REFCURSOR; el_rc2 SYS_REFCURSOR; BEGIN OPEN el_rc1 FOR ");
        wrapped.Should().Contain("DBMS_SQL.RETURN_RESULT(el_rc1);");
        wrapped.Should().Contain("DBMS_SQL.RETURN_RESULT(el_rc2); END;");

        // Already-wrapped PL/SQL block (BEGIN & DECLARE) is preserved untouched
        var passthrough = PagedQueryExtensions.WrapMultiSelectForOraclePlSql(wrapped);
        passthrough.Should().Be(wrapped);
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("BEGIN NULL; END;").Should().Be("BEGIN NULL; END;");

        // PL/SQL splitter skips ';', '-- ;', '/* * ; */', '' and "" quotes; ignores empty ';' statements
        const string quotedMulti = "SELECT 'a''b;c', \"d\"\"e;f\" FROM t -- ;\n; SELECT COUNT(*) FROM t /* * ; */ -- tail\n;";
        var wrappedQuoted = PagedQueryExtensions.WrapMultiSelectForOraclePlSql(quotedMulti);
        wrappedQuoted.Should().Contain("OPEN el_rc1 FOR SELECT 'a''b;c', \"d\"\"e;f\" FROM t -- ;");
        wrappedQuoted.Should().Contain("OPEN el_rc2 FOR SELECT COUNT(*) FROM t /* * ; */ -- tail");

        // Single statement with trailing ';' or unclosed comment falls back cleanly to TrimEnd(';')
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("SELECT 1 FROM DUAL;; ").Should().Be("SELECT 1 FROM DUAL");
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("SELECT 1 FROM DUAL /* unclosed;").Should().Be("SELECT 1 FROM DUAL /* unclosed");
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("SELECT 'a;b'; SELECT 2").Should().Contain("OPEN el_rc1 FOR SELECT 'a;b';").And.Contain("OPEN el_rc2 FOR SELECT 2;");
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("'a'; SELECT 2").Should().Contain("OPEN el_rc1 FOR 'a';").And.Contain("OPEN el_rc2 FOR SELECT 2;");
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("SELECT 'unclosed").Should().Be("SELECT 'unclosed");
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("SELECT 'a'").Should().Be("SELECT 'a'");
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("SELECT 'a'; SELECT 2").Should().Contain("OPEN el_rc1 FOR SELECT 'a';");
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("SELECT 1-1; SELECT 2").Should().Contain("OPEN el_rc1 FOR SELECT 1-1;");
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("-- ;\nSELECT 1; SELECT 2").Should().Contain("OPEN el_rc1 FOR -- ;\nSELECT 1;");
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("SELECT 1 -- eof").Should().Be("SELECT 1 -- eof");
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("/* ; */ SELECT 1; SELECT 2").Should().Contain("OPEN el_rc1 FOR /* ; */ SELECT 1;");
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("SELECT 1 /*").Should().Be("SELECT 1 /*");
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("SELECT 1 /*/").Should().Be("SELECT 1 /*/");
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("SELECT 1 * 2; SELECT 2").Should().Contain("OPEN el_rc1 FOR SELECT 1 * 2;");
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("SELECT 1 /* *").Should().Be("SELECT 1 /* *");
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("SELECT 1 /* a / ; */ ; SELECT 2").Should().Contain("OPEN el_rc1 FOR SELECT 1 /* a / ; */;");
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("SELECT 1 /*c*/; SELECT 2").Should().Contain("OPEN el_rc1 FOR SELECT 1 /*c*/;");
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("-1; SELECT 2").Should().Contain("OPEN el_rc1 FOR -1;");
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("/1; SELECT 2").Should().Contain("OPEN el_rc1 FOR /1;");
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("SELECT 1 -").Should().Be("SELECT 1 -");
        PagedQueryExtensions.WrapMultiSelectForOraclePlSql("SELECT 1 /").Should().Be("SELECT 1 /");
    }

    [Fact]
    public void PagedQueryExtensions_HandlesOracleVSessionDollarIdentifiers_MinusSetOperator_AndQQuoteLiterals()
    {
        // v$session / a$b$c identifiers MUST NOT be swallowed as PostgreSQL dollar-quoted strings!
        var vSession = PagedQueryExtensions.AppendCursorFilter(
            "SELECT sid, a$b$c FROM v$session WHERE status = 'ACTIVE'",
            "sid > :__cursorValue");
        vSession.Should().Be("SELECT sid, a$b$c FROM v$session WHERE status = 'ACTIVE' AND sid > :__cursorValue");

        // Oracle MINUS resets hasWhere for second branch
        var minusSql = PagedQueryExtensions.AppendCursorFilter(
            "SELECT id FROM active_orders WHERE status = 1 MINUS SELECT id FROM cancelled_orders",
            "id > :__cursorValue");
        minusSql.Should().EndWith("MINUS SELECT id FROM cancelled_orders WHERE id > :__cursorValue");

        // Oracle q'[it's WHERE]' alternative quote literal ignores unbalanced single quote and WHERE keyword
        var qQuote = PagedQueryExtensions.AppendCursorFilter(
            "SELECT id, q'[it's WHERE x = 1]' AS note FROM orders",
            "id > :__cursorValue");
        qQuote.Should().EndWith("WHERE id > :__cursorValue");

        PagedQueryExtensions.IsValidColumnName("[id]").Should().BeFalse();
        PagedQueryExtensions.IsValidColumnName("`id`").Should().BeFalse();
        PagedQueryExtensions.IsValidColumnName("id\n").Should().BeFalse();
        PagedQueryExtensions.IsValidColumnName("id\0").Should().BeFalse();
        int dIdx1 = 0;
        PagedQueryExtensions.TrySkipDollarQuotedString("$a$x$a$", ref dIdx1, out bool dTerm1).Should().BeTrue();
        dTerm1.Should().BeTrue();
        int dIdx2 = 0;
        PagedQueryExtensions.TrySkipDollarQuotedString("$a$open", ref dIdx2, out bool dTerm2).Should().BeTrue();
        dTerm2.Should().BeFalse();
        PagedQueryExtensions.HasTopLevelWhereClause("SELECT 1 FROM DUAL WHERE active = 1").Should().BeTrue();
        PagedQueryExtensions.HasTopLevelWhereClause("SELECT 1 FROM DUAL").Should().BeFalse();
        PagedQueryExtensions.AppendCursorFilter("HAVING COUNT(*) > 0", "a = 1").Should().Be(" WHERE a = 1 HAVING COUNT(*) > 0");
        PagedQueryExtensions.AppendCursorFilter("GROUP BY x", "a = 1").Should().Be(" WHERE a = 1 GROUP BY x");
        PagedQueryExtensions.AppendCursorFilter("ORDER BY id", "a = 1").Should().Be(" WHERE a = 1 ORDER BY id");
        PagedQueryExtensions.AppendCursorFilter("FOR UPDATE", "a = 1").Should().Be(" WHERE a = 1 FOR UPDATE");
        PagedQueryExtensions.AppendCursorFilter("SELECT id FROM c ORDER BY id", "id > 1").Should().Be("SELECT id FROM c WHERE id > 1 ORDER BY id");
        PagedQueryExtensions.AppendCursorFilter("SELECT id FROM c FOR UPDATE ORDER BY id", "id > 1").Should().Be("SELECT id FROM c WHERE id > 1 FOR UPDATE ORDER BY id");
        ((Action)(() => PagedQueryExtensions.AppendCursorFilter(";", "a = 1"))).Should().Throw<ArgumentException>().WithParameterName("sql");
        PagedQueryExtensions.AppendCursorFilter("HAVING a > 0 ORDER BY id", "x = 1").Should().Be(" WHERE x = 1 HAVING a > 0 ORDER BY id");
        PagedQueryExtensions.AppendCursorFilter("HAVING a > 0 FOR UPDATE", "x = 1").Should().Be(" WHERE x = 1 HAVING a > 0 FOR UPDATE");
        PagedQueryExtensions.AppendCursorFilter("ORDER BY id GROUP BY x", "x = 1").Should().Be(" WHERE x = 1 ORDER BY id GROUP BY x");
        PagedQueryExtensions.AppendCursorFilter("GROUP BY x HAVING a > 0", "x = 1").Should().Be(" WHERE x = 1 GROUP BY x HAVING a > 0");
        ((Action)(() => PagedQueryExtensions.AppendCursorFilter("SELECT 1", " "))).Should().Throw<ArgumentException>().WithParameterName("predicate");
        PagedQueryExtensions.AppendCursorFilter("/* x */", "id > 1").Should().Be("/* x */ WHERE id > 1");
        PagedQueryExtensions.AppendCursorFilter("-- x", "id > 1").Should().Be("-- x\nWHERE id > 1");
        PagedQueryExtensions.IsValidColumnName(null!).Should().BeFalse();
        ((Action)(() => PagedQueryExtensions.AppendCursorFilter(" ", "a = 1"))).Should().Throw<ArgumentException>().WithParameterName("sql");
    }

    [Fact]
    public void OracleJsonTypeHandler_PromotesLargePayloadsToClob_AndSupportsAotAndUtf8BlobBytes()
    {
        var handler = new JsonTypeHandler<OracleJsonDoc>(OracleJsonContext.Default.OracleJsonDoc);
        OracleTypeHandlerRegistrar.RegisterJsonHandler(OracleJsonContext.Default.OracleJsonDoc);
        SqlMapper.HasTypeHandler(typeof(UniqueOracleRegDto)).Should().BeFalse();
        OracleTypeHandlerRegistrar.RegisterJsonHandler(OracleJsonContext.Default.UniqueOracleRegDto);
        SqlMapper.HasTypeHandler(typeof(UniqueOracleRegDto)).Should().BeTrue();

        var largeParam = new OracleParameter();
        handler.SetValue(largeParam, new OracleJsonDoc(1, new string('X', 3_000)));
        largeParam.OracleDbType.Should().Be(OracleDbType.Clob);

        var smallParam = new OracleParameter();
        handler.SetValue(smallParam, new OracleJsonDoc(2, "tiny"));
        smallParam.DbType.Should().Be(System.Data.DbType.String);

        var utf8Blob = Encoding.UTF8.GetBytes("{\"Id\":99,\"Body\":\"blob-json\"}");
        handler.Parse(utf8Blob).Should().Be(new OracleJsonDoc(99, "blob-json"));
        handler.Parse(OracleClob.Null).Should().BeNull();
        handler.Parse(OracleBlob.Null).Should().BeNull();
    }

    [Fact]
    public async Task OracleConnection_BindByNameEnabledAutomatically_AndBulkBuilderMultiBatchRewriteAndGuards_WorkCorrectly()
    {
        // BindByName auto-enable on OracleConnection before connection open across PagedQueryExtensions & BulkExtensions
        var pgParams = PaginationParameters.Create(1, 5);
        var curParams = new CursorPaginationParameters { First = 2 };
        using var canceledCts = new System.Threading.CancellationTokenSource();
        await canceledCts.CancelAsync();
        var ct = canceledCts.Token;

        await AssertBindByNameEnabledAsync(c => c.QueryPagedAsync<OracleJsonDoc>("SELECT 1 FROM DUAL", "SELECT 1 FROM DUAL", pgParams, cancellationToken: ct));
        await AssertBindByNameEnabledAsync(c => c.QueryPagedMultipleAsync<OracleJsonDoc>("SELECT 1 FROM DUAL; SELECT 1 FROM DUAL;", pgParams, cancellationToken: ct));
        await AssertBindByNameEnabledAsync(c => c.QueryCursorPagedAsync<OracleJsonDoc>("SELECT 1 FROM DUAL", "Id", curParams, x => x.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), cancellationToken: ct));
        await AssertBindByNameEnabledAsync(c => c.QueryCursorPagedAsync<OracleJsonDoc, int>("SELECT 1 FROM DUAL", "Id", curParams, x => x.Id, int.Parse, cancellationToken: ct));
        await AssertBindByNameEnabledAsync(c => c.BulkInsertAsync("INSERT INTO t VALUES (:p0)", new DynamicParameters(new { p0 = 1 }), cancellationToken: ct));

        var oneBatchBuilder = BulkBuilder.From(new[] { new OracleJsonDoc(1, "A") }).Table("\"a\"\"b.c\"").Column("\"Id\"", x => x.Id);
        oneBatchBuilder.BuildBatches()[0].Sql.Should().Contain("INSERT ALL INTO \"a\"\"b.c\" (\"Id\") VALUES");
        await AssertBindByNameEnabledAsync(c => c.BulkInsertAsync(oneBatchBuilder, cancellationToken: ct));

        // Empty BulkBuilder skips DB call + null connection guard
        var emptyBuilder = BulkBuilder.From(Array.Empty<OracleJsonDoc>()).Table("items").Column("Id", x => x.Id);
        emptyBuilder.BuildBatches().Should().BeEmpty();
        using var spyClosed = new TestAdoConnection(ConnectionState.Closed);
        (await spyClosed.BulkInsertAsync(emptyBuilder)).Should().Be(0);
        spyClosed.Spy.OpenAsyncCount.Should().Be(0);
        await ((Func<Task>)(() => ((IDbConnection)null!).BulkInsertAsync(emptyBuilder))).Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");

        // 1-batch skips local tx; 2-batch honors external tx + prefix/suffix & verb rewrite across batches
        using var spySingle = new TestAdoConnection(ConnectionState.Open) { NonQueryFactory = (_, _) => 1 };
        (await spySingle.BulkInsertAsync(BulkBuilder.From(new[] { new OracleJsonDoc(7, "B") }).Table("items").Column("Id", x => x.Id))).Should().Be(1);
        spySingle.Spy.BeginTransactionAsyncCount.Should().Be(0);
        spySingle.Spy.BeginTransactionCount.Should().Be(0);

        using var spyMulti = new TestAdoConnection(ConnectionState.Open) { NonQueryFactory = (_, _) => 1 };
        var multi = BulkBuilder.From(new[] { new OracleJsonDoc(1, "A"), new OracleJsonDoc(2, "B") })
            .Table("items").Column("Id", x => x.Id).Column("Body", x => x.Body).BatchSize(1);
        using (var extTx = await spyMulti.BeginTransactionAsync())
        {
            (await spyMulti.BulkInsertAsync(multi, transaction: extTx)).Should().Be(2);
            spyMulti.Spy.LastTransaction.Should().BeSameAs(extTx);
            spyMulti.Spy.LastExecutedTransaction.Should().BeSameAs(extTx);
        }

        spyMulti.Spy.ExecutedCommands.Clear();
        (await spyMulti.BulkInsertAsync(multi)).Should().Be(2);
        spyMulti.State.Should().Be(ConnectionState.Open);

        var (raw, p) = multi.Build();
        var prefixed = "/* b */ " + raw + " /* s */";
        spyMulti.Spy.ExecutedCommands.Clear();
        (await spyMulti.BulkUpsertAsync(prefixed, p)).Should().Be(2);
        spyMulti.Spy.ExecutedCommands.Should().HaveCount(2);
        spyMulti.Spy.ExecutedCommands[1].Should().StartWith("/* b */ INSERT ALL INTO").And.EndWith("/* s */");

        var verbRewritten = raw!.Replace("INSERT ALL INTO ", "INSERT FIRST INTO ", StringComparison.Ordinal);
        spyMulti.Spy.ExecutedCommands.Clear();
        (await spyMulti.BulkUpsertAsync(verbRewritten, p)).Should().Be(2);
        spyMulti.Spy.ExecutedCommands.Should().HaveCount(2);
        spyMulti.Spy.ExecutedCommands[1].Should().StartWith("INSERT FIRST INTO ").And.NotContain("INSERT ALL INTO ");

        spyMulti.Spy.ExecutedCommands.Clear();
        (await spyMulti.BulkUpsertAsync(raw + " /* s */", p)).Should().Be(2);
        spyMulti.Spy.ExecutedCommands.Should().HaveCount(2);
        spyMulti.Spy.ExecutedCommands[1].Should().StartWith("INSERT ALL INTO ").And.EndWith("/* s */");

        var noVerb = raw!["INSERT ALL INTO ".Length..];
        spyMulti.Spy.ExecutedCommands.Clear();
        (await spyMulti.BulkUpsertAsync(noVerb, p)).Should().Be(2);
        spyMulti.Spy.ExecutedCommands.Should().HaveCount(2);

        ((Action)(() => BulkBuilder.From(new[] { new OracleJsonDoc(1, "A") }).Table(".t")))
            .Should().Throw<ArgumentException>().WithParameterName("tableName").WithMessage("Invalid table identifier*");
        BulkBuilder.From(new[] { new OracleJsonDoc(1, "A") }).Table("\"\".b").Column("Id", x => x.Id).BuildBatches()[0].Sql.Should().Contain("INSERT ALL INTO \"\".\"B\"");

        var actQuoteCol = () => BulkBuilder.From(new[] { new OracleJsonDoc(1, "A") }).Table("items").Column("\"", x => x.Id);
        actQuoteCol.Should().NotThrow();
        var colEdgeBuilder = BulkBuilder.From(new[] { new OracleJsonDoc(1, "A") }).Table("items").Column("a\"", x => x.Id).Column("\"\"", x => x.Body);
        colEdgeBuilder.BuildBatches()[0].Sql.Should().Contain("(\"A\"\"\", \"\")");

        using var spyMultiClosed = new TestAdoConnection(ConnectionState.Closed) { NonQueryFactory = (_, _) => 1 };
        (await spyMultiClosed.BulkInsertAsync(multi)).Should().Be(2);
        spyMultiClosed.Spy.LastTransaction.Should().NotBeNull();
        spyMultiClosed.Spy.LastExecutedTransaction.Should().BeSameAs(spyMultiClosed.Spy.LastTransaction);
        spyMultiClosed.State.Should().Be(ConnectionState.Closed);

        await ((Func<Task>)(() => ((IDbConnection)null!).BulkInsertAsync("INSERT INTO t VALUES (1)", parameters: null))).Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");
        await ((Func<Task>)(() => ((IDbConnection)null!).QueryPagedMultipleAsync<OracleJsonDoc>("SELECT 1 FROM DUAL; SELECT 1 FROM DUAL;", PaginationParameters.Create(1, 5)))).Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");

        using var cursorSpy = new TestAdoConnection { ReaderFactory = (_, _) => new TestAdoDataReader([]) };
        await cursorSpy.QueryCursorPagedAsync<OracleJsonDoc, int>("SELECT Id, Body FROM items", "Id", new CursorPaginationParameters(), x => x.Id, int.Parse);
        cursorSpy.Spy.ExecutedCommands[0].Should().Contain("ORDER BY Id ASC");
        await ((Func<Task>)(() => cursorSpy.QueryCursorPagedAsync<OracleJsonDoc, int>(null!, "Id", new CursorPaginationParameters(), x => x.Id, int.Parse))).Should().ThrowAsync<ArgumentNullException>().WithParameterName("sql");
        await ((Func<Task>)(() => cursorSpy.QueryCursorPagedAsync<OracleJsonDoc>("SELECT Id FROM items", null!, new CursorPaginationParameters(), x => x.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)))).Should().ThrowAsync<ArgumentNullException>().WithParameterName("cursorColumn");
        await ((Func<Task>)(() => cursorSpy.QueryCursorPagedAsync<OracleJsonDoc, int>("SELECT Id FROM items", null!, new CursorPaginationParameters(), x => x.Id, int.Parse))).Should().ThrowAsync<ArgumentNullException>().WithParameterName("cursorColumn");
    }

    private static async Task AssertBindByNameEnabledAsync(Func<OracleConnection, Task> action)
    {
        using var oracleConn = new OracleConnection("Data Source=localhost:1521/ORCL;User Id=u;Password=p;");
        oracleConn.BindByName.Should().BeFalse();
        try { await action(oracleConn); } catch (Exception) { }
        oracleConn.BindByName.Should().BeTrue();
    }
}
