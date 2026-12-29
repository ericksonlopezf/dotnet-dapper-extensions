// Copyright © Erickson Lopez. MIT License.
using System;

namespace EricksonLopez.DapperExtensions;

/// <summary>
/// Specifies that a partial class is a SQL entity for which the Roslyn incremental source generator
/// emits compile-time, zero-reflection Native AOT hydration methods (<c>ReadFromDataReader</c>,
/// <c>GetMultiMapReaderFactory</c>, and <see cref="MultiMap.IDataReaderMapper{T}"/>).
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false, Inherited = false)]
public sealed class SqlEntityAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="SqlEntityAttribute"/> class.
    /// </summary>
    public SqlEntityAttribute()
    {
    }

    /// <summary>
    /// Gets or sets the optional database table name metadata associated with this entity.
    /// </summary>
    public string? TableName { get; set; }
}
