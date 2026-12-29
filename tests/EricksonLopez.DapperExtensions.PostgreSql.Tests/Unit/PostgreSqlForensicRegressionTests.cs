// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.PostgreSql.Bulk;
using EricksonLopez.DapperExtensions.PostgreSql.Configuration;
using EricksonLopez.DapperExtensions.PostgreSql.Pagination;
using EricksonLopez.DapperExtensions.PostgreSql.Transactions;
using EricksonLopez.DapperExtensions.PostgreSql.TypeHandlers;
using EricksonLopez.DapperExtensions.Testing.Common;
using EricksonLopez.Pagination;
using EricksonLopez.Pagination.Abstractions;
using Npgsql;
using NpgsqlTypes;
using NSubstitute;
using Xunit;

namespace EricksonLopez.DapperExtensions.PostgreSql.Tests.Unit;

public sealed partial class PostgreSqlForensicRegressionTests
{
    private static readonly byte[] _singleBytePayload = [1];

    public sealed record PgJsonPayload(int Id, string Tag);
    public sealed record UniquePgRegDto(int X);

    [JsonSerializable(typeof(PgJsonPayload))]
    [JsonSerializable(typeof(UniquePgRegDto))]
    internal sealed partial class PgJsonContext : JsonSerializerContext
    {
    }

    [Fact]
    public void BulkParameters_NestedArraysOrDuplicateNames_ThrowsArgumentException()
    {
        var items = new[] { (Id: 1, Tags: new[] { "a", "b" }) };

        var actArrayFlag = () => BulkParameters.From(items)
            .Add("tags", x => x.Tags, NpgsqlDbType.Text | NpgsqlDbType.Array);
        actArrayFlag.Should().Throw<ArgumentException>();

        var actClrArray = () => BulkParameters.From(items)
            .Add("tags", x => x.Tags, NpgsqlDbType.Text);
        actClrArray.Should().Throw<ArgumentException>();

        // byte[] (bytea) remains allowed
        var bytesItems = new[] { (Id: 1, Payload: new byte[] { 1, 2, 3 }) };
        var built = BulkParameters.From(bytesItems)
            .Add("id", x => x.Id, NpgsqlDbType.Integer)
            .Add("payload", x => x.Payload, NpgsqlDbType.Bytea)
            .Build();
        built.Should().HaveCount(2);

        var actDup = () => BulkParameters.From(bytesItems)
            .Add("id", x => x.Id, NpgsqlDbType.Integer)
            .Add("@ID", x => x.Id, NpgsqlDbType.Integer);
        actDup.Should().Throw<ArgumentException>().WithMessage("*Duplicate*");

        var actNestedMsg = () => BulkParameters.From(items)
            .Add("tags", x => x.Tags, NpgsqlDbType.Text);
        actNestedMsg.Should().Throw<ArgumentException>().WithMessage("*multidimensional arrays*");

        var actNullChar = () => BulkParameters.From(bytesItems)
            .Add("id\0bad", x => x.Id, NpgsqlDbType.Integer);
        actNullChar.Should().Throw<ArgumentException>().WithParameterName("parameterName").WithMessage("*null characters*");
    }

    [Fact]
    public async Task BulkInsertAsync_RejectsMismatchedUnnestArrayLengths_AndNullElements()
    {
        using var conn = new TestAdoConnection(ConnectionState.Broken);
        // Valid byte[] (NOT treated as UNNEST array) alongside NpgsqlDbType.Array length 2 on Broken connection
        var validWithBytes = new[]
        {
            new NpgsqlParameter("ids", NpgsqlDbType.Integer | NpgsqlDbType.Array) { Value = new[] { 1, 2 } },
            new NpgsqlParameter("raw", NpgsqlDbType.Bytea) { Value = new byte[] { 10, 20, 30 } }
        };
        var inserted = await conn.BulkInsertAsync("INSERT INTO t SELECT * FROM UNNEST(@ids, @raw)", validWithBytes);
        inserted.Should().Be(42);
        conn.Spy.CloseCount.Should().Be(2);
        conn.Spy.WasOpenAsyncCalled.Should().BeTrue();
        conn.Spy.ExecutedCommands.Should().ContainSingle();

        var customConn = new TestAdoConnection(ConnectionState.Open);
        var singleByteParam = new[] { new NpgsqlParameter("x", NpgsqlDbType.Bytea) { Value = _singleBytePayload } };
        await customConn.BulkInsertAsync("INSERT INTO t VALUES (@x)", singleByteParam, commandTimeout: 0);

        // Non-zero CommandTimeout on non-NpgsqlConnection DbCommand is preserved (NOT overwritten to 30)
        var mockCmdConn = NSubstitute.Substitute.For<System.Data.Common.DbConnection>();
        var mockCmd = NSubstitute.Substitute.For<System.Data.Common.DbCommand>();
        var mockParams = NSubstitute.Substitute.For<System.Data.Common.DbParameterCollection>();
        mockCmdConn.State.Returns(ConnectionState.Open);
        mockCmdConn.CreateCommand().Returns(mockCmd);
        mockCmd.Parameters.Returns(mockParams);
        mockCmd.CommandTimeout = 15;
        await mockCmdConn.BulkInsertAsync("INSERT INTO t VALUES (@x)", new[] { new NpgsqlParameter("x", NpgsqlDbType.Integer) { Value = 1 } });
        mockCmd.CommandTimeout.Should().Be(15);

        // Array param WITHOUT NpgsqlDbType.Array flag STILL participates in length mismatch check!
        var mismatchedNoFlag = new[]
        {
            new NpgsqlParameter("ids", NpgsqlDbType.Integer) { Value = new[] { 1, 2, 3 } },
            new NpgsqlParameter("names", NpgsqlDbType.Text) { Value = new[] { "A", "B" } }
        };
        await ((Func<Task>)(() => conn.BulkInsertAsync("INSERT INTO t SELECT * FROM UNNEST(@ids, @names)", mismatchedNoFlag)))
            .Should().ThrowAsync<ArgumentException>().WithMessage("*identical length*");

        var mismatched = new[]
        {
            new NpgsqlParameter("ids", NpgsqlDbType.Integer | NpgsqlDbType.Array) { Value = new[] { 1, 2, 3 } },
            new NpgsqlParameter("names", NpgsqlDbType.Text | NpgsqlDbType.Array) { Value = new[] { "A", "B" } }
        };

        var actMismatch = async () => await conn.BulkInsertAsync("INSERT INTO t SELECT * FROM UNNEST(@ids, @names)", mismatched);
        await actMismatch.Should().ThrowAsync<ArgumentException>().WithMessage("*identical length*");

        var withNull = new NpgsqlParameter[] { new("a", NpgsqlDbType.Integer), null! };
        var actNull = async () => await conn.BulkInsertAsync("INSERT INTO t SELECT * FROM UNNEST(@ids)", withNull);
        await actNull.Should().ThrowAsync<ArgumentException>().WithMessage("*index 1*");
    }

    [Theory]
    [InlineData("Host=aws-0.pooler.supabase.com;Database=postgres;Username=postgres.projectref123;Password=secret")]
    [InlineData("Host=myserver.postgres.database.azure.com;Database=app;Username=postgres@myserver;Password=secret")]
    [InlineData("Host=cockroach.internal;Database=app;Username=root;Password=secret")]
    [InlineData("Host=rds.internal;Database=app;Username=rdsadmin;Password=secret")]
    [InlineData("Host=rds.internal;Database=app;Username=rds_superuser;Password=secret")]
    [InlineData("Host=gcp.internal;Database=app;Username=cloudsqlsuperuser;Password=secret")]
    [InlineData("Host=azure.internal;Database=app;Username=azure_pg_admin;Password=secret")]
    [InlineData("Host= ,replica.internal;Database=app;Username=app_user;Password=secret")]
    public void ValidateOrThrow_CloudSuperuserOrMalformedMultiHost_ThrowsInvalidOperationException(string connStr)
    {
        var opts = new PostgreSqlConnectionOptions
        {
            ConnectionString = connStr,
            RejectSuperuserUsername = true
        };

        var act = () => opts.ValidateOrThrow();
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ValidateOrThrow_LeadingDotOrAtNotMatchedAsPoolerPrefix_AllowsNonSuperuser()
    {
        var optsDot = new PostgreSqlConnectionOptions { ConnectionString = "Host=db;Database=app;Username=.postgres;Password=secret" };
        ((Action)(() => optsDot.ValidateOrThrow())).Should().NotThrow();

        var optsAt = new PostgreSqlConnectionOptions { ConnectionString = "Host=db;Database=app;Username=@postgres;Password=secret" };
        ((Action)(() => optsAt.ValidateOrThrow())).Should().NotThrow();
        new PostgreSqlConnectionOptions().ConnectionString.Should().BeEmpty();
    }

    [Fact]
    public void JsonbTypeHandler_AotJsonTypeInfo_AndUtf8BytesAndAlreadyTypedParsing_WorkWithoutReflection()
    {
        var handler = new JsonbTypeHandler<PgJsonPayload>(PgJsonContext.Default.PgJsonPayload);
        NpgsqlTypeHandlerRegistrar.RegisterJsonbHandler(PgJsonContext.Default.PgJsonPayload);
        SqlMapper.HasTypeHandler(typeof(UniquePgRegDto)).Should().BeFalse();
        NpgsqlTypeHandlerRegistrar.RegisterJsonbHandler(PgJsonContext.Default.UniquePgRegDto);
        SqlMapper.HasTypeHandler(typeof(UniquePgRegDto)).Should().BeTrue();

        var param = new NpgsqlParameter();
        handler.SetValue(param, new PgJsonPayload(7, "aot"));
        param.NpgsqlDbType.Should().Be(NpgsqlDbType.Jsonb);

        var utf8 = Encoding.UTF8.GetBytes("{\"Id\":7,\"Tag\":\"aot\"}");
        handler.Parse(utf8).Should().Be(new PgJsonPayload(7, "aot"));
        handler.Parse(new PgJsonPayload(9, "direct")).Should().Be(new PgJsonPayload(9, "direct"));
        handler.Parse("   ").Should().BeNull();
    }

    [Fact]
    public async Task PagedQueryExtensions_BackslashPath_DollarIdentifier_TrailingComment_Semicolon_AndInvalidQuotes_HandledSafely()
    {
        // 1. Standard conforming string 'C:\' must NOT flip quote state and inject inside literal!
        var appended = PagedQueryExtensions.AppendCursorFilter(
            "SELECT id FROM logs WHERE dir = 'C:\\' AND msg <> ' GROUP BY user '",
            "id > @__cursorValue");
        appended.Should().EndWith("AND msg <> ' GROUP BY user ' AND id > @__cursorValue");

        // 2. PostgreSQL E'it\'s WHERE' escape string skips \' properly (plus E at index 1/preceded by identifier/following WHERE)
        var escapedPg = PagedQueryExtensions.AppendCursorFilter(
            "SELECT id, E'it\\'s ORDER BY x' AS lbl FROM logs WHERE active = 1",
            "id > @__cursorValue");
        escapedPg.Should().EndWith("WHERE active = 1 AND id > @__cursorValue");

        PagedQueryExtensions.AppendCursorFilter("E'a\\'WHERE' WHERE active = 1", "id > 1").Should().EndWith("AND id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT id, E\"a\\\" FROM c WHERE active = 1", "id > 1").Should().EndWith("AND id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT _E'a\\' WHERE x = ''' AND active = 1", "id > 1").Should().EndWith("AND id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT $E'a\\' WHERE x = ''' AND active = 1", "id > 1").Should().EndWith("AND id > 1");
        PagedQueryExtensions.AppendCursorFilter("SELECT aE'b' WHERE active = 1", "id > 1").Should().EndWith("AND id > 1");
        PagedQueryExtensions.HasTopLevelWhereClause("SELECT 1 WHERE active = 1").Should().BeTrue();
        PagedQueryExtensions.HasTopLevelWhereClause("SELECT 1").Should().BeFalse();

        // UnknownTypeCursorParameter sets NpgsqlDbType.Unknown on direct & ALL 4 wrapped NpgsqlParameter decorators
        foreach (var mode in new[] { "Direct", "InnerParameter", "InternalParameter", "WrappedParameter", "UnderlyingParameter" })
        {
            var rawParamCmd = new WrappedNpgsqlCommand(NpgsqlDbType.Text, mode);
            var wrappedConn = new WrappedParamTestConnection(rawParamCmd);
            await wrappedConn.QueryCursorPagedAsync<PagedQueryExtensionsTestsBase.Customer>(
                "SELECT id, name, email FROM customers", "id",
                new CursorPaginationParameters { First = 2, After = "abc" }, c => c.Id.ToString());
            rawParamCmd.InnerNpgsqlParam.NpgsqlDbType.Should().Be(NpgsqlDbType.Unknown, $"mode={mode}");
        }

        // Unclosed escape quote at EOF ending in '\' + null-char column + TrySkipDollarQuotedString termination out-param + tailClauseIndex == 0
        PagedQueryExtensions.AppendCursorFilter("SELECT id, E'\\", "id > 1").Should().EndWith("WHERE id > 1");
        PagedQueryExtensions.IsValidColumnName("id\0").Should().BeFalse();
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
        int idxTerm = 0;
        PagedQueryExtensions.TrySkipDollarQuotedString("$a$x$a$", ref idxTerm, out bool isTerm1).Should().BeTrue();
        isTerm1.Should().BeTrue();
        int idxUnterm = 0;
        PagedQueryExtensions.TrySkipDollarQuotedString("$a$open", ref idxUnterm, out bool isTerm2).Should().BeTrue();
        isTerm2.Should().BeFalse();

        // 3. Mid-identifier $ (price$usd$) does NOT trigger dollar-quoting
        var dollarIdent = PagedQueryExtensions.AppendCursorFilter(
            "SELECT id, price$usd$ FROM orders WHERE active = true",
            "id > @__cursorValue");
        dollarIdent.Should().Be("SELECT id, price$usd$ FROM orders WHERE active = true AND id > @__cursorValue");

        // 4. FOR UPDATE / WINDOW tail clauses place WHERE/AND before locking clause
        var forUpdate = PagedQueryExtensions.AppendCursorFilter(
            "SELECT id FROM orders WHERE active = true FOR UPDATE",
            "id > @__cursorValue");
        forUpdate.Should().Be("SELECT id FROM orders WHERE active = true AND id > @__cursorValue FOR UPDATE");

        // 5. Trailing -- comment inserts newline so LIMIT/WHERE are NEVER commented out; trailing ; is stripped
        string? capturedSql = null;
        using var conn = new TestAdoConnection
        {
            ReaderFactory = (sql, _) =>
            {
                capturedSql = sql;
                return new TestAdoDataReader([new System.Collections.Generic.Dictionary<string, object?> { ["Id"] = 1L, ["Name"] = "A", ["Email"] = "a@b.c" }]);
            },
            ScalarFactory = (_, _) => 1L
        };

        await conn.QueryPagedAsync<PagedQueryExtensionsTestsBase.Customer>(
            "SELECT id, name, email FROM customers; -- trailing comment",
            "SELECT COUNT(*) FROM customers;",
            PaginationParameters.Create(1, 5));
        capturedSql.Should().Contain("\nLIMIT 5 OFFSET 0");

        // 6. Newline injection "id\n" and cross-dialect [id] / `id` rejected
        PagedQueryExtensions.IsValidColumnName("id\n").Should().BeFalse();
        PagedQueryExtensions.IsValidColumnName("[id]").Should().BeFalse();
        PagedQueryExtensions.IsValidColumnName("`id`").Should().BeFalse();
        PagedQueryExtensions.IsValidColumnName("\"id\"").Should().BeTrue();

        // 7. TransactionExtensions preserves primary exception inside AggregateException (keeping transient detector visibility!) when RollbackAsync also throws, and never masks CommitAsync exceptions
        using var txConn = new TestAdoConnection(ConnectionState.Open);
        var actTx = async () => await txConn.ExecuteInTransactionAsync(async tx =>
        {
            ((TestAdoTransaction)tx).OnRollback = () => throw new InvalidOperationException("Secondary rollback failure");
            await Task.Yield();
            throw new TimeoutException("Primary transient failure");
        });
        var combined = (await actTx.Should().ThrowAsync<InvalidOperationException>()).Which;
        combined.InnerException.Should().BeOfType<TimeoutException>();
        EricksonLopez.DapperExtensions.Resilience.PostgreSqlTransientErrorDetector.Default.IsTransient(combined).Should().BeTrue();

        var actCommitFail = async () => await txConn.ExecuteInTransactionAsync(async tx =>
        {
            ((TestAdoTransaction)tx).OnCommit = () => throw new TimeoutException("Commit network drop");
            ((TestAdoTransaction)tx).OnRollback = () => throw new InvalidOperationException("Transaction already completed");
            await Task.CompletedTask;
        });
        await actCommitFail.Should().ThrowAsync<TimeoutException>().WithMessage("Commit network drop");
    }

    private sealed class WrappedParamTestConnection(System.Data.Common.DbCommand customCmd) : TestAdoConnection(ConnectionState.Open)
    {
        protected override System.Data.Common.DbCommand CreateDbCommand() => customCmd;
    }

#nullable disable
    private sealed class WrappedNpgsqlCommand(NpgsqlDbType initialType, string mode = "UnderlyingParameter") : System.Data.Common.DbCommand
    {
        public NpgsqlParameter InnerNpgsqlParam { get; } = new() { NpgsqlDbType = initialType };
        private readonly ParamCol _params = new();
        public override string CommandText { get; set; } = string.Empty;
        public override int CommandTimeout { get; set; } = 30;
        public override CommandType CommandType { get; set; } = CommandType.Text;
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get; set; }
        protected override System.Data.Common.DbConnection DbConnection { get; set; }
        protected override System.Data.Common.DbParameterCollection DbParameterCollection => _params;
        protected override System.Data.Common.DbTransaction DbTransaction { get; set; }
        public override void Cancel() { }
        public override int ExecuteNonQuery() => 0;
        public override object ExecuteScalar() => null;
        public override void Prepare() { }
        protected override System.Data.Common.DbParameter CreateDbParameter() => mode switch
        {
            "Direct" => InnerNpgsqlParam,
            "InnerParameter" => new InnerParamWrapper(InnerNpgsqlParam),
            "InternalParameter" => new InternalParamWrapper(InnerNpgsqlParam),
            "WrappedParameter" => new WrappedParamWrapper(InnerNpgsqlParam),
            _ => new UnderlyingParamWrapper(InnerNpgsqlParam)
        };
        protected override System.Data.Common.DbDataReader ExecuteDbDataReader(CommandBehavior behavior) => new TestAdoDataReader([]);

        private sealed class InnerParamWrapper(NpgsqlParameter inner) : ParamWrapperBase(inner)
        {
            public NpgsqlParameter InnerParameter => Inner;
        }

        private sealed class InternalParamWrapper(NpgsqlParameter inner) : ParamWrapperBase(inner)
        {
            public NpgsqlParameter InternalParameter => Inner;
        }

        private sealed class WrappedParamWrapper(NpgsqlParameter inner) : ParamWrapperBase(inner)
        {
            public NpgsqlParameter WrappedParameter => Inner;
        }

        private sealed class UnderlyingParamWrapper(NpgsqlParameter inner) : ParamWrapperBase(inner)
        {
            public NpgsqlParameter UnderlyingParameter => Inner;
        }

        private abstract class ParamWrapperBase(NpgsqlParameter inner) : System.Data.Common.DbParameter
        {
            protected NpgsqlParameter Inner => inner;
            public override DbType DbType { get => inner.DbType; set => inner.DbType = value; }
            public override ParameterDirection Direction { get => inner.Direction; set => inner.Direction = value; }
            public override bool IsNullable { get => inner.IsNullable; set => inner.IsNullable = value; }
            public override string ParameterName { get => inner.ParameterName; set => inner.ParameterName = value; }
            public override int Size { get => inner.Size; set => inner.Size = value; }
            public override string SourceColumn { get => inner.SourceColumn; set => inner.SourceColumn = value; }
            public override bool SourceColumnNullMapping { get => inner.SourceColumnNullMapping; set => inner.SourceColumnNullMapping = value; }
            public override object Value { get => inner.Value; set => inner.Value = value; }
            public override void ResetDbType() => inner.ResetDbType();
        }

        private sealed class ParamCol : System.Data.Common.DbParameterCollection
        {
            private readonly System.Collections.Generic.List<object> _list = [];
            public override int Count => _list.Count;
            public override object SyncRoot => _list;
            public override int Add(object value) { _list.Add(value); return _list.Count - 1; }
            public override void AddRange(Array values) { foreach (var v in values) _list.Add(v); }
            public override void Clear() => _list.Clear();
            public override bool Contains(object value) => _list.Contains(value);
            public override bool Contains(string value) => false;
            public override void CopyTo(Array array, int index) => ((System.Collections.ICollection)_list).CopyTo(array, index);
            public override System.Collections.IEnumerator GetEnumerator() => _list.GetEnumerator();
            public override int IndexOf(object value) => _list.IndexOf(value);
            public override int IndexOf(string parameterName) => -1;
            public override void Insert(int index, object value) => _list.Insert(index, value);
            public override void Remove(object value) => _list.Remove(value);
            public override void RemoveAt(int index) => _list.RemoveAt(index);
            public override void RemoveAt(string parameterName) { }
            protected override System.Data.Common.DbParameter GetParameter(int index) => (System.Data.Common.DbParameter)_list[index];
            protected override System.Data.Common.DbParameter GetParameter(string parameterName) => null;
            protected override void SetParameter(int index, System.Data.Common.DbParameter value) => _list[index] = value;
            protected override void SetParameter(string parameterName, System.Data.Common.DbParameter value) { }
        }
    }
#nullable enable
}
