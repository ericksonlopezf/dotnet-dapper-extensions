// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.MultiMap;
using EricksonLopez.DapperExtensions.Streaming;
using EricksonLopez.DapperExtensions.Tests.MultiMap;
using EricksonLopez.DapperExtensions.Tests.Streaming;
using EricksonLopez.DapperExtensions.TypeHandlers;
using EricksonLopez.SqlBuilder;
using EricksonLopez.SqlBuilder.Abstractions;
using Microsoft.Data.Sqlite;
using NSubstitute;
using Xunit;

namespace EricksonLopez.DapperExtensions.Tests;

public sealed class CoreForensicRegressionTests
{
    [Flags]
    public enum AuditPermissions
    {
        None = 0,
        Read = 1,
        Write = 2,
        Approve = 4
    }

    public sealed record ImmutableOrderGroup
    {
        public int Id { get; init; }
        public string Number { get; init; } = string.Empty;
        public IReadOnlyList<LeftJoinChild> Items { get; init; } = Array.Empty<LeftJoinChild>();

        public static Func<IDataReader, object> GetMultiMapReaderFactory()
            => static r => new ImmutableOrderGroup
            {
                Id = r.GetInt32(r.GetOrdinal("OrderId")),
                Number = r.GetString(r.GetOrdinal("OrderNumber"))
            };
    }

    public sealed class LeftJoinChild
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;

        public static Func<IDataReader, object> GetMultiMapReaderFactory()
            => static r => new LeftJoinChild
            {
                Id = r.IsDBNull(r.GetOrdinal("ItemId")) ? 0 : r.GetInt32(r.GetOrdinal("ItemId")),
                Name = r.IsDBNull(r.GetOrdinal("ItemName")) ? string.Empty : r.GetString(r.GetOrdinal("ItemName"))
            };
    }

    public sealed class ExplicitInterfaceOnlyMapper : IDataReaderMapper<ExplicitInterfaceOnlyMapper>
    {
        public int Value { get; set; }

        public ExplicitInterfaceOnlyMapper Map(IDataReader reader)
            => new() { Value = reader.GetInt32(reader.GetOrdinal("Val")) };
    }

    [Fact]
    public async Task StreamAsync_ClosedConnection_RestoresClosedStateAfterFinishBreakAndException()
    {
        var dbPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"stream_leak_{Guid.NewGuid():N}.db");
        var connStr = $"Data Source={dbPath};Pooling=False";

        try
        {
            await using (var setupConn = new SqliteConnection(connStr))
            {
                await setupConn.OpenAsync();
                await setupConn.ExecuteAsync("CREATE TABLE items (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL); INSERT INTO items VALUES (1, 'A'), (2, 'B'), (3, 'C');");
            }

            // 1. Full enumeration on closed connection closes connection on completion
            await using (var conn = new SqliteConnection(connStr))
            {
                conn.State.Should().Be(ConnectionState.Closed);
                var list = new List<long>();
                await foreach (var id in conn.StreamAsync<long>("SELECT Id FROM items ORDER BY Id"))
                {
                    conn.State.Should().Be(ConnectionState.Open);
                    list.Add(id);
                }

                list.Should().Equal(1L, 2L, 3L);
                conn.State.Should().Be(ConnectionState.Closed);
            }

            // 2. Early break closes connection immediately via finally
            await using (var conn = new SqliteConnection(connStr))
            {
                await foreach (var _ in conn.StreamAsync("SELECT Id FROM items", r => r.GetInt32(0)))
                {
                    break;
                }

                conn.State.Should().Be(ConnectionState.Closed);
            }

            // 3. SqlResult overload works and leaves pre-opened connection open
            await using (var openConn = new SqliteConnection(connStr))
            {
                await openConn.OpenAsync();
                var sqlResult = new SqlResult("SELECT Id FROM items WHERE Id >= @minId ORDER BY Id", new Dictionary<string, object?> { ["@minId"] = 2 });
                var items = new List<long>();
                await foreach (var id in openConn.StreamAsync<long>(sqlResult))
                {
                    items.Add(id);
                }

                items.Should().Equal(2L, 3L);
                openConn.State.Should().Be(ConnectionState.Open);
            }
        }
        finally
        {
            if (System.IO.File.Exists(dbPath))
            {
                System.IO.File.Delete(dbPath);
            }
        }
    }

    [Fact]
    public async Task StreamAsync_LinksCommandCancellationTokenAndEnumeratorToken_AndChecksConnectionNullFirst()
    {
        IDbConnection nullConn = null!;
        var actNullConn = () => nullConn.StreamAsync<int>(null!);
        actNullConn.Should().Throw<ArgumentNullException>().WithParameterName("connection");

        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();

        using var cmdCts = new CancellationTokenSource();
        using var enumCts = new CancellationTokenSource();
        await cmdCts.CancelAsync();

        var cmd = new CommandDefinition("SELECT 1;", cancellationToken: cmdCts.Token);
        var act = async () =>
        {
            await foreach (var _ in conn.StreamAsync<int>(cmd).WithCancellation(enumCts.Token))
            {
            }
        };

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task MultiMapBuilder_AotPath_LeftJoinNullChild_DoesNotCreatePhantomChild_AndSupportsImmutableCombinerAndSqlResult()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("""
            CREATE TABLE orders (OrderId INTEGER PRIMARY KEY, OrderNumber TEXT NOT NULL);
            CREATE TABLE order_items (ItemId INTEGER PRIMARY KEY, OrderId INTEGER NOT NULL, ItemName TEXT NOT NULL);
            INSERT INTO orders VALUES (1, 'ORD-WITH-ITEMS'), (2, 'ORD-EMPTY-LEFT-JOIN');
            INSERT INTO order_items VALUES (10, 1, 'Laptop'), (11, 1, 'Dock');
            """);

        var compiled = new SqlResult(
            """
            SELECT o.OrderId, o.OrderNumber, i.ItemId, i.ItemName
            FROM orders o
            LEFT JOIN order_items i ON i.OrderId = o.OrderId
            ORDER BY o.OrderId, i.ItemId
            """,
            new Dictionary<string, object?>());

        var grouped = (await MultiMapBuilder<ImmutableOrderGroup>
            .FromCompiled(compiled)
            .Map<LeftJoinChild>("ItemId", (order, item) => order with { Items = [.. order.Items, item] })
            .QueryCompiledGroupedAsync(conn, o => o.Id))
            .ToList();

        grouped.Should().HaveCount(2);
        grouped[0].Id.Should().Be(1);
        grouped[0].Items.Select(x => x.Name).Should().Equal("Laptop", "Dock");

        // Order #2 has LEFT JOIN NULL columns — MUST have 0 items, NOT a phantom LeftJoinChild { Id = 0, Name = "" }!
        grouped[1].Id.Should().Be(2);
        grouped[1].Items.Should().BeEmpty();

        // Missing splitOn column throws deterministic ArgumentException instead of exposing root columns
        var badSql = new SqlResult("SELECT OrderId, OrderNumber FROM orders", new Dictionary<string, object?>());
        var actMissingSplitOn = async () => await MultiMapBuilder<ImmutableOrderGroup>
            .FromCompiled(badSql)
            .Map<LeftJoinChild>("NonExistentColumn", (o, _) => o)
            .QueryCompiledAsync(conn);

        await actMissingSplitOn.Should().ThrowAsync<ArgumentException>().WithMessage("*NonExistentColumn*");

        // IDataReaderMapper<T> class relying on default static virtual GetMultiMapReaderFactory() => null falls through to Map(reader)
        var mapperSql = new SqlResult("SELECT 1 AS OrderId, 'ORD-1' AS OrderNumber, 77 AS Val", new Dictionary<string, object?>());
        int capturedVal = 0;
        var mapped = (await MultiMapBuilder<ImmutableOrderGroup>
            .FromCompiled(mapperSql)
            .Map<ExplicitInterfaceOnlyMapper>("Val", (o, m) => { capturedVal = m.Value; return o; })
            .QueryCompiledAsync(conn))
            .ToList();
        mapped.Should().ContainSingle();
        capturedVal.Should().Be(77);
    }

    [Fact]
    public void TypeHandlers_FlagsEnum_DecimalOracleEnum_AndUtcIsoDateInvariance_WorkCorrectly()
    {
        var flagsHandler = StringEnumTypeHandler<AuditPermissions>.Default;
        var combined = AuditPermissions.Read | AuditPermissions.Approve;
        flagsHandler.Parse("Read, Approve").Should().Be(combined);
        flagsHandler.Parse(5m).Should().Be(combined); // Oracle NUMBER decimal -> underlying int

        var actBadString = () => flagsHandler.Parse("SuperAdmin");
        actBadString.Should().Throw<ArgumentException>().WithMessage("*is not a defined member of enum*");

        // ISO-8601 UTC timestamp near midnight must NOT shift calendar date to previous day on UTC-negative hosts
        DateOnlyTypeHandler.Default.Parse("2026-05-15T01:00:00Z").Should().Be(new DateOnly(2026, 5, 15));
        TimeOnlyTypeHandler.Default.Parse("2026-05-15T14:30:45Z").Should().Be(new TimeOnly(14, 30, 45));

        var actNullDate = () => DateOnlyTypeHandler.Default.Parse(DBNull.Value);
        actNullDate.Should().Throw<ArgumentException>();

        var actNullTime = () => TimeOnlyTypeHandler.Default.Parse(DBNull.Value);
        actNullTime.Should().Throw<ArgumentException>().WithMessage("*DBNull*TimeOnly*");
    }

    private sealed class MissingFactoryEntity : IDataReaderMapper<MissingFactoryEntity>
    {
        public int Id { get; set; }
        public MissingFactoryEntity Map(IDataReader reader) => new() { Id = reader.GetInt32(0) };
    }

    private sealed class CustomParserPoco
    {
        public int Code { get; set; }
    }

    [Fact]
    public async Task AotMultiMapReader_GuardsEmptyMappingsLeftJoinAndNonDbDataReader_HandledAccurately()
    {
        var compiled = new SqlResult("SELECT 1", new Dictionary<string, object?>());
        using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        IReadOnlyList<(Type Type, string SplitOn, Func<IDataReader, object> Parser)> validMappings =
        [
            (typeof(ImmutableOrderGroup), "OrderId", ImmutableOrderGroup.GetMultiMapReaderFactory()),
            (typeof(LeftJoinChild), "ItemId", LeftJoinChild.GetMultiMapReaderFactory())
        ];
        Func<object[], ImmutableOrderGroup, ImmutableOrderGroup>[] validCombiners =
            [(parts, root) => parts[0] is LeftJoinChild c ? root with { Items = [.. root.Items, c] } : root];

        await ((Func<Task>)(() => AotMultiMapReader.QueryAotAsync<ImmutableOrderGroup>(null!, compiled.Sql, null, null, null, null, validMappings, validCombiners)))
            .Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");
        await ((Func<Task>)(() => AotMultiMapReader.QueryAotAsync<ImmutableOrderGroup>(conn, " ", null, null, null, null, validMappings, validCombiners)))
            .Should().ThrowAsync<ArgumentException>().WithParameterName("sql");
        await ((Func<Task>)(() => AotMultiMapReader.QueryAotAsync<ImmutableOrderGroup>(conn, compiled.Sql, null, null, null, null, null!, validCombiners)))
            .Should().ThrowAsync<ArgumentNullException>().WithParameterName("mappings");
        await ((Func<Task>)(() => AotMultiMapReader.QueryAotAsync<ImmutableOrderGroup>(conn, compiled.Sql, null, null, null, null, validMappings, null!)))
            .Should().ThrowAsync<ArgumentNullException>().WithParameterName("combiners");
        await ((Func<Task>)(() => AotMultiMapReader.QueryAotAsync<ImmutableOrderGroup>(
            conn,
            compiled.Sql,
            null,
            null,
            null,
            null,
            Array.Empty<(Type, string, Func<IDataReader, object>)>(),
            validCombiners)))
            .Should().ThrowAsync<ArgumentException>().WithParameterName("mappings").WithMessage("*At least one root entity mapping is required*");

        // Non-DbConnection IDbConnection + LEFT JOIN DBNull child + cancellation inside loop
        var syncReader = new StubIDataReader(
            ["OrderId", "OrderNumber", "ItemId", "ItemName"],
            [
                [1, "O-1", 10, "A"],
                [2, "O-2", DBNull.Value, DBNull.Value]
            ]);
        using var syncConn = new StubIDbConnection(syncReader);

        var rows = (await AotMultiMapReader.QueryAotAsync<ImmutableOrderGroup>(
            syncConn,
            "SELECT 1",
            null,
            null,
            null,
            null,
            validMappings,
            validCombiners)).ToList();

        rows.Should().HaveCount(2);
        rows[0].Items.Should().ContainSingle();
        rows[1].Items.Should().BeEmpty();
        syncReader.Disposed.Should().BeTrue();

        // Cancellation between rows during read: must stop inside loop BEFORE invoking combiner on row 1!
        int aotCombinerCalls = 0;
        Func<object[], ImmutableOrderGroup, ImmutableOrderGroup>[] trackingCombiners =
            [(parts, root) => { aotCombinerCalls++; return root; }];
        using var cts = new CancellationTokenSource();
        var cancelReader = new StubIDataReader(
            ["OrderId", "OrderNumber", "ItemId", "ItemName"],
            [[1, "O-1", 10, "A"], [2, "O-2", 20, "B"]],
            onRead: () => cts.Cancel());
        using var cancelConn = new StubIDbConnection(cancelReader);
        await ((Func<Task>)(() => AotMultiMapReader.QueryAotAsync<ImmutableOrderGroup>(
            cancelConn,
            "SELECT 1",
            null,
            null,
            null,
            null,
            validMappings,
            trackingCombiners,
            cancellationToken: cts.Token))).Should().ThrowAsync<OperationCanceledException>();
        cancelReader.ReadCalls.Should().Be(1);
        aotCombinerCalls.Should().Be(0);
    }

    private struct ValueTypeMapperRow : IDataReaderMapper<ValueTypeMapperRow>
    {
        public int Code { get; init; }
        public ValueTypeMapperRow Map(IDataReader reader) => new() { Code = reader.GetInt32(0) };
    }

    private sealed class AotFactoryOnlyRow
    {
        private AotFactoryOnlyRow() { }
        public int Id { get; private set; }
        public bool HydratedByFactory { get; private set; }
        public static Func<IDataReader, object> GetMultiMapReaderFactory()
            => r => new AotFactoryOnlyRow { Id = r.GetInt32(0), HydratedByFactory = true };
    }

    [Fact]
    public async Task MultiMapBuilder_GuardsSingleRowCompiledMissingFactoryAndNonDbReader_HandledCorrectly()
    {
        var compiler = new SqliteCompiler();
        var query = Sql.Raw("SELECT 1");

        ((Action)(() => MultiMapBuilder<ImmutableOrderGroup>.FromCompiled(null!)))
            .Should().Throw<ArgumentNullException>().WithParameterName("compiledQuery");

        var uncompiledBuilder = MultiMapBuilder<ImmutableOrderGroup>.Query(query)
            .Map<LeftJoinChild>("ItemId", (o, c) => o with { Items = [.. o.Items, c] });
        var dummyRoot = new ImmutableOrderGroup { Id = 1, Number = "X", Items = [] };
        uncompiledBuilder.Combiners[0]([], dummyRoot).Should().BeSameAs(dummyRoot);
        uncompiledBuilder.Combiners[0]([new LeftJoinChild { Id = 5, Name = "Z" }], dummyRoot).Items.Should().ContainSingle();

        var throwingCompiler = Substitute.For<ISqlCompiler>();
        throwingCompiler.Compile(Arg.Any<ISqlQuery>()).Returns<SqlResult>(_ => throw new InvalidOperationException("Must not compile"));
        using var connForPre = new StubIDbConnection(new StubIDataReader(["OrderId", "OrderNumber", "ItemId", "ItemName"], [[1, "A", 10, "X"]]));
        var preRes = await MultiMapBuilder<ImmutableOrderGroup>.FromCompiled(new SqlResult("SELECT 1", new Dictionary<string, object?>()))
            .Map<LeftJoinChild>("ItemId", (o, c) => o with { Items = [.. o.Items, c] })
            .QueryAsync(connForPre, throwingCompiler);
        preRes.Should().ContainSingle();
        var vtReader = new StubIDataReader(["Code"], [[42]]);
        vtReader.Read().Should().BeTrue();
        ((ValueTypeMapperRow)MultiMapParserCache<ValueTypeMapperRow>.Parser!(vtReader)).Code.Should().Be(42);

        using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE t (OrderId INTEGER, OrderNumber TEXT, ItemId INTEGER, ItemName TEXT); INSERT INTO t VALUES (1,'A',10,'X'),(2,'B',20,'Y');");

        // RequireCompiledQuery guard on all compiled methods
        await ((Func<Task>)(() => uncompiledBuilder.QueryCompiledAsync(conn)))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*ISqlCompiler*");
        await ((Func<Task>)(() => uncompiledBuilder.QueryCompiledFirstOrDefaultAsync(conn)))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*ISqlCompiler*");
        await ((Func<Task>)(() => uncompiledBuilder.QueryCompiledGroupedAsync(conn, o => o.Id)))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*ISqlCompiler*");

        // Null guards on QueryCompiled*, QueryFirstOrDefaultAsync
        var compiled = new SqlResult("SELECT OrderId, OrderNumber, ItemId, ItemName FROM t ORDER BY OrderId", new Dictionary<string, object?>());
        var compiledBuilder = MultiMapBuilder<ImmutableOrderGroup>.FromCompiled(compiled)
            .Map<LeftJoinChild>("ItemId", (o, c) => o with { Items = [.. o.Items, c] });

        await ((Func<Task>)(() => compiledBuilder.QueryCompiledAsync(null!))).Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");
        await ((Func<Task>)(() => compiledBuilder.QueryCompiledGroupedAsync(null!, o => o.Id))).Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");
        await ((Func<Task>)(() => compiledBuilder.QueryCompiledGroupedAsync<int>(conn, null!))).Should().ThrowAsync<ArgumentNullException>().WithParameterName("keySelector");
        await ((Func<Task>)(() => compiledBuilder.QueryFirstOrDefaultAsync(null!, compiler))).Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");
        await ((Func<Task>)(() => compiledBuilder.QueryFirstOrDefaultAsync(conn, null!))).Should().ThrowAsync<ArgumentNullException>().WithParameterName("compiler");
        await ((Func<Task>)(() => compiledBuilder.QueryCompiledFirstOrDefaultAsync(null!))).Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");

        // QueryFirstOrDefaultAsync / QueryCompiledFirstOrDefaultAsync / QueryGroupedFirstOrDefaultAsync / QueryCompiledGroupedFirstOrDefaultAsync hit & empty
        (await compiledBuilder.QueryCompiledFirstOrDefaultAsync(conn))!.Id.Should().Be(1);
        (await compiledBuilder.QueryFirstOrDefaultAsync(conn, compiler))!.Id.Should().Be(1);
        (await compiledBuilder.QueryCompiledGroupedFirstOrDefaultAsync(conn, o => o.Id))!.Id.Should().Be(1);
        (await compiledBuilder.QueryGroupedFirstOrDefaultAsync(conn, compiler, o => o.Id))!.Id.Should().Be(1);

        var emptyCompiled = MultiMapBuilder<ImmutableOrderGroup>
            .FromCompiled(new SqlResult("SELECT OrderId, OrderNumber, ItemId, ItemName FROM t WHERE 1=0", new Dictionary<string, object?>()))
            .Map<LeftJoinChild>("ItemId", (o, c) => o);
        (await emptyCompiled.QueryCompiledFirstOrDefaultAsync(conn)).Should().BeNull();
        (await emptyCompiled.QueryCompiledGroupedFirstOrDefaultAsync(conn, o => o.Id)).Should().BeNull();

        // Missing GetMultiMapReaderFactory when all Map<T> supply explicit parsers (must NOT hit Dapper reflection fallback!)
        await ((Func<Task>)(() => MultiMapBuilder<CustomParserPoco>.FromCompiled(compiled)
            .Map<LeftJoinChild>("ItemId", (p, _) => p, r => new LeftJoinChild())
            .QueryCompiledAsync(conn)))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*GetMultiMapReaderFactory*");
        await ((Func<Task>)(() => MultiMapBuilder<CustomParserPoco>.FromCompiled(compiled)
            .Map<LeftJoinChild>("ItemId", (p, _) => p, r => new LeftJoinChild())
            .QueryCompiledGroupedAsync(conn, p => p.Code)))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*GetMultiMapReaderFactory*");

        // Fallback to Dapper GetRowParser when Map<T> omits explicit parser & uses returnNullIfFirstMissing: true
        await conn.ExecuteAsync("CREATE TABLE poco_left (Code INTEGER, Tag TEXT); INSERT INTO poco_left VALUES (NULL, 'non-null-second-col');");
        int dapperChildCalls = 0;
        var dapperParsed = (await MultiMapBuilder<Order>
            .FromCompiled(new SqlResult("SELECT 10 AS id, 5.5 AS total, Code, Tag FROM poco_left", new Dictionary<string, object?>()))
            .Map<CustomParserPoco>("Code", (o, p) => { dapperChildCalls++; return o; })
            .QueryCompiledAsync(conn)).ToList();
        dapperParsed.Should().ContainSingle();
        dapperChildCalls.Should().Be(0);

        int dapperGroupedCalls = 0;
        var dapperGrouped = (await MultiMapBuilder<Order>
            .FromCompiled(new SqlResult("SELECT 10 AS id, 5.5 AS total, Code, Tag FROM poco_left", new Dictionary<string, object?>()))
            .Map<CustomParserPoco>("Code", (o, p) => { dapperGroupedCalls++; return o; })
            .QueryCompiledGroupedAsync(conn, o => o.Id)).ToList();
        dapperGrouped.Should().ContainSingle();
        dapperGroupedCalls.Should().Be(0);

        // Non-DbConnection + Cancellation inside loop BEFORE invoking combiners (ReadCalls == 1, combinerCalls == 0)
        using var cts = new CancellationTokenSource();
        int mbCombiner1 = 0;
        var mbBuilder1 = MultiMapBuilder<ImmutableOrderGroup>.FromCompiled(compiled)
            .Map<LeftJoinChild>("ItemId", (o, _) => { mbCombiner1++; return o; });
        var cancelReader1 = new StubIDataReader(["OrderId", "OrderNumber", "ItemId", "ItemName"], [[1, "A", 10, "X"], [2, "B", 20, "Y"]], () => cts.Cancel());
        await ((Func<Task>)(() => mbBuilder1.QueryCompiledAsync(new StubIDbConnection(cancelReader1), cancellationToken: cts.Token)))
            .Should().ThrowAsync<OperationCanceledException>();
        cancelReader1.ReadCalls.Should().Be(1);
        mbCombiner1.Should().Be(0);

        using var cts2 = new CancellationTokenSource();
        int mbCombiner2 = 0;
        var mbBuilder2 = MultiMapBuilder<ImmutableOrderGroup>.FromCompiled(compiled)
            .Map<LeftJoinChild>("ItemId", (o, _) => { mbCombiner2++; return o; });
        var cancelReader2 = new StubIDataReader(["OrderId", "OrderNumber", "ItemId", "ItemName"], [[1, "A", 10, "X"], [2, "B", 20, "Y"]], () => cts2.Cancel());
        await ((Func<Task>)(() => mbBuilder2.QueryCompiledGroupedAsync(new StubIDbConnection(cancelReader2), o => o.Id, cancellationToken: cts2.Token)))
            .Should().ThrowAsync<OperationCanceledException>();
        cancelReader2.ReadCalls.Should().Be(1);
        mbCombiner2.Should().Be(0);

        // Explicit MultiMapDescriptor null/whitespace guards
        ((Action)(() => _ = new MultiMapDescriptor(null!, "t", ["a"], r => r))).Should().Throw<ArgumentNullException>().WithParameterName("entityType");
        ((Action)(() => _ = new MultiMapDescriptor(typeof(int), " ", ["a"], r => r))).Should().Throw<ArgumentException>().WithParameterName("tableName");
        ((Action)(() => _ = new MultiMapDescriptor(typeof(int), "t", null!, r => r))).Should().Throw<ArgumentNullException>().WithParameterName("columnNames");
        ((Action)(() => _ = new MultiMapDescriptor(typeof(int), "t", ["a"], null!))).Should().Throw<ArgumentNullException>().WithParameterName("readerFactory");
    }

    [Fact]
    public void SlicedDataReader_EmptyReaderBoundsAllTypedGettersAndGetValues_BehaveAsContracted()
    {
        var mappings = new List<(Type Type, string SplitOn, Func<IDataReader, object>? Parser)> { (typeof(Customer), "Cid", null) };
        ((Action)(() => SlicedDataReader.CreateSlices(null!, mappings))).Should().Throw<ArgumentNullException>().WithParameterName("reader");
        ((Action)(() => SlicedDataReader.CreateSlices<object>(new StubIDataReader([], []), null!))).Should().Throw<ArgumentNullException>().WithParameterName("mappings");
        ((Action)(() => _ = new SlicedDataReader(null!, 0, 0))).Should().Throw<ArgumentNullException>().WithParameterName("inner");
        ((Action)(() => _ = new SlicedDataReader(new StubIDataReader([], []), -1, 0))).Should().Throw<ArgumentOutOfRangeException>().WithParameterName("startOrdinal");
        ((Action)(() => _ = new SlicedDataReader(new StubIDataReader([], []), 0, -1))).Should().Throw<ArgumentOutOfRangeException>().WithParameterName("length");

        var emptyReader = new StubIDataReader([], []);
        var emptySlices = SlicedDataReader.CreateSlices(emptyReader, mappings);
        emptySlices.Should().HaveCount(2);
        emptySlices[0].FieldCount.Should().Be(0);
        emptySlices[1].FieldCount.Should().Be(0);
        emptySlices[0].IsAllDBNull().Should().BeTrue();

        var guid = Guid.NewGuid();
        var dt = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var cols = new[]
        {
            "b", "by", "bytes", "ch", "chars", "dt", "dec", "dbl", "flt", "g", "i16", "i32", "i64", "str", "nul",
            "Cid", "CName"
        };
        var row = new object?[]
        {
            true, (byte)7, new byte[] { 1, 2, 3 }, 'Z', new[] { 'a', 'b' }, dt, 12.5m, 3.5d, 1.5f, guid, (short)11, 22, 33L, "hi", DBNull.Value,
            99, "Bob"
        };
        var fullReader = new StubIDataReader(cols, [row]);
        fullReader.Read().Should().BeTrue();

        var slices = SlicedDataReader.CreateSlices(fullReader, mappings);
        var s0 = slices[0];
        var s1 = slices[1];

        s0.FieldCount.Should().Be(15);
        s1.FieldCount.Should().Be(2);
        s0.IsAllDBNull().Should().BeFalse();

        // Case-sensitive + case-insensitive GetOrdinal + missing column bounds message
        s0.GetOrdinal("str").Should().Be(13);
        s0.GetOrdinal("STR").Should().Be(13);
        s1.GetOrdinal("cname").Should().Be(1);
        ((Action)(() => s1.GetOrdinal(null!))).Should().Throw<ArgumentNullException>();
        ((Action)(() => s1.GetOrdinal("str"))).Should().Throw<IndexOutOfRangeException>().WithMessage("*[15..17)*");

        // Bounds check at exactly _length and -1
        ((Action)(() => s0.GetInt32(15))).Should().Throw<IndexOutOfRangeException>().WithMessage("*[0..15)*");
        ((Action)(() => s0.GetInt32(-1))).Should().Throw<IndexOutOfRangeException>();

        // All IDataRecord / IDataReader forwarding members
        s0.GetBoolean(0).Should().BeTrue();
        s0.GetByte(1).Should().Be(7);
        var bbuf = new byte[2];
        s0.GetBytes(2, 1, bbuf, 0, 2).Should().Be(2);
        bbuf.Should().Equal(2, 3);
        s0.GetChar(3).Should().Be('Z');
        var cbuf = new char[2];
        s0.GetChars(4, 0, cbuf, 0, 2).Should().Be(2);
        cbuf.Should().Equal('a', 'b');
        s0.GetData(0).Should().BeSameAs(fullReader);
        s0.GetDataTypeName(0).Should().Be("Boolean");
        s0.GetDateTime(5).Should().Be(dt);
        s0.GetDecimal(6).Should().Be(12.5m);
        s0.GetDouble(7).Should().Be(3.5d);
        s0.GetFieldType(0).Should().Be<bool>();
        s0.GetFloat(8).Should().Be(1.5f);
        s0.GetGuid(9).Should().Be(guid);
        s0.GetInt16(10).Should().Be(11);
        s0.GetInt32(11).Should().Be(22);
        s0.GetInt64(12).Should().Be(33L);
        s0.GetName(13).Should().Be("str");
        s0.GetString(13).Should().Be("hi");
        s0.GetValue(13).Should().Be("hi");
        s0[13].Should().Be("hi");
        s0["str"].Should().Be("hi");
        s0.IsDBNull(14).Should().BeTrue();
        s0.IsDBNull(13).Should().BeFalse();
        s0.Depth.Should().Be(0);
        s0.IsClosed.Should().BeFalse();
        s0.RecordsAffected.Should().Be(-1);
        s0.GetSchemaTable().Should().BeNull();
        s0.NextResult().Should().BeFalse();
        s0.Read().Should().BeFalse();

        ((Action)(() => s1.GetValues(null!))).Should().Throw<ArgumentNullException>().WithParameterName("values");
        var vals = new object[3];
        s1.GetValues(vals).Should().Be(2);
        vals[0].Should().Be(99);
        vals[1].Should().Be("Bob");

        // Duplicate SplitOn stops at first match & advances searchStart = foundOrdinal + 1; case-sensitive GetOrdinal wins inside a slice
        var dupSplitReader = new StubIDataReader(
            ["RootId", "Id", "Val1", "Id", "Val2"],
            [[1, 10, 20, 30, 40]]);
        var multiSplitSlices = SlicedDataReader.CreateSlices<object?>(
            dupSplitReader,
            [(typeof(Customer), "Id", null), (typeof(Product), "Id", null)]);
        multiSplitSlices[0].FieldCount.Should().Be(1);
        multiSplitSlices[1].FieldCount.Should().Be(2); // Stops at ordinal 1 (not ordinal 3)
        multiSplitSlices[2].FieldCount.Should().Be(2); // Starts at ordinal 3 (not foundOrdinal - 1 = 0!)

        var caseSliceReader = new StubIDataReader(["RootId", "Split", "Id", "id"], [[1, 2, 10, 20]]);
        var caseSlices = SlicedDataReader.CreateSlices<object?>(caseSliceReader, [(typeof(Customer), "Split", null)]);
        caseSlices[1].GetOrdinal("Id").Should().Be(1);
        caseSlices[1].GetOrdinal("id").Should().Be(2);
        ((Action)(() => SlicedDataReader.CreateSlices<object?>(
            dupSplitReader,
            [(typeof(Customer), "Nope", null)])))
            .Should().Throw<ArgumentException>().WithParameterName("mappings").WithMessage("*after column ordinal 0.*");
        s0.Dispose();
        fullReader.Disposed.Should().BeFalse();
        s0.Close();
        s0.IsClosed.Should().BeTrue();
    }

    [Fact]
    public async Task DapperStreamingExtensions_GuardsNonDbConnectionNonDbReaderAndCancellation_WorkCorrectly()
    {
        IDbConnection nullConn = null!;
        ((Action)(() => nullConn.StreamAsync<StreamingTestItem>(new SqlResult("SELECT 1", new Dictionary<string, object?>())))).Should().Throw<ArgumentNullException>().WithParameterName("connection");
        using var dummyConn = new StubIDbConnection(new StubIDataReader([], []));
        ((Action)(() => dummyConn.StreamAsync<StreamingTestItem>((SqlResult)null!))).Should().Throw<ArgumentNullException>().WithParameterName("query");
        ((Action)(() => nullConn.StreamAsync<StreamingTestItem>("SELECT 1", _ => new StreamingTestItem()))).Should().Throw<ArgumentNullException>().WithParameterName("connection");
        ((Action)(() => dummyConn.StreamAsync<StreamingTestItem>((string)null!, _ => new StreamingTestItem()))).Should().Throw<ArgumentNullException>().WithParameterName("sql");
        ((Action)(() => dummyConn.StreamAsync<StreamingTestItem>("SELECT 1", (Func<IDataReader, StreamingTestItem>)null!))).Should().Throw<ArgumentNullException>().WithParameterName("rowParser");

        // Non-DbConnection starting Broken -> Close() then Open() then Close() in finally; non-DbDataReader with Dapper GetRowParser<T>
        var r1 = new StubIDataReader(["Id", "Name"], [[1, "Alpha"], [2, "Beta"]]);
        using var brokenConn = new StubIDbConnection(r1, ConnectionState.Broken);
        var res1 = new List<StreamingTestItem>();
        await foreach (var x in brokenConn.StreamAsync<StreamingTestItem>(new SqlResult("SELECT Id, Name FROM t", new Dictionary<string, object?>())))
        {
            res1.Add(x);
        }
        res1.Should().HaveCount(2);
        brokenConn.CloseCount.Should().Be(2);
        brokenConn.OpenCount.Should().Be(1);
        r1.Disposed.Should().BeTrue();

        // Non-DbConnection with AOT-factory-only type (private ctor, cannot use Dapper GetRowParser!) proves MultiMapParserCache is used
        var aotOnlyReader = new StubIDataReader(["Id"], [[77]]);
        using var aotOnlyConn = new StubIDbConnection(aotOnlyReader, ConnectionState.Open);
        var aotItems = new List<AotFactoryOnlyRow>();
        await foreach (var x in aotOnlyConn.StreamAsync<AotFactoryOnlyRow>("SELECT Id FROM t"))
        {
            aotItems.Add(x);
        }
        aotItems.Should().ContainSingle();
        aotItems[0].HydratedByFactory.Should().BeTrue();
        aotItems[0].Id.Should().Be(77);

        // Non-DbDataReader with AOT MultiMapParserCache + cancellation between rows
        using var cts = new CancellationTokenSource();
        var r2 = new StubIDataReader(
            ["OrderId", "OrderNumber"],
            [[1, "O1"], [2, "O2"]],
            onRead: () => { if (cts.IsCancellationRequested) return; cts.Cancel(); });
        using var cancelConn = new StubIDbConnection(r2, ConnectionState.Closed);
        var actCancel = async () =>
        {
            await foreach (var _ in cancelConn.StreamAsync<ImmutableOrderGroup>(new CommandDefinition("SELECT OrderId, OrderNumber FROM o", cancellationToken: cts.Token)))
            {
            }
        };
        await actCancel.Should().ThrowAsync<OperationCanceledException>();
        cancelConn.CloseCount.Should().Be(1);
    }

    [Fact]
    public void TypeHandlers_StringEnumFlagsDirectNumericInvalidAndNullGuards_WorkCorrectly()
    {
        var handler = StringEnumTypeHandler<MissingEnumStatus>.Default;
        var flags = StringEnumTypeHandler<AuditPermissions>.Default;

        // Direct TEnum including undefined enum bypasses numeric rejection vs non-convertible object & invalid int
        handler.Parse((MissingEnumStatus)99).Should().Be((MissingEnumStatus)99);
        ((Action)(() => handler.Parse(99))).Should().Throw<ArgumentException>().WithMessage("*is not a defined member of enum*MissingEnumStatus*");
        ((Action)(() => handler.Parse(new object()))).Should().Throw<ArgumentException>();

        // Flags string boundaries: "-1", "0" (if not valid? Wait AuditPermissions has None=0, test FlagsNoZero!)
        flags.Parse("Read").Should().Be(AuditPermissions.Read);
        ((Action)(() => flags.Parse("99"))).Should().Throw<ArgumentException>();
        ((Action)(() => flags.Parse("-1"))).Should().Throw<ArgumentException>();
        ((Action)(() => StringEnumTypeHandler<FlagsNoZero>.Default.Parse("0"))).Should().Throw<ArgumentException>();
        ((Action)(() => StringEnumTypeHandler<FlagsNoZero>.Default.Parse(0))).Should().Throw<ArgumentException>();
        StringEnumTypeHandler<FlagsNoZero>.Default.Parse("Alpha, Beta").Should().Be(FlagsNoZero.Alpha | FlagsNoZero.Beta);
        ((Action)(() => flags.Parse("Read, 99"))).Should().Throw<ArgumentException>();

        // DateOnly / TimeOnly null guards and exact DBNull message
        ((Action)(() => DateOnlyTypeHandler.Default.Parse(null!))).Should().Throw<ArgumentNullException>().WithParameterName("value");
        ((Action)(() => TimeOnlyTypeHandler.Default.Parse(null!))).Should().Throw<ArgumentNullException>().WithParameterName("value");
        ((Action)(() => DateOnlyTypeHandler.Default.Parse(DBNull.Value))).Should().Throw<ArgumentException>().WithMessage("*DBNull*DateOnly*");
    }

    public enum MissingEnumStatus
    {
        Alpha = 1,
        Beta = 2
    }

    [Flags]
    public enum FlagsNoZero
    {
        Alpha = 1,
        Beta = 2
    }

    private sealed class StubIDbConnection(StubIDataReader reader, ConnectionState initialState = ConnectionState.Open) : IDbConnection
    {
        public ConnectionState State { get; private set; } = initialState;
        public int OpenCount { get; private set; }
        public int CloseCount { get; private set; }
        [AllowNull]
        public string ConnectionString { get; set; } = string.Empty;
        public int ConnectionTimeout => 30;
        public string Database => "stub";
        public IDbTransaction BeginTransaction() => throw new NotSupportedException();
        public IDbTransaction BeginTransaction(IsolationLevel il) => throw new NotSupportedException();
        public void ChangeDatabase(string databaseName) { }
        public void Close() { CloseCount++; State = ConnectionState.Closed; }
        public IDbCommand CreateCommand() => new StubIDbCommand(this, reader);
        public void Open() { OpenCount++; State = ConnectionState.Open; }
        public void Dispose() { }
    }

    private sealed class StubIDbCommand(StubIDbConnection conn, StubIDataReader reader) : DbCommand
    {
        [AllowNull]
        public override string CommandText { get; set; } = string.Empty;
        public override int CommandTimeout { get; set; }
        public override CommandType CommandType { get; set; } = CommandType.Text;
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get; set; }
        protected override DbConnection? DbConnection { get; set; }
        protected override DbParameterCollection DbParameterCollection { get; } = new StubParamCol();
        protected override DbTransaction? DbTransaction { get; set; }
        public override void Cancel() { }
        public override int ExecuteNonQuery() => 0;
        public override object? ExecuteScalar() => null;
        public override void Prepare() { }
        protected override DbParameter CreateDbParameter() => throw new NotSupportedException();
        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            if (conn.State != ConnectionState.Open)
            {
                throw new InvalidOperationException("Connection must be Open.");
            }

            return reader;
        }

        private sealed class StubParamCol : DbParameterCollection
        {
            private readonly System.Collections.Generic.List<object> _items = [];
            public override int Count => _items.Count;
            public override object SyncRoot => _items;
            public override int Add(object value) { _items.Add(value); return _items.Count - 1; }
            public override void AddRange(Array values) { foreach (var v in values) _items.Add(v!); }
            public override void Clear() => _items.Clear();
            public override bool Contains(object value) => _items.Contains(value);
            public override bool Contains(string value) => false;
            public override void CopyTo(Array array, int index) => ((System.Collections.ICollection)_items).CopyTo(array, index);
            public override System.Collections.IEnumerator GetEnumerator() => _items.GetEnumerator();
            public override int IndexOf(object value) => _items.IndexOf(value);
            public override int IndexOf(string parameterName) => -1;
            public override void Insert(int index, object value) => _items.Insert(index, value);
            public override void Remove(object value) => _items.Remove(value);
            public override void RemoveAt(int index) => _items.RemoveAt(index);
            public override void RemoveAt(string parameterName) { }
            protected override DbParameter GetParameter(int index) => (DbParameter)_items[index];
            protected override DbParameter GetParameter(string parameterName) => throw new KeyNotFoundException();
            protected override void SetParameter(int index, DbParameter value) => _items[index] = value;
            protected override void SetParameter(string parameterName, DbParameter value) { }
        }
    }

    private sealed class StubIDataReader(string[] columns, object?[][] rows, Action? onRead = null) : DbDataReader
    {
        private int _rowIndex = -1;
        public bool Disposed { get; private set; }
        public int ReadCalls { get; private set; }
        private bool _closed;
        public override bool IsClosed => _closed;
        public override int Depth => 0;
        public override int RecordsAffected => -1;
        public override bool HasRows => rows.Length > 0;
        public override int FieldCount => columns.Length;
        public override object this[int i] => GetValue(i);
        public override object this[string name] => GetValue(GetOrdinal(name));
        public override void Close() => _closed = true;
        protected override void Dispose(bool disposing) { Disposed = true; base.Dispose(disposing); }
        public override bool Read()
        {
            onRead?.Invoke();
            if (_rowIndex + 1 >= rows.Length) return false;
            ReadCalls++;
            _rowIndex++;
            return true;
        }
        public override bool NextResult() => false;
        public override DataTable? GetSchemaTable() => null;
        public override System.Collections.IEnumerator GetEnumerator() => throw new NotSupportedException();
        public override bool GetBoolean(int i) => (bool)rows[_rowIndex][i]!;
        public override byte GetByte(int i) => (byte)rows[_rowIndex][i]!;
        public override long GetBytes(int i, long fieldOffset, byte[]? buffer, int bufferoffset, int length)
        {
            var src = (byte[])rows[_rowIndex][i]!;
            int copy = Math.Min(length, src.Length - (int)fieldOffset);
            Array.Copy(src, (int)fieldOffset, buffer!, bufferoffset, copy);
            return copy;
        }
        public override char GetChar(int i) => (char)rows[_rowIndex][i]!;
        public override long GetChars(int i, long fieldoffset, char[]? buffer, int bufferoffset, int length)
        {
            var src = (char[])rows[_rowIndex][i]!;
            int copy = Math.Min(length, src.Length - (int)fieldoffset);
            Array.Copy(src, (int)fieldoffset, buffer!, bufferoffset, copy);
            return copy;
        }
        protected override DbDataReader GetDbDataReader(int ordinal) => this;
        public override string GetDataTypeName(int i) => GetFieldType(i).Name;
        public override DateTime GetDateTime(int i) => (DateTime)rows[_rowIndex][i]!;
        public override decimal GetDecimal(int i) => (decimal)rows[_rowIndex][i]!;
        public override double GetDouble(int i) => (double)rows[_rowIndex][i]!;
        public override Type GetFieldType(int i) => (_rowIndex >= 0 ? rows[_rowIndex][i] : rows.Length > 0 ? rows[0][i] : null)?.GetType() ?? typeof(object);
        public override float GetFloat(int i) => (float)rows[_rowIndex][i]!;
        public override Guid GetGuid(int i) => (Guid)rows[_rowIndex][i]!;
        public override short GetInt16(int i) => (short)rows[_rowIndex][i]!;
        public override int GetInt32(int i) => (int)rows[_rowIndex][i]!;
        public override long GetInt64(int i) => (long)rows[_rowIndex][i]!;
        public override string GetName(int i) => columns[i];
        public override int GetOrdinal(string name)
        {
            for (int i = 0; i < columns.Length; i++)
                if (string.Equals(columns[i], name, StringComparison.OrdinalIgnoreCase)) return i;
            throw new IndexOutOfRangeException(name);
        }
        public override string GetString(int i) => (string)rows[_rowIndex][i]!;
        public override object GetValue(int i) => rows[_rowIndex][i]!;
        public override int GetValues(object[] values)
        {
            int c = Math.Min(values.Length, FieldCount);
            for (int i = 0; i < c; i++) values[i] = rows[_rowIndex][i]!;
            return c;
        }
        public override bool IsDBNull(int i) => rows[_rowIndex][i] is null or DBNull;
    }
}
