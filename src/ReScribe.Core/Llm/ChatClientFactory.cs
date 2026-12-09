using Microsoft.Extensions.AI;
using ReScribe.Core.Config;
using ReScribe.Core.Models;

namespace ReScribe.Core.Llm;

/// <summary>
/// Instantiates a configured <see cref="IChatClient"/> after enforcing the V1 explicit opt-in guard
/// (`RS9001` if provider/model/endpoint/env var is missing). Credentials are read strictly from
/// environment variables and never persisted or logged.
/// </summary>
public sealed class ChatClientFactory
{
    private readonly IEnvironmentReader _environmentReader;
    private readonly ICredentialsStore _credentialsStore;
    private readonly HttpClient? _sharedHttpClient;

    public ChatClientFactory(
        IEnvironmentReader? environmentReader = null,
        HttpClient? sharedHttpClient = null,
        ICredentialsStore? credentialsStore = null)
    {
        _environmentReader = environmentReader ?? SystemEnvironmentReader.Instance;
        _sharedHttpClient = sharedHttpClient;
        _credentialsStore = credentialsStore ??
                            (ReferenceEquals(_environmentReader, SystemEnvironmentReader.Instance)
                                ? FileCredentialsStore.CreateDefault(env: _environmentReader)
                                : EmptyCredentialsStore.Instance);
    }

    public IChatClient Create(ConfigResolver configResolver)
    {
        ArgumentNullException.ThrowIfNull(configResolver);

        // Enforce explicit provider/model/endpoint/API-key guard (RS9001).
        configResolver.ValidateLlmReadyForAnalysis();

        return Create(configResolver.ProjectConfig.Llm);
    }

    public IChatClient Create(ResolvedLlmConfig llmConfig)
    {
        ArgumentNullException.ThrowIfNull(llmConfig);

        if (llmConfig.Provider.Value is not { } provider)
        {
            throw new ConfigurationException(
                "No LLM provider configured. Configure '[llm].provider' in rescribe.toml or pass '--provider NAME'.");
        }

        if (string.IsNullOrWhiteSpace(llmConfig.Model.Value))
        {
            throw new ConfigurationException(
                "No LLM model configured. Configure '[llm].model' in rescribe.toml or pass '--model NAME'.");
        }

        var model = llmConfig.Model.Value;
        var timeout = TimeSpan.FromSeconds(llmConfig.TimeoutSeconds.Value);
        var apiKeyEnv = llmConfig.ApiKeyEnv.Value;
        var apiKey = !string.IsNullOrEmpty(apiKeyEnv)
            ? _environmentReader.GetEnvironmentVariable(apiKeyEnv)
            : null;

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            apiKey = _credentialsStore.TryGetApiKey(provider);
        }

        var requiresKey = provider != LlmProviderKind.OpenAiCompatible ||
                          llmConfig.ApiKeyEnv.Origin.Layer != ConfigLayer.Default;

        if (requiresKey && string.IsNullOrWhiteSpace(apiKey))
        {
            var provName = ConfigParsingHelpers.FormatProvider(provider);
            throw new ConfigurationException(
                $"No API key found for provider '{provName}'. Run 'rescribe auth set {provName}' or set environment variable '{apiKeyEnv}'.");
        }

        return provider switch
        {
            LlmProviderKind.OpenAi or LlmProviderKind.AzureOpenAi or LlmProviderKind.OpenAiCompatible =>
                new OpenAiCompatibleChatClient(
                    provider,
                    model,
                    llmConfig.Endpoint.Value,
                    apiKey,
                    timeout,
                    _sharedHttpClient),

            LlmProviderKind.Anthropic =>
                new AnthropicChatClient(
                    model,
                    llmConfig.Endpoint.Value,
                    apiKey!,
                    timeout,
                    _sharedHttpClient),

            LlmProviderKind.Gemini =>
                new GeminiChatClient(
                    model,
                    llmConfig.Endpoint.Value,
                    apiKey!,
                    timeout,
                    _sharedHttpClient),

            _ => throw new ConfigurationException($"Unsupported LLM provider '{provider}'.")
        };
    }

    public static string BuildModelIdentity(ResolvedLlmConfig llmConfig)
    {
        var provider = llmConfig.Provider.Value is { } p
            ? ConfigParsingHelpers.FormatProvider(p)
            : "none";
        var model = llmConfig.Model.Value ?? "none";
        var endpoint = llmConfig.Endpoint.Value?.ToString() ?? string.Empty;
        return $"{provider}:{model}:{endpoint}";
    }
}
