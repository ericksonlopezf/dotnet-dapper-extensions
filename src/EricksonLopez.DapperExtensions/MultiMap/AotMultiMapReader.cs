// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Dapper;

namespace EricksonLopez.DapperExtensions.MultiMap;

/// <summary>
/// Provides a low-level, Native AOT-compatible reader for multi-entity query results
/// that parses each row using explicit per-type reader delegates without Dapper reflection.
/// </summary>
internal static class AotMultiMapReader
{
    /// <summary>
    /// Executes a low-level, Native AOT-compatible multi-mapping query using explicit per-type reader delegates.
    /// </summary>
    public static async Task<IEnumerable<TReturn>> QueryAotAsync<TReturn>(
        IDbConnection connection,
        string sql,
        object? param,
        IDbTransaction? transaction,
        int? commandTimeout,
        CommandType? commandType,
        IReadOnlyList<(Type Type, string SplitOn, Func<IDataReader, object> Parser)> mappings,
        Func<object[], TReturn, TReturn>[] combiners,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        ArgumentNullException.ThrowIfNull(mappings);
        ArgumentNullException.ThrowIfNull(combiners);

        if (mappings.Count == 0)
        {
            throw new ArgumentException("At least one root entity mapping is required.", nameof(mappings));
        }

        var results = new List<TReturn>();

        var command = new CommandDefinition(
            sql,
            param,
            transaction,
            commandTimeout,
            commandType,
            CommandFlags.None,
            cancellationToken);

        var reader = await connection.ExecuteReaderAsync(command).ConfigureAwait(false);
        try
        {
            var relatedMappings = new List<(Type Type, string SplitOn, Func<IDataReader, object> Parser)>(Math.Max(0, mappings.Count - 1));
            for (int i = 1; i < mappings.Count; i++)
            {
                relatedMappings.Add(mappings[i]);
            }

            var slices = SlicedDataReader.CreateSlices(reader, relatedMappings);

            while (reader is DbDataReader dbReader
                ? await dbReader.ReadAsync(cancellationToken).ConfigureAwait(false)
                : reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();

                var parts = new object?[mappings.Count];
                parts[0] = mappings[0].Parser(slices[0]);

                for (int i = 0; i < combiners.Length; i++)
                {
                    parts[i + 1] = slices[i + 1].IsAllDBNull() ? null : mappings[i + 1].Parser(slices[i + 1]);
                }

                var root = (TReturn)parts[0]!;
                for (int i = 0; i < combiners.Length; i++)
                {
                    root = combiners[i](parts[(i + 1)..]!, root);
                }

                results.Add(root);
            }

            return results;
        }
        finally
        {
            if (reader is DbDataReader asyncReader)
            {
                await asyncReader.DisposeAsync().ConfigureAwait(false);
            }
            else
            {
                reader.Dispose();
            }
        }
    }
}
