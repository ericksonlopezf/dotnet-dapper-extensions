// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Oracle.ManagedDataAccess.Client;
namespace EricksonLopez.DapperExtensions.Oracle.Bulk;

/// <summary>
/// Provides extension methods for bulk INSERT, UPSERT, UPDATE, and DELETE operations on Oracle Database connections.
/// </summary>
public static class BulkExtensions
{
    internal static readonly ConditionalWeakTable<DynamicParameters, IReadOnlyList<(string Sql, DynamicParameters Parameters)>> BatchedParametersRegistry = new();

    /// <summary>
    /// Executes a bulk INSERT statement using a configured <see cref="BulkBuilder{T}"/>, automatically chunking into safe parameter-bounded batches inside an atomic transaction when needed.
    /// </summary>
    /// <typeparam name="T">The entity type being inserted.</typeparam>
    /// <param name="connection">The Oracle Database connection on which to execute the bulk insert.</param>
    /// <param name="builder">The configured bulk builder defining the table, columns, and items.</param>
    /// <param name="transaction">An optional active transaction within which to execute all batches.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds per batch.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains the total number of affected rows.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="builder"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="builder"/> has no table name or column mappings configured.</exception>
    public static Task<int> BulkInsertAsync<T>(
        this IDbConnection connection,
        BulkBuilder<T> builder,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(builder);

        var batches = builder.BuildBatches();
        if (batches.Count == 0)
        {
            return Task.FromResult(0);
        }

        return ExecuteBatchesAsync(connection, batches, callerModifiedFirstSql: null, transaction, commandTimeout, cancellationToken);
    }

    /// <summary>
    /// Executes a bulk INSERT statement using pre-built SQL and parameters.
    /// Returns <c>0</c> without executing a database command when <paramref name="sql"/> is empty/whitespace or <paramref name="parameters"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="connection">The Oracle Database connection on which to execute the bulk insert.</param>
    /// <param name="sql">The pre-built SQL statement to execute.</param>
    /// <param name="parameters">The bound <see cref="DynamicParameters"/> payload, or <see langword="null"/> to skip execution.</param>
    /// <param name="transaction">An optional active transaction within which to execute the command.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains the total number of affected rows.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is <see langword="null"/>.</exception>
    public static async Task<int> BulkInsertAsync(
        this IDbConnection connection,
        string? sql,
        DynamicParameters? parameters,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);

        if (string.IsNullOrWhiteSpace(sql) || parameters is null)
        {
            return 0;
        }

        if (connection is OracleConnection oracleConn && !oracleConn.BindByName)
        {
            oracleConn.BindByName = true;
        }
        if (BatchedParametersRegistry.TryGetValue(parameters, out var batches))
        {
            return await ExecuteBatchesAsync(connection, batches, sql, transaction, commandTimeout, cancellationToken).ConfigureAwait(false);
        }

        var command = new CommandDefinition(
            sql,
            parameters,
            transaction,
            commandTimeout,
            CommandType.Text,
            CommandFlags.None,
            cancellationToken);

        return await connection.ExecuteAsync(command).ConfigureAwait(false);
    }

    /// <summary>
    /// Executes a bulk UPSERT statement using pre-built SQL and parameters (propagating prefix/suffix UPSERT clauses across all registered batches).
    /// Returns <c>0</c> when <paramref name="sql"/> is empty/whitespace or <paramref name="parameters"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="connection">The Oracle Database connection on which to execute the bulk upsert.</param>
    /// <param name="sql">The pre-built SQL statement to execute.</param>
    /// <param name="parameters">The bound <see cref="DynamicParameters"/> payload, or <see langword="null"/> to skip execution.</param>
    /// <param name="transaction">An optional active transaction within which to execute the command.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains the total number of affected rows.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is <see langword="null"/>.</exception>
    public static Task<int> BulkUpsertAsync(
        this IDbConnection connection,
        string? sql,
        DynamicParameters? parameters,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
        => connection.BulkInsertAsync(sql, parameters, transaction, commandTimeout, cancellationToken);

    /// <summary>
    /// Executes a bulk DELETE statement using pre-built SQL and parameters.
    /// Returns <c>0</c> when <paramref name="sql"/> is empty/whitespace or <paramref name="parameters"/> is <see langword="null"/> (pass <c>new DynamicParameters()</c> for parameterless SQL).
    /// </summary>
    /// <param name="connection">The Oracle Database connection on which to execute the bulk delete.</param>
    /// <param name="sql">The pre-built SQL statement to execute.</param>
    /// <param name="parameters">The bound <see cref="DynamicParameters"/> payload, or <see langword="null"/> to skip execution.</param>
    /// <param name="transaction">An optional active transaction within which to execute the command.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains the total number of affected rows.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is <see langword="null"/>.</exception>
    public static Task<int> BulkDeleteAsync(
        this IDbConnection connection,
        string? sql,
        DynamicParameters? parameters,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
        => connection.BulkInsertAsync(sql, parameters, transaction, commandTimeout, cancellationToken);

    /// <summary>
    /// Executes a bulk UPDATE statement using pre-built SQL and parameters.
    /// Returns <c>0</c> when <paramref name="sql"/> is empty/whitespace or <paramref name="parameters"/> is <see langword="null"/> (pass <c>new DynamicParameters()</c> for parameterless SQL).
    /// </summary>
    /// <param name="connection">The Oracle Database connection on which to execute the bulk update.</param>
    /// <param name="sql">The pre-built SQL statement to execute.</param>
    /// <param name="parameters">The bound <see cref="DynamicParameters"/> payload, or <see langword="null"/> to skip execution.</param>
    /// <param name="transaction">An optional active transaction within which to execute the command.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains the total number of affected rows.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is <see langword="null"/>.</exception>
    public static Task<int> BulkUpdateAsync(
        this IDbConnection connection,
        string? sql,
        DynamicParameters? parameters,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
        => connection.BulkInsertAsync(sql, parameters, transaction, commandTimeout, cancellationToken);

    private static async Task<int> ExecuteBatchesAsync(
        IDbConnection connection,
        IReadOnlyList<(string Sql, DynamicParameters Parameters)> batches,
        string? callerModifiedFirstSql,
        IDbTransaction? transaction,
        int? commandTimeout,
        CancellationToken cancellationToken)
    {
        if (connection is OracleConnection oracleConn && !oracleConn.BindByName)
        {
            oracleConn.BindByName = true;
        }
        (string Prefix, string OldVerb, string Suffix)? rewrite = null;
        if (callerModifiedFirstSql is not null &&
            !string.Equals(callerModifiedFirstSql, batches[0].Sql, StringComparison.Ordinal))
        {
            rewrite = ExtractBatchSqlRewrite(batches[0].Sql, callerModifiedFirstSql);
        }

        bool manageLocalTx = batches.Count > 1 && transaction is null && connection is DbConnection;
        bool openedByUs = false;
        DbTransaction? localTx = null;

        if (manageLocalTx && connection is DbConnection dbConn)
        {
            var initialState = dbConn.State;
            if (initialState == ConnectionState.Broken)
            {
                await dbConn.CloseAsync().ConfigureAwait(false);
                initialState = ConnectionState.Closed;
            }

            if (initialState != ConnectionState.Open)
            {
                await dbConn.OpenAsync(cancellationToken).ConfigureAwait(false);
                openedByUs = true;
            }

            localTx = await dbConn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            var effectiveTx = transaction ?? localTx;
            int totalAffected = 0;

            for (int i = 0; i < batches.Count; i++)
            {
                var (batchSql, batchParams) = batches[i];
                var effectiveSql = rewrite.HasValue
                    ? ApplyBatchSqlRewrite(batchSql, rewrite.Value)
                    : batchSql;

                var batchCommand = new CommandDefinition(
                    effectiveSql,
                    batchParams,
                    effectiveTx,
                    commandTimeout,
                    CommandType.Text,
                    CommandFlags.None,
                    cancellationToken);
                totalAffected += await connection.ExecuteAsync(batchCommand).ConfigureAwait(false);
            }

            if (localTx is not null)
            {
                await localTx.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            return totalAffected;
        }
        catch
        {
            if (localTx is not null)
            {
                try
                {
                    await localTx.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception rollbackEx) when (rollbackEx is DbException or InvalidOperationException or ObjectDisposedException or TimeoutException)
                {
                    System.Diagnostics.Debug.WriteLine(rollbackEx.ToString());
                }
            }

            throw;
        }
        finally
        {
            if (localTx is not null)
            {
                await localTx.DisposeAsync().ConfigureAwait(false);
            }

            if (openedByUs && connection is DbConnection dbConnToClose)
            {
                await dbConnToClose.CloseAsync().ConfigureAwait(false);
            }
        }
    }

    private static (string Prefix, string OldVerb, string Suffix) ExtractBatchSqlRewrite(string originalBatch0Sql, string modifiedSql)
    {
        // Direct append (e.g. rawSql + " ON CONFLICT (...) DO UPDATE ..." or " ON DUPLICATE KEY UPDATE ...")
        int exactIdx = modifiedSql.IndexOf(originalBatch0Sql, StringComparison.Ordinal);
        if (exactIdx >= 0)
        {
            string prefix = modifiedSql[..exactIdx];
            string suffix = modifiedSql[(exactIdx + originalBatch0Sql.Length)..];
            return (prefix, string.Empty, suffix);
        }

        // Leading verb replacement (e.g. rawSql.Replace("INSERT ALL INTO ", "INSERT FIRST INTO ") or "INSERT /*+ APPEND */ ALL INTO ")
        const string insertInto = "INSERT ALL INTO ";
        if (originalBatch0Sql.StartsWith(insertInto, StringComparison.Ordinal))
        {
            string tail = originalBatch0Sql[insertInto.Length..];
            int tailIdx = modifiedSql.IndexOf(tail, StringComparison.Ordinal);
            if (tailIdx >= 0)
            {
                string newVerb = modifiedSql[..tailIdx];
                string suffix = modifiedSql[(tailIdx + tail.Length)..];
                return (newVerb, insertInto, suffix);
            }
        }

        throw new InvalidOperationException(
            "Custom SQL modifications on a multi-batch BulkBuilder.Build() result must preserve the generated column and VALUES structure (only verb replacements like 'INSERT OR REPLACE INTO' / 'INSERT IGNORE INTO' or trailing conflict clauses like 'ON CONFLICT' / 'ON DUPLICATE KEY UPDATE' are supported across batches). Use BulkBuilder.BuildBatches() for arbitrary per-batch SQL rewrites.");
    }

    private static string ApplyBatchSqlRewrite(string batchSql, (string Prefix, string OldVerb, string Suffix) rewrite)
    {
        if (rewrite.OldVerb.Length > 0 && batchSql.StartsWith(rewrite.OldVerb, StringComparison.Ordinal))
        {
            return string.Concat(rewrite.Prefix, batchSql.AsSpan(rewrite.OldVerb.Length), rewrite.Suffix);
        }

        return string.Concat(rewrite.Prefix, batchSql, rewrite.Suffix);
    }
}
