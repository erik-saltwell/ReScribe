using ReScribe.Core.Config;
using ReScribe.Core.Models;

namespace ReScribe.Cli.Rendering;

/// <summary>
/// Formats text with ANSI escape sequences when color output is enabled, and returns the text unchanged when it is disabled. Instances are created via the constructor or <see cref="Create"/>, which resolves enablement from <see cref="ColorMode"/>, interactive output status, and the <c>NO_COLOR</c> environment variable.
/// </summary>
public sealed class ColorFormatter
{
    /// <summary>
    /// Gets a value indicating whether <see cref="ColorFormatter"/> emits ANSI color codes in its formatted output.
    /// </summary>
    public bool Enabled { get; }

    /// <summary>
    /// Creates a formatter that emits ANSI color codes in its output when <paramref name="enabled"/> is <see langword="true"/>, and emits plain text otherwise.
    /// </summary>
    /// <param name="enabled">
    /// <see langword="true"/> to enable ANSI color codes in formatted output; <see langword="false"/> to suppress them. Exposed through <see cref="Enabled"/>.
    /// </param>
    public ColorFormatter(bool enabled)
    {
        Enabled = enabled;
    }

    /// <summary>
    /// Creates a <see cref="ColorFormatter"/> whose color output is determined by <paramref name="mode"/>, with the <c>NO_COLOR</c> environment variable suppressing color in <see cref="ColorMode.Auto"/> mode. <see cref="ColorMode.Never"/> always disables color and <see cref="ColorMode.Always"/> always enables it, regardless of <paramref name="isInteractiveOutput"/> or the environment.
    /// </summary>
    /// <param name="mode">
    /// The color mode that selects whether color is forced on, forced off, or resolved from the environment and output context.
    /// </param>
    /// <param name="isInteractiveOutput">
    /// <see langword="true"/> if the output target is an interactive terminal; used as the color setting only when <paramref name="mode"/> does not force a value and <c>NO_COLOR</c> is not set.
    /// </param>
    /// <param name="env">
    /// The environment reader used to read <c>NO_COLOR</c>. If <see langword="null"/>, the shared system environment reader is used.
    /// </param>
    /// <returns>
    /// A <see cref="ColorFormatter"/> with color enabled or disabled according to the resolved mode.
    /// </returns>
    public static ColorFormatter Create(
        ColorMode mode,
        bool isInteractiveOutput,
        IEnvironmentReader? env = null)
    {
        if (mode == ColorMode.Never)
        {
            return new ColorFormatter(false);
        }

        if (mode == ColorMode.Always)
        {
            return new ColorFormatter(true);
        }

        var noColor = (env ?? SystemEnvironmentReader.Instance).GetEnvironmentVariable("NO_COLOR");
        if (!string.IsNullOrEmpty(noColor))
        {
            return new ColorFormatter(false);
        }

        return new ColorFormatter(isInteractiveOutput);
    }

    /// <summary>
    /// Wraps <paramref name="text"/> in the ANSI bold escape sequence when formatting is enabled, otherwise returns <paramref name="text"/> unchanged.
    /// </summary>
    /// <param name="text">The text to format.</param>
    /// <returns>
    /// The bold-formatted text when <see cref="Enabled"/> is <see langword="true"/>; otherwise the original text.
    /// </returns>
    public string Bold(string text) => Wrap(text, "\x1b[1m");
    /// <summary>
    /// Returns <paramref name="text"/> wrapped in the ANSI dim (faint) escape sequence when <see cref="Enabled"/> is <see langword="true"/>, or <paramref name="text"/> unchanged otherwise.
    /// </summary>
    /// <param name="text">The text to format.</param>
    /// <returns>The formatted text, or the original text when color output is disabled.</returns>
    public string Dim(string text) => Wrap(text, "\x1b[2m");
    /// <summary>
    /// Returns <paramref name="text"/> wrapped in the ANSI red foreground escape sequence and a reset sequence when color output is enabled, or <paramref name="text"/> unchanged when it is disabled.
    /// </summary>
    /// <param name="text">The text to format.</param>
    /// <returns>The formatted text, or <paramref name="text"/> unmodified when color is disabled.</returns>
    public string Red(string text) => Wrap(text, "\x1b[31m");
    /// <summary>
    /// Returns <paramref name="text"/> wrapped in the ANSI yellow foreground escape sequence and a reset sequence when <see cref="Enabled"/> is <see langword="true"/>, or <paramref name="text"/> unchanged when it is <see langword="false"/>.
    /// </summary>
    /// <param name="text">The text to colorize.</param>
    /// <returns>The colorized text, or the original text when color output is disabled.</returns>
    public string Yellow(string text) => Wrap(text, "\x1b[33m");
    /// <summary>
    /// Wraps <paramref name="text"/> in the cyan ANSI escape sequence and reset sequence when colorization is <see cref="Enabled"/>, otherwise returns <paramref name="text"/> unchanged.
    /// </summary>
    /// <param name="text">The text to colorize.</param>
    /// <returns>
    /// The colorized text when <see cref="Enabled"/> is <see langword="true"/>; otherwise the original text.
    /// </returns>
    public string Cyan(string text) => Wrap(text, "\x1b[36m");
    /// <summary>
    /// Wraps <paramref name="text"/> in the ANSI green foreground escape sequence when color output is enabled, otherwise returns <paramref name="text"/> unchanged.
    /// </summary>
    /// <param name="text">The text to colorize.</param>
    /// <returns>
    /// The text prefixed with the green ANSI escape code and suffixed with the ANSI reset code when <see cref="Enabled"/> is <see langword="true"/>; otherwise the original text.
    /// </returns>
    public string Green(string text) => Wrap(text, "\x1b[32m");

    private string Wrap(string text, string code) =>
        Enabled ? $"{code}{text}\x1b[0m" : text;
}
