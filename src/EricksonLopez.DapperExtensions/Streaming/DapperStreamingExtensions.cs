// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using EricksonLopez.DapperExtensions.MultiMap;
using EricksonLopez.SqlBuilder.Abstractions;

namespace EricksonLopez.DapperExtensions.Streaming;

/// <summary>
/// Provides unbuffered, memory-efficient streaming extensions for Dapper queries returning <see cref="IAsyncEnumerable{T}"/>.
/// </summary>
/// <remarks>
/// <para>
/// <c>Memory Profile O(1) for the streaming operation:</c> Standard Dapper <c>QueryAsync&lt;T&gt;</c> buffers the entire result set into an in-memory list
/// before returning. For large datasets (10K+ rows), this causes high LOH allocations and GC Gen 2 pressure.
/// These extension methods stream rows one-by-one off the wire, keeping the streaming operation itself at O(1) memory.
/// Note: if the caller accumulates results in a <c>List&lt;T&gt;</c> or similar collection, overall memory usage becomes O(N).
/// </para>
/// <para>
/// When <c>T</c> is decorated with <c>[SqlEntity]</c> (or implements <see cref="IDataReaderMapper{T}"/>)
/// or an explicit <c>rowParser</c> delegate is supplied, rows are hydrated without runtime reflection or IL generation.
/// Otherwise, streaming falls back to Dapper's <c>GetRowParser&lt;T&gt;()</c>.
/// </para>
/// </remarks>
public static class DapperStreamingExtensions
{
    private const DynamicallyAccessedMemberTypes _entityMemberTypes =
        DynamicallyAccessedMemberTypes.PublicMethods |
        DynamicallyAccessedMemberTypes.PublicProperties |
        DynamicallyAccessedMemberTypes.PublicFields |
        DynamicallyAccessedMemberTypes.PublicConstructors |
        DynamicallyAccessedMemberTypes.PublicParameterlessConstructor;

    /// <summary>
    /// Streams rows one-by-one from the database connection without buffering the full result set into memory.
    /// </summary>
    /// <typeparam name="T">The entity or projected type.</typeparam>
    /// <param name="connection">The database connection. Must be open or capable of being opened.</param>
    /// <param name="sql">The SQL query text.</param>
    /// <param name="param">Optional query parameters.</param>
    /// <param name="transaction">Optional active database transaction.</param>
    /// <param name="commandTimeout">Optional command timeout in seconds.</param>
    /// <param name="commandType">Optional command type (Text, StoredProcedure, TableDirect).</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>An asynchronous stream of <typeparamref name="T"/> entities.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="sql"/> is <see langword="null"/>.</exception>
    [OverloadResolutionPriority(1)]
    public static IAsyncEnumerable<T> StreamAsync<[DynamicallyAccessedMembers(_entityMemberTypes)] T>(
        this IDbConnection connection,
        string sql,
        object? param = null,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CommandType? commandType = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sql);

        var command = new CommandDefinition(
            commandText: sql,
            parameters: param,
            transaction: transaction,
            commandTimeout: commandTimeout,
            commandType: commandType,
            flags: CommandFlags.None,
            cancellationToken: cancellationToken);

        return CoreStreamAsync<T>(connection, command, customRowParser: null, cancellationToken);
    }

    /// <summary>
    /// Streams rows one-by-one from the database connection using a compiled <see cref="SqlResult"/> query without buffering the full result set.
    /// </summary>
    /// <typeparam name="T">The entity or projected type.</typeparam>
    /// <param name="connection">The database connection. Must be open or capable of being opened.</param>
    /// <param name="query">The compiled SQL query containing command text and parameters.</param>
    /// <param name="transaction">Optional active database transaction.</param>
    /// <param name="commandTimeout">Optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>An asynchronous stream of <typeparamref name="T"/> entities.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="query"/> is <see langword="null"/>.</exception>
    public static IAsyncEnumerable<T> StreamAsync<[DynamicallyAccessedMembers(_entityMemberTypes)] T>(
        this IDbConnection connection,
        SqlResult query,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(query);

        var command = new CommandDefinition(
            commandText: query.Sql,
            parameters: query.Parameters,
            transaction: transaction,
            commandTimeout: commandTimeout,
            commandType: CommandType.Text,
            flags: CommandFlags.None,
            cancellationToken: cancellationToken);

        return CoreStreamAsync<T>(connection, command, customRowParser: null, cancellationToken);
    }

    /// <summary>
    /// Streams rows one-by-one from the database connection using an explicit Native AOT-safe row parser delegate.
    /// </summary>
    /// <typeparam name="T">The entity or projected type.</typeparam>
    /// <param name="connection">The database connection. Must be open or capable of being opened.</param>
    /// <param name="sql">The SQL query text.</param>
    /// <param name="rowParser">The explicit row parser delegate invoked for each row in the <see cref="IDataReader"/>.</param>
    /// <param name="param">Optional query parameters.</param>
    /// <param name="transaction">Optional active database transaction.</param>
    /// <param name="commandTimeout">Optional command timeout in seconds.</param>
    /// <param name="commandType">Optional command type (Text, StoredProcedure, TableDirect).</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>An asynchronous stream of <typeparamref name="T"/> entities.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/>, <paramref name="sql"/>, or <paramref name="rowParser"/> is <see langword="null"/>.</exception>
    [OverloadResolutionPriority(1)]
    public static IAsyncEnumerable<T> StreamAsync<[DynamicallyAccessedMembers(_entityMemberTypes)] T>(
        this IDbConnection connection,
        string sql,
        Func<IDataReader, T> rowParser,
        object? param = null,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CommandType? commandType = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(sql);
        ArgumentNullException.ThrowIfNull(rowParser);

        var command = new CommandDefinition(
            commandText: sql,
            parameters: param,
            transaction: transaction,
            commandTimeout: commandTimeout,
            commandType: commandType,
            flags: CommandFlags.None,
            cancellationToken: cancellationToken);

        return CoreStreamAsync<T>(connection, command, rowParser, cancellationToken);
    }

    /// <summary>
    /// Streams rows one-by-one from the database connection using a <see cref="CommandDefinition"/> with unbuffered execution.
    /// </summary>
    /// <typeparam name="T">The entity or projected type.</typeparam>
    /// <param name="connection">The database connection.</param>
    /// <param name="command">The command definition specifying query parameters, timeout, and cancellation token.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>An asynchronous stream of <typeparamref name="T"/> entities.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is <see langword="null"/>.</exception>
    public static IAsyncEnumerable<T> StreamAsync<[DynamicallyAccessedMembers(_entityMemberTypes)] T>(
        this IDbConnection connection,
        CommandDefinition command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);

        return CoreStreamAsync<T>(connection, command, customRowParser: null, cancellationToken);
    }

    private static async IAsyncEnumerable<T> CoreStreamAsync<[DynamicallyAccessedMembers(_entityMemberTypes)] T>(
        IDbConnection connection,
        CommandDefinition command,
        Func<IDataReader, T>? customRowParser,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var linkedCts = cancellationToken.CanBeCanceled &&
                              command.CancellationToken.CanBeCanceled &&
                              cancellationToken != command.CancellationToken
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, command.CancellationToken)
            : null;

        var effectiveToken = linkedCts?.Token
            ?? (cancellationToken.CanBeCanceled ? cancellationToken : command.CancellationToken);

        bool openedByUs = false;
        try
        {
            var initialState = connection.State;
            if (initialState == ConnectionState.Broken)
            {
                if (connection is DbConnection brokenDbConn)
                {
                    await brokenDbConn.CloseAsync().ConfigureAwait(false);
                }
                else
                {
                    connection.Close();
                }

                initialState = ConnectionState.Closed;
            }

            if (initialState != ConnectionState.Open)
            {
                if (connection is DbConnection dbConn)
                {
                    await dbConn.OpenAsync(effectiveToken).ConfigureAwait(false);
                }
                else
                {
                    effectiveToken.ThrowIfCancellationRequested();
                    connection.Open();
                }

                openedByUs = true;
            }

            var unbufferedCommand = new CommandDefinition(
                commandText: command.CommandText,
                parameters: command.Parameters,
                transaction: command.Transaction,
                commandTimeout: command.CommandTimeout,
                commandType: command.CommandType,
                flags: CommandFlags.None,
                cancellationToken: effectiveToken);

            var reader = await connection.ExecuteReaderAsync(unbufferedCommand).ConfigureAwait(false);
            var aotParser = customRowParser is null ? MultiMapParserCache<T>.Parser : null;

            if (reader is DbDataReader dbReader)
            {
                await using (dbReader.ConfigureAwait(false))
                {
                    var rowParser = customRowParser
                        ?? (aotParser is not null ? (r => (T)aotParser(r)) : reader.GetRowParser<T>());

                    while (await dbReader.ReadAsync(effectiveToken).ConfigureAwait(false))
                    {
                        yield return rowParser(reader);
                    }
                }
            }
            else
            {
                using (reader)
                {
                    var rowParser = customRowParser
                        ?? (aotParser is not null ? (r => (T)aotParser(r)) : reader.GetRowParser<T>());

                    while (reader.Read())
                    {
                        effectiveToken.ThrowIfCancellationRequested();
                        yield return rowParser(reader);
                    }
                }
            }
        }
        finally
        {
            if (openedByUs && connection.State != ConnectionState.Closed)
            {
                if (connection is DbConnection dbConn)
                {
                    await dbConn.CloseAsync().ConfigureAwait(false);
                }
                else
                {
                    connection.Close();
                }
            }
        }
    }
}
