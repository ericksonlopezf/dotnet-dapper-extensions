// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using Polly.Timeout;

namespace EricksonLopez.DapperExtensions.Resilience;

/// <summary>
/// Provides transient error detection for MySQL and MariaDB databases.
/// </summary>
/// <remarks>
/// <list type="bullet">
///   <item><description>1213 — ER_LOCK_DEADLOCK (deadlock found).</description></item>
///   <item><description>1205 — ER_LOCK_WAIT_TIMEOUT (lock wait timeout exceeded).</description></item>
///   <item><description>2002 / 2003 — CR_CONNECTION_ERROR / CR_CONN_HOST_ERROR.</description></item>
///   <item><description>2006 — CR_SERVER_GONE_ERROR (MySQL/MariaDB server has gone away).</description></item>
///   <item><description>2013 — CR_SERVER_LOST (lost connection to server).</description></item>
///   <item><description>1158..1161 — ER_NET_READ/WRITE_ERROR/INTERRUPTED.</description></item>
///   <item><description>3024 / 1969 — MySQL ER_QUERY_TIMEOUT / MariaDB ER_STATEMENT_TIMEOUT.</description></item>
///   <item><description>1040 / 1047 / 1053 / 1290 / 1836 — Connection pool saturation, Galera WSREP, server shutdown, read-only failover.</description></item>
/// </list>
/// </remarks>
public sealed class MySqlTransientErrorDetector : ISqlTransientErrorDetector
{
    private static readonly int[] _transientErrorNumbers = new[]
    {
        1213, // ER_LOCK_DEADLOCK
        1205, // ER_LOCK_WAIT_TIMEOUT
        2002, // CR_CONNECTION_ERROR
        2003, // CR_CONN_HOST_ERROR
        2006, // CR_SERVER_GONE_ERROR
        2013, // CR_SERVER_LOST
        1158, // ER_NET_READ_ERROR
        1159, // ER_NET_READ_INTERRUPTED
        1160, // ER_NET_ERROR_ON_WRITE
        1161, // ER_NET_WRITE_INTERRUPTED
        3024, // ER_QUERY_TIMEOUT (MySQL)
        1969, // ER_STATEMENT_TIMEOUT (MariaDB)
        1040, // ER_CON_COUNT_ERROR
        1047, // ER_UNKNOWN_COM_ERROR (MariaDB Galera WSREP node not ready)
        1053, // ER_SERVER_SHUTDOWN
        1290, // ER_OPTION_PREVENTS_STATEMENT (read-only failover window)
        1836, // ER_READ_ONLY_MODE
    };

    private static readonly ConcurrentDictionary<Type, PropertyInfo?> _numberPropertyCache = new();
    private static readonly MySqlTransientErrorDetector _default = new();

    /// <summary>
    /// Gets the default singleton instance of the <see cref="MySqlTransientErrorDetector"/> class.
    /// </summary>
    public static MySqlTransientErrorDetector Default => _default;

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

                if (Array.IndexOf(_transientErrorNumbers, dbEx.ErrorCode) >= 0)
                    return true;

                if (TryGetProviderErrorNumber(dbEx, out int providerNumber) && providerNumber != 0)
                {
                    if (Array.IndexOf(_transientErrorNumbers, providerNumber) >= 0)
                        return true;
                }
                else if (dbEx.Data["ServerErrorStatus"] is int serverStatus && serverStatus != 0)
                {
                    if (Array.IndexOf(_transientErrorNumbers, serverStatus) >= 0)
                        return true;
                }
                else if (dbEx.Data["Number"] is int num && num != 0)
                {
                    if (Array.IndexOf(_transientErrorNumbers, num) >= 0)
                        return true;
                }
                else if (!dbEx.Data.Contains("ServerErrorStatus") && !dbEx.Data.Contains("Number") && IsTransientMessage(dbEx.Message))
                {
                    return true;
                }
            }

            ex = ex.InnerException;
        }

        if (exception.GetType() == typeof(Exception))
        {
            return IsTransientMessage(exception.Message);
        }

        return false;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070",
        Justification = "MySqlException.Number is preserved via ILLink.Descriptors.xml when MySqlConnector is referenced.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075",
        Justification = "MySqlException.Number is preserved via ILLink.Descriptors.xml when MySqlConnector is referenced.")]
    private static bool TryGetProviderErrorNumber(DbException dbEx, out int errorNumber)
    {
        var prop = _numberPropertyCache.GetOrAdd(
            dbEx.GetType(),
            static t => t.GetProperty("Number", BindingFlags.Public | BindingFlags.Instance));

        if (prop is not null)
        {
            var raw = prop.GetValue(dbEx);
            if (raw is int intVal)
            {
                errorNumber = intVal;
                return true;
            }

            if (raw is IConvertible convertible)
            {
                errorNumber = convertible.ToInt32(CultureInfo.InvariantCulture);
                return true;
            }
        }

        errorNumber = 0;
        return false;
    }

    private static bool IsTransientMessage(string? message)
    {
        if (string.IsNullOrEmpty(message)) return false;
        if (message.Contains("non-transient", StringComparison.OrdinalIgnoreCase)
            || message.Contains("connection string", StringComparison.OrdinalIgnoreCase)
            || message.Contains("already open", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return message.Contains("deadlock", StringComparison.OrdinalIgnoreCase)
            || message.Contains("timeout", StringComparison.OrdinalIgnoreCase)
            || message.Contains("gone away", StringComparison.OrdinalIgnoreCase)
            || message.Contains("lost connection", StringComparison.OrdinalIgnoreCase);
    }
}
