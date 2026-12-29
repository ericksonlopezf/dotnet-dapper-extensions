// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Data.Common;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.SqlClient;

namespace EricksonLopez.DapperExtensions.SqlServer.Bulk;

/// <summary>
/// Provides extension methods for bulk INSERT, UPDATE, and DELETE operations on SQL Server connections.
/// </summary>
public static class BulkExtensions
{
    private static readonly Regex _tsqlSegmentRegex = new(
        @"\A(?:[#@a-zA-Z_][a-zA-Z0-9_@#$]*|\[(?:[^\]]|\]\])+\]|""(?:[^""]|"""")+"")\z",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(250));

    /// <summary>
    /// Executes a high-throughput bulk INSERT into a SQL Server table using <see cref="SqlBulkCopy"/>.
    /// </summary>
    /// <param name="connection">The SQL Server database connection on which to write the bulk copy.</param>
    /// <param name="destinationTableName">The validated target SQL Server table identifier (1 to 3 dot-separated parts).</param>
    /// <param name="dataTable">The populated <see cref="DataTable"/> whose columns map by name to the destination table.</param>
    /// <param name="transaction">An optional active <see cref="SqlTransaction"/> within which to execute the bulk copy.</param>
    /// <param name="batchSize">The number of rows in each batch sent to the server, or <c>0</c> to send all rows in a single batch. Defaults to <c>0</c>.</param>
    /// <param name="bulkCopyTimeout">The time in seconds allowed for the bulk copy operation to complete before timing out, or <c>0</c> for no timeout. Defaults to <c>30</c>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains the number of rows copied.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="dataTable"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="destinationTableName"/> is empty, whitespace, or invalid; <paramref name="connection"/> is not a <see cref="SqlConnection"/>; or <paramref name="transaction"/> is non-null and not a <see cref="SqlTransaction"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="batchSize"/> or <paramref name="bulkCopyTimeout"/> is negative.</exception>
    public static Task<int> BulkInsertAsync(
        this DbConnection connection,
        string destinationTableName,
        DataTable dataTable,
        DbTransaction? transaction = null,
        int batchSize = 0,
        int bulkCopyTimeout = 30,
        CancellationToken cancellationToken = default)
        => BulkInsertInternalAsync(
            connection,
            destinationTableName,
            dataTable,
            transaction,
            batchSize,
            bulkCopyTimeout,
            copyOptions: SqlBulkCopyOptions.Default,
            executor: null,
            cancellationToken);

    /// <summary>
    /// Executes a high-throughput bulk INSERT into a SQL Server table using <see cref="SqlBulkCopy"/> with explicit <see cref="SqlBulkCopyOptions"/>
    /// (such as <see cref="SqlBulkCopyOptions.CheckConstraints"/> or <see cref="SqlBulkCopyOptions.FireTriggers"/>).
    /// </summary>
    /// <param name="connection">The SQL Server database connection on which to write the bulk copy.</param>
    /// <param name="destinationTableName">The validated target SQL Server table identifier (1 to 3 dot-separated parts).</param>
    /// <param name="dataTable">The populated <see cref="DataTable"/> whose columns map by name to the destination table.</param>
    /// <param name="copyOptions">Bitwise options controlling <see cref="SqlBulkCopy"/> behavior.</param>
    /// <param name="transaction">An optional active <see cref="SqlTransaction"/> within which to execute the bulk copy.</param>
    /// <param name="batchSize">The number of rows in each batch sent to the server, or <c>0</c> to send all rows in a single batch. Defaults to <c>0</c>.</param>
    /// <param name="bulkCopyTimeout">The time in seconds allowed for the bulk copy operation to complete before timing out, or <c>0</c> for no timeout. Defaults to <c>30</c>.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains the number of rows copied.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="dataTable"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="destinationTableName"/> is empty, whitespace, or invalid; <paramref name="connection"/> is not a <see cref="SqlConnection"/>; or <paramref name="transaction"/> is non-null and not a <see cref="SqlTransaction"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="batchSize"/> or <paramref name="bulkCopyTimeout"/> is negative.</exception>
    public static Task<int> BulkInsertAsync(
        this DbConnection connection,
        string destinationTableName,
        DataTable dataTable,
        SqlBulkCopyOptions copyOptions,
        DbTransaction? transaction = null,
        int batchSize = 0,
        int bulkCopyTimeout = 30,
        CancellationToken cancellationToken = default)
        => BulkInsertInternalAsync(
            connection,
            destinationTableName,
            dataTable,
            transaction,
            batchSize,
            bulkCopyTimeout,
            copyOptions,
            executor: null,
            cancellationToken);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters", Justification = "Internal bulk copy test hook requires executor parameter alongside ADO.NET and cancellation configuration.")]
    internal static Task<int> BulkInsertInternalAsync(
        this DbConnection connection,
        string destinationTableName,
        DataTable dataTable,
        DbTransaction? transaction = null,
        int batchSize = 0,
        int bulkCopyTimeout = 30,
        Func<SqlConnection, string, DataTable, SqlTransaction?, int, int, CancellationToken, Task<int>>? executor = null,
        CancellationToken cancellationToken = default)
        => BulkInsertInternalAsync(
            connection,
            destinationTableName,
            dataTable,
            transaction,
            batchSize,
            bulkCopyTimeout,
            SqlBulkCopyOptions.Default,
            executor,
            cancellationToken);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Major Code Smell", "S107:Methods should not have too many parameters", Justification = "Internal bulk copy test hook requires copyOptions and executor parameters alongside ADO.NET and cancellation configuration.")]
    internal static async Task<int> BulkInsertInternalAsync(
        this DbConnection connection,
        string destinationTableName,
        DataTable dataTable,
        DbTransaction? transaction,
        int batchSize,
        int bulkCopyTimeout,
        SqlBulkCopyOptions copyOptions,
        Func<SqlConnection, string, DataTable, SqlTransaction?, int, int, CancellationToken, Task<int>>? executor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationTableName);
        ValidateDestinationTableName(destinationTableName);
        ArgumentNullException.ThrowIfNull(dataTable);
        ArgumentOutOfRangeException.ThrowIfNegative(batchSize);
        ArgumentOutOfRangeException.ThrowIfNegative(bulkCopyTimeout);

        if (dataTable.Rows.Count == 0)
        {
            return 0;
        }

        if (connection is not SqlConnection && executor == null)
        {
            throw new ArgumentException(
                $"Connection must be a {nameof(SqlConnection)}. Got: {connection.GetType().Name}",
                nameof(connection));
        }

        if (transaction is not null && transaction is not SqlTransaction && executor == null)
        {
            throw new ArgumentException(
                $"Transaction must be a {nameof(SqlTransaction)}. Got: {transaction.GetType().Name}",
                nameof(transaction));
        }

        var sqlConnection = connection as SqlConnection;
        var sqlTransaction = transaction as SqlTransaction;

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

            if (executor is not null)
            {
                return await executor(
                    sqlConnection!,
                    destinationTableName,
                    dataTable,
                    sqlTransaction,
                    batchSize,
                    bulkCopyTimeout,
                    cancellationToken).ConfigureAwait(false);
            }

            var bulkCopy = CreateSqlBulkCopy(sqlConnection!, sqlTransaction, destinationTableName, dataTable, batchSize, bulkCopyTimeout, copyOptions);
            return await ExecuteSqlBulkCopyAsync(bulkCopy, dataTable, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (openedByUs)
            {
                await connection.CloseAsync().ConfigureAwait(false);
            }
        }
    }

    internal static readonly Func<SqlConnection, string, DataTable, SqlTransaction?, int, int, CancellationToken, Task<int>> DefaultBulkCopyExecutor =
        (sqlConnection, destinationTableName, dataTable, sqlTransaction, batchSize, bulkCopyTimeout, cancellationToken) =>
        {
            var bulkCopy = CreateSqlBulkCopy(sqlConnection, sqlTransaction, destinationTableName, dataTable, batchSize, bulkCopyTimeout);
            return ExecuteSqlBulkCopyAsync(bulkCopy, dataTable, cancellationToken);
        };

    internal static SqlBulkCopy CreateSqlBulkCopy(
        SqlConnection connection,
        SqlTransaction? transaction,
        string destinationTableName,
        DataTable dataTable,
        int batchSize,
        int bulkCopyTimeout,
        SqlBulkCopyOptions copyOptions = SqlBulkCopyOptions.Default)
    {
        ValidateDestinationTableName(destinationTableName);
        var bulkCopy = new SqlBulkCopy(connection, copyOptions, transaction);
        bulkCopy.DestinationTableName = destinationTableName;
        bulkCopy.BatchSize = batchSize;
        bulkCopy.BulkCopyTimeout = bulkCopyTimeout;

        foreach (DataColumn col in dataTable.Columns)
        {
            bulkCopy.ColumnMappings.Add(col.ColumnName, col.ColumnName);
        }

        return bulkCopy;
    }

    internal static readonly Func<SqlBulkCopy, DataTable, CancellationToken, Task<int>> DefaultBulkCopyWriter =
        async (bulkCopy, dataTable, cancellationToken) =>
        {
            await bulkCopy.WriteToServerAsync(dataTable, cancellationToken).ConfigureAwait(false);
            return bulkCopy.RowsCopied;
        };

    internal static async Task<int> ExecuteSqlBulkCopyAsync(
        SqlBulkCopy bulkCopy,
        DataTable dataTable,
        CancellationToken cancellationToken,
        Func<SqlBulkCopy, DataTable, CancellationToken, Task<int>>? writer = null)
    {
        using (bulkCopy)
        {
            var effectiveWriter = writer ?? DefaultBulkCopyWriter;
            return await effectiveWriter(bulkCopy, dataTable, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Executes a bulk DELETE operation on SQL Server using parameterized criteria or Table-Valued Parameters.
    /// </summary>
    /// <param name="connection">The SQL Server database connection on which to execute the command.</param>
    /// <param name="sql">The parameterized DELETE SQL statement.</param>
    /// <param name="param">Optional Dapper parameters or Table-Valued Parameter payload.</param>
    /// <param name="transaction">An optional active transaction within which to execute the command.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains the number of rows affected.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="sql"/> is null, empty, or whitespace.</exception>
    public static async Task<int> BulkDeleteAsync(
        this DbConnection connection,
        string sql,
        object? param = null,
        DbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);

        var command = new Dapper.CommandDefinition(
            sql,
            param,
            transaction,
            commandTimeout,
            CommandType.Text,
            CommandFlags.None,
            cancellationToken);

        return await Dapper.SqlMapper.ExecuteAsync(connection, command).ConfigureAwait(false);
    }

    /// <summary>
    /// Executes a bulk UPDATE operation on SQL Server using parameterized criteria or Table-Valued Parameters.
    /// </summary>
    /// <param name="connection">The SQL Server database connection on which to execute the command.</param>
    /// <param name="sql">The parameterized UPDATE SQL statement.</param>
    /// <param name="param">Optional Dapper parameters or Table-Valued Parameter payload.</param>
    /// <param name="transaction">An optional active transaction within which to execute the command.</param>
    /// <param name="commandTimeout">An optional command timeout in seconds.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains the number of rows affected.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="sql"/> is null, empty, or whitespace.</exception>
    public static async Task<int> BulkUpdateAsync(
        this DbConnection connection,
        string sql,
        object? param = null,
        DbTransaction? transaction = null,
        int? commandTimeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);

        var command = new Dapper.CommandDefinition(
            sql,
            param,
            transaction,
            commandTimeout,
            CommandType.Text,
            CommandFlags.None,
            cancellationToken);

        return await Dapper.SqlMapper.ExecuteAsync(connection, command).ConfigureAwait(false);
    }

    private static void ValidateDestinationTableName(string destinationTableName)
    {
        if (destinationTableName.Contains('\0', StringComparison.Ordinal) ||
            destinationTableName.Contains(';', StringComparison.Ordinal) ||
            destinationTableName.Contains("--", StringComparison.Ordinal) ||
            destinationTableName.Contains("/*", StringComparison.Ordinal))
        {
            throw new ArgumentException($"Invalid SQL Server destination table identifier '{destinationTableName}'.", nameof(destinationTableName));
        }

        // Split top-level '.' outside [...] and "..."
        int partCount = 0;
        int start = 0;
        int i = 0;
        while (i < destinationTableName.Length)
        {
            char c = destinationTableName[i];
            if (c == '[')
            {
                i++;
                while (i < destinationTableName.Length)
                {
                    if (destinationTableName[i] == ']')
                    {
                        if (i + 1 < destinationTableName.Length && destinationTableName[i + 1] == ']')
                        {
                            i += 2;
                            continue;
                        }

                        i++;
                        break;
                    }

                    i++;
                }

                continue;
            }

            if (c == '"')
            {
                i++;
                while (i < destinationTableName.Length)
                {
                    if (destinationTableName[i] == '"')
                    {
                        if (i + 1 < destinationTableName.Length && destinationTableName[i + 1] == '"')
                        {
                            i += 2;
                            continue;
                        }

                        i++;
                        break;
                    }

                    i++;
                }

                continue;
            }

            if (c == '.')
            {
                var segment = destinationTableName[start..i].Trim();
                if (!_tsqlSegmentRegex.IsMatch(segment))
                {
                    throw new ArgumentException($"Invalid SQL Server destination table identifier '{destinationTableName}'.", nameof(destinationTableName));
                }

                partCount++;
                start = i + 1;
            }

            i++;
        }

        var lastSegment = destinationTableName[start..].Trim();
        partCount++;
        if (partCount > 3 || !_tsqlSegmentRegex.IsMatch(lastSegment))
        {
            throw new ArgumentException($"Invalid SQL Server destination table identifier '{destinationTableName}'.", nameof(destinationTableName));
        }
    }
}
