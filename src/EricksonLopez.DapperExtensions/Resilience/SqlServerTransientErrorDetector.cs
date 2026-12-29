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
/// Provides transient error detection for Microsoft SQL Server databases.
/// </summary>
/// <remarks>
/// Transient error codes per Microsoft documentation:
/// <list type="bullet">
///   <item><description>1205 — Deadlock victim.</description></item>
///   <item><description>1222 — Lock timeout exceeded.</description></item>
///   <item><description>233 — Connection initialization error.</description></item>
///   <item><description>64 — Connection terminated during handshake.</description></item>
///   <item><description>4060 — Database not available (AlwaysOn failover).</description></item>
///   <item><description>40143 — Service encountered a transient error.</description></item>
///   <item><description>40197 — Service error (retry shortly).</description></item>
///   <item><description>40501 — Service busy (retry in 10 seconds).</description></item>
///   <item><description>40613 — Database not currently available.</description></item>
///   <item><description>49918 / 49919 / 49920 — Cannot process request (not enough resources).</description></item>
/// </list>
/// </remarks>
public sealed class SqlServerTransientErrorDetector : ISqlTransientErrorDetector
{
    private static readonly int[] _transientErrorNumbers = new[]
    {
        1205,  // Deadlock victim
        1222,  // Lock timeout exceeded
        233,   // Connection initialization error
        64,    // Connection terminated during handshake
        4060,  // Database not available
        40143, // Transient error
        40197, // Service error
        40501, // Service busy
        40613, // Database currently unavailable
        49918, // Not enough resources
        49919, // Cannot process create/update request (too many operations)
        49920, // Cannot process request (too many operations)
        10928, // Resource pool limit
        10929, // Resource pool requests limit
        10053, // Transport-level error
        10054, // Connection forcibly closed
        10060, // Connection timeout
        -2,    // Client timeout
    };

    private static readonly ConcurrentDictionary<Type, PropertyInfo?> _numberPropertyCache = new();
    private static readonly SqlServerTransientErrorDetector _default = new();

    /// <summary>
    /// Gets the default singleton instance of the <see cref="SqlServerTransientErrorDetector"/> class.
    /// </summary>
    public static SqlServerTransientErrorDetector Default => _default;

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
                else if (dbEx.Data["Number"] is int num && num != 0)
                {
                    if (Array.IndexOf(_transientErrorNumbers, num) >= 0)
                        return true;
                }
                else if (!dbEx.Data.Contains("Number") && IsTransientMessage(dbEx.Message))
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
        Justification = "SqlException.Number is preserved via ILLink.Descriptors.xml when Microsoft.Data.SqlClient is referenced.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075",
        Justification = "SqlException.Number is preserved via ILLink.Descriptors.xml when Microsoft.Data.SqlClient is referenced.")]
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

        return message.Contains("timeout", StringComparison.OrdinalIgnoreCase)
            || message.Contains("connection", StringComparison.OrdinalIgnoreCase)
            || message.Contains("deadlock", StringComparison.OrdinalIgnoreCase)
            || message.Contains("transient", StringComparison.OrdinalIgnoreCase);
    }
}
