// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Globalization;
using Dapper;

namespace EricksonLopez.DapperExtensions.TypeHandlers;

/// <summary>
/// Provides a Dapper type handler for mapping <see cref="TimeOnly"/> values to and from database time and timespan columns.
/// </summary>
public sealed class TimeOnlyTypeHandler : SqlMapper.TypeHandler<TimeOnly>
{
    /// <summary>
    /// Gets the default singleton instance of the <see cref="TimeOnlyTypeHandler"/> class.
    /// </summary>
    public static readonly TimeOnlyTypeHandler Default = new();

    /// <summary>
    /// Assigns a <see cref="TimeOnly"/> value to a database parameter as <see cref="DbType.Time"/> using its <see cref="TimeSpan"/> offset.
    /// </summary>
    /// <param name="parameter">The database parameter to configure.</param>
    /// <param name="value">The <see cref="TimeOnly"/> value to bind.</param>
    /// <exception cref="ArgumentNullException"><paramref name="parameter"/> is <see langword="null"/>.</exception>
    public override void SetValue(IDbDataParameter parameter, TimeOnly value)
    {
        ArgumentNullException.ThrowIfNull(parameter);
        parameter.DbType = DbType.Time;
        parameter.Value = value.ToTimeSpan();
    }

    /// <summary>
    /// Parses a database column value into a <see cref="TimeOnly"/> instance.
    /// </summary>
    /// <param name="value">The raw column value returned by the data reader.</param>
    /// <returns>The parsed <see cref="TimeOnly"/> value.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="value"/> is <see cref="DBNull"/>.</exception>
    public override TimeOnly Parse(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value is DBNull)
        {
            throw new ArgumentException("Cannot parse DBNull into non-nullable TimeOnly.", nameof(value));
        }

        return value switch
        {
            TimeOnly t => t,
            TimeSpan ts => TimeOnly.FromTimeSpan(ts),
            DateTime dt => TimeOnly.FromDateTime(dt),
            DateTimeOffset dto => TimeOnly.FromDateTime(dto.DateTime),
            string s when TimeOnly.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) => parsed,
            string s when DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dtoParsed) => TimeOnly.FromDateTime(dtoParsed.DateTime),
            _ => TimeOnly.FromTimeSpan((TimeSpan)value)
        };
    }
}
