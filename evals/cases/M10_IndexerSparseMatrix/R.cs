using System;
using System.Collections.Generic;

namespace EvalSubject;

public sealed class SparseMatrix(int rowCount, int columnCount)
{
    private readonly Dictionary<(int Row, int Col), double> _cells = new();
    public int RowCount { get; } = rowCount;
    public int ColumnCount { get; } = columnCount;
    public int NonZeroCount => _cells.Count;

    private void ValidateBounds(int row, int col)
    {
        if (row < 0 || row >= RowCount) throw new ArgumentOutOfRangeException(nameof(row));
        if (col < 0 || col >= ColumnCount) throw new ArgumentOutOfRangeException(nameof(col));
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
            ValidateBounds(row, col);
            return _cells.GetValueOrDefault((row, col), 0.0);
        }
        set
        {
            ValidateBounds(row, col);
            if (value == 0.0) _cells.Remove((row, col));
            else _cells[(row, col)] = value;
        }
    }
}
