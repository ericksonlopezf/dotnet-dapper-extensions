// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Dapper;
using Npgsql;
using NpgsqlTypes;
namespace EricksonLopez.DapperExtensions.PostgreSql.TypeHandlers;

/// <summary>
/// Provides a Dapper type handler for PostgreSQL JSON columns using <see cref="JsonSerializer"/>.
/// </summary>
/// <typeparam name="T">The .NET type to serialize and deserialize.</typeparam>
public sealed class JsonbTypeHandler<T> : SqlMapper.TypeHandler<T>
{
    private const string _aotMessage =
        "Reflection-based JSON type handler initialization requires unreferenced and dynamic code. " +
        "For NativeAOT and trimmed applications, pass a source-generated JsonTypeInfo<T> from a JsonSerializerContext. " +
        "See ADR-006 for the library's AOT policy.";

    private static readonly JsonSerializerOptions _options = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly Func<T, string> _serialize;
    private readonly Func<string, T?> _deserializeString;
    private readonly Func<byte[], T?> _deserializeUtf8;

    /// <summary>
    /// Initializes a new instance of the <see cref="JsonbTypeHandler{T}"/> class using default reflection-based serialization options.
    /// </summary>
    [RequiresUnreferencedCode(_aotMessage)]
    [RequiresDynamicCode(_aotMessage)]
    public JsonbTypeHandler()
    {
        _serialize = SerializeReflection;
        _deserializeString = DeserializeStringReflection;
        _deserializeUtf8 = DeserializeUtf8Reflection;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="JsonbTypeHandler{T}"/> class using source-generated <see cref="JsonTypeInfo{T}"/> metadata (100% NativeAOT and Trimming safe).
    /// </summary>
    /// <param name="jsonTypeInfo">The source-generated JSON type metadata.</param>
    /// <exception cref="ArgumentNullException"><paramref name="jsonTypeInfo"/> is <see langword="null"/>.</exception>
    public JsonbTypeHandler(JsonTypeInfo<T> jsonTypeInfo)
    {
        ArgumentNullException.ThrowIfNull(jsonTypeInfo);
        _serialize = value => JsonSerializer.Serialize(value, jsonTypeInfo);
        _deserializeString = json => JsonSerializer.Deserialize(json, jsonTypeInfo);
        _deserializeUtf8 = utf8Bytes => JsonSerializer.Deserialize(utf8Bytes, jsonTypeInfo);
    }

    /// <summary>
    /// Serializes a <typeparamref name="T"/> value to JSON and binds it to the database parameter with <see cref="NpgsqlDbType.Jsonb"/> when targeting <see cref="NpgsqlParameter"/>, or <see cref="DBNull.Value"/> when <see langword="null"/>.
    /// </summary>
    /// <param name="parameter">The database parameter to configure.</param>
    /// <param name="value">The value to serialize and bind, or <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="parameter"/> is <see langword="null"/>.</exception>
    public override void SetValue(IDbDataParameter parameter, T? value)
    {
        ArgumentNullException.ThrowIfNull(parameter);

        if (value is null)
        {
            parameter.Value = DBNull.Value;
        }
        else
        {
            parameter.Value = _serialize(value);
        }

        if (parameter is NpgsqlParameter npgsqlParameter)
        {
            npgsqlParameter.NpgsqlDbType = NpgsqlDbType.Jsonb;
        }
    }

    /// <summary>
    /// Deserializes a PostgreSQL <c>jsonb</c> or <c>json</c> column value from UTF-8 byte array, memory, character array, or string payloads into <typeparamref name="T"/>.
    /// </summary>
    /// <param name="value">The raw database column value.</param>
    /// <returns>The deserialized <typeparamref name="T"/> instance, or <see langword="default"/> when <paramref name="value"/> is <see langword="null"/>, <see cref="DBNull"/>, or empty.</returns>
    public override T? Parse(object value)
    {
        if (value is DBNull or null)
        {
            return default;
        }

        if (value is T alreadyTyped && typeof(T) != typeof(object))
        {
            return alreadyTyped;
        }

        if (value is byte[] utf8Bytes)
        {
            return utf8Bytes.Length == 0 ? default : _deserializeUtf8(utf8Bytes);
        }

        if (value is ReadOnlyMemory<byte> utf8Memory)
        {
            return utf8Memory.IsEmpty ? default : _deserializeUtf8(utf8Memory.ToArray());
        }

        if (value is char[] chars)
        {
            var text = new string(chars);
            return string.IsNullOrWhiteSpace(text) ? default : _deserializeString(text);
        }

        var json = value is string str ? str : value.ToString();
        if (string.IsNullOrWhiteSpace(json))
        {
            return default;
        }

        return _deserializeString(json);
    }

    [RequiresUnreferencedCode(_aotMessage)]
    [RequiresDynamicCode(_aotMessage)]
    private static string SerializeReflection(T value)
        => JsonSerializer.Serialize(value, _options);

    [RequiresUnreferencedCode(_aotMessage)]
    [RequiresDynamicCode(_aotMessage)]
    private static T? DeserializeStringReflection(string json)
        => JsonSerializer.Deserialize<T>(json, _options);

    [RequiresUnreferencedCode(_aotMessage)]
    [RequiresDynamicCode(_aotMessage)]
    private static T? DeserializeUtf8Reflection(byte[] utf8Bytes)
        => JsonSerializer.Deserialize<T>(utf8Bytes, _options);
}
