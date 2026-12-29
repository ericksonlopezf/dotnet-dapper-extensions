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
/// Provides transient error detection for Oracle databases.
/// </summary>
public sealed class OracleTransientErrorDetector : ISqlTransientErrorDetector
{
    private static readonly int[] _transientErrorNumbers = new[]
    {
        60,    // ORA-00060: Deadlock
        18,    // ORA-00018: Maximum sessions exceeded
        54,    // ORA-00054: Resource busy
        8177,  // ORA-08177: Serialization failure
        3113,  // ORA-03113: End-of-file on communication channel
        3114,  // ORA-03114: Not connected
        3135,  // ORA-03135: Connection lost
        12170, // ORA-12170: Connect timeout
        12541, // ORA-12541: No listener
        12560, // ORA-12560: Protocol adapter error
        12571, // ORA-12571: Packet writer failure
        4031,  // ORA-04031: Unable to allocate shared memory (transient resource)
    };

    private static readonly string[] _transientMessageFragments = new[]
    {
        "ORA-00060",
        "ORA-08177",
        "ORA-03113",
        "ORA-03114",
        "ORA-03135",
        "ORA-12170",
        "ORA-12541",
        "ORA-12560",
        "ORA-12571",
        "deadlock",
        "connection lost",
        "end-of-file",
        "timeout",
        "serialization failure",
    };

    private static readonly ConcurrentDictionary<Type, PropertyInfo?> _numberPropertyCache = new();
    private static readonly OracleTransientErrorDetector _default = new();

    /// <summary>
    /// Gets the default singleton instance of the <see cref="OracleTransientErrorDetector"/> class.
    /// </summary>
    public static OracleTransientErrorDetector Default => _default;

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
        Justification = "OracleException.Number is preserved via ILLink.Descriptors.xml when Oracle.ManagedDataAccess.Core is referenced.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075",
        Justification = "OracleException.Number is preserved via ILLink.Descriptors.xml when Oracle.ManagedDataAccess.Core is referenced.")]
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

        foreach (var fragment in _transientMessageFragments)
        {
            if (message.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
