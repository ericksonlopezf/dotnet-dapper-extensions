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
/// Provides transient error detection for SQLite databases.
/// </summary>
public sealed class SqliteTransientErrorDetector : ISqlTransientErrorDetector
{
    private static readonly int[] _transientErrorCodes = new[]
    {
        5,   // SQLITE_BUSY
        6,   // SQLITE_LOCKED
        261, // SQLITE_BUSY_RECOVERY
        262, // SQLITE_LOCKED_SHAREDCACHE
        517, // SQLITE_BUSY_SNAPSHOT
        773, // SQLITE_BUSY_TIMEOUT
    };

    private static readonly string[] _transientMessageFragments = new[]
    {
        "database is locked",
        "database table is locked",
        "unable to open database",
        "disk I/O error",
        "SQLITE_BUSY",
        "SQLITE_LOCKED",
    };

    private static readonly ConcurrentDictionary<Type, (PropertyInfo? ErrorCodeProp, PropertyInfo? ExtendedCodeProp)> _propertyCache = new();
    private static readonly SqliteTransientErrorDetector _default = new();

    /// <summary>
    /// Gets the default singleton instance of the <see cref="SqliteTransientErrorDetector"/> class.
    /// </summary>
    public static SqliteTransientErrorDetector Default => _default;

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

                if (Array.IndexOf(_transientErrorCodes, dbEx.ErrorCode) >= 0)
                    return true;

                if (TryEvaluateSqlitePropertyCode(dbEx, out bool isTransientCode))
                {
                    if (isTransientCode)
                        return true;
                }
                else if (dbEx.Data["SqliteErrorCode"] is int sqliteCode && sqliteCode != 0)
                {
                    if (Array.IndexOf(_transientErrorCodes, sqliteCode) >= 0)
                        return true;
                }
                else if (dbEx.Data["SqliteExtendedErrorCode"] is int extCode && extCode != 0)
                {
                    if (Array.IndexOf(_transientErrorCodes, extCode) >= 0 || Array.IndexOf(_transientErrorCodes, extCode & 0xFF) >= 0)
                        return true;
                }
                else if (!dbEx.Data.Contains("SqliteErrorCode") && !dbEx.Data.Contains("SqliteExtendedErrorCode") && IsTransientMessage(dbEx.Message))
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
        Justification = "SqliteException properties are preserved via ILLink.Descriptors.xml when Microsoft.Data.Sqlite is referenced.")]
    [UnconditionalSuppressMessage("Trimming", "IL2075",
        Justification = "SqliteException properties are preserved via ILLink.Descriptors.xml when Microsoft.Data.Sqlite is referenced.")]
    private static bool TryEvaluateSqlitePropertyCode(DbException dbEx, out bool isTransient)
    {
        var (errorCodeProp, extendedCodeProp) = _propertyCache.GetOrAdd(
            dbEx.GetType(),
            static t => (
                t.GetProperty("SqliteErrorCode", BindingFlags.Public | BindingFlags.Instance),
                t.GetProperty("SqliteExtendedErrorCode", BindingFlags.Public | BindingFlags.Instance)));

        bool hasNonZeroCode = false;

        if (TryReadIntProperty(dbEx, errorCodeProp, out int code) && code != 0)
        {
            hasNonZeroCode = true;
            if (Array.IndexOf(_transientErrorCodes, code) >= 0)
            {
                isTransient = true;
                return true;
            }
        }

        if (TryReadIntProperty(dbEx, extendedCodeProp, out int extCode) && extCode != 0)
        {
            hasNonZeroCode = true;
            if (Array.IndexOf(_transientErrorCodes, extCode) >= 0 || Array.IndexOf(_transientErrorCodes, extCode & 0xFF) >= 0)
            {
                isTransient = true;
                return true;
            }
        }

        isTransient = false;
        return hasNonZeroCode;
    }

    private static bool TryReadIntProperty(DbException dbEx, PropertyInfo? prop, out int value)
    {
        if (prop is not null)
        {
            var raw = prop.GetValue(dbEx);
            if (raw is int intVal)
            {
                value = intVal;
                return true;
            }

            if (raw is IConvertible convertible)
            {
                value = convertible.ToInt32(CultureInfo.InvariantCulture);
                return true;
            }
        }

        value = 0;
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
