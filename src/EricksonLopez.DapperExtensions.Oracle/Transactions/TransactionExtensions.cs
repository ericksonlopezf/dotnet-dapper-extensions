// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

namespace EricksonLopez.DapperExtensions.Oracle.Transactions;

/// <summary>
/// Provides extension methods for executing operations within an Oracle Database transaction scope.
/// </summary>
public static class TransactionExtensions
{
    /// <summary>
    /// Executes an asynchronous operation within a newly opened transaction, committing automatically on success and rolling back on failure.
    /// </summary>
    /// <param name="connection">The database connection on which to open the transaction.</param>
    /// <param name="operation">The asynchronous callback to execute within the transaction.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous transactional operation.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="operation"/> is <see langword="null"/>.</exception>
    public static Task ExecuteInTransactionAsync(
        this DbConnection connection,
        Func<DbTransaction, Task> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(operation);

        return ExecuteInTransactionCoreAsync(
            connection,
            (tx, _) => operation(tx),
            isolationLevel: null,
            cancellationToken);
    }

    /// <summary>
    /// Executes an asynchronous operation within a newly opened transaction using an explicit <see cref="IsolationLevel"/>.
    /// </summary>
    /// <param name="connection">The database connection on which to open the transaction.</param>
    /// <param name="operation">The asynchronous callback to execute within the transaction.</param>
    /// <param name="isolationLevel">The transaction isolation level to request from the database.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous transactional operation.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="operation"/> is <see langword="null"/>.</exception>
    public static Task ExecuteInTransactionAsync(
        this DbConnection connection,
        Func<DbTransaction, CancellationToken, Task> operation,
        IsolationLevel isolationLevel,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(operation);

        return ExecuteInTransactionCoreAsync(
            connection,
            operation,
            isolationLevel,
            cancellationToken);
    }

    /// <summary>
    /// Executes an asynchronous operation returning a result within a newly opened transaction, committing on success and rolling back on failure.
    /// </summary>
    /// <typeparam name="TResult">The result type produced by <paramref name="operation"/>.</typeparam>
    /// <param name="connection">The database connection on which to open the transaction.</param>
    /// <param name="operation">The asynchronous callback returning a result within the transaction.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains the value produced by <paramref name="operation"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="operation"/> is <see langword="null"/>.</exception>
    public static Task<TResult> ExecuteInTransactionAsync<TResult>(
        this DbConnection connection,
        Func<DbTransaction, Task<TResult>> operation,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(operation);

        return ExecuteInTransactionCoreAsync(
            connection,
            (tx, _) => operation(tx),
            isolationLevel: null,
            cancellationToken);
    }

    /// <summary>
    /// Executes an asynchronous operation returning a result within a newly opened transaction using an explicit <see cref="IsolationLevel"/>.
    /// </summary>
    /// <typeparam name="TResult">The result type produced by <paramref name="operation"/>.</typeparam>
    /// <param name="connection">The database connection on which to open the transaction.</param>
    /// <param name="operation">The asynchronous callback returning a result within the transaction.</param>
    /// <param name="isolationLevel">The transaction isolation level to request from the database.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains the value produced by <paramref name="operation"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="operation"/> is <see langword="null"/>.</exception>
    public static Task<TResult> ExecuteInTransactionAsync<TResult>(
        this DbConnection connection,
        Func<DbTransaction, CancellationToken, Task<TResult>> operation,
        IsolationLevel isolationLevel,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(operation);

        return ExecuteInTransactionCoreAsync(
            connection,
            operation,
            isolationLevel,
            cancellationToken);
    }

    private static async Task ExecuteInTransactionCoreAsync(
        DbConnection connection,
        Func<DbTransaction, CancellationToken, Task> operation,
        IsolationLevel? isolationLevel,
        CancellationToken cancellationToken)
    {
        var initialState = connection.State;
        if (initialState == ConnectionState.Broken)
        {
            await connection.CloseAsync().ConfigureAwait(false);
            initialState = ConnectionState.Closed;
        }

        bool wasClosed = initialState != ConnectionState.Open;
        bool openedByUs = false;
        try
        {
            if (wasClosed)
            {
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
                openedByUs = true;
            }

            var transaction = isolationLevel.HasValue
                ? await connection.BeginTransactionAsync(isolationLevel.Value, cancellationToken).ConfigureAwait(false)
                : await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                bool operationSucceeded = false;
                try
                {
                    await operation(transaction, cancellationToken).ConfigureAwait(false);
                    operationSucceeded = true;
                }
                catch (Exception primaryEx)
                {
                    try
                    {
                        await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception rollbackEx)
                    {
                        var combined = new InvalidOperationException(rollbackEx.Message, primaryEx);
                        combined.Data["RollbackException"] = rollbackEx;
                        throw combined;
                    }

                    throw;
                }

                if (operationSucceeded)
                {
                    try
                    {
                        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch
                    {
                        try
                        {
                            await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                        }
                        catch
                        {
                            // Preserve the commit ambiguity / failure exception without masking it with post-commit rollback errors.
                        }

                        throw;
                    }
                }
            }
            finally
            {
                await transaction.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            if (openedByUs)
            {
                await connection.CloseAsync().ConfigureAwait(false);
            }
        }
    }

    private static async Task<TResult> ExecuteInTransactionCoreAsync<TResult>(
        DbConnection connection,
        Func<DbTransaction, CancellationToken, Task<TResult>> operation,
        IsolationLevel? isolationLevel,
        CancellationToken cancellationToken)
    {
        var initialState = connection.State;
        if (initialState == ConnectionState.Broken)
        {
            await connection.CloseAsync().ConfigureAwait(false);
            initialState = ConnectionState.Closed;
        }

        bool wasClosed = initialState != ConnectionState.Open;
        bool openedByUs = false;
        try
        {
            if (wasClosed)
            {
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
                openedByUs = true;
            }

            var transaction = isolationLevel.HasValue
                ? await connection.BeginTransactionAsync(isolationLevel.Value, cancellationToken).ConfigureAwait(false)
                : await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                TResult result;
                try
                {
                    result = await operation(transaction, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception primaryEx)
                {
                    try
                    {
                        await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (Exception rollbackEx)
                    {
                        var combined = new InvalidOperationException(rollbackEx.Message, primaryEx);
                        combined.Data["RollbackException"] = rollbackEx;
                        throw combined;
                    }

                    throw;
                }

                try
                {
                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    try
                    {
                        await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                    catch
                    {
                        // Preserve the commit ambiguity / failure exception without masking it with post-commit rollback errors.
                    }

                    throw;
                }

                return result;
            }
            finally
            {
                await transaction.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            if (openedByUs)
            {
                await connection.CloseAsync().ConfigureAwait(false);
            }
        }
    }
}
