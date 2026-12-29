// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Globalization;
using System.Reflection;
using Dapper;

namespace EricksonLopez.DapperExtensions.TypeHandlers;

/// <summary>
/// Provides a Dapper type handler for mapping enumeration values to and from string or varchar database columns.
/// </summary>
/// <typeparam name="TEnum">The enumeration type to map.</typeparam>
public sealed class StringEnumTypeHandler<TEnum> : SqlMapper.TypeHandler<TEnum> where TEnum : struct, Enum
{
    private static readonly bool _isFlagsEnum = typeof(TEnum).IsDefined(typeof(FlagsAttribute), inherit: false);

    /// <summary>
    /// Gets the default singleton instance of the <see cref="StringEnumTypeHandler{TEnum}"/> class.
    /// </summary>
    public static readonly StringEnumTypeHandler<TEnum> Default = new();

    /// <summary>
    /// Assigns an enumeration value to a database parameter as <see cref="DbType.String"/> using its string representation.
    /// </summary>
    /// <param name="parameter">The database parameter to configure.</param>
    /// <param name="value">The enumeration value to bind.</param>
    /// <exception cref="ArgumentNullException"><paramref name="parameter"/> is <see langword="null"/>.</exception>
    public override void SetValue(IDbDataParameter parameter, TEnum value)
    {
        ArgumentNullException.ThrowIfNull(parameter);
        parameter.DbType = DbType.String;
        parameter.Value = value.ToString();
    }

    /// <summary>
    /// Parses a database string or numeric column value into a defined <typeparamref name="TEnum"/> member, or returns <see langword="default"/> for <see langword="null"/>, <see cref="DBNull"/>, or whitespace.
    /// </summary>
    /// <param name="value">The raw column value returned by the data reader.</param>
    /// <returns>The parsed <typeparamref name="TEnum"/> value, or <see langword="default"/> when <paramref name="value"/> is <see langword="null"/>, <see cref="DBNull"/>, or whitespace.</returns>
    /// <exception cref="ArgumentException"><paramref name="value"/> is not a defined member or valid <see cref="FlagsAttribute"/> combination of <typeparamref name="TEnum"/>.</exception>
    public override TEnum Parse(object value)
    {
        if (value is null or DBNull)
        {
            return default;
        }

        if (value is TEnum directEnum)
        {
            return directEnum;
        }

        if (value is string str)
        {
            if (string.IsNullOrWhiteSpace(str))
            {
                return default;
            }

            if (Enum.TryParse<TEnum>(str, ignoreCase: true, out var parsed) && IsValidParsedEnum(parsed, str))
            {
                return parsed;
            }

            throw new ArgumentException($"Value '{value}' is not a defined member of enum '{typeof(TEnum).Name}'.", nameof(value));
        }

        object numericValue = value;
        var underlyingType = Enum.GetUnderlyingType(typeof(TEnum));
        if (value is IConvertible && value.GetType() != underlyingType)
        {
            numericValue = Convert.ChangeType(value, underlyingType, CultureInfo.InvariantCulture);
        }

        var converted = (TEnum)Enum.ToObject(typeof(TEnum), numericValue);
        if (!IsValidEnumValue(converted))
        {
            throw new ArgumentException($"Value '{value}' is not a defined member of enum '{typeof(TEnum).Name}'.", nameof(value));
        }

        return converted;
    }

    private static bool IsValidParsedEnum(TEnum candidate, string rawText)
    {
        if (Enum.IsDefined(candidate))
        {
            return true;
        }

        if (!_isFlagsEnum)
        {
            return false;
        }

        // For [Flags] enums, Enum.TryParse formats valid flag combinations back to named identifiers,
        // whereas undefined numeric combinations format back as digits.
        var formatted = candidate.ToString();
        return formatted.Length > 0 && !char.IsDigit(formatted[0]) && formatted[0] != '-' && !char.IsDigit(rawText.TrimStart()[0]);
    }

    private static bool IsValidEnumValue(TEnum candidate)
    {
        if (Enum.IsDefined(candidate))
        {
            return true;
        }

        if (!_isFlagsEnum)
        {
            return false;
        }

        var formatted = candidate.ToString();
        return formatted.Length > 0 && !char.IsDigit(formatted[0]) && formatted[0] != '-';
    }
}
