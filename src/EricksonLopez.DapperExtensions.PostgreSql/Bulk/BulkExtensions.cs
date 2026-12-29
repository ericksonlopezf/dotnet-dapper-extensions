// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;

namespace EricksonLopez.DapperExtensions.PostgreSql.Bulk;

/// <summary>
/// Provides extension methods for bulk INSERT, UPSERT, UPDATE, and DELETE operations using PostgreSQL UNNEST.
/// </summary>
public static class BulkExtensions
{
    /// <summary>
    /// Executes a bulk INSERT statement using PostgreSQL UNNEST array parameters.
    /// </summary>
    /// <param name="connection">The database connection to execute the command on.</param>
    /// <param name="sql">The SQL INSERT...SELECT FROM UNNEST(...) statement.</param>
    /// <param name="parameters">The array parameters built with <see cref="BulkParameters{T}"/>.</param>
    /// <param name="transaction">The optional transaction to execute within.</param>
    /// <param name="commandTimeout">The optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>A task representing the asynchronous operation. The task result contains the number of rows affected.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="parameters"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="sql"/> is empty or whitespace, or <paramref name="parameters"/> contains null elements or mismatched UNNEST array lengths.</exception>
    public static async Task<int> BulkInsertAsync(
        this DbConnection connection,
        string sql,
        NpgsqlParameter[] parameters,
        DbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        ArgumentNullException.ThrowIfNull(parameters);

        if (parameters.Length == 0)
        {
            return 0;
        }

        int? expectedArrayLength = null;
        for (int i = 0; i < parameters.Length; i++)
        {
            var param = parameters[i];
            if (param is null)
            {
                throw new ArgumentException($"Parameter at index {i} cannot be null.", nameof(parameters));
            }

            bool isUnnestArray = (param.NpgsqlDbType & NpgsqlDbType.Array) != 0 ||
                                 (param.Value is Array && param.Value is not byte[]);
            if (isUnnestArray && param.Value is Array arr)
            {
                if (expectedArrayLength is null)
                {
                    expectedArrayLength = arr.Length;
                }
                else if (arr.Length != expectedArrayLength.Value)
                {
                    throw new ArgumentException(
                        $"All UNNEST array parameters must have identical length to prevent silent NULL padding. Expected {expectedArrayLength.Value}, but parameter '{param.ParameterName}' had length {arr.Length}.",
                        nameof(parameters));
                }
            }
        }

        if (expectedArrayLength == 0)
        {
            return 0;
        }

        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        if (commandTimeout.HasValue)
        {
            command.CommandTimeout = commandTimeout.Value;
        }
        else if (command.CommandTimeout == 0 && connection is not NpgsqlConnection)
        {
            command.CommandTimeout = 30;
        }

        if (transaction is not null)
        {
            command.Transaction = transaction;
        }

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
            command.Parameters.AddRange(parameters);

            if (wasClosed)
            {
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
                openedByUs = true;
            }

            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            command.Parameters.Clear();
            if (openedByUs)
            {
                await connection.CloseAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Executes a bulk INSERT ... ON CONFLICT DO UPDATE (upsert) statement using PostgreSQL UNNEST array parameters.
    /// </summary>
    /// <param name="connection">The database connection to execute the command on.</param>
    /// <param name="sql">The SQL INSERT...SELECT FROM UNNEST(...) ON CONFLICT statement.</param>
    /// <param name="parameters">The array parameters built with <see cref="BulkParameters{T}"/>.</param>
    /// <param name="transaction">The optional transaction to execute within.</param>
    /// <param name="commandTimeout">The optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>A task representing the asynchronous operation. The task result contains the number of rows affected.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="parameters"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="sql"/> is empty or whitespace, or <paramref name="parameters"/> contains null elements or mismatched UNNEST array lengths.</exception>
    public static Task<int> BulkUpsertAsync(
        this DbConnection connection,
        string sql,
        NpgsqlParameter[] parameters,
        DbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
        => connection.BulkInsertAsync(sql, parameters, transaction, commandTimeout, cancellationToken);

    /// <summary>
    /// Executes a bulk DELETE statement using PostgreSQL UNNEST array parameters.
    /// </summary>
    /// <param name="connection">The database connection to execute the command on.</param>
    /// <param name="sql">The SQL DELETE statement referencing UNNEST array parameters.</param>
    /// <param name="parameters">The array parameters built with <see cref="BulkParameters{T}"/>.</param>
    /// <param name="transaction">The optional transaction to execute within.</param>
    /// <param name="commandTimeout">The optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>A task representing the asynchronous operation. The task result contains the number of rows affected.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="parameters"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="sql"/> is empty or whitespace, or <paramref name="parameters"/> contains null elements or mismatched UNNEST array lengths.</exception>
    public static Task<int> BulkDeleteAsync(
        this DbConnection connection,
        string sql,
        NpgsqlParameter[] parameters,
        DbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
        => connection.BulkInsertAsync(sql, parameters, transaction, commandTimeout, cancellationToken);

    /// <summary>
    /// Executes a bulk UPDATE statement using PostgreSQL UNNEST array parameters.
    /// </summary>
    /// <param name="connection">The database connection to execute the command on.</param>
    /// <param name="sql">The SQL UPDATE...FROM UNNEST(...) statement.</param>
    /// <param name="parameters">The array parameters built with <see cref="BulkParameters{T}"/>.</param>
    /// <param name="transaction">The optional transaction to execute within.</param>
    /// <param name="commandTimeout">The optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>A task representing the asynchronous operation. The task result contains the number of rows affected.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="parameters"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="sql"/> is empty or whitespace, or <paramref name="parameters"/> contains null elements or mismatched UNNEST array lengths.</exception>
    public static Task<int> BulkUpdateAsync(
        this DbConnection connection,
        string sql,
        NpgsqlParameter[] parameters,
        DbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
        => connection.BulkInsertAsync(sql, parameters, transaction, commandTimeout, cancellationToken);
}
