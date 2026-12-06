using System;

namespace EvalSubject;

public sealed class ConnectionSettings
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan MinTimeout = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan MaxTimeout = TimeSpan.FromMinutes(5);

    public TimeSpan? ConfiguredTimeout { get; init; }

    /// <summary>
    /// Gets the effective connection timeout: <see cref="DefaultTimeout"/> (30 seconds) when <see cref="ConfiguredTimeout"/> is <see langword="null"/>,
    /// or <see cref="ConfiguredTimeout"/> clamped to the inclusive range [<see cref="MinTimeout"/>, <see cref="MaxTimeout"/>] (1 second to 5 minutes).
    /// </summary>
    public TimeSpan EffectiveTimeout
    {
        get
        {
            if (ConfiguredTimeout is null) return DefaultTimeout;
            if (ConfiguredTimeout.Value < MinTimeout) return MinTimeout;
            if (ConfiguredTimeout.Value > MaxTimeout) return MaxTimeout;
            return ConfiguredTimeout.Value;
        }
    }
}
