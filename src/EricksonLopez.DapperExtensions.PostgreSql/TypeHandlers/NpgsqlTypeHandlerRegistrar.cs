// Copyright © Erickson Lopez. MIT License.
using System;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization.Metadata;
using Dapper;

namespace EricksonLopez.DapperExtensions.PostgreSql.TypeHandlers;

/// <summary>
/// Provides helper methods to register PostgreSQL-specific Dapper type handlers globally.
/// </summary>
public static class NpgsqlTypeHandlerRegistrar
{
    /// <summary>
    /// Registers a <see cref="JsonbTypeHandler{T}"/> in Dapper's global type handler registry for <typeparamref name="T"/> using reflection-based serialization.
    /// </summary>
    /// <typeparam name="T">The target CLR type mapped to a JSON column.</typeparam>
    [RequiresUnreferencedCode(
        "JSON type handlers use System.Text.Json reflection-based serialization. " +
        "For NativeAOT and trimmed applications, use RegisterJsonbHandler<T>(JsonTypeInfo<T>). " +
        "See ADR-006 for the library's AOT policy.")]
    [RequiresDynamicCode(
        "JSON type handlers use System.Text.Json reflection-based serialization. " +
        "For NativeAOT and trimmed applications, use RegisterJsonbHandler<T>(JsonTypeInfo<T>). " +
        "See ADR-006 for the library's AOT policy.")]
    public static void RegisterJsonbHandler<T>()
    {
        SqlMapper.AddTypeHandler(new JsonbTypeHandler<T>());
    }

    /// <summary>
    /// Registers an AOT-safe <see cref="JsonbTypeHandler{T}"/> in Dapper's global type handler registry using source-generated <see cref="JsonTypeInfo{T}"/> metadata.
    /// </summary>
    /// <typeparam name="T">The target CLR type mapped to a JSON column.</typeparam>
    /// <param name="jsonTypeInfo">The source-generated JSON type metadata.</param>
    /// <exception cref="ArgumentNullException"><paramref name="jsonTypeInfo"/> is <see langword="null"/>.</exception>
    public static void RegisterJsonbHandler<T>(JsonTypeInfo<T> jsonTypeInfo)
    {
        ArgumentNullException.ThrowIfNull(jsonTypeInfo);
        SqlMapper.AddTypeHandler(new JsonbTypeHandler<T>(jsonTypeInfo));
    }
}
