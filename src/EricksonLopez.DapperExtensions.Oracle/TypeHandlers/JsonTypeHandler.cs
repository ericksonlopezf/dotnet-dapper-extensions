// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Dapper;
using Oracle.ManagedDataAccess.Client;
using Oracle.ManagedDataAccess.Types;
namespace EricksonLopez.DapperExtensions.Oracle.TypeHandlers;

/// <summary>
/// Provides a Dapper type handler for Oracle Database JSON columns using <see cref="JsonSerializer"/>.
/// </summary>
/// <typeparam name="T">The .NET type to serialize and deserialize.</typeparam>
public sealed class JsonTypeHandler<T> : SqlMapper.TypeHandler<T>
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
    /// Initializes a new instance of the <see cref="JsonTypeHandler{T}"/> class using default reflection-based serialization options.
    /// </summary>
    [RequiresUnreferencedCode(_aotMessage)]
    [RequiresDynamicCode(_aotMessage)]
    public JsonTypeHandler()
    {
        _serialize = SerializeReflection;
        _deserializeString = DeserializeStringReflection;
        _deserializeUtf8 = DeserializeUtf8Reflection;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="JsonTypeHandler{T}"/> class using source-generated <see cref="JsonTypeInfo{T}"/> metadata (100% NativeAOT and Trimming safe).
    /// </summary>
    /// <param name="jsonTypeInfo">The source-generated JSON type metadata.</param>
    /// <exception cref="ArgumentNullException"><paramref name="jsonTypeInfo"/> is <see langword="null"/>.</exception>
    public JsonTypeHandler(JsonTypeInfo<T> jsonTypeInfo)
    {
        ArgumentNullException.ThrowIfNull(jsonTypeInfo);
        _serialize = value => JsonSerializer.Serialize(value, jsonTypeInfo);
        _deserializeString = json => JsonSerializer.Deserialize(json, jsonTypeInfo);
        _deserializeUtf8 = utf8Bytes => JsonSerializer.Deserialize(utf8Bytes, jsonTypeInfo);
    }

    /// <summary>
    /// Serializes a <typeparamref name="T"/> value to JSON and binds it to the database parameter as <see cref="OracleDbType.Clob"/> when the payload exceeds <c>2000</c> characters (or as <see cref="DbType.String"/> otherwise), or <see cref="DBNull.Value"/> when <see langword="null"/>.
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
            parameter.DbType = DbType.String;
            return;
        }

        var json = _serialize(value);
        parameter.Value = json;
        if (parameter is OracleParameter oracleParam && json.Length > 2000)
        {
            oracleParam.OracleDbType = OracleDbType.Clob;
        }
        else
        {
            parameter.DbType = DbType.String;
        }
    }

    /// <summary>
    /// Deserializes a JSON column value from <see cref="OracleClob"/>, <see cref="OracleBlob"/>, UTF-8 byte array, memory, character array, or string payloads into <typeparamref name="T"/>.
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

        if (value is OracleClob oracleClob)
        {
            return oracleClob.IsNull ? default : ParseJsonString(oracleClob.Value);
        }

        if (value is OracleBlob oracleBlob)
        {
            return oracleBlob.IsNull ? default : ParseUtf8Json(oracleBlob.Value);
        }

        if (value is byte[] utf8Bytes)
        {
            return ParseUtf8Json(utf8Bytes);
        }

        if (value is ReadOnlyMemory<byte> utf8Memory)
        {
            return utf8Memory.IsEmpty ? default : _deserializeUtf8(utf8Memory.ToArray());
        }

        if (value is char[] chars)
        {
            return ParseJsonString(new string(chars));
        }

        return ParseJsonString(value is string str ? str : value.ToString());
    }

    private T? ParseJsonString(string? json)
        => string.IsNullOrWhiteSpace(json) ? default : _deserializeString(json);

    private T? ParseUtf8Json(byte[]? utf8Bytes)
        => utf8Bytes is null || utf8Bytes.Length == 0 ? default : _deserializeUtf8(utf8Bytes);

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
