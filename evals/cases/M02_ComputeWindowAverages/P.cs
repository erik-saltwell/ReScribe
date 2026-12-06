using System;
using System.Collections.Generic;

namespace EvalSubject;

public sealed class TelemetrySmoother
{
    private static double MeanSlice(IReadOnlyList<double> data, int start, int length)
    {
        double total = 0;
        for (int offset = 0; offset < length; offset++)
            total += data[start + offset];
        return total / length;
    }

    /// <summary>
    /// Computes the simple moving average (arithmetic mean) over each contiguous window of <paramref name="windowSize"/> elements in <paramref name="samples"/>.
    /// </summary>
    /// <param name="samples">The ordered sequence of sample values.</param>
    /// <param name="windowSize">The number of elements per window; must be at least 1.</param>
    /// <returns>The moving averages in order, or an empty list if <paramref name="samples"/> has fewer elements than <paramref name="windowSize"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="samples"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="windowSize"/> is less than 1.</exception>
    public IReadOnlyList<double> ComputeWindowAverages(IReadOnlyList<double> samples, int windowSize)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (windowSize < 1)
            throw new ArgumentOutOfRangeException(nameof(windowSize));

        int windowCount = samples.Count - windowSize + 1;
        if (windowCount <= 0)
            return [];

        var averages = new List<double>(windowCount);
        for (int start = 0; start < windowCount; start++)
            averages.Add(MeanSlice(samples, start, windowSize));

        return averages;
    }
}
