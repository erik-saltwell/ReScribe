using ReScribe.Core.Config;
using ReScribe.Core.Llm;
using ReScribe.Core.Models;

namespace ReScribe.Core.Test.Config;

public sealed class CredentialsStoreTests
{
    [Fact]
    public void FileCredentialsStore_SetGetClear_UsesOwnerOnlyPermissionsOnUnix_AndEnvVarWinsOverStoredKey()
    {
        using var ws = new TempWorkspace();
        var credsPath = Path.Combine(ws.RootPath, "rescribe", "credentials.toml");
        var store = new FileCredentialsStore(credsPath);

        Assert.False(File.Exists(credsPath));
        Assert.False(store.HasApiKey(LlmProviderKind.Anthropic));
        Assert.Null(store.TryGetApiKey(LlmProviderKind.Anthropic));

        const string storedSecret = "sk-ant-stored-secret-12345";
        store.SetApiKey(LlmProviderKind.Anthropic, storedSecret);
        Assert.True(File.Exists(credsPath));
        Assert.Equal(storedSecret, store.TryGetApiKey(LlmProviderKind.Anthropic));

        if (!OperatingSystem.IsWindows())
        {
            var mode = File.GetUnixFileMode(credsPath);
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, mode);
        }

        // ConfigResolver + ChatClientFactory pick up stored key when env var is unset
        ws.WriteFile("rescribe.toml", """
            [llm]
            provider = "anthropic"
            model = "claude-haiku-4-5"
            """);

        var emptyEnv = new FakeEnvironmentReader();
        var resolverStored = ConfigResolver.Create(ws.RootPath, CliConfigOverrides.Empty, emptyEnv, credentialsStore: store);
        Assert.True(resolverStored.ProjectConfig.Llm.ApiKeyPresent);
        Assert.Equal(ApiKeySource.CredentialsFile, resolverStored.ProjectConfig.Llm.ApiKeySource);
        resolverStored.ValidateLlmReadyForAnalysis();

        // Env var takes precedence when both are present
        var withEnv = new FakeEnvironmentReader(new Dictionary<string, string> { ["ANTHROPIC_API_KEY"] = "sk-ant-env-override" });
        var resolverEnv = ConfigResolver.Create(ws.RootPath, CliConfigOverrides.Empty, withEnv, credentialsStore: store);
        Assert.True(resolverEnv.ProjectConfig.Llm.ApiKeyPresent);
        Assert.Equal(ApiKeySource.Environment, resolverEnv.ProjectConfig.Llm.ApiKeySource);

        // ChatClientFactory constructs AnthropicChatClient from stored credentials without throwing
        var factory = new ChatClientFactory(emptyEnv, credentialsStore: store);
        using var client = factory.Create(resolverStored);
        Assert.IsType<AnthropicChatClient>(client);

        // Clear single key removes file when last entry deleted
        Assert.True(store.ClearApiKey(LlmProviderKind.Anthropic));
        Assert.False(File.Exists(credsPath));
        Assert.False(store.HasApiKey(LlmProviderKind.Anthropic));
    }
}
