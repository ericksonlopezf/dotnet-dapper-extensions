// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Dapper;

namespace EricksonLopez.DapperExtensions.OpenTelemetry;

/// <summary>
/// Provides extension methods for instrumenting database operations with OpenTelemetry tracing and metrics.
/// </summary>
public static class OpenTelemetryDbConnectionExtensions
{
    /// <summary>
    /// Executes a SQL command instrumented with OpenTelemetry activity tracing and duration metrics.
    /// </summary>
    /// <param name="connection">The database connection to execute the command on.</param>
    /// <param name="sql">The SQL statement to execute.</param>
    /// <param name="param">The optional command parameters.</param>
    /// <param name="transaction">The optional transaction to execute within.</param>
    /// <param name="commandTimeout">The optional command timeout in seconds.</param>
    /// <param name="commandType">The optional command type.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>A task representing the asynchronous operation. The task result contains the number of rows affected.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="sql"/> is empty or whitespace.</exception>
    public static async Task<int> ExecuteWithTelemetryAsync(
        this IDbConnection connection,
        string sql,
        object? param = null,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CommandType? commandType = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);

        using var activity = StartActivity("Execute", sql, connection);
        var startTimestamp = Stopwatch.GetTimestamp();

        try
        {
            var command = new CommandDefinition(
                sql,
                param,
                transaction,
                commandTimeout,
                commandType,
                CommandFlags.Buffered,
                cancellationToken);

            var rowsAffected = await connection.ExecuteAsync(command).ConfigureAwait(false);

            RecordSuccess(activity, Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds, "Execute", rowsAffected);
            return rowsAffected;
        }
        catch (Exception ex)
        {
            RecordFailure(activity, Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds, "Execute", ex);
            throw;
        }
    }

    /// <summary>
    /// Executes a SQL query instrumented with OpenTelemetry activity tracing and duration metrics.
    /// </summary>
    /// <typeparam name="T">The target entity type to map each row to.</typeparam>
    /// <param name="connection">The database connection to execute the query on.</param>
    /// <param name="sql">The SQL query to execute.</param>
    /// <param name="param">The optional query parameters.</param>
    /// <param name="transaction">The optional transaction to execute within.</param>
    /// <param name="commandTimeout">The optional command timeout in seconds.</param>
    /// <param name="commandType">The optional command type.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>A task representing the asynchronous operation. The task result contains the sequence of mapped <typeparamref name="T"/> instances.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="sql"/> is empty or whitespace.</exception>
    public static async Task<IEnumerable<T>> QueryWithTelemetryAsync<T>(
        this IDbConnection connection,
        string sql,
        object? param = null,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CommandType? commandType = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);

        using var activity = StartActivity("Query", sql, connection);
        var startTimestamp = Stopwatch.GetTimestamp();

        try
        {
            var command = new CommandDefinition(
                sql,
                param,
                transaction,
                commandTimeout,
                commandType,
                CommandFlags.Buffered,
                cancellationToken);

            var results = await connection.QueryAsync<T>(command).ConfigureAwait(false);

            RecordSuccess(activity, Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds, "Query", null);
            return results;
        }
        catch (Exception ex)
        {
            RecordFailure(activity, Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds, "Query", ex);
            throw;
        }
    }

    /// <summary>
    /// Instruments a bulk operation delegate with OpenTelemetry activity tracing and records affected bulk rows.
    /// </summary>
    /// <param name="connection">The database connection.</param>
    /// <param name="operationName">The name of the bulk operation being performed (e.g., BulkInsert, BulkUpdate).</param>
    /// <param name="targetTable">The name of the target database table.</param>
    /// <param name="bulkAction">The asynchronous bulk execution delegate returning the number of rows affected.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>A task representing the asynchronous operation. The task result contains the number of rows affected.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="bulkAction"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="operationName"/> or <paramref name="targetTable"/> is empty or whitespace.</exception>
    public static Task<int> TraceBulkOperationAsync(
        this IDbConnection connection,
        string operationName,
        string targetTable,
        Func<CancellationToken, Task<int>> bulkAction,
        CancellationToken cancellationToken = default)
        => TraceBulkOperationCoreAsync(connection, operationName, targetTable, bulkAction, customDbSystem: null, cancellationToken);

    /// <summary>
    /// Instruments a bulk operation delegate with OpenTelemetry activity tracing and records affected bulk rows using an explicit database system identifier.
    /// </summary>
    /// <param name="connection">The database connection.</param>
    /// <param name="operationName">The name of the bulk operation being performed (e.g., BulkInsert, BulkUpdate).</param>
    /// <param name="targetTable">The name of the target database table.</param>
    /// <param name="bulkAction">The asynchronous bulk execution delegate returning the number of rows affected.</param>
    /// <param name="dbSystem">The explicit database system identifier (e.g., <c>mariadb</c> when sharing <c>MySqlConnection</c>).</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>A task representing the asynchronous operation. The task result contains the number of rows affected.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> or <paramref name="bulkAction"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="operationName"/> or <paramref name="targetTable"/> is empty or whitespace.</exception>
    public static Task<int> TraceBulkOperationAsync(
        this IDbConnection connection,
        string operationName,
        string targetTable,
        Func<CancellationToken, Task<int>> bulkAction,
        string? dbSystem,
        CancellationToken cancellationToken = default)
        => TraceBulkOperationCoreAsync(connection, operationName, targetTable, bulkAction, dbSystem, cancellationToken);

    /// <summary>
    /// Executes a SQL command on a <see cref="System.Data.Common.DbConnection"/> instrumented with OpenTelemetry activity tracing and metrics, using an explicit database system identifier.
    /// </summary>
    /// <param name="connection">The database connection to execute the command on.</param>
    /// <param name="sql">The SQL statement to execute.</param>
    /// <param name="param">The optional command parameters.</param>
    /// <param name="dbSystem">The optional explicit database system identifier tag (e.g., <c>mariadb</c>).</param>
    /// <param name="transaction">The optional transaction to execute within.</param>
    /// <param name="commandTimeout">The optional command timeout in seconds.</param>
    /// <param name="commandType">The optional command type.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>A task representing the asynchronous operation. The task result contains the number of rows affected.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="sql"/> is empty or whitespace.</exception>
    public static async Task<int> TracedExecuteAsync(
        this System.Data.Common.DbConnection connection,
        string sql,
        object? param = null,
        string? dbSystem = null,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CommandType? commandType = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);

        using var activity = StartActivity("Execute", sql, connection, dbSystem);
        var startTimestamp = Stopwatch.GetTimestamp();

        try
        {
            var command = new CommandDefinition(
                sql,
                param,
                transaction,
                commandTimeout,
                commandType,
                CommandFlags.Buffered,
                cancellationToken);

            var rowsAffected = await connection.ExecuteAsync(command).ConfigureAwait(false);

            RecordSuccess(activity, Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds, "Execute", rowsAffected);
            return rowsAffected;
        }
        catch (Exception ex)
        {
            RecordFailure(activity, Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds, "Execute", ex);
            throw;
        }
    }

    /// <summary>
    /// Executes a SQL query on a <see cref="System.Data.Common.DbConnection"/> instrumented with OpenTelemetry activity tracing and metrics, using an explicit database system identifier.
    /// </summary>
    /// <typeparam name="T">The target entity type to map each row to.</typeparam>
    /// <param name="connection">The database connection to execute the query on.</param>
    /// <param name="sql">The SQL query to execute.</param>
    /// <param name="param">The optional query parameters.</param>
    /// <param name="dbSystem">The optional explicit database system identifier tag (e.g., <c>mariadb</c>).</param>
    /// <param name="transaction">The optional transaction to execute within.</param>
    /// <param name="commandTimeout">The optional command timeout in seconds.</param>
    /// <param name="commandType">The optional command type.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>A task representing the asynchronous operation. The task result contains the sequence of mapped <typeparamref name="T"/> instances.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="sql"/> is empty or whitespace.</exception>
    public static async Task<IEnumerable<T>> TracedQueryAsync<T>(
        this System.Data.Common.DbConnection connection,
        string sql,
        object? param = null,
        string? dbSystem = null,
        IDbTransaction? transaction = null,
        int? commandTimeout = null,
        CommandType? commandType = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);

        using var activity = StartActivity("Query", sql, connection, dbSystem);
        var startTimestamp = Stopwatch.GetTimestamp();

        try
        {
            var command = new CommandDefinition(
                sql,
                param,
                transaction,
                commandTimeout,
                commandType,
                CommandFlags.Buffered,
                cancellationToken);

            var results = await connection.QueryAsync<T>(command).ConfigureAwait(false);

            RecordSuccess(activity, Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds, "Query", null);
            return results;
        }
        catch (Exception ex)
        {
            RecordFailure(activity, Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds, "Query", ex);
            throw;
        }
    }

    private static async Task<int> TraceBulkOperationCoreAsync(
        IDbConnection connection,
        string operationName,
        string targetTable,
        Func<CancellationToken, Task<int>> bulkAction,
        string? customDbSystem,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(operationName);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetTable);
        ArgumentNullException.ThrowIfNull(bulkAction);

        using var activity = DapperDiagnostics.ActivitySource.HasListeners()
            ? DapperDiagnostics.ActivitySource.StartActivity(
                name: $"Bulk {operationName} {targetTable}",
                kind: ActivityKind.Client)
            : null;

        if (activity != null)
        {
            var resolvedSystem = !string.IsNullOrWhiteSpace(customDbSystem)
                ? customDbSystem
                : ResolveDbSystem(connection);

            activity.SetTag(DapperDiagnostics.TagDbSystem, resolvedSystem);
            activity.SetTag(DapperDiagnostics.TagDbOperation, operationName);
            activity.SetTag(DapperDiagnostics.TagDbName, connection.Database);
            activity.SetTag("db.table", targetTable);
            if (connection is System.Data.Common.DbConnection dbConn && !string.IsNullOrWhiteSpace(dbConn.DataSource))
            {
                activity.SetTag(DapperDiagnostics.TagServerAddress, dbConn.DataSource);
            }
        }

        var startTimestamp = Stopwatch.GetTimestamp();
        try
        {
            var rowsAffected = await bulkAction(cancellationToken).ConfigureAwait(false);

            activity?.SetStatus(ActivityStatusCode.Ok);
            activity?.SetTag(DapperDiagnostics.TagDbRowsAffected, rowsAffected);

            var elapsedMs = Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
            if (DapperDiagnostics.Options.EnableMetrics)
            {
                if (DapperDiagnostics.CommandDurationHistogram.Enabled)
                {
                    DapperDiagnostics.CommandDurationHistogram.Record(
                        elapsedMs,
                        new KeyValuePair<string, object?>(DapperDiagnostics.TagDbOperation, operationName));
                }

                if (DapperDiagnostics.CommandExecutionsCounter.Enabled)
                {
                    DapperDiagnostics.CommandExecutionsCounter.Add(
                        1,
                        new KeyValuePair<string, object?>(DapperDiagnostics.TagDbOperation, operationName),
                        new KeyValuePair<string, object?>("status", "ok"));
                }

                if (DapperDiagnostics.BulkRowsCounter.Enabled)
                {
                    DapperDiagnostics.BulkRowsCounter.Add(
                        rowsAffected,
                        new KeyValuePair<string, object?>(DapperDiagnostics.TagDbOperation, operationName));
                }
            }

            return rowsAffected;
        }
        catch (Exception ex)
        {
            RecordFailure(activity, Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds, operationName, ex);
            throw;
        }
    }

    private static Activity? StartActivity(string operation, string sql, IDbConnection connection, string? customDbSystem = null)
    {
        if (!DapperDiagnostics.ActivitySource.HasListeners())
        {
            return null;
        }

        var dbName = connection.Database;
        var activityName = string.IsNullOrWhiteSpace(dbName) ? operation : $"{operation} {dbName}";

        var activity = DapperDiagnostics.ActivitySource.StartActivity(
            name: activityName,
            kind: ActivityKind.Client);

        if (activity != null)
        {
            var options = DapperDiagnostics.Options;
            var resolvedSystem = !string.IsNullOrWhiteSpace(customDbSystem)
                ? customDbSystem
                : ResolveDbSystem(connection);

            activity.SetTag(DapperDiagnostics.TagDbSystem, resolvedSystem);
            activity.SetTag(DapperDiagnostics.TagDbOperation, operation);
            activity.SetTag(DapperDiagnostics.TagDbName, dbName);

            if (connection is System.Data.Common.DbConnection dbConn && !string.IsNullOrWhiteSpace(dbConn.DataSource))
            {
                activity.SetTag(DapperDiagnostics.TagServerAddress, dbConn.DataSource);
            }

            if (options.CaptureSqlStatements)
            {
                int maxLength = options.MaxStatementLength;
                if (maxLength > 0)
                {
                    string statement;
                    if (sql.Length > maxLength)
                    {
                        int safeLen = char.IsHighSurrogate(sql[maxLength - 1]) ? maxLength - 1 : maxLength;
                        statement = safeLen > 0 ? sql[..safeLen] : string.Empty;
                    }
                    else
                    {
                        statement = sql;
                    }

                    activity.SetTag(DapperDiagnostics.TagDbStatement, statement);
                }
            }
        }

        return activity;
    }

    private static void RecordSuccess(Activity? activity, double durationMs, string operation, int? rowsAffected)
    {
        if (activity != null)
        {
            activity.SetStatus(ActivityStatusCode.Ok);
            if (rowsAffected.HasValue)
            {
                activity.SetTag(DapperDiagnostics.TagDbRowsAffected, rowsAffected.Value);
            }
        }

        if (DapperDiagnostics.Options.EnableMetrics)
        {
            if (DapperDiagnostics.CommandDurationHistogram.Enabled)
            {
                DapperDiagnostics.CommandDurationHistogram.Record(
                    durationMs,
                    new KeyValuePair<string, object?>(DapperDiagnostics.TagDbOperation, operation));
            }

            if (DapperDiagnostics.CommandExecutionsCounter.Enabled)
            {
                DapperDiagnostics.CommandExecutionsCounter.Add(
                    1,
                    new KeyValuePair<string, object?>(DapperDiagnostics.TagDbOperation, operation),
                    new KeyValuePair<string, object?>("status", "ok"));
            }
        }
    }

    private static void RecordFailure(Activity? activity, double durationMs, string operation, Exception ex)
    {
        if (activity != null)
        {
            activity.SetStatus(ActivityStatusCode.Error, ex.Message);
            activity.SetTag(DapperDiagnostics.TagErrorType, ex.GetType().FullName);
            activity.AddException(ex);
        }

        if (DapperDiagnostics.Options.EnableMetrics)
        {
            if (DapperDiagnostics.CommandDurationHistogram.Enabled)
            {
                DapperDiagnostics.CommandDurationHistogram.Record(
                    durationMs,
                    new KeyValuePair<string, object?>(DapperDiagnostics.TagDbOperation, operation));
            }

            if (DapperDiagnostics.CommandExecutionsCounter.Enabled)
            {
                DapperDiagnostics.CommandExecutionsCounter.Add(
                    1,
                    new KeyValuePair<string, object?>(DapperDiagnostics.TagDbOperation, operation),
                    new KeyValuePair<string, object?>("status", "error"));
            }
        }
    }

    private static string ResolveDbSystem(IDbConnection connection)
    {
        var typeName = connection.GetType().Name;
        if (typeName.Contains("mariadb", StringComparison.OrdinalIgnoreCase))
        {
            return "mariadb";
        }

        if (typeName.Contains("mysql", StringComparison.OrdinalIgnoreCase))
        {
            return "mysql";
        }

        if (typeName.Contains("npgsql", StringComparison.OrdinalIgnoreCase) ||
            typeName.Contains("postgres", StringComparison.OrdinalIgnoreCase))
        {
            return "postgresql";
        }

        if (typeName.Contains("sqlite", StringComparison.OrdinalIgnoreCase))
        {
            return "sqlite";
        }

        if (typeName.Contains("oracle", StringComparison.OrdinalIgnoreCase))
        {
            return "oracle";
        }

        if (typeName.Contains("sqlconnection", StringComparison.OrdinalIgnoreCase) ||
            typeName.Contains("mssql", StringComparison.OrdinalIgnoreCase))
        {
            return "mssql";
        }

        return "other_sql";
    }
}
