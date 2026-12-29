// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Dapper;

namespace EricksonLopez.DapperExtensions.MariaDb.Bulk;

/// <summary>
/// Builds parameterized multi-row INSERT SQL statements and Dapper parameters for bulk operations on MariaDB.
/// </summary>
/// <typeparam name="T">The entity type to bulk-insert.</typeparam>
public sealed class BulkBuilder<T>
{
    /// <summary>
    /// Defines the maximum number of SQL parameters permitted in a single MariaDB statement batch.
    /// </summary>
    public const int MaxParametersPerStatement = 60_000;

    private readonly List<T> _items;
    private string? _tableName;
    private int? _customBatchSize;
    private readonly List<(string ColumnName, Func<T, object?> Selector)> _columns = [];
    private readonly HashSet<string> _columnNames = new(StringComparer.OrdinalIgnoreCase);

    internal BulkBuilder(IEnumerable<T> items)
    {
        _items = items.ToList();
    }

    /// <summary>
    /// Sets the destination table name for the bulk INSERT operation.
    /// </summary>
    /// <param name="tableName">The destination table identifier (in <c>table</c> or <c>schema.table</c> form).</param>
    /// <returns>The current <see cref="BulkBuilder{T}"/> instance for method chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="tableName"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="tableName"/> is empty, whitespace, contains null characters, has trailing whitespace, or is not a valid table identifier.</exception>
    public BulkBuilder<T> Table(string tableName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);
        if (tableName.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("Table name cannot contain null characters.", nameof(tableName));
        }

        var parts = SplitTableSegments(tableName);
        if (parts.Count is < 1 or > 2 || parts.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException($"Invalid table identifier '{tableName}'. Expected 'table' or 'schema.table' with non-empty segments.", nameof(tableName));
        }

        if (parts.Any(static p => char.IsWhiteSpace(p[^1])))
        {
            throw new ArgumentException($"Invalid {nameof(tableName)} '{tableName}'. MySQL/MariaDB identifiers cannot end with trailing whitespace.", nameof(tableName));
        }
        _tableName = tableName;
        return this;
    }

    /// <summary>
    /// Adds a column mapping to the bulk INSERT operation.
    /// </summary>
    /// <param name="columnName">The target database column name.</param>
    /// <param name="selector">The delegate that extracts the column value from each entity.</param>
    /// <returns>The current <see cref="BulkBuilder{T}"/> instance for method chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="columnName"/> or <paramref name="selector"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="columnName"/> is empty, whitespace, contains null characters, ends with trailing whitespace, or has already been mapped.</exception>
    public BulkBuilder<T> Column(string columnName, Func<T, object?> selector)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(columnName);
        if (columnName.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException("Column name cannot contain null characters.", nameof(columnName));
        }

        if (char.IsWhiteSpace(columnName[^1]))
        {
            throw new ArgumentException($"Invalid {nameof(columnName)} '{columnName}'. MySQL/MariaDB column names cannot end with trailing whitespace.", nameof(columnName));
        }
        ArgumentNullException.ThrowIfNull(selector);

        var normalized = NormalizeColumnKey(columnName);
        if (!_columnNames.GetAlternateLookup<ReadOnlySpan<char>>().Add(normalized))
        {
            throw new ArgumentException($"Column '{columnName}' has already been mapped.", nameof(columnName));
        }

        _columns.Add((columnName, selector));
        return this;
    }

    /// <summary>
    /// Sets the maximum number of rows per generated SQL batch.
    /// </summary>
    /// <param name="maxRowsPerBatch">The positive maximum number of rows to include in each batch.</param>
    /// <returns>The current <see cref="BulkBuilder{T}"/> instance for method chaining.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxRowsPerBatch"/> is less than or equal to zero.</exception>
    public BulkBuilder<T> BatchSize(int maxRowsPerBatch)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxRowsPerBatch, 0);
        _customBatchSize = maxRowsPerBatch;
        return this;
    }

    /// <summary>
    /// Builds the SQL INSERT statement and a <see cref="DynamicParameters"/> object.
    /// When the collection requires multiple batches, all batches are registered for automatic execution via <see cref="BulkExtensions.BulkInsertAsync(System.Data.IDbConnection, string?, DynamicParameters?, System.Data.IDbTransaction?, int?, System.Threading.CancellationToken)"/>.
    /// </summary>
    /// <remarks>
    /// Always execute the returned tuple through <see cref="BulkExtensions"/> (or use <see cref="BuildBatches"/> directly) rather than raw <c>SqlMapper.ExecuteAsync</c> so multi-batch payloads are never partially executed.
    /// </remarks>
    /// <returns>
    /// A tuple containing the generated INSERT SQL statement and bound <see cref="DynamicParameters"/>,
    /// or <c>(null, null)</c> when the input collection is empty.
    /// </returns>
    /// <exception cref="InvalidOperationException">No table name or column mappings have been configured.</exception>
    public (string? Sql, DynamicParameters? Parameters) Build()
    {
        if (string.IsNullOrWhiteSpace(_tableName))
        {
            throw new InvalidOperationException("Table name must be set via Table() before calling Build().");
        }

        if (_columns.Count == 0)
        {
            throw new InvalidOperationException("At least one column must be added via Column() before calling Build().");
        }

        if (_items.Count == 0)
        {
            return (null, null);
        }

        int maxRowsPerBatch = Math.Min(_customBatchSize ?? int.MaxValue, Math.Max(1, MaxParametersPerStatement / _columns.Count));
        if (_items.Count > maxRowsPerBatch)
        {
            var batches = BuildBatches();
            BulkExtensions.BatchedParametersRegistry.AddOrUpdate(batches[0].Parameters, batches);
            return (batches[0].Sql, batches[0].Parameters);
        }

        return BuildRange(0, _items.Count);
    }

    /// <summary>
    /// Builds one or more parameter-bounded SQL INSERT batches so large collections never exceed MariaDB limits.
    /// </summary>
    /// <returns>A read-only list of SQL and parameter tuples representing each batch, or an empty list when there are no items.</returns>
    /// <exception cref="InvalidOperationException">No table name or column mappings have been configured.</exception>
    public IReadOnlyList<(string Sql, DynamicParameters Parameters)> BuildBatches()
    {
        if (string.IsNullOrWhiteSpace(_tableName))
        {
            throw new InvalidOperationException("Table name must be set via Table() before calling BuildBatches().");
        }

        if (_columns.Count == 0)
        {
            throw new InvalidOperationException("At least one column must be added via Column() before calling BuildBatches().");
        }

        if (_items.Count == 0)
        {
            return [];
        }

        int maxRowsPerBatch = Math.Min(_customBatchSize ?? int.MaxValue, Math.Max(1, MaxParametersPerStatement / _columns.Count));
        var batches = new List<(string Sql, DynamicParameters Parameters)>((_items.Count + maxRowsPerBatch - 1) / maxRowsPerBatch);

        for (int offset = 0; offset < _items.Count; offset += maxRowsPerBatch)
        {
            int count = Math.Min(maxRowsPerBatch, _items.Count - offset);
            batches.Add(BuildRange(offset, count));
        }

        return batches;
    }

    private (string Sql, DynamicParameters Parameters) BuildRange(int startIndex, int count)
    {
        var quotedTable = QuoteTableIdentifier(_tableName!);
        var columnList = string.Join(", ", _columns.Select(static c => QuoteIdentifierSegment(c.ColumnName)));
        var parameters = new DynamicParameters();
        var sb = new StringBuilder(64 + quotedTable.Length + columnList.Length + (count * _columns.Count * 10));
        sb.Append("INSERT INTO ").Append(quotedTable).Append(" (").Append(columnList).Append(") VALUES ");

        for (int i = 0; i < count; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            var item = _items[startIndex + i];
            sb.Append('(');
            for (int j = 0; j < _columns.Count; j++)
            {
                if (j > 0)
                {
                    sb.Append(", ");
                }

                var paramName = $"p{i}_{j}";
                parameters.Add(paramName, _columns[j].Selector(item));
                sb.Append('@').Append(paramName);
            }

            sb.Append(')');
        }

        return (sb.ToString(), parameters);
    }

    private static string QuoteTableIdentifier(string tableName)
        => string.Join(".", SplitTableSegments(tableName).Select(QuoteIdentifierSegment));

    private static List<string> SplitTableSegments(string tableName)
    {
        var segments = new List<string>(2);
        int start = 0;
        bool inQuotes = false;
        for (int i = 0; i < tableName.Length; i++)
        {
            char c = tableName[i];
            if (c == '`')
            {
                if (inQuotes && i + 1 < tableName.Length && tableName[i + 1] == '`')
                {
                    i++;
                    continue;
                }

                inQuotes = !inQuotes;
                continue;
            }

            if (c == '.' && !inQuotes)
            {
                segments.Add(tableName[start..i]);
                start = i + 1;
            }
        }

        segments.Add(tableName[start..]);
        return segments;
    }

    private static ReadOnlySpan<char> NormalizeColumnKey(string columnName)
    {
        ReadOnlySpan<char> span = columnName.AsSpan();
        if (span.Length >= 2 && span[0] == '`' && span[^1] == '`')
        {
            return span[1..^1];
        }

        return span;
    }

    private static string QuoteIdentifierSegment(string segment)
    {
        if (segment.Length >= 2 && segment[0] == '`' && segment[^1] == '`')
        {
            var inner = segment[1..^1].Replace("``", "`", StringComparison.Ordinal);
            return $"`{inner.Replace("`", "``", StringComparison.Ordinal)}`";
        }

        return $"`{segment.Replace("`", "``", StringComparison.Ordinal)}`";
    }

    /// <summary>
    /// Gets the number of items to be inserted.
    /// </summary>
    public int Count => _items.Count;
}
