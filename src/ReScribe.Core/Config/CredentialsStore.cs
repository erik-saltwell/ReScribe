using System.Text;
using ReScribe.Core.Models;
using Tomlyn;
using Tomlyn.Model;

namespace ReScribe.Core.Config;

public enum ApiKeySource
{
    None,
    Environment,
    CredentialsFile
}

public interface ICredentialsStore
{
    string FilePath { get; }

    string? TryGetApiKey(LlmProviderKind provider);

    bool HasApiKey(LlmProviderKind provider);

    IReadOnlyList<LlmProviderKind> ListConfiguredProviders();

    void SetApiKey(LlmProviderKind provider, string apiKey);

    bool ClearApiKey(LlmProviderKind provider);

    int ClearAll();
}

public sealed class EmptyCredentialsStore : ICredentialsStore
{
    public static EmptyCredentialsStore Instance { get; } = new();

    public string FilePath => string.Empty;

    public string? TryGetApiKey(LlmProviderKind provider) => null;

    public bool HasApiKey(LlmProviderKind provider) => false;

    public IReadOnlyList<LlmProviderKind> ListConfiguredProviders() => [];

    public void SetApiKey(LlmProviderKind provider, string apiKey) =>
        throw new NotSupportedException("EmptyCredentialsStore is read-only.");

    public bool ClearApiKey(LlmProviderKind provider) => false;

    public int ClearAll() => 0;
}

/// <summary>
/// Manages durable, ReScribe-isolated user-level API credentials stored outside Git repositories:
/// - Linux/macOS: <c>$XDG_CONFIG_HOME/rescribe/credentials.toml</c> or <c>~/.config/rescribe/credentials.toml</c> (<c>0600</c> owner-only permissions).
/// - Windows: <c>%APPDATA%\rescribe\credentials.toml</c>.
/// Stores credentials ONLY (never policy or model settings) so local and CI runs remain consistent.
/// Environment variables always take precedence over stored credentials.
/// </summary>
public sealed class FileCredentialsStore : ICredentialsStore
{
    public const int CurrentSchemaVersion = 1;
    public const string FileName = "credentials.toml";

    private readonly string _filePath;

    public FileCredentialsStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = Path.GetFullPath(filePath);
    }

    public string FilePath => _filePath;

    public static FileCredentialsStore CreateDefault(
        string? userHomeOverride = null,
        IEnvironmentReader? env = null) =>
        new(ResolveDefaultFilePath(userHomeOverride, env));

    public static string ResolveDefaultFilePath(
        string? userHomeOverride = null,
        IEnvironmentReader? env = null)
    {
        if (OperatingSystem.IsWindows())
        {
            var appData = !string.IsNullOrWhiteSpace(userHomeOverride)
                ? Path.Combine(Path.GetFullPath(userHomeOverride), "AppData", "Roaming")
                : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

            if (string.IsNullOrWhiteSpace(appData))
            {
                throw new ConfigurationException(
                    "Unable to resolve %APPDATA% for ReScribe credentials storage.");
            }

            return Path.Combine(appData, "rescribe", FileName);
        }

        if (string.IsNullOrWhiteSpace(userHomeOverride))
        {
            var xdg = (env ?? SystemEnvironmentReader.Instance).GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (!string.IsNullOrWhiteSpace(xdg))
            {
                return Path.Combine(Path.GetFullPath(xdg), "rescribe", FileName);
            }
        }

        var home = !string.IsNullOrWhiteSpace(userHomeOverride)
            ? Path.GetFullPath(userHomeOverride)
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        if (string.IsNullOrWhiteSpace(home))
        {
            throw new ConfigurationException(
                "Unable to resolve user home directory for ReScribe credentials storage.");
        }

        return Path.Combine(home, ".config", "rescribe", FileName);
    }

    public string? TryGetApiKey(LlmProviderKind provider)
    {
        var entries = LoadMap();
        return entries.TryGetValue(provider, out var key) && !string.IsNullOrWhiteSpace(key)
            ? key
            : null;
    }

    public bool HasApiKey(LlmProviderKind provider) => TryGetApiKey(provider) is not null;

    public IReadOnlyList<LlmProviderKind> ListConfiguredProviders()
    {
        var entries = LoadMap();
        return entries.Keys
            .OrderBy(p => ConfigParsingHelpers.FormatProvider(p), StringComparer.Ordinal)
            .ToArray();
    }

    public void SetApiKey(LlmProviderKind provider, string apiKey)
    {
        var trimmed = apiKey?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new ConfigurationException("API key cannot be empty.");
        }

        var entries = LoadMap();
        entries[provider] = trimmed;
        SaveMapAtomic(entries);
    }

    public bool ClearApiKey(LlmProviderKind provider)
    {
        if (!File.Exists(_filePath))
        {
            return false;
        }

        var entries = LoadMap();
        if (!entries.Remove(provider))
        {
            return false;
        }

        if (entries.Count == 0)
        {
            File.Delete(_filePath);
        }
        else
        {
            SaveMapAtomic(entries);
        }

        return true;
    }

    public int ClearAll()
    {
        if (!File.Exists(_filePath))
        {
            return 0;
        }

        var count = LoadMap().Count;
        File.Delete(_filePath);
        return count;
    }

    private Dictionary<LlmProviderKind, string> LoadMap()
    {
        var map = new Dictionary<LlmProviderKind, string>();
        if (!File.Exists(_filePath))
        {
            return map;
        }

        var content = File.ReadAllText(_filePath, Encoding.UTF8);
        if (string.IsNullOrWhiteSpace(content))
        {
            return map;
        }

        TomlTable table;
        try
        {
            table = TomlSerializer.Deserialize<TomlTable>(content)
                ?? throw new ConfigurationException($"Credentials file '{_filePath}' is empty.", _filePath);
        }
        catch (ConfigurationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new ConfigurationException($"Malformed TOML in credentials file '{_filePath}': {ex.Message}", _filePath);
        }

        if (!table.TryGetValue("schema_version", out var svObj) || svObj is not long sv || sv != CurrentSchemaVersion)
        {
            throw new ConfigurationException(
                $"Unsupported or missing 'schema_version' in credentials file '{_filePath}'. Expected {CurrentSchemaVersion}.",
                _filePath);
        }

        if (table.TryGetValue("providers", out var provObj))
        {
            if (provObj is not TomlTable provTable)
            {
                throw new ConfigurationException(
                    $"'[providers]' in credentials file '{_filePath}' must be a TOML table.",
                    _filePath);
            }

            foreach (var (rawKey, rawVal) in provTable)
            {
                if (!ConfigParsingHelpers.TryParseProvider(rawKey, out var provider))
                {
                    throw new ConfigurationException(
                        $"Unknown provider '{rawKey}' in credentials file '{_filePath}'.",
                        _filePath);
                }

                if (rawVal is not string secret || string.IsNullOrWhiteSpace(secret))
                {
                    throw new ConfigurationException(
                        $"Provider '{rawKey}' in credentials file '{_filePath}' must have a non-empty string key.",
                        _filePath);
                }

                map[provider] = secret.Trim();
            }
        }

        return map;
    }

    private void SaveMapAtomic(Dictionary<LlmProviderKind, string> entries)
    {
        var dir = Path.GetDirectoryName(_filePath)
            ?? throw new ConfigurationException($"Invalid credentials file path '{_filePath}'.");

        Directory.CreateDirectory(dir);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var sb = new StringBuilder();
        sb.Append("schema_version = ").Append(CurrentSchemaVersion).Append('\n');
        sb.Append('\n');
        sb.Append("[providers]\n");

        foreach (var kv in entries.OrderBy(k => ConfigParsingHelpers.FormatProvider(k.Key), StringComparer.Ordinal))
        {
            var provName = ConfigParsingHelpers.FormatProvider(kv.Key);
            sb.Append(provName).Append(" = ").Append(EscapeTomlString(kv.Value)).Append('\n');
        }

        var tempPath = Path.Combine(dir, $".{FileName}.{Guid.NewGuid():N}.tmp");
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                // Create temp file with owner-only 0600 permissions before writing secret bytes!
                var opts = new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    Share = FileShare.None,
                    UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                };
                using var fs = new FileStream(tempPath, opts);
                using var writer = new StreamWriter(fs, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                writer.Write(sb.ToString());
                writer.Flush();
            }
            else
            {
                File.WriteAllText(tempPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }

            File.Move(tempPath, _filePath, overwrite: true);

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(_filePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch (IOException) { }
            }
        }
    }

    private static string EscapeTomlString(string value)
    {
        var sb = new StringBuilder(value.Length + 2);
        sb.Append('"');
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\r': sb.Append("\\r"); break;
                case '\n': sb.Append("\\n"); break;
                case '\t': sb.Append("\\t"); break;
                default: sb.Append(ch); break;
            }
        }

        sb.Append('"');
        return sb.ToString();
    }
}
