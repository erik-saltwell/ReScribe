using ReScribe.Core.Config;
using ReScribe.Core.Models;

namespace ReScribe.Cli.Rendering;

/// <summary>
/// Controls ANSI color styling honoring `--color &lt;auto|always|never&gt;`, `NO_COLOR`, and TTY redirection.
/// </summary>
public sealed class ColorFormatter
{
    public bool Enabled { get; }

    public ColorFormatter(bool enabled)
    {
        Enabled = enabled;
    }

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

    public string Bold(string text) => Wrap(text, "\x1b[1m");
    public string Dim(string text) => Wrap(text, "\x1b[2m");
    public string Red(string text) => Wrap(text, "\x1b[31m");
    public string Yellow(string text) => Wrap(text, "\x1b[33m");
    public string Cyan(string text) => Wrap(text, "\x1b[36m");
    public string Green(string text) => Wrap(text, "\x1b[32m");

    private string Wrap(string text, string code) =>
        Enabled ? $"{code}{text}\x1b[0m" : text;
}
