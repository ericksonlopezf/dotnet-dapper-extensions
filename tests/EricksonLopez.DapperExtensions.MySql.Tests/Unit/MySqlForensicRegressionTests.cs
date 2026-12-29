// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.MySql.Bulk;
using EricksonLopez.DapperExtensions.MySql.Pagination;
using EricksonLopez.DapperExtensions.MySql.Transactions;
using EricksonLopez.DapperExtensions.MySql.TypeHandlers;
using EricksonLopez.DapperExtensions.Testing.Common;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Microsoft.Data.Sqlite;
using Xunit;

namespace EricksonLopez.DapperExtensions.MySql.Tests.Unit;

public sealed partial class MySqlForensicRegressionTests
{
    public sealed record MySqlItem(int Id, string Name);
    public sealed record UniqueMySqlRegDto(int X);

    [JsonSerializable(typeof(MySqlItem))]
    [JsonSerializable(typeof(UniqueMySqlRegDto))]
    internal sealed partial class MySqlJsonContext : JsonSerializerContext
    {
    }

    [Fact]
    public void PagedQueryExtensions_RejectsDoubleQuotedStringLiteralColumn_HandlesBackslashInDoubleQuotes_AndHashComments()
    {
        // Without ANSI_QUOTES, "id" in MySQL/MariaDB is a string constant literal, NOT a column identifier!
        PagedQueryExtensions.IsValidColumnName("\"id\"").Should().BeFalse();
        PagedQueryExtensions.IsValidColumnName("[id]").Should().BeFalse();
        PagedQueryExtensions.IsValidColumnName("id\n").Should().BeFalse();
        PagedQueryExtensions.IsValidColumnName("`id`").Should().BeTrue();

        // Double-quoted string literal with \" escape and # comment containing WHERE
        var filtered = PagedQueryExtensions.AppendCursorFilter(
            "SELECT id, \"a\\\" WHERE 1=1\" AS lbl FROM orders # WHERE comment",
            "id > @__cursorValue");
        filtered.Should().Contain("\nWHERE id > @__cursorValue");

        // Executable MySQL comment /*! WHERE archived = 0 */ and /*!50700 ... */ IS active SQL -> must emit AND!
        var execComment = PagedQueryExtensions.AppendCursorFilter(
            "SELECT id FROM orders /*! WHERE archived = 0 */",
            "id > @__cursorValue");
        execComment.Should().EndWith("AND id > @__cursorValue");

        PagedQueryExtensions.AppendCursorFilter("SELECT id FROM orders /*!50700 WHERE a = 1 */", "id > 1").Should().EndWith("AND id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT id FROM orders /*!123456 WHERE a = 1 */", "id > 1").Should().EndWith("AND id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT id, 'a\\' WHERE x = 1' FROM orders # c1", "id > 1").Should().Contain("\nWHERE id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT id, 'a\\\\' FROM orders WHERE a = 1", "id > 1").Should().EndWith("AND id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT id FROM orders WHERE a = 1 */", "id > 1").Should().EndWith("AND id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT id, 'a\\", "id > 1").Should().Contain("WHERE id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT id FROM orders /*!", "id > 1").Should().Contain("WHERE id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT id FROM orders /*!5", "id > 1").Should().Contain("WHERE id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT id FROM c /*!123451q'[' FROM c WHERE active = 1 */", "id > 1").Should().EndWith("AND id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT id FROM orders /*!*/WHERE active = 1", "id > 1").Should().EndWith("AND id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT (/ WHERE active = 1 ) FROM c", "id > 1").Should().Contain("WHERE id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT 1 *a WHERE active = 1", "id > 1").Should().EndWith("AND id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT 1 *", "id > 1").Should().EndWith("WHERE id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT 1 /*/", "id > 1").Should().EndWith("WHERE id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT id FROM c\n# WHERE 1 = 1\nWHERE active = 1", "id > 1").Should().EndWith("AND id > 1");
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
        PagedQueryExtensions.AppendCursorFilter("HAVING a > 0 ORDER BY id", "x = 1").Should().Be(" WHERE x = 1 HAVING a > 0 ORDER BY id");
        PagedQueryExtensions.AppendCursorFilter("HAVING a > 0 FOR UPDATE", "x = 1").Should().Be(" WHERE x = 1 HAVING a > 0 FOR UPDATE");
        PagedQueryExtensions.AppendCursorFilter("ORDER BY id GROUP BY x", "x = 1").Should().Be(" WHERE x = 1 ORDER BY id GROUP BY x");
        PagedQueryExtensions.AppendCursorFilter("GROUP BY x HAVING a > 0", "x = 1").Should().Be(" WHERE x = 1 GROUP BY x HAVING a > 0");
        ((Action)(() => PagedQueryExtensions.AppendCursorFilter("SELECT 1", " "))).Should().Throw<ArgumentException>().WithParameterName("predicate");
        PagedQueryExtensions.AppendCursorFilter("/* x */", "id > 1").Should().Be("/* x */ WHERE id > 1");
        PagedQueryExtensions.AppendCursorFilter("-- x", "id > 1").Should().Be("-- x\nWHERE id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT id FROM orders /*", "id > 1").Should().EndWith("WHERE id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT 1 */* WHERE active = 1 */", "id > 1").Should().EndWith("AND id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT 1 *' WHERE active = 1", "id > 1").Should().Contain("WHERE id > 1");
        PagedQueryExtensions.IsValidColumnName(null!).Should().BeFalse();
        ((Action)(() => PagedQueryExtensions.AppendCursorFilter(" ", "a = 1"))).Should().Throw<ArgumentException>().WithParameterName("sql");
    }

    [Fact]
    public async Task BulkUpsertAsync_PropagatesModifiedSqlAcrossMultipleBatches_AndRollsBackAtomicallyOnMidBatchFailure()
    {
        // Validate multi-batch SQL rewrite propagation using SQLite engine executing backtick-quoted SQL (SQLite supports `...` identifiers!)
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE `items` (`id` INTEGER PRIMARY KEY, `name` TEXT NOT NULL); INSERT INTO `items` VALUES (1, 'Old-1'), (4, 'Old-4');");

        var items = Enumerable.Range(1, 5).Select(i => new MySqlItem(i, $"Updated-{i}")).ToArray();
        var (rawSql, upsertParams) = BulkBuilder.From(items)
            .Table("items")
            .Column("id", x => x.Id)
            .Column("name", x => x.Name)
            .BatchSize(2)
            .Build();

        // Rewrite verb to INSERT OR REPLACE INTO — MUST apply to ALL 3 batches, not just batch 0!
        var upsertSql = rawSql!.Replace("INSERT INTO ", "INSERT OR REPLACE INTO ", StringComparison.Ordinal);
        var affected = await conn.BulkUpsertAsync(upsertSql, upsertParams);
        affected.Should().Be(5);

        var names = (await conn.QueryAsync<string>("SELECT `name` FROM `items` ORDER BY `id`")).ToList();
        names.Should().Equal("Updated-1", "Updated-2", "Updated-3", "Updated-4", "Updated-5");

        // Atomic rollback when batch 2 fails with PK violation and transaction == null
        var badBatch = new[] { new MySqlItem(100, "Ok-1"), new MySqlItem(101, "Ok-2"), new MySqlItem(1, "Duplicate-PK") };
        var badBuilder = BulkBuilder.From(badBatch)
            .Table("items")
            .Column("id", x => x.Id)
            .Column("name", x => x.Name)
            .BatchSize(2);

        var actAtomic = async () => await conn.BulkInsertAsync(badBuilder);
        await actAtomic.Should().ThrowAsync<SqliteException>();

        // Rows 100 and 101 from Batch 0 MUST have been rolled back!
        (await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM `items` WHERE `id` >= 100")).Should().Be(0);
    }

    [Fact]
    public async Task BulkBuilder_RejectsTrailingSpaceAndDuplicateColumns_AndJsonTypeHandlerSupportsAot()
    {
        var actSpace = () => BulkBuilder.From(new[] { new MySqlItem(1, "A") }).Table("orders ");
        actSpace.Should().Throw<ArgumentException>();

        var actDup = () => BulkBuilder.From(new[] { new MySqlItem(1, "A") })
            .Table("orders")
            .Column("id", x => x.Id)
            .Column("`ID`", x => x.Id);
        actDup.Should().Throw<ArgumentException>();

        var handler = new JsonTypeHandler<MySqlItem>(MySqlJsonContext.Default.MySqlItem);
        MySqlTypeHandlerRegistrar.RegisterJsonHandler(MySqlJsonContext.Default.MySqlItem);
        SqlMapper.HasTypeHandler(typeof(UniqueMySqlRegDto)).Should().BeFalse();
        MySqlTypeHandlerRegistrar.RegisterJsonHandler(MySqlJsonContext.Default.UniqueMySqlRegDto);
        SqlMapper.HasTypeHandler(typeof(UniqueMySqlRegDto)).Should().BeTrue();
        handler.Parse(Encoding.UTF8.GetBytes("{\"Id\":3,\"Name\":\"aot\"}")).Should().Be(new MySqlItem(3, "aot"));

        // Backtick escaped quotes in table/column, empty batches, 1-batch (no local tx), external tx propagation, prefix+suffix rewrite
        var emptyBuilder = BulkBuilder.From(Array.Empty<MySqlItem>()).Table("items").Column("id", x => x.Id);
        emptyBuilder.BuildBatches().Should().BeEmpty();
        using var spyClosed = new TestAdoConnection(ConnectionState.Closed);
        (await spyClosed.BulkInsertAsync(emptyBuilder)).Should().Be(0);
        spyClosed.Spy.OpenAsyncCount.Should().Be(0);
        await ((Func<Task>)(() => ((IDbConnection)null!).BulkInsertAsync(emptyBuilder))).Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");

        var singleBuilder = BulkBuilder.From(new[] { new MySqlItem(9, "N") }).Table("`a``b.c`").Column("`id`", x => x.Id);
        var b1 = singleBuilder.BuildBatches();
        b1.Should().ContainSingle();
        b1[0].Sql.Should().Contain("INSERT INTO `a``b.c` (`id`) VALUES");
        using var spySingle = new TestAdoConnection(ConnectionState.Open) { NonQueryFactory = (_, _) => 1 };
        (await spySingle.BulkInsertAsync(singleBuilder)).Should().Be(1);
        spySingle.Spy.BeginTransactionAsyncCount.Should().Be(0);
        spySingle.Spy.BeginTransactionCount.Should().Be(0);

        // Column quote edge cases (` , a` , ``) + TestAdoConnection Closed 2-batch localTx verification + tailIdx == 0 rewrite
        var actBacktick = () => BulkBuilder.From(new[] { new MySqlItem(1, "A") }).Table("items").Column("`", x => x.Id);
        actBacktick.Should().NotThrow();
        var colEdgeBuilder = BulkBuilder.From(new[] { new MySqlItem(1, "A") }).Table("items").Column("a`", x => x.Id).Column("``", x => x.Name);
        colEdgeBuilder.BuildBatches()[0].Sql.Should().Contain("(`a```, ``)");

        var twoBatch = BulkBuilder.From(new[] { new MySqlItem(1, "A"), new MySqlItem(2, "B") }).Table("items").Column("id", x => x.Id).Column("name", x => x.Name).BatchSize(1);
        using var spyMultiClosed = new TestAdoConnection(ConnectionState.Closed) { NonQueryFactory = (_, _) => 1 };
        (await spyMultiClosed.BulkInsertAsync(twoBatch)).Should().Be(2);
        spyMultiClosed.Spy.LastTransaction.Should().NotBeNull();
        spyMultiClosed.Spy.LastExecutedTransaction.Should().BeSameAs(spyMultiClosed.Spy.LastTransaction);
        spyMultiClosed.State.Should().Be(ConnectionState.Closed);

        using var spyMultiExt = new TestAdoConnection(ConnectionState.Open) { NonQueryFactory = (_, _) => 1 };
        using var spyExtTx = await spyMultiExt.BeginTransactionAsync();
        (await spyMultiExt.BulkInsertAsync(twoBatch, transaction: spyExtTx)).Should().Be(2);
        spyMultiExt.Spy.LastExecutedTransaction.Should().BeSameAs(spyExtTx);

        BulkBuilder.From(new[] { new MySqlItem(1, "A") }).Table("``.b").Column("id", x => x.Id).BuildBatches()[0].Sql.Should().Contain("INSERT INTO ``.`b`");

        var (rawTwo, pTwo) = twoBatch.Build();
        var noVerb = rawTwo!["INSERT INTO ".Length..];
        (await spyMultiClosed.BulkUpsertAsync(noVerb, pTwo)).Should().Be(2);

        spyMultiClosed.Spy.ExecutedCommands.Clear();
        (await spyMultiClosed.BulkUpsertAsync(rawTwo + " /* s */", pTwo)).Should().Be(2);
        spyMultiClosed.Spy.ExecutedCommands[1].Should().StartWith("INSERT INTO ").And.EndWith("/* s */");

        await ((Func<Task>)(() => ((IDbConnection)null!).BulkInsertAsync("INSERT INTO t VALUES (1)", parameters: null))).Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");
        await ((Func<Task>)(() => ((IDbConnection)null!).QueryPagedMultipleAsync<MySqlItem>("SELECT 1; SELECT 1;", PaginationParameters.Create(1, 5)))).Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");

        using var cursorSpy = new TestAdoConnection { ReaderFactory = (_, _) => new TestAdoDataReader([]) };
        await cursorSpy.QueryCursorPagedAsync<MySqlItem, int>("SELECT Id, Name FROM items", "Id", new CursorPaginationParameters(), x => x.Id, int.Parse);
        cursorSpy.Spy.ExecutedCommands[0].Should().Contain("ORDER BY Id ASC");
        await ((Func<Task>)(() => cursorSpy.QueryCursorPagedAsync<MySqlItem, int>(null!, "Id", new CursorPaginationParameters(), x => x.Id, int.Parse))).Should().ThrowAsync<ArgumentNullException>().WithParameterName("sql");
    }

    [Fact]
    public async Task BulkExtensions_ExternalTransactionAndPrefixSuffixRewrite_PropagateAcrossBatches()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE `items` (`id` INTEGER PRIMARY KEY, `name` TEXT NOT NULL);");

        var items = Enumerable.Range(1, 3).Select(i => new MySqlItem(i, $"V-{i}")).ToArray();
        var builder = BulkBuilder.From(items).Table("items").Column("id", x => x.Id).Column("name", x => x.Name).BatchSize(2);
        await using (var extTx = await conn.BeginTransactionAsync())
        {
            int inserted = await conn.BulkInsertAsync(builder, transaction: extTx);
            inserted.Should().Be(3);
            await extTx.RollbackAsync();
        }
        (await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM `items`")).Should().Be(0);

        var (raw, p) = builder.Build();
        var prefixed = "/* b */ " + raw + " ON CONFLICT(`id`) DO UPDATE SET `name` = excluded.`name`";
        (await conn.BulkUpsertAsync(prefixed, p)).Should().Be(3);
        (await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM `items`")).Should().Be(3);

        // Exact prefix/suffix/verb rewrite assertions across batches, rollback exception swallow, 5-digit executable comment boundary, and post-commit rollback swallow
        var twoBatch = BulkBuilder.From(new[] { new MySqlItem(1, "A"), new MySqlItem(2, "B") }).Table("items").Column("id", x => x.Id).Column("name", x => x.Name).BatchSize(1);
        var (rawTwo, pTwo) = twoBatch.Build();
        var batchesTwo = twoBatch.BuildBatches();
        using var spyMulti = new TestAdoConnection(ConnectionState.Closed) { NonQueryFactory = (_, _) => 1 };
        (await spyMulti.BulkUpsertAsync("/* pre */ " + rawTwo! + " /* suf */", pTwo)).Should().Be(2);
        spyMulti.Spy.ExecutedCommands[0].Should().Be("/* pre */ " + batchesTwo[0].Sql + " /* suf */");
        spyMulti.Spy.ExecutedCommands[1].Should().Be("/* pre */ " + batchesTwo[1].Sql + " /* suf */");

        spyMulti.Spy.ExecutedCommands.Clear();
        var verbRewritten = rawTwo!.Replace("INSERT INTO ", "INSERT IGNORE INTO ", StringComparison.Ordinal) + " /* v */";
        (await spyMulti.BulkUpsertAsync(verbRewritten, pTwo)).Should().Be(2);
        spyMulti.Spy.ExecutedCommands[1].Should().Be("INSERT IGNORE INTO " + batchesTwo[1].Sql["INSERT INTO ".Length..] + " /* v */");

        int callIdx = 0;
        using var rollbackThrowConn = new TestAdoConnection(ConnectionState.Closed)
        {
            NonQueryFactory = (_, _) => ++callIdx == 2 ? throw new InvalidOperationException("batch2 boom") : 1,
            TransactionFactory = (c, il) => new TestAdoTransaction(c, il) { OnRollback = () => throw new ObjectDisposedException("tx disposed") }
        };
        var actRbSwallow = async () => await rollbackThrowConn.BulkInsertAsync(twoBatch);
        (await actRbSwallow.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be("batch2 boom");
        rollbackThrowConn.State.Should().Be(ConnectionState.Closed);

        PagedQueryExtensions.AppendCursorFilter("SELECT id FROM orders /*!5070 WHERE a = 1 */", "id > 1").Should().EndWith("AND id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT id FROM orders /*!50701WHERE a = 1 */", "id > 1").Should().EndWith("AND id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT id FROM orders /*!50701' WHERE a = 1' */", "id > 1").Should().EndWith("WHERE id > 1");

        using var commitFailConn = new TestAdoConnection(ConnectionState.Closed)
        {
            TransactionFactory = (c, il) => new TestAdoTransaction(c, il)
            {
                OnCommit = () => throw new InvalidOperationException("commit boom"),
                OnRollback = () => throw new ObjectDisposedException("post-commit rollback boom")
            }
        };
        var actTxVoid = async () => await commitFailConn.ExecuteInTransactionAsync(_ => Task.CompletedTask);
        (await actTxVoid.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be("commit boom");
        commitFailConn.State.Should().Be(ConnectionState.Closed);

        var actTxRes = async () => await commitFailConn.ExecuteInTransactionAsync(_ => Task.FromResult(42));
        (await actTxRes.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Be("commit boom");
        commitFailConn.State.Should().Be(ConnectionState.Closed);

        // Table trailing escaped backtick, QueryCursorPagedAsync guards + trailing -- comment, and Registrar null guard
        var escapedTableBuilder = BulkBuilder.From(new[] { new MySqlItem(1, "x") }).Table("`tbl``").Column("id", x => x.Id).Column("name", x => x.Name);
        escapedTableBuilder.BuildBatches()[0].Sql.Should().StartWith("INSERT INTO `tbl``` (");

        ((Action)(() => MySqlTypeHandlerRegistrar.RegisterJsonHandler<MySqlItem>(null!)))
            .Should().Throw<ArgumentNullException>()
            .Which.StackTrace.Should().Contain(nameof(MySqlTypeHandlerRegistrar));

        using var cursorSpy = new TestAdoConnection { ReaderFactory = (_, _) => new TestAdoDataReader([]) };
        (await ((Func<Task>)(() => ((IDbConnection)null!).QueryCursorPagedAsync<MySqlItem>("SELECT 1", "Id", new CursorPaginationParameters(), _ => "1")))
            .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("connection");
        (await ((Func<Task>)(() => cursorSpy.QueryCursorPagedAsync<MySqlItem>(null!, "Id", new CursorPaginationParameters(), _ => "1")))
            .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("sql");
        (await ((Func<Task>)(() => cursorSpy.QueryCursorPagedAsync<MySqlItem>("   ", "Id", new CursorPaginationParameters(), _ => "1")))
            .Should().ThrowAsync<ArgumentException>()).WithParameterName("sql");
        (await ((Func<Task>)(() => ((IDbConnection)null!).QueryCursorPagedAsync<MySqlItem, int>("SELECT 1", "Id", new CursorPaginationParameters(), x => x.Id, int.Parse)))
            .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("connection");
        (await ((Func<Task>)(() => cursorSpy.QueryCursorPagedAsync<MySqlItem, int>("   ", "Id", new CursorPaginationParameters(), x => x.Id, int.Parse)))
            .Should().ThrowAsync<ArgumentException>()).WithParameterName("sql");

        cursorSpy.Spy.ExecutedCommands.Clear();
        await cursorSpy.QueryCursorPagedAsync<MySqlItem>("SELECT Id, Name FROM items -- trailing", "Id", new CursorPaginationParameters(), _ => "1");
        cursorSpy.Spy.ExecutedCommands[0].Should().Contain("\nORDER BY Id ASC");

        // Targeted kills for BulkBuilder StringBuilder capacity & quoted dot, BulkExtensions pure InvalidOperationException rollback, Broken generic transaction, and PagedQueryExtensions guards
        BulkBuilder.From(Enumerable.Range(1, 10).Select(i => new MySqlItem(i, "x")))
            .Table("t").Column("id", x => x.Id).Column("name", x => x.Name).Build().Sql.Should().NotBeNullOrEmpty();
        BulkBuilder.From(new[] { new MySqlItem(1, "x") })
            .Table("t").Column(new string('c', 120), x => x.Id).Build().Sql.Should().NotBeNullOrEmpty();
        BulkBuilder.From(new[] { new MySqlItem(1, "x") })
            .Table(new string('t', 120)).Column("c", x => x.Id).Build().Sql.Should().NotBeNullOrEmpty();
        BulkBuilder.From(new[] { new MySqlItem(1, "x") })
            .Table("`a.b`.c").Column("id", x => x.Id).Build().Sql.Should().StartWith("INSERT INTO `a.b`.`c` (");

        int pureRbCall = 0;
        using var pureRbConn = new TestAdoConnection(ConnectionState.Closed)
        {
            NonQueryFactory = (_, _) => ++pureRbCall == 2 ? throw new InvalidOperationException("batch2 pure boom") : 1,
            TransactionFactory = (c, il) => new TestAdoTransaction(c, il) { OnRollback = () => throw new InvalidOperationException("pure rb fail") }
        };
        (await ((Func<Task>)(() => pureRbConn.BulkInsertAsync(twoBatch))).Should().ThrowAsync<InvalidOperationException>())
            .Which.Message.Should().Be("batch2 pure boom");

        using var brokenGenericConn = new TestAdoConnection(ConnectionState.Broken);
        (await brokenGenericConn.ExecuteInTransactionAsync(_ => Task.FromResult(99))).Should().Be(99);
        brokenGenericConn.Spy.CloseCount.Should().BeGreaterThanOrEqualTo(2);

        (await ((Func<Task>)(() => cursorSpy.QueryPagedAsync<MySqlItem>("SELECT 1", "   ", PaginationParameters.Create(1, 10))))
            .Should().ThrowAsync<ArgumentException>()).WithParameterName("countSql");
        (await ((Func<Task>)(() => cursorSpy.QueryCursorPagedAsync<MySqlItem>("SELECT 1", "   ", new CursorPaginationParameters(), _ => "1")))
            .Should().ThrowAsync<ArgumentException>()).WithParameterName("cursorColumn");
        (await ((Func<Task>)(() => cursorSpy.QueryCursorPagedAsync<MySqlItem>("SELECT 1", "Id", new CursorPaginationParameters(), null!)))
            .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("cursorSelector");
        (await ((Func<Task>)(() => cursorSpy.QueryCursorPagedAsync<MySqlItem, int>("SELECT 1", "Id", new CursorPaginationParameters(), null!, int.Parse)))
            .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("cursorSelector");
        (await ((Func<Task>)(() => cursorSpy.QueryCursorPagedAsync<MySqlItem, int>("SELECT 1", "Id", new CursorPaginationParameters(), x => x.Id, null!)))
            .Should().ThrowAsync<ArgumentNullException>()).WithParameterName("cursorParser");
    }
}
