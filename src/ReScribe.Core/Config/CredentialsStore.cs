using System.Text;
using ReScribe.Core.Models;
using Tomlyn;
using Tomlyn.Model;

namespace ReScribe.Core.Config;

/// <summary>
/// Specifies where ReScribe obtains its API key: <see cref="None"/> disables key lookup, <see cref="Environment"/> reads it from an environment variable, and <see cref="CredentialsFile"/> reads it from a credentials file.
/// </summary>
public enum ApiKeySource
{
    /// <summary>
    /// Indicates that no API key source is configured, so no key is resolved from configuration or the environment.
    /// </summary>
    None,
    /// <summary>Indicates that the API key is read from an environment variable at runtime.</summary>
    Environment,
    /// <summary>
    /// Indicates that the API key is read from a credentials file managed by the local tool configuration.
    /// </summary>
    CredentialsFile
}

/// <summary>
/// Defines storage for per-provider LLM API keys, persisted at <see cref="FilePath"/>, with operations to read, check, set, clear, and enumerate configured providers.
/// </summary>
public interface ICredentialsStore
{
    /// <summary>Gets the file system path of the file that backs this credentials store.</summary>
    string FilePath { get; }

    /// <summary>
    /// Returns the API key stored for <paramref name="provider"/>, or <see langword="null"/> if no key is available for that provider.
    /// </summary>
    /// <param name="provider">The LLM provider whose API key to retrieve.</param>
    /// <returns>
    /// The stored API key for <paramref name="provider"/>, or <see langword="null"/> if none is stored.
    /// </returns>
    string? TryGetApiKey(LlmProviderKind provider);

    /// <summary>Determines whether an API key is stored for the specified <paramref name="provider"/>.</summary>
    /// <param name="provider">The LLM provider to check for a stored API key.</param>
    /// <returns>
    /// <see langword="true"/> if an API key is stored for <paramref name="provider"/>; otherwise, <see langword="false"/>.
    /// </returns>
    bool HasApiKey(LlmProviderKind provider);

    /// <summary>
    /// Returns the LLM provider kinds that currently have stored credentials in the credentials store.
    /// </summary>
    /// <returns>The <see cref="LlmProviderKind"/> values for which credentials are configured.</returns>
    IReadOnlyList<LlmProviderKind> ListConfiguredProviders();

    /// <summary>Stores the API key used to authenticate requests to the specified LLM provider.</summary>
    /// <param name="provider">
    /// The <see cref="ReScribe.Core.Models.LlmProviderKind"/> identifying the provider whose key is set.
    /// </param>
    /// <param name="apiKey">The API key to store for <paramref name="provider"/>.</param>
    void SetApiKey(LlmProviderKind provider, string apiKey);

    /// <summary>
    /// Clears the stored API key for the specified <paramref name="provider"/> from the credentials store.
    /// </summary>
    /// <param name="provider">The LLM provider whose API key is to be cleared.</param>
    /// <returns><see langword="true"/> if a stored API key was cleared; otherwise, <see langword="false"/>.</returns>
    bool ClearApiKey(LlmProviderKind provider);

    /// <summary>Removes all stored credentials from the credentials store.</summary>
    /// <returns>The number of credentials that were removed.</returns>
    int ClearAll();
}

/// <summary>
/// A read-only <see cref="ICredentialsStore"/> implementation that never stores or returns API keys. <see cref="FilePath"/> is empty, <see cref="TryGetApiKey"/> and lookups report no key, <see cref="ListConfiguredProviders"/> returns an empty list, and <see cref="SetApiKey"/> throws <see cref="NotSupportedException"/>. Use <see cref="Instance"/> to obtain the shared instance.
/// </summary>
public sealed class EmptyCredentialsStore : ICredentialsStore
{
    /// <summary>
    /// Gets the shared singleton instance of <see cref="EmptyCredentialsStore"/>, which represents a credentials store that contains no credentials.
    /// </summary>
    public static EmptyCredentialsStore Instance { get; } = new();

    /// <summary>
    /// Returns an empty string as the file path, indicating that no credentials file is associated with this store.
    /// </summary>
    public string FilePath => string.Empty;

    /// <summary>
    /// Always returns <see langword="null"/>, indicating that no API key is stored for <paramref name="provider"/>.
    /// </summary>
    /// <param name="provider">The LLM provider whose API key is requested. The value is not inspected.</param>
    /// <returns>Always <see langword="null"/>.</returns>
    public string? TryGetApiKey(LlmProviderKind provider) => null;

    /// <summary>
    /// Always reports that no API key is stored for <paramref name="provider"/>, regardless of the provider specified.
    /// </summary>
    /// <param name="provider">The LLM provider whose API key presence is checked.</param>
    /// <returns>Always <see langword="false"/>.</returns>
    public bool HasApiKey(LlmProviderKind provider) => false;

    /// <summary>
    /// Returns an empty list of configured LLM providers, indicating that this store holds no provider credentials.
    /// </summary>
    /// <returns>
    /// An empty <see cref="System.Collections.Generic.IReadOnlyList{T}"/> of <see cref="LlmProviderKind"/> values.
    /// </returns>
    public IReadOnlyList<LlmProviderKind> ListConfiguredProviders() => [];

    /// <summary>
    /// Always throws <see cref="System.NotSupportedException"/> because this store is read-only and does not persist credentials.
    /// </summary>
    /// <param name="provider">
    /// The LLM provider whose API key would be set. The value is not used because the operation always throws.
    /// </param>
    /// <param name="apiKey">
    /// The API key that would be stored. The value is not used because the operation always throws.
    /// </param>
    public void SetApiKey(LlmProviderKind provider, string apiKey) =>
        throw new NotSupportedException("EmptyCredentialsStore is read-only.");

    /// <summary>
    /// Always returns <see langword="false"/> and does not remove any stored API key, since this store holds no credentials.
    /// </summary>
    /// <param name="provider">The LLM provider whose API key would be cleared; the value is not used.</param>
    /// <returns>Always <see langword="false"/>, indicating that no API key was cleared.</returns>
    public bool ClearApiKey(LlmProviderKind provider) => false;

    /// <summary>
    /// Clears all stored credentials and reports zero entries removed, as this empty store holds no credentials.
    /// </summary>
    /// <returns>The number of credentials removed, which is always <c>0</c>.</returns>
    public int ClearAll() => 0;
}

/// <summary>
/// File-backed implementation of <see cref="ICredentialsStore"/> that persists per-provider LLM API keys in a TOML file at <see cref="FilePath"/>. The constructor throws <see cref="ArgumentException"/> if <c>filePath</c> is <see langword="null"/>, empty, or whitespace, and stores its full path. <see cref="SetApiKey"/> trims the key and throws <see cref="ConfigurationException"/> if it is empty, and reads of a malformed or unsupported credentials file throw <see cref="ConfigurationException"/>."}],"use_inheritdoc":false}
/// </summary>
public sealed class FileCredentialsStore : ICredentialsStore
{
    /// <summary>
    /// Specifies the schema version number written to and expected in credentials store files managed by <see cref="FileCredentialsStore"/>.
    /// </summary>
    public const int CurrentSchemaVersion = 1;
    /// <summary>
    /// The file name, <c>credentials.toml</c>, used for the credentials file stored by <see cref="FileCredentialsStore"/>.
    /// </summary>
    public const string FileName = "credentials.toml";

    private readonly string _filePath;

    /// <summary>
    /// Creates a credentials store that persists to the file at the absolute form of <paramref name="filePath"/>. Throws <see cref="ArgumentException"/> if <paramref name="filePath"/> is <see langword="null"/>, empty, or consists only of white-space characters.
    /// </summary>
    /// <param name="filePath">
    /// The path of the credentials file, resolved to its full path when the store is created. Must not be <see langword="null"/>, empty, or white space.
    /// </param>
    public FileCredentialsStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = Path.GetFullPath(filePath);
    }

    /// <summary>
    /// Gets the full path of the credentials file used by this store, as resolved when the store was created.
    /// </summary>
    public string FilePath => _filePath;

    /// <summary>
    /// Creates a <see cref="FileCredentialsStore"/> that persists to the default ReScribe credentials file path resolved from <paramref name="userHomeOverride"/> and <paramref name="env"/>.
    /// </summary>
    /// <param name="userHomeOverride">
    /// An optional home directory that replaces the system user profile when non-whitespace; <see langword="null"/> or whitespace uses the system default.
    /// </param>
    /// <param name="env">
    /// The environment reader used to resolve the default path, or <see langword="null"/> to use the process environment.
    /// </param>
    /// <returns>A credentials store bound to the resolved default credentials file path.</returns>
    public static FileCredentialsStore CreateDefault(
        string? userHomeOverride = null,
        IEnvironmentReader? env = null) =>
        new(ResolveDefaultFilePath(userHomeOverride, env));

    /// <summary>
    /// Resolves the platform-specific file path for the ReScribe credentials file, using <paramref name="userHomeOverride"/> as the home directory when it is non-whitespace. On Windows the path is under the application data folder, and on other platforms it honors <c>XDG_CONFIG_HOME</c> when no home override is supplied, otherwise it falls back to <c>~/.config/rescribe</c> under the user home. Throws <see cref="ConfigurationException"/> if the application data folder (Windows) or the user home directory (non-Windows) cannot be resolved.
    /// </summary>
    /// <param name="userHomeOverride">
    /// An optional home directory path that replaces the system user profile or application data location when non-whitespace; <see langword="null"/> or whitespace uses the system default.
    /// </param>
    /// <param name="env">
    /// The environment reader used to read <c>XDG_CONFIG_HOME</c> on non-Windows platforms, or <see langword="null"/> to use the process environment.
    /// </param>
    /// <returns>The full path to the <c>credentials.toml</c> file in the ReScribe configuration directory.</returns>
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

    /// <summary>
    /// Returns the configured API key for <paramref name="provider"/> from the credentials file, or <see langword="null"/> if no key is stored for that provider or the stored key is empty or whitespace. Throws <see cref="ConfigurationException"/> if the credentials file is malformed or has an unsupported schema version.
    /// </summary>
    /// <param name="provider">The LLM provider whose API key to retrieve.</param>
    /// <returns>
    /// The trimmed API key for <paramref name="provider"/>, or <see langword="null"/> if no usable key is available.
    /// </returns>
    public string? TryGetApiKey(LlmProviderKind provider)
    {
        var entries = LoadMap();
        return entries.TryGetValue(provider, out var key) && !string.IsNullOrWhiteSpace(key)
            ? key
            : null;
    }

    /// <inheritdoc/>
    public bool HasApiKey(LlmProviderKind provider) => TryGetApiKey(provider) is not null;

    /// <inheritdoc/>
    public IReadOnlyList<LlmProviderKind> ListConfiguredProviders()
    {
        var entries = LoadMap();
        return entries.Keys
            .OrderBy(p => ConfigParsingHelpers.FormatProvider(p), StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Stores the trimmed API key for <paramref name="provider"/> in the credentials file, replacing any existing key for that provider. Throws <see cref="ConfigurationException"/> if the trimmed key is empty or whitespace-only.
    /// </summary>
    /// <param name="provider">The <see cref="ReScribe.Core.Models.LlmProviderKind"/> whose key is set.</param>
    /// <param name="apiKey">
    /// The API key to store. Leading and trailing whitespace is removed before storage. A <see langword="null"/> value is treated as empty and throws <see cref="ConfigurationException"/>.
    /// </param>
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

    /// <summary>
    /// Removes the stored API key for <paramref name="provider"/> from the credentials file. If no entries remain afterward, the file is deleted; otherwise the file is atomically rewritten with the remaining entries. Throws <see cref="ConfigurationException"/> if the existing credentials file is malformed.
    /// </summary>
    /// <param name="provider">The provider whose API key should be removed.</param>
    /// <returns>
    /// <see langword="true"/> if an API key for <paramref name="provider"/> was found and removed; otherwise, <see langword="false"/>, including when the credentials file does not exist.
    /// </returns>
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

    /// <summary>
    /// Deletes the credentials file at the configured path and returns the number of provider entries it contained. Throws <see cref="ConfigurationException"/> if the existing file is malformed or fails schema validation, in which case the file is not deleted.
    /// </summary>
    /// <returns>
    /// The number of provider entries that were in the deleted file, or <c>0</c> if the file did not exist.
    /// </returns>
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
