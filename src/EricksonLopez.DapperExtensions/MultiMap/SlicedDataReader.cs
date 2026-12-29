// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics.CodeAnalysis;

namespace EricksonLopez.DapperExtensions.MultiMap;

/// <summary>
/// Wraps an <see cref="IDataReader"/> and restricts column visibility and ordinal resolution
/// to a contiguous slice <c>[startOrdinal, startOrdinal + length)</c> for multi-mapped joined queries.
/// </summary>
internal sealed class SlicedDataReader : IDataReader
{
    private readonly IDataReader _inner;
    private readonly int _startOrdinal;
    private readonly int _length;

    public SlicedDataReader(IDataReader inner, int startOrdinal, int length)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentOutOfRangeException.ThrowIfNegative(startOrdinal);
        ArgumentOutOfRangeException.ThrowIfNegative(length);

        _inner = inner;
        _startOrdinal = startOrdinal;
        _length = length;
    }

    public static SlicedDataReader[] CreateSlices<TParser>(
        IDataReader reader,
        IReadOnlyList<(Type Type, string SplitOn, TParser Parser)> mappings)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(mappings);

        int fieldCount = reader.FieldCount;
        int sliceCount = mappings.Count + 1;

        if (fieldCount == 0)
        {
            var emptySlices = new SlicedDataReader[sliceCount];
            for (int i = 0; i < sliceCount; i++)
            {
                emptySlices[i] = new SlicedDataReader(reader, 0, 0);
            }

            return emptySlices;
        }

        var splitOrdinals = new int[sliceCount + 1];
        splitOrdinals[0] = 0;
        splitOrdinals[sliceCount] = fieldCount;

        int searchStart = 1;
        for (int m = 0; m < mappings.Count; m++)
        {
            string splitOn = mappings[m].SplitOn;
            int foundOrdinal = -1;

            for (int col = Math.Min(searchStart, fieldCount); col < fieldCount; col++)
            {
                if (string.Equals(reader.GetName(col), splitOn, StringComparison.OrdinalIgnoreCase))
                {
                    foundOrdinal = col;
                    break;
                }
            }

            if (foundOrdinal < 0)
            {
                throw new ArgumentException(
                    $"When using MultiMap, splitOn column '{splitOn}' was not found in the result set after column ordinal {searchStart - 1}.",
                    nameof(mappings));
            }

            splitOrdinals[m + 1] = foundOrdinal;
            searchStart = foundOrdinal + 1;
        }

        var slices = new SlicedDataReader[sliceCount];
        for (int i = 0; i < sliceCount; i++)
        {
            int start = splitOrdinals[i];
            int end = splitOrdinals[i + 1];
            slices[i] = new SlicedDataReader(reader, start, Math.Max(0, end - start));
        }

        return slices;
    }

    internal bool IsAllDBNull()
    {
        if (_length == 0)
        {
            return true;
        }

        for (int i = 0; i < _length; i++)
        {
            if (!_inner.IsDBNull(_startOrdinal + i))
            {
                return false;
            }
        }

        return true;
    }

    public int FieldCount => _length;

    public object this[int i] => _inner[MapOrdinal(i)];

    public object this[string name] => _inner[MapOrdinal(GetOrdinal(name))];

    public int Depth => _inner.Depth;

    public bool IsClosed => _inner.IsClosed;

    public int RecordsAffected => _inner.RecordsAffected;

    public void Close() => _inner.Close();

    public void Dispose()
    {
        // Underlying reader lifecycle is managed by the caller.
    }

    public bool GetBoolean(int i) => _inner.GetBoolean(MapOrdinal(i));

    public byte GetByte(int i) => _inner.GetByte(MapOrdinal(i));

    public long GetBytes(int i, long fieldOffset, byte[]? buffer, int bufferoffset, int length)
        => _inner.GetBytes(MapOrdinal(i), fieldOffset, buffer, bufferoffset, length);

    public char GetChar(int i) => _inner.GetChar(MapOrdinal(i));

    public long GetChars(int i, long fieldoffset, char[]? buffer, int bufferoffset, int length)
        => _inner.GetChars(MapOrdinal(i), fieldoffset, buffer, bufferoffset, length);

    public IDataReader GetData(int i) => _inner.GetData(MapOrdinal(i));

    public string GetDataTypeName(int i) => _inner.GetDataTypeName(MapOrdinal(i));

    public DateTime GetDateTime(int i) => _inner.GetDateTime(MapOrdinal(i));

    public decimal GetDecimal(int i) => _inner.GetDecimal(MapOrdinal(i));

    public double GetDouble(int i) => _inner.GetDouble(MapOrdinal(i));

    [return: System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicFields | System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicProperties)]
    public Type GetFieldType(int i) => _inner.GetFieldType(MapOrdinal(i));

    public float GetFloat(int i) => _inner.GetFloat(MapOrdinal(i));

    public Guid GetGuid(int i) => _inner.GetGuid(MapOrdinal(i));

    public short GetInt16(int i) => _inner.GetInt16(MapOrdinal(i));

    public int GetInt32(int i) => _inner.GetInt32(MapOrdinal(i));

    public long GetInt64(int i) => _inner.GetInt64(MapOrdinal(i));

    public string GetName(int i) => _inner.GetName(MapOrdinal(i));

    [SuppressMessage("Usage", "CA2201:Do not raise reserved exception types", Justification = "ADO.NET IDataRecord.GetOrdinal contract specifies IndexOutOfRangeException.")]
    public int GetOrdinal(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        for (int i = 0; i < _length; i++)
        {
            if (string.Equals(_inner.GetName(_startOrdinal + i), name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        for (int i = 0; i < _length; i++)
        {
            if (string.Equals(_inner.GetName(_startOrdinal + i), name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        throw new IndexOutOfRangeException($"Column '{name}' was not found in the current entity slice [{_startOrdinal}..{_startOrdinal + _length}).");
    }

    public DataTable? GetSchemaTable() => _inner.GetSchemaTable();

    public string GetString(int i) => _inner.GetString(MapOrdinal(i));

    public object GetValue(int i) => _inner.GetValue(MapOrdinal(i));

    public int GetValues(object[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        int count = Math.Min(values.Length, _length);
        for (int i = 0; i < count; i++)
        {
            values[i] = _inner.GetValue(_startOrdinal + i);
        }

        return count;
    }

    public bool IsDBNull(int i) => _inner.IsDBNull(MapOrdinal(i));

    public bool NextResult() => _inner.NextResult();

    public bool Read() => _inner.Read();

    [SuppressMessage("Usage", "CA2201:Do not raise reserved exception types", Justification = "ADO.NET IDataRecord ordinal access contract specifies IndexOutOfRangeException.")]
    private int MapOrdinal(int relativeOrdinal)
    {
        if ((uint)relativeOrdinal >= (uint)_length)
        {
            throw new IndexOutOfRangeException($"Ordinal {relativeOrdinal} is outside the valid slice range [0..{_length}).");
        }

        return _startOrdinal + relativeOrdinal;
    }
}
