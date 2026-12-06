using System;

namespace EvalSubject;

public class TextNormalizer
{
    /// <summary>
    /// Trims leading and trailing whitespace from <paramref name="input"/>.
    /// Throws <see cref="ArgumentNullException"/> if <paramref name="input"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="input">The non-null input string to normalize.</param>
    /// <returns>The trimmed string.</returns>
    public virtual string Normalize(string input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.Trim();
    }
}

public sealed class UpperCaseNormalizer : TextNormalizer
{
    private static string ApplyUpper(string value) => value.ToUpperInvariant();

    /// <inheritdoc/>
    /// <summary>
    /// Trims leading and trailing whitespace from <paramref name="text"/> and converts the result to uppercase using invariant culture.
    /// </summary>
    public override string Normalize(string text)
    {
        var trimmed = base.Normalize(text);
        return ApplyUpper(trimmed);
    }
}
