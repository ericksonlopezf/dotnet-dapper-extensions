// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Dapper;
using EricksonLopez.DapperExtensions.UnitOfWork;
using Microsoft.Data.Sqlite;
using Xunit;

namespace EricksonLopez.DapperExtensions.UnitOfWork.UnitTests;

public sealed class UnitOfWorkForensicRegressionTests
{
    [Fact]
    public async Task SavepointNameRegex_RejectsTrailingNewline_AndPostCompletionSavepointOperationsThrow()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();

        await using var uow = await conn.BeginUnitOfWorkAsync();
        var actNewline = async () => await uow.CreateSavepointAsync("SP_1\n");
        await actNewline.Should().ThrowAsync<ArgumentException>().WithParameterName("name");

        var sp = await uow.CreateSavepointAsync("sp_valid");
        await uow.CommitAsync();

        var actCreateAfterCommit = async () => await uow.CreateSavepointAsync("sp_after_commit");
        await actCreateAfterCommit.Should().ThrowAsync<InvalidOperationException>();

        var actRollbackSpAfterCommit = async () => await sp.RollbackAsync();
        await actRollbackSpAfterCommit.Should().ThrowAsync<InvalidOperationException>();

        var actReleaseSpAfterCommit = async () => await sp.ReleaseAsync();
        await actReleaseSpAfterCommit.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task WithUnitOfWorkAsync_WhenUserCallbackCommitsOrRollsBackExplicitly_DoesNotThrowDoubleCommitError()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        await conn.ExecuteAsync("CREATE TABLE ledger (Id INTEGER PRIMARY KEY, Amount INTEGER NOT NULL);");

        await conn.WithUnitOfWorkAsync(async (uow, ct) =>
        {
            await conn.ExecuteAsync("INSERT INTO ledger VALUES (1, 500);", transaction: uow.Transaction);
            await uow.CommitAsync(ct);
        });

        var result = await conn.WithUnitOfWorkAsync(async (uow, ct) =>
        {
            await conn.ExecuteAsync("INSERT INTO ledger VALUES (2, 999);", transaction: uow.Transaction);
            await uow.RollbackAsync(ct);
            return 42;
        });

        result.Should().Be(42);
        var count = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM ledger;");
        count.Should().Be(1);
    }

    [Fact]
    public async Task UnitOfWorkExtensions_NonDbConnectionAndDbConnectionBrokenClosedAndBeginFailure_ManageStateCleanly()
    {
        // 1. Pure IDbConnection (not DbConnection) starting Broken -> Close, Open, BeginTransaction(IsolationLevel), DisposeAsync -> Rollback + Close
        var stubTx = new StubTx();
        var brokenNonDb = new StubNonDbConn(ConnectionState.Broken, stubTx);
        await using (var uow = await brokenNonDb.BeginUnitOfWorkAsync(IsolationLevel.Serializable))
        {
            brokenNonDb.CloseCalls.Should().Be(1);
            brokenNonDb.OpenCalls.Should().Be(1);
            stubTx.IsolationLevel.Should().Be(IsolationLevel.Serializable);
        }
        stubTx.RollbackCalls.Should().Be(1);
        stubTx.Disposed.Should().BeTrue();
        brokenNonDb.CloseCalls.Should().Be(2);

        // 2. Non-DbConnection canceled before Open (Closed) and canceled before BeginTransaction (Open)
        using var canceledCts = new CancellationTokenSource();
        await canceledCts.CancelAsync();
        var closedNonDb = new StubNonDbConn(ConnectionState.Closed, new StubTx());
        await ((Func<Task>)(() => closedNonDb.BeginUnitOfWorkAsync(cancellationToken: canceledCts.Token)))
            .Should().ThrowAsync<OperationCanceledException>();
        closedNonDb.OpenCalls.Should().Be(0);

        var openNonDb = new StubNonDbConn(ConnectionState.Open, new StubTx());
        await ((Func<Task>)(() => openNonDb.BeginUnitOfWorkAsync(cancellationToken: canceledCts.Token)))
            .Should().ThrowAsync<OperationCanceledException>();
        openNonDb.CloseCalls.Should().Be(0); // ownsConnection == false must NOT close caller's Open connection!

        // 3. Non-DbConnection Closed + BeginTransaction throws -> Close() cleanup runs; original exception preserved even if Close throws
        var failCloseNonDb = new StubNonDbConn(ConnectionState.Closed, new StubTx(), throwOnBegin: true);
        await ((Func<Task>)(() => failCloseNonDb.BeginUnitOfWorkAsync()))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("begin failed");
        failCloseNonDb.CloseCalls.Should().Be(1);

        // 4. DbConnection (not IDbConnection path) Broken -> CloseAsync; Closed + BeginTransactionAsync throws -> CloseAsync; Open + throws -> NO CloseAsync
        var brokenDbConn = new StubAsyncDbConn(ConnectionState.Broken);
        await using (var dbUow = await brokenDbConn.BeginUnitOfWorkAsync(IsolationLevel.RepeatableRead))
        {
            brokenDbConn.CloseCount.Should().Be(1);
            brokenDbConn.OpenCount.Should().Be(1);
        }
        brokenDbConn.CloseCount.Should().Be(2);
        brokenDbConn.LastTransaction!.RollbackAsyncCalls.Should().Be(1);

        var closedFailDb = new StubAsyncDbConn(ConnectionState.Closed, throwOnBegin: true);
        await ((Func<Task>)(() => closedFailDb.BeginUnitOfWorkAsync()))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("begin async failed");
        closedFailDb.CloseCount.Should().Be(1);

        var openFailDb = new StubAsyncDbConn(ConnectionState.Open, throwOnBegin: true);
        await ((Func<Task>)(() => openFailDb.BeginUnitOfWorkAsync()))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("begin async failed");
        openFailDb.CloseCount.Should().Be(0);
    }

    [Fact]
    public async Task UnitOfWork_SavepointsCancellationNonDbTransactionAndPostRollbackGuards_BehaveAsContracted()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();

        await using var uow = await conn.BeginUnitOfWorkAsync();
        await ((Func<Task>)(() => uow.CreateSavepointAsync("sp\0bad")))
            .Should().ThrowAsync<ArgumentException>().WithParameterName("name")
            .WithMessage("*^[a-zA-Z_][a-zA-Z0-9_]*");

        using var canceledCts = new CancellationTokenSource();
        await canceledCts.CancelAsync();
        await ((Func<Task>)(() => uow.CreateSavepointAsync("sp_ok", canceledCts.Token)))
            .Should().ThrowAsync<OperationCanceledException>();

        var sp = await uow.CreateSavepointAsync("sp_live");
        await uow.RollbackAsync();

        // Post-rollback exact error messages on Savepoint & CreateSavepointAsync
        await ((Func<Task>)(() => uow.CreateSavepointAsync("sp_after_rb")))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*rolled back*");
        await ((Func<Task>)(() => sp.RollbackAsync()))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*rolled back*");
        await ((Func<Task>)(() => sp.ReleaseAsync()))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*rolled back*");

        // Post-commit exact error message
        await using var uowCommitted = await conn.BeginUnitOfWorkAsync();
        var sp2 = await uowCommitted.CreateSavepointAsync("sp_two");
        await uowCommitted.CommitAsync();
        await ((Func<Task>)(() => uowCommitted.CreateSavepointAsync("sp_after_commit")))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*committed*");
        await ((Func<Task>)(() => sp2.RollbackAsync()))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*committed*");

        // Also verify CreateSavepointAsync checks cancellation BEFORE SaveAsync even when DbTransaction ignores CT
        await using var uowDbCancel = await new StubAsyncDbConn(ConnectionState.Open).BeginUnitOfWorkAsync();
        await ((Func<Task>)(() => uowDbCancel.CreateSavepointAsync("sp_cancel", canceledCts.Token)))
            .Should().ThrowAsync<OperationCanceledException>();

        // Non-DbTransaction cancellation + DisposeAsync swallowing Rollback failure while still closing owned connection
        var nonDbTx = new StubTx();
        var nonDbConn = new StubNonDbConn(ConnectionState.Open, nonDbTx);
        var uowSync = new EricksonLopez.DapperExtensions.UnitOfWork.UnitOfWork(nonDbTx, nonDbConn, ownsConnection: true);
        await ((Func<Task>)(() => uowSync.CommitAsync(canceledCts.Token))).Should().ThrowAsync<OperationCanceledException>();
        await ((Func<Task>)(() => uowSync.RollbackAsync(canceledCts.Token))).Should().ThrowAsync<OperationCanceledException>();

        nonDbTx.ThrowOnRollback = true;
        await uowSync.DisposeAsync();
        nonDbTx.RollbackCalls.Should().Be(1);
        nonDbTx.Disposed.Should().BeTrue();
        nonDbConn.CloseCalls.Should().Be(1);
    }

    private sealed class StubTx : IDbTransaction
    {
        public IDbConnection? Connection { get; set; }
        public IsolationLevel IsolationLevel { get; set; }
        public int RollbackCalls { get; private set; }
        public bool Disposed { get; private set; }
        public bool ThrowOnRollback { get; set; }
        public void Commit() { }
        public void Rollback()
        {
            RollbackCalls++;
            if (ThrowOnRollback) throw new InvalidOperationException("rb fail");
        }
        public void Dispose() => Disposed = true;
    }

    private sealed class StubNonDbConn(ConnectionState state, StubTx tx, bool throwOnBegin = false) : IDbConnection
    {
        public ConnectionState State { get; private set; } = state;
        public int OpenCalls { get; private set; }
        public int CloseCalls { get; private set; }
        [AllowNull]
        public string ConnectionString { get; set; } = string.Empty;
        public int ConnectionTimeout => 30;
        public string Database => "stub";
        public IDbTransaction BeginTransaction() => BeginTransaction(IsolationLevel.ReadCommitted);
        public IDbTransaction BeginTransaction(IsolationLevel il)
        {
            if (throwOnBegin) throw new InvalidOperationException("begin failed");
            tx.Connection = this;
            tx.IsolationLevel = il;
            return tx;
        }
        public void ChangeDatabase(string databaseName) { }
        public void Close() { CloseCalls++; State = ConnectionState.Closed; }
        public IDbCommand CreateCommand() => throw new NotSupportedException();
        public void Open() { OpenCalls++; State = ConnectionState.Open; }
        public void Dispose() { }
    }

    private sealed class StubAsyncDbConn(ConnectionState initialState, bool throwOnBegin = false) : DbConnection
    {
        private ConnectionState _state = initialState;
        public int OpenCount { get; private set; }
        public int CloseCount { get; private set; }
        public StubDbTx? LastTransaction { get; private set; }
        [AllowNull]
        public override string ConnectionString { get; set; } = string.Empty;
        public override string Database => "stub";
        public override string DataSource => "stub";
        public override string ServerVersion => "1.0";
        public override ConnectionState State => _state;
        public override void ChangeDatabase(string databaseName) { }
        public override void Close() { CloseCount++; _state = ConnectionState.Closed; }
        public override Task CloseAsync() { Close(); return Task.CompletedTask; }
        public override void Open() { OpenCount++; _state = ConnectionState.Open; }
        public override Task OpenAsync(CancellationToken cancellationToken) { Open(); return Task.CompletedTask; }
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
        {
            if (throwOnBegin) throw new InvalidOperationException("begin async failed");
            LastTransaction = new StubDbTx(this, isolationLevel);
            return LastTransaction;
        }
        protected override DbCommand CreateDbCommand() => throw new NotSupportedException();

        public sealed class StubDbTx(DbConnection conn, IsolationLevel il) : DbTransaction
        {
            public int RollbackAsyncCalls { get; private set; }
            public override IsolationLevel IsolationLevel => il;
            protected override DbConnection DbConnection => conn;
            public override void Commit() { }
            public override void Rollback() { }
            public override Task RollbackAsync(CancellationToken cancellationToken = default) { RollbackAsyncCalls++; return Task.CompletedTask; }
            public override Task SaveAsync(string savepointName, CancellationToken cancellationToken = default) => Task.CompletedTask;
        }
    }
}
