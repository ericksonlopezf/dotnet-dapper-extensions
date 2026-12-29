// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Xunit;

namespace EricksonLopez.DapperExtensions.Testing.Common;

public abstract class TransactionExtensionsTestsBase
{
    protected abstract Task ExecuteAsync(DbConnection connection, Func<DbTransaction, Task> operation, CancellationToken cancellationToken = default);
    protected abstract Task ExecuteWithIsolationAsync(DbConnection connection, Func<DbTransaction, CancellationToken, Task> operation, IsolationLevel isolationLevel, CancellationToken cancellationToken = default);
    protected abstract Task<TResult> ExecuteAsync<TResult>(DbConnection connection, Func<DbTransaction, Task<TResult>> operation, CancellationToken cancellationToken = default);
    protected abstract Task<TResult> ExecuteWithIsolationAsync<TResult>(DbConnection connection, Func<DbTransaction, CancellationToken, Task<TResult>> operation, IsolationLevel isolationLevel, CancellationToken cancellationToken = default);

    [Fact]
    public async Task ExecuteInTransactionAsync_WhenConnectionNull_ThrowsArgumentNullException()
    {
        DbConnection connection = null!;
        var act = async () => await ExecuteAsync(connection, async trx => await Task.Yield());
        await act.Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_WhenOperationNull_ThrowsArgumentNullException()
    {
        using var connection = new TestAdoConnection();
        Func<DbTransaction, Task> operation = null!;
        var act = async () => await ExecuteAsync(connection, operation);
        await act.Should().ThrowAsync<ArgumentNullException>().WithParameterName("operation");
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_WhenConnectionClosed_OpensCommitsAndCloses()
    {
        using var connection = new TestAdoConnection(initialState: ConnectionState.Closed);
        var cts = new CancellationTokenSource();
        DbTransaction? capturedTrx = null;

        await ExecuteAsync(connection, async trx =>
        {
            await Task.Yield();
            capturedTrx = trx;
        }, cts.Token);

        connection.Spy.WasOpenAsyncCalled.Should().BeTrue();
        connection.Spy.CloseCount.Should().Be(1);
        connection.Spy.LastTransaction.Should().NotBeNull();
        connection.Spy.LastTransaction!.WasCommitAsyncCalled.Should().BeTrue();
        capturedTrx.Should().BeSameAs(connection.Spy.LastTransaction);
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_WhenConnectionOpen_DoesNotOpenOrClose()
    {
        using var connection = new TestAdoConnection(initialState: ConnectionState.Open);

        await ExecuteAsync(connection, async trx => await Task.Yield());

        connection.Spy.WasOpenAsyncCalled.Should().BeFalse();
        connection.Spy.CloseCount.Should().Be(0);
        connection.Spy.LastTransaction.Should().NotBeNull();
        connection.Spy.LastTransaction!.WasCommitAsyncCalled.Should().BeTrue();
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_WhenOperationThrows_RollsBackClosesAndRethrows()
    {
        using var connection = new TestAdoConnection(initialState: ConnectionState.Closed);

        var act = async () => await ExecuteAsync(connection, async trx =>
        {
            await Task.Yield();
            throw new InvalidOperationException("Operation failure");
        });

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("Operation failure");
        connection.Spy.LastTransaction.Should().NotBeNull();
        connection.Spy.LastTransaction!.WasRollbackAsyncCalled.Should().BeTrue();
        connection.Spy.LastTransaction!.WasCommitAsyncCalled.Should().BeFalse();
        connection.Spy.CloseCount.Should().Be(1);
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_WhenOperationThrows_WhenConnectionOpen_RollsBackAndRethrows()
    {
        using var connection = new TestAdoConnection(initialState: ConnectionState.Open);

        var act = async () => await ExecuteAsync(connection, async trx =>
        {
            await Task.Yield();
            throw new InvalidOperationException("Operation failure");
        });

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("Operation failure");
        connection.Spy.WasOpenAsyncCalled.Should().BeFalse();
        connection.Spy.CloseCount.Should().Be(0);
        connection.Spy.LastTransaction.Should().NotBeNull();
        connection.Spy.LastTransaction!.WasRollbackAsyncCalled.Should().BeTrue();
    }

    [Fact]
    public async Task ExecuteInTransactionAsyncGeneric_WhenConnectionNull_ThrowsArgumentNullException()
    {
        DbConnection connection = null!;
        var act = async () => await ExecuteAsync<int>(connection, async trx =>
        {
            await Task.Yield();
            return 1;
        });
        await act.Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");
    }

    [Fact]
    public async Task ExecuteInTransactionAsyncGeneric_WhenOperationNull_ThrowsArgumentNullException()
    {
        using var connection = new TestAdoConnection();
        Func<DbTransaction, Task<int>> operation = null!;
        var act = async () => await ExecuteAsync(connection, operation);
        await act.Should().ThrowAsync<ArgumentNullException>().WithParameterName("operation");
    }

    [Fact]
    public async Task ExecuteInTransactionAsyncGeneric_WhenConnectionClosed_OpensCommitsReturnsAndCloses()
    {
        using var connection = new TestAdoConnection(initialState: ConnectionState.Closed);
        var cts = new CancellationTokenSource();

        var result = await ExecuteAsync(connection, async trx =>
        {
            await Task.Yield();
            return "SUCCESS";
        }, cts.Token);

        result.Should().Be("SUCCESS");
        connection.Spy.WasOpenAsyncCalled.Should().BeTrue();
        connection.Spy.CloseCount.Should().Be(1);
        connection.Spy.LastTransaction.Should().NotBeNull();
        connection.Spy.LastTransaction!.WasCommitAsyncCalled.Should().BeTrue();
    }

    [Fact]
    public async Task ExecuteInTransactionAsyncGeneric_WhenConnectionOpen_DoesNotOpenOrClose()
    {
        using var connection = new TestAdoConnection(initialState: ConnectionState.Open);

        var result = await ExecuteAsync(connection, async trx =>
        {
            await Task.Yield();
            return 99;
        });

        result.Should().Be(99);
        connection.Spy.WasOpenAsyncCalled.Should().BeFalse();
        connection.Spy.CloseCount.Should().Be(0);
        connection.Spy.LastTransaction.Should().NotBeNull();
        connection.Spy.LastTransaction!.WasCommitAsyncCalled.Should().BeTrue();
    }

    [Fact]
    public async Task ExecuteInTransactionAsyncGeneric_WhenOperationThrows_RollsBackClosesAndRethrows()
    {
        using var connection = new TestAdoConnection(initialState: ConnectionState.Closed);

        var act = async () => await ExecuteAsync<int>(connection, async trx =>
        {
            await Task.Yield();
            throw new ArgumentOutOfRangeException("error");
        });

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
        connection.Spy.LastTransaction.Should().NotBeNull();
        connection.Spy.LastTransaction!.WasRollbackAsyncCalled.Should().BeTrue();
        connection.Spy.CloseCount.Should().Be(1);
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_WithResult_ShouldThrowIfRollbackFails()
    {
        using var connection = new TestAdoConnection(initialState: ConnectionState.Open);
        connection.TransactionFactory = (conn, iso) =>
        {
            var tx = new TestAdoTransaction(conn, iso);
            tx.OnRollbackAsync = ct => Task.FromException(new Exception("Rollback failed"));
            return tx;
        };

        var cts = new CancellationTokenSource();
        var act = async () => await ExecuteAsync<int>(connection, async trx =>
        {
            await Task.Yield();
            throw new InvalidOperationException("Test exception");
        }, cts.Token);

        await act.Should().ThrowAsync<Exception>().WithMessage("Rollback failed");
        connection.Spy.WasOpenAsyncCalled.Should().BeFalse();
        connection.Spy.LastTransaction.Should().NotBeNull();
        connection.Spy.LastTransaction!.WasRollbackAsyncCalled.Should().BeTrue();
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_WhenCallerTokenCanceledInsideOperation_RollsBackWithNonCanceledTokenAndPreservesException()
    {
        using var connection = new TestAdoConnection(initialState: ConnectionState.Closed);
        CancellationToken capturedRollbackToken = default;
        connection.TransactionFactory = (conn, iso) =>
        {
            var tx = new TestAdoTransaction(conn, iso);
            tx.OnRollbackAsync = ct =>
            {
                capturedRollbackToken = ct;
                ct.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            };
            return tx;
        };

        using var cts = new CancellationTokenSource();
        var act = async () => await ExecuteAsync(connection, async _ =>
        {
            await Task.Yield();
            await cts.CancelAsync();
            throw new InvalidOperationException("Domain failure after cancellation");
        }, cts.Token);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("Domain failure after cancellation");
        capturedRollbackToken.CanBeCanceled.Should().BeFalse();
        connection.Spy.LastTransaction!.WasRollbackAsyncCalled.Should().BeTrue();
        connection.Spy.CloseCount.Should().Be(1);
    }

    [Fact]
    public async Task ExecuteInTransactionAsync_WhenBeginTransactionThrowsAfterOpen_ClosesConnectionInFinally()
    {
        using var connection = new TestAdoConnection(initialState: ConnectionState.Closed);
        connection.TransactionFactory = (_, _) => throw new InvalidOperationException("BeginTransaction failed");

        var act = async () => await ExecuteAsync(connection, _ => Task.CompletedTask);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("BeginTransaction failed");
        connection.Spy.WasOpenAsyncCalled.Should().BeTrue();
        connection.Spy.CloseCount.Should().Be(1);
    }

    [Fact]
    public async Task ExecuteInTransactionAsyncWithIsolation_GuardsBrokenStateCommitRollbackAndDataAttachment_WorkAsContracted()
    {
        // 1. Null guards on IsolationLevel Action & Func<TResult> overloads
        DbConnection nullConn = null!;
        await ((Func<Task>)(() => ExecuteWithIsolationAsync(nullConn, (_, _) => Task.CompletedTask, IsolationLevel.Serializable)))
            .Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");
        await ((Func<Task>)(() => ExecuteWithIsolationAsync<int>(nullConn, (_, _) => Task.FromResult(1), IsolationLevel.Serializable)))
            .Should().ThrowAsync<ArgumentNullException>().WithParameterName("connection");

        using var conn = new TestAdoConnection(initialState: ConnectionState.Broken);
        await ((Func<Task>)(() => ExecuteWithIsolationAsync(conn, null!, IsolationLevel.Serializable)))
            .Should().ThrowAsync<ArgumentNullException>().WithParameterName("operation");
        await ((Func<Task>)(() => ExecuteWithIsolationAsync<int>(conn, null!, IsolationLevel.Serializable)))
            .Should().ThrowAsync<ArgumentNullException>().WithParameterName("operation");

        // 2. Broken state closes before opening + applies explicit IsolationLevel for Action & Func<TResult>
        await ExecuteWithIsolationAsync(conn, (_, _) => Task.CompletedTask, IsolationLevel.Serializable);
        conn.Spy.CloseCount.Should().Be(2); // 1 from Broken CloseAsync + 1 from finally CloseAsync
        conn.Spy.WasOpenAsyncCalled.Should().BeTrue();
        conn.Spy.LastTransaction!.IsolationLevel.Should().Be(IsolationLevel.Serializable);
        conn.Spy.LastTransaction.WasCommitAsyncCalled.Should().BeTrue();

        conn.SetState(ConnectionState.Broken);
        var val = await ExecuteWithIsolationAsync(conn, (_, _) => Task.FromResult(77), IsolationLevel.RepeatableRead);
        val.Should().Be(77);
        conn.Spy.LastTransaction!.IsolationLevel.Should().Be(IsolationLevel.RepeatableRead);

        // 3. Commit failure rolls back cleanly + masks neither commit exception when rollback throws (both Action & Func<TResult>)
        using var commitConn = new TestAdoConnection(initialState: ConnectionState.Open);
        commitConn.TransactionFactory = (c, iso) =>
        {
            var tx = new TestAdoTransaction(c, iso);
            tx.OnCommit = () => throw new InvalidOperationException("Commit dropped");
            return tx;
        };
        await ((Func<Task>)(() => ExecuteAsync(commitConn, _ => Task.CompletedTask)))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Commit dropped");
        commitConn.Spy.LastTransaction!.WasRollbackAsyncCalled.Should().BeTrue();

        commitConn.TransactionFactory = (c, iso) =>
        {
            var tx = new TestAdoTransaction(c, iso);
            tx.OnCommit = () => throw new InvalidOperationException("Commit dropped generic");
            tx.OnRollback = () => throw new TimeoutException("Rollback masked attempt");
            return tx;
        };
        await ((Func<Task>)(() => ExecuteAsync<int>(commitConn, _ => Task.FromResult(1))))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Commit dropped generic");

        // 4. Operation + Rollback failure attaches Data["RollbackException"] & preserves primary InnerException
        var rbEx = new TimeoutException("Rollback boom");
        var primaryEx = new InvalidOperationException("Op boom");
        commitConn.TransactionFactory = (c, iso) =>
        {
            var tx = new TestAdoTransaction(c, iso);
            tx.OnRollbackAsync = _ => Task.FromException(rbEx);
            return tx;
        };
        var caughtAction = (await ((Func<Task>)(() => ExecuteAsync(commitConn, _ => Task.FromException(primaryEx))))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Rollback boom")).Which;
        caughtAction.InnerException.Should().BeSameAs(primaryEx);
        caughtAction.Data["RollbackException"].Should().BeSameAs(rbEx);

        var caughtFunc = (await ((Func<Task>)(() => ExecuteAsync<int>(commitConn, _ => Task.FromException<int>(primaryEx))))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Rollback boom")).Which;
        caughtFunc.InnerException.Should().BeSameAs(primaryEx);
        caughtFunc.Data["RollbackException"].Should().BeSameAs(rbEx);
    }
}
