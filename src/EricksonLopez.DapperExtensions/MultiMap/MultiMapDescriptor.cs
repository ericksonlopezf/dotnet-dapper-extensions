// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;

namespace EricksonLopez.DapperExtensions.MultiMap;

/// <summary>
/// Describes how to split and hydrate an entity type in a multi-mapping query result.
/// </summary>
public sealed class MultiMapDescriptor
{
    /// <summary>
    /// Gets the CLR type of the entity.
    /// </summary>
    public Type EntityType { get; }

    /// <summary>
    /// Gets the database table name associated with the entity.
    /// </summary>
    public string TableName { get; }

    /// <summary>
    /// Gets the column names occupied by this entity in the result set.
    /// </summary>
    public string[] ColumnNames { get; }

    /// <summary>
    /// Gets the factory delegate that hydrates an entity instance from an <see cref="IDataReader"/> row.
    /// </summary>
    public Func<IDataReader, object> ReaderFactory { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="MultiMapDescriptor"/> class.
    /// </summary>
    /// <param name="entityType">The CLR type of the entity.</param>
    /// <param name="tableName">The database table name associated with the entity.</param>
    /// <param name="columnNames">The column names occupied by this entity in the result set.</param>
    /// <param name="readerFactory">The factory delegate that hydrates an entity instance from an <see cref="IDataReader"/> row.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entityType"/>, <paramref name="columnNames"/>, or <paramref name="readerFactory"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="tableName"/> is empty or whitespace.</exception>
    public MultiMapDescriptor(
        Type entityType,
        string tableName,
        string[] columnNames,
        Func<IDataReader, object> readerFactory)
    {
        ArgumentNullException.ThrowIfNull(entityType);
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);
        ArgumentNullException.ThrowIfNull(columnNames);
        ArgumentNullException.ThrowIfNull(readerFactory);

        EntityType = entityType;
        TableName = tableName;
        ColumnNames = columnNames;
        ReaderFactory = readerFactory;
    }
}
