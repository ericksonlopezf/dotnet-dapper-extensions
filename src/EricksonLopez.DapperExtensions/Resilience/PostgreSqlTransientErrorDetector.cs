// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data.Common;
using Polly.Timeout;

namespace EricksonLopez.DapperExtensions.Resilience;

/// <summary>
/// Provides transient error detection for PostgreSQL databases.
/// </summary>
/// <remarks>
/// Uses PostgreSQL SQLSTATE codes per the PostgreSQL documentation.
/// <list type="bullet">
///   <item><description>40001 — <c>serialization_failure</c> (<c>REPEATABLE READ</c> / <c>SERIALIZABLE</c> conflicts).</description></item>
///   <item><description>40P01 — <c>deadlock_detected</c>.</description></item>
///   <item><description>55P03 — <c>lock_not_available</c>.</description></item>
///   <item><description>08006 — <c>connection_failure</c>.</description></item>
///   <item><description>08001 — <c>sqlclient_unable_to_establish_sqlconnection</c>.</description></item>
///   <item><description>08004 — <c>sqlserver_rejected_establishment_of_sqlconnection</c>.</description></item>
///   <item><description>57P01 — <c>admin_shutdown</c> (server restarting).</description></item>
///   <item><description>57P02 — <c>crash_shutdown</c>.</description></item>
///   <item><description>57P03 — <c>cannot_connect_now</c> (startup in progress).</description></item>
/// </list>
/// </remarks>
public sealed class PostgreSqlTransientErrorDetector : ISqlTransientErrorDetector
{
    private static readonly string[] _transientSqlStates = new[]
    {
        "40001", // serialization_failure
        "40P01", // deadlock_detected
        "55P03", // lock_not_available
        "08000", // connection_exception
        "08003", // connection_does_not_exist
        "08006", // connection_failure
        "08001", // sqlclient_unable_to_establish_sqlconnection
        "08004", // sqlserver_rejected_establishment_of_sqlconnection
        "57P01", // admin_shutdown
        "57P02", // crash_shutdown
        "57P03", // cannot_connect_now
        "53300", // too_many_connections
        "53400", // configuration_limit_exceeded
    };

    private static readonly PostgreSqlTransientErrorDetector _default = new();

    /// <summary>
    /// Gets the default singleton instance of the <see cref="PostgreSqlTransientErrorDetector"/> class.
    /// </summary>
    public static PostgreSqlTransientErrorDetector Default => _default;

    /// <inheritdoc />
    public bool IsTransient(Exception exception)
    {
        if (exception is null or OperationCanceledException)
        {
            return false;
        }

        if (exception is AggregateException aggEx)
        {
            var inner = aggEx.Flatten().InnerExceptions;
            if (inner.Count == 0) return false;
            for (int i = 0; i < inner.Count; i++)
            {
                if (!IsTransient(inner[i])) return false;
            }

            return true;
        }

        var ex = exception;
        while (ex != null)
        {
            if (ex is OperationCanceledException)
                return false;

            if (ex is TimeoutException or TimeoutRejectedException)
                return true;

            if (ex is DbException dbEx)
            {
                if (dbEx.IsTransient)
                    return true;

                if (dbEx.SqlState is string sqlState && Array.IndexOf(_transientSqlStates, sqlState) >= 0)
                    return true;

                var dataSqlState = dbEx.Data["SqlState"] as string;
                if (dataSqlState is not null && Array.IndexOf(_transientSqlStates, dataSqlState) >= 0)
                    return true;

                if (!HasAuthoritativeSqlState(dbEx.SqlState) && !HasAuthoritativeSqlState(dataSqlState) && IsTransientMessage(dbEx.Message))
                    return true;
            }

            ex = ex.InnerException;
        }

        if (exception.GetType() == typeof(Exception))
        {
            return IsTransientMessage(exception.Message);
        }

        return false;
    }

    private static bool HasAuthoritativeSqlState(string? sqlState)
        => sqlState is { Length: 5 } && !string.Equals(sqlState, "00000", StringComparison.Ordinal);

    private static bool IsTransientMessage(string? message)
    {
        if (string.IsNullOrEmpty(message)) return false;
        if (IsExcludedPermanentPhrase(message)) return false;

        return message.Contains("timeout", StringComparison.OrdinalIgnoreCase)
            || message.Contains("connection", StringComparison.OrdinalIgnoreCase)
            || message.Contains("deadlock", StringComparison.OrdinalIgnoreCase)
            || message.Contains("serialization", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsExcludedPermanentPhrase(string message)
        => message.Contains("non-transient", StringComparison.OrdinalIgnoreCase)
        || message.Contains("connection string", StringComparison.OrdinalIgnoreCase)
        || message.Contains("json serialization", StringComparison.OrdinalIgnoreCase)
        || message.Contains("already open", StringComparison.OrdinalIgnoreCase);
}
