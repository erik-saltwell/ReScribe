using ReScribe.Core.Config;
using ReScribe.Core.Llm;
using ReScribe.Core.Models;
using ReScribe.Core.Test.Config;

namespace ReScribe.Core.Test.Llm;

public sealed class ChatClientFactoryProviderTests
{
    [Fact]
    public void Create_UndefinedProviderValueWithoutApiKey_ThrowsConfigurationException()
    {
        var origin = new ConfigOrigin(ConfigLayer.Toml);
        var config = new ResolvedLlmConfig(
            Provider: new ResolvedValue<LlmProviderKind?>((LlmProviderKind)9999, origin),
            Model: new ResolvedValue<string?>("some-model", origin),
            Endpoint: new ResolvedValue<Uri?>(null, origin),
            ApiKeyEnv: new ResolvedValue<string?>("SOME_API_KEY", origin),
            ApiKeyPresent: false,
            Concurrency: new ResolvedValue<int>(1, origin),
            MaxRetries: new ResolvedValue<int>(1, origin),
            TimeoutSeconds: new ResolvedValue<int>(30, origin));

        var factory = new ChatClientFactory(new FakeEnvironmentReader());

        var ex = Assert.Throws<ConfigurationException>(() => factory.Create(config));
        Assert.Contains("Unsupported LLM provider", ex.Message);
    }
}
