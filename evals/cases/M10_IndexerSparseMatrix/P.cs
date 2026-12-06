using System;
using System.Collections.Generic;

namespace EvalSubject;

public sealed class SparseMatrix(int rowCount, int columnCount)
{
    private readonly Dictionary<long, double> _storage = new();
    public int RowCount { get; } = rowCount;
    public int ColumnCount { get; } = columnCount;
    public int NonZeroCount => _storage.Count;

    private long EncodeKey(int row, int col)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(row);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, RowCount);
        ArgumentOutOfRangeException.ThrowIfNegative(col);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(col, ColumnCount);
        return ((long)row << 32) | (uint)col;
    }

    /// <summary>
    /// Gets or sets the value at the zero-based (<paramref name="row"/>, <paramref name="col"/>) coordinate.
    /// Unset coordinates return <c>0.0</c>, and assigning <c>0.0</c> clears the stored non-zero entry (updating <see cref="NonZeroCount"/>).
    /// </summary>
    /// <param name="row">The zero-based row index in the range [0, <see cref="RowCount"/>).</param>
    /// <param name="col">The zero-based column index in the range [0, <see cref="ColumnCount"/>).</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="row"/> or <paramref name="col"/> is outside its valid bounds.</exception>
    public double this[int row, int col]
    {
        get
        {
            var key = EncodeKey(row, col);
            return _storage.TryGetValue(key, out var v) ? v : 0.0;
        }
        set
        {
            var key = EncodeKey(row, col);
            if (value == 0.0)
                _storage.Remove(key);
            else
                _storage[key] = value;
        }
    }
}
