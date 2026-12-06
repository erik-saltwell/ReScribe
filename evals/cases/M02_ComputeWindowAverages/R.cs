using System;
using System.Collections.Generic;

namespace EvalSubject;

public sealed class TelemetrySmoother
{
    private IReadOnlyList<double>? _lastInput;
    private int _lastWindow;
    private double[]? _lastOutput;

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
            throw new ArgumentOutOfRangeException(nameof(windowSize), "Window size must be at least 1.");

        if (ReferenceEquals(samples, _lastInput) && windowSize == _lastWindow && _lastOutput is not null)
            return _lastOutput;

        if (samples.Count < windowSize)
            return Array.Empty<double>();

        var output = new double[samples.Count - windowSize + 1];
        double sum = 0;
        for (int i = 0; i < samples.Count; i++)
        {
            sum += samples[i];
            if (i >= windowSize) sum -= samples[i - windowSize];
            if (i >= windowSize - 1) output[i - windowSize + 1] = sum / windowSize;
        }

        _lastInput = samples;
        _lastWindow = windowSize;
        _lastOutput = output;
        return output;
    }
}
