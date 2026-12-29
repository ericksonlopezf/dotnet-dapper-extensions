// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.DapperExtensions.SqlServer.Bulk;
using EricksonLopez.DapperExtensions.Testing.Common;
using Microsoft.Data.SqlClient;
using Xunit;

namespace EricksonLopez.DapperExtensions.SqlServer.Tests.Unit;

public sealed class BulkExtensionsTests
{

    [Fact]
    public async Task BulkInsertAsync_WhenConnectionNull_ThrowsArgumentNullException()
    {
        DbConnection connection = null!;
        using var table = new DataTable();

        var act = () => connection.BulkInsertAsync("dbo.Products", table);
        await act.Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task BulkInsertAsync_WhenDestinationTableNullOrWhiteSpace_ThrowsArgumentException(string? invalidTable)
    {
        using var connection = new TestAdoConnection();
        using var table = new DataTable();

        var act = () => connection.BulkInsertAsync(invalidTable!, table);
        await act.Should().ThrowAsync<ArgumentException>().WithParameterName("destinationTableName");
    }

    [Fact]
    public async Task BulkInsertAsync_WhenDataTableNull_ThrowsArgumentNullException()
    {
        using var connection = new TestAdoConnection();

        var act = () => connection.BulkInsertAsync("dbo.Products", null!);
        await act.Should().ThrowAsync<ArgumentNullException>().WithParameterName("dataTable");
    }

    [Fact]
    public async Task BulkInsertAsync_WhenDataTableIsEmpty_ReturnsZeroImmediately()
    {
        using var connection = new TestAdoConnection(ConnectionState.Closed);
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(int));

        var rowsWritten = await connection.BulkInsertAsync("dbo.Products", table);

        rowsWritten.Should().Be(0);
        connection.Spy.OpenCount.Should().Be(0);
    }

    [Fact]
    public async Task BulkInsertAsync_WhenConnectionIsNotSqlConnection_ThrowsArgumentException()
    {
        using var connection = new TestAdoConnection(ConnectionState.Open);
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Rows.Add(1);

        var act = () => connection.BulkInsertAsync("dbo.Products", table);
        await act.Should().ThrowAsync<ArgumentException>()
            .WithParameterName("connection")
            .WithMessage("*SqlConnection*");
    }

    [Fact]
    public async Task BulkInsertAsync_WithClosedConnection_WhenOpenAsyncFails_PropagatesException()
    {
        using var connection = new FailingOpenAdoConnection();
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Rows.Add(1);

        var act = () => connection.BulkInsertInternalAsync(
            "dbo.Products",
            table,
            executor: (_, _, _, _, _, _, _) => Task.FromResult(1));

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Simulated connection open failure");
    }

    private sealed class FailingOpenAdoConnection : TestAdoConnection
    {
        public FailingOpenAdoConnection() : base(ConnectionState.Closed) { }

        public override Task OpenAsync(CancellationToken cancellationToken)
            => Task.FromException(new InvalidOperationException("Simulated connection open failure"));
    }

    [Fact]
    public async Task BulkInsertAsync_WithOverriddenExecutor_AndOpenConnection_ExecutesWithoutReopening()
    {
        SqlConnection? capturedConn = null;
        string? capturedTable = null;
        DataTable? capturedDt = null;
        SqlTransaction? capturedTx = null;
        int capturedBatch = -1;
        int capturedTimeout = -1;
        CancellationToken capturedCt = default;

        Task<int> SpyExecutor(SqlConnection conn, string table, DataTable dt, SqlTransaction? tx, int batch, int timeout, CancellationToken ct)
        {
            capturedConn = conn;
            capturedTable = table;
            capturedDt = dt;
            capturedTx = tx;
            capturedBatch = batch;
            capturedTimeout = timeout;
            capturedCt = ct;
            return Task.FromResult(dt.Rows.Count);
        }

        using var connection = new TestAdoConnection(ConnectionState.Open);
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Rows.Add(10);
        table.Rows.Add(20);

        using var cts = new CancellationTokenSource();

        var rows = await connection.BulkInsertInternalAsync(
            "dbo.CustomTable",
            table,
            transaction: null,
            batchSize: 100,
            bulkCopyTimeout: 60,
            executor: SpyExecutor,
            cancellationToken: cts.Token);

        rows.Should().Be(2);
        connection.Spy.OpenCount.Should().Be(0);
        connection.Spy.CloseCount.Should().Be(0);
        connection.State.Should().Be(ConnectionState.Open);
        capturedTable.Should().Be("dbo.CustomTable");
        capturedBatch.Should().Be(100);
        capturedTimeout.Should().Be(60);
        capturedCt.Should().Be(cts.Token);
    }

    [Fact]
    public async Task BulkInsertAsync_WithOverriddenExecutor_AndClosedConnection_OpensConnectionAndExecutes()
    {
        Task<int> SpyExecutor(SqlConnection conn, string table, DataTable dt, SqlTransaction? tx, int batch, int timeout, CancellationToken ct) => Task.FromResult(dt.Rows.Count);

        using var connection = new TestAdoConnection(ConnectionState.Closed);
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Rows.Add(10);

        var rows = await connection.BulkInsertInternalAsync(
            "dbo.CustomTable",
            table,
            executor: SpyExecutor);

        rows.Should().Be(1);
        connection.Spy.OpenCount.Should().Be(1);
        connection.Spy.CloseCount.Should().Be(1);
        connection.State.Should().Be(ConnectionState.Closed);
    }

    private const string _dummyConnectionString = "Data Source=localhost;Initial Catalog=TestDb;Integrated Security=True;Encrypt=False;";

    [Fact]
    public async Task ExecuteSqlBulkCopyAsync_WithOverriddenWriter_ReturnsWriterResult()
    {
        using var connection = new SqlConnection(_dummyConnectionString);
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Rows.Add(1);

        using var bulkCopy = BulkExtensions.CreateSqlBulkCopy(connection, null, "dbo.TestTable", table, 0, 30);
        var rows = await BulkExtensions.ExecuteSqlBulkCopyAsync(bulkCopy, table, default, writer: (bc, dt, ct) => Task.FromResult(99));

        rows.Should().Be(99);
    }

    [Fact]
    public void CreateSqlBulkCopy_StandardOptions_ConfiguresAllProperties()
    {
        using var connection = new SqlConnection(_dummyConnectionString);
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));

        using var bulkCopy = BulkExtensions.CreateSqlBulkCopy(connection, null, "dbo.TestTable", table, 50, 45);

        bulkCopy.DestinationTableName.Should().Be("dbo.TestTable");
        bulkCopy.BatchSize.Should().Be(50);
        bulkCopy.BulkCopyTimeout.Should().Be(45);
        bulkCopy.ColumnMappings.Count.Should().Be(2);
        bulkCopy.ColumnMappings[0].SourceColumn.Should().Be("Id");
        bulkCopy.ColumnMappings[0].DestinationColumn.Should().Be("Id");
        bulkCopy.ColumnMappings[1].SourceColumn.Should().Be("Name");
        bulkCopy.ColumnMappings[1].DestinationColumn.Should().Be("Name");
    }

    [Fact]
    public async Task ExecuteSqlBulkCopyAsync_WithClosedConnection_ThrowsInvalidOperationException()
    {
        using var connection = new SqlConnection(_dummyConnectionString);
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Rows.Add(1);

        var bulkCopy = BulkExtensions.CreateSqlBulkCopy(connection, null, "dbo.TestTable", table, 0, 30);
        var act = async () => await BulkExtensions.ExecuteSqlBulkCopyAsync(bulkCopy, table, default);
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task DefaultBulkCopyExecutor_WhenGivenValidDataTable_RunsPipelineAndThrowsInvalidOperationOnClosedConn()
    {
        using var connection = new SqlConnection(_dummyConnectionString);
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Rows.Add(1, "Test");

        var act = async () => await BulkExtensions.DefaultBulkCopyExecutor(connection, "dbo.TestTable", table, null, 50, 45, default);
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task BulkDeleteAsync_WhenConnectionNull_ThrowsArgumentNullException()
    {
        DbConnection connection = null!;
        var act = () => connection.BulkDeleteAsync("DELETE FROM dbo.Products WHERE Id = 1");
        await act.Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task BulkDeleteAsync_WhenSqlNullOrWhiteSpace_ThrowsArgumentException(string? invalidSql)
    {
        using var connection = new TestAdoConnection();
        var act = () => connection.BulkDeleteAsync(invalidSql!);
        await act.Should().ThrowAsync<ArgumentException>().WithParameterName("sql");
    }

    [Fact]
    public async Task BulkDeleteAsync_WhenConnectionClosed_OpensConnectionAndExecutesSql()
    {
        using var connection = new TestAdoConnection(ConnectionState.Closed);
        var result = await connection.BulkDeleteAsync(
            "DELETE FROM dbo.Products WHERE Price > @MinPrice",
            new { MinPrice = 100m },
            commandTimeout: 45);

        result.Should().Be(42);
        connection.Spy.OpenCount.Should().Be(1);
        connection.Spy.LastCommandText.Should().Be("DELETE FROM dbo.Products WHERE Price > @MinPrice");
    }

    [Fact]
    public async Task BulkDeleteAsync_WhenConnectionOpen_DoesNotReOpen()
    {
        using var connection = new TestAdoConnection(ConnectionState.Open);
        var result = await connection.BulkDeleteAsync("DELETE FROM dbo.Products");

        result.Should().Be(42);
        connection.Spy.OpenCount.Should().Be(0);
    }

    [Fact]
    public async Task BulkUpdateAsync_WhenConnectionNull_ThrowsArgumentNullException()
    {
        DbConnection connection = null!;
        var act = () => connection.BulkUpdateAsync("UPDATE dbo.Products SET Price = 0");
        await act.Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task BulkUpdateAsync_WhenSqlNullOrWhiteSpace_ThrowsArgumentException(string? invalidSql)
    {
        using var connection = new TestAdoConnection();
        var act = () => connection.BulkUpdateAsync(invalidSql!);
        await act.Should().ThrowAsync<ArgumentException>().WithParameterName("sql");
    }

    [Fact]
    public async Task BulkUpdateAsync_WhenConnectionClosed_OpensConnectionAndExecutesSql()
    {
        using var connection = new TestAdoConnection(ConnectionState.Closed);
        var result = await connection.BulkUpdateAsync(
            "UPDATE dbo.Products SET Price = @Price WHERE CategoryId = @CategoryId",
            new { Price = 19.99m, CategoryId = 5 },
            commandTimeout: 60);

        result.Should().Be(42);
        connection.Spy.OpenCount.Should().Be(1);
        connection.Spy.LastCommandText.Should().Be("UPDATE dbo.Products SET Price = @Price WHERE CategoryId = @CategoryId");
    }

    [Fact]
    public async Task BulkUpdateAsync_WhenConnectionOpen_DoesNotReOpen()
    {
        using var connection = new TestAdoConnection(ConnectionState.Open);
        var result = await connection.BulkUpdateAsync("UPDATE dbo.Products SET IsActive = 1");

        result.Should().Be(42);
        connection.Spy.OpenCount.Should().Be(0);
    }

    [Fact]
    public void CreateSqlBulkCopy_CustomBulkCopyOptions_ConfiguresProperties()
    {
        using var conn = new SqlConnection("Server=127.0.0.1;Database=TestDB;Integrated Security=true;TrustServerCertificate=true;");
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));

        var bulkCopy = BulkExtensions.CreateSqlBulkCopy(conn, null, "dbo.TargetTable", table, batchSize: 500, bulkCopyTimeout: 120);

        bulkCopy.Should().NotBeNull();
        bulkCopy.DestinationTableName.Should().Be("dbo.TargetTable");
        bulkCopy.BatchSize.Should().Be(500);
        bulkCopy.BulkCopyTimeout.Should().Be(120);
        bulkCopy.ColumnMappings.Count.Should().Be(2);
        bulkCopy.ColumnMappings[0].SourceColumn.Should().Be("Id");
        bulkCopy.ColumnMappings[0].DestinationColumn.Should().Be("Id");
        bulkCopy.ColumnMappings[1].SourceColumn.Should().Be("Name");
        bulkCopy.ColumnMappings[1].DestinationColumn.Should().Be("Name");
    }

    [Fact]
    public void DefaultBulkCopyExecutor_And_Writer_AreNotNull()
    {
        BulkExtensions.DefaultBulkCopyExecutor.Should().NotBeNull();
        BulkExtensions.DefaultBulkCopyWriter.Should().NotBeNull();
    }

    [Fact]
    public async Task BulkInsertAsync_WhenCancellationTokenCanceled_ThrowsOperationCanceledException()
    {
        using var connection = new TestAdoConnection(ConnectionState.Closed);
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Rows.Add(1);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = async () => await connection.BulkInsertInternalAsync(
            "dbo.Products",
            table,
            executor: (_, _, _, _, _, _, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                return Task.FromResult(1);
            },
            cancellationToken: cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task BulkInsertAsync_ValidationBrokenStateOptionsAndQuotedDestinationIdentifiers_BehaveAsContracted()
    {
        using var conn = new TestAdoConnection(ConnectionState.Broken);
        using var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        table.Rows.Add(1);

        // Broken connection closes before OpenAsync and closes on completion + dot inside brackets/quotes
        var copied = await conn.BulkInsertInternalAsync("[d]].bo].[tbl.v2]]col]", table, executor: (_, _, dt, _, _, _, _) => Task.FromResult(dt.Rows.Count));
        copied.Should().Be(1);
        conn.Spy.CloseCount.Should().Be(2);
        conn.Spy.WasOpenAsyncCalled.Should().BeTrue();

        // Valid escaped bracket, quoted with dots inside, 3-part name, and non-SqlTransaction WITH executor (allowed!)
        await conn.BulkInsertInternalAsync("\"d\"\"b.o\".\"items\"\"v2.x\".\"t\"", table, transaction: NSubstitute.Substitute.For<DbTransaction>(), batchSize: 0, bulkCopyTimeout: 30, copyOptions: SqlBulkCopyOptions.Default, executor: (_, _, dt, _, _, _, _) => Task.FromResult(dt.Rows.Count), cancellationToken: CancellationToken.None);
        await conn.BulkInsertInternalAsync("[a]]b.c].[d].e", table, executor: (_, _, dt, _, _, _, _) => Task.FromResult(dt.Rows.Count));
        await conn.BulkInsertInternalAsync("db1.dbo.items", table, executor: (_, _, dt, _, _, _, _) => Task.FromResult(dt.Rows.Count));

        using var tmpSqlConn = new SqlConnection("Server=127.0.0.1;Database=TestDb;Integrated Security=True;TrustServerCertificate=True;");
        ((Action)(() => BulkExtensions.CreateSqlBulkCopy(tmpSqlConn, null, "dbo.bad;table", table, 0, 30)))
            .Should().Throw<ArgumentException>().WithParameterName("destinationTableName").WithMessage("*Invalid SQL Server destination table identifier*");

        // SqlBulkCopyOptions overload validates transaction & opens/throws on non-SqlConnection
        using var sqlConn = new SqlConnection("Server=127.0.0.1;Database=TestDb;Integrated Security=True;TrustServerCertificate=True;");
        var fakeTx = NSubstitute.Substitute.For<DbTransaction>();
        await ((Func<Task>)(() => sqlConn.BulkInsertAsync("dbo.Items", table, SqlBulkCopyOptions.CheckConstraints, transaction: fakeTx)))
            .Should().ThrowAsync<ArgumentException>().WithParameterName("transaction").WithMessage("*SqlTransaction*");

        // Negative bulkCopyTimeout guard
        await ((Func<Task>)(() => conn.BulkInsertAsync("dbo.Items", table, bulkCopyTimeout: -1)))
            .Should().ThrowAsync<ArgumentOutOfRangeException>().WithParameterName("bulkCopyTimeout");

        // Malicious / 4-part destination table names rejected
        foreach (var badTable in new[] { "dbo.t\0x", "dbo.t;x", "dbo.t--x", "dbo.t/*x", "a.b.c.d", "bad seg.tbl", "dbo.bad seg" })
        {
            await ((Func<Task>)(() => conn.BulkInsertInternalAsync(badTable, table, executor: (_, _, dt, _, _, _, _) => Task.FromResult(1))))
                .Should().ThrowAsync<ArgumentException>().WithParameterName("destinationTableName").WithMessage("*Invalid SQL Server destination table identifier*");
        }

        // BulkDeleteAsync & BulkUpdateAsync null connection and whitespace SQL guards
        DbConnection nullConn = null!;
        await ((Func<Task>)(() => nullConn.BulkDeleteAsync("DELETE FROM x"))).Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");
        await ((Func<Task>)(() => nullConn.BulkUpdateAsync("UPDATE x SET y = 1"))).Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");
        await ((Func<Task>)(() => conn.BulkDeleteAsync("  "))).Should().ThrowAsync<ArgumentException>().WithParameterName("sql");
    }
}
