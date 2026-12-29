// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Globalization;
using Dapper;

namespace EricksonLopez.DapperExtensions.TypeHandlers;

/// <summary>
/// Provides a Dapper type handler for mapping <see cref="DateOnly"/> values to and from database date and datetime columns.
/// </summary>
public sealed class DateOnlyTypeHandler : SqlMapper.TypeHandler<DateOnly>
{
    /// <summary>
    /// Gets the default singleton instance of the <see cref="DateOnlyTypeHandler"/> class.
    /// </summary>
    public static readonly DateOnlyTypeHandler Default = new();

    /// <summary>
    /// Assigns a <see cref="DateOnly"/> value to a database parameter as <see cref="DbType.Date"/>.
    /// </summary>
    /// <param name="parameter">The database parameter to configure.</param>
    /// <param name="value">The <see cref="DateOnly"/> value to bind.</param>
    /// <exception cref="ArgumentNullException"><paramref name="parameter"/> is <see langword="null"/>.</exception>
    public override void SetValue(IDbDataParameter parameter, DateOnly value)
    {
        ArgumentNullException.ThrowIfNull(parameter);
        parameter.DbType = DbType.Date;
        parameter.Value = value.ToDateTime(TimeOnly.MinValue);
    }

    /// <summary>
    /// Parses a database column value into a <see cref="DateOnly"/> instance.
    /// </summary>
    /// <param name="value">The raw column value returned by the data reader.</param>
    /// <returns>The parsed <see cref="DateOnly"/> value.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="value"/> is <see cref="DBNull"/>.</exception>
    public override DateOnly Parse(object value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value is DBNull)
        {
            throw new ArgumentException("Cannot parse DBNull into non-nullable DateOnly.", nameof(value));
        }

        return value switch
        {
            DateOnly d => d,
            DateTime dt => DateOnly.FromDateTime(dt),
            DateTimeOffset dto => DateOnly.FromDateTime(dto.DateTime),
            string s when DateOnly.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) => parsed,
            string s when DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dtoParsed) => DateOnly.FromDateTime(dtoParsed.DateTime),
            _ => DateOnly.FromDateTime(Convert.ToDateTime(value, CultureInfo.InvariantCulture))
        };
    }
}
