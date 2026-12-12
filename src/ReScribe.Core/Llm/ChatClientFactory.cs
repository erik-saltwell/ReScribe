using Microsoft.Extensions.AI;
using ReScribe.Core.Config;
using ReScribe.Core.Models;

namespace ReScribe.Core.Llm;

/// <summary>
/// Creates <see cref="IChatClient"/> instances for configured LLM providers, resolving API keys from the environment, the credentials store, or the configured store fallback. Each created client uses the optional shared <see cref="HttpClient"/> when one was supplied to the constructor.
/// </summary>
public sealed class ChatClientFactory
{
    private readonly IEnvironmentReader _environmentReader;
    private readonly ICredentialsStore _credentialsStore;
    private readonly HttpClient? _sharedHttpClient;

    /// <summary>
    /// Creates a <see cref="ChatClientFactory"/> that resolves its dependencies, defaulting <paramref name="environmentReader"/> to the process environment and <paramref name="credentialsStore"/> to the default file-backed store when the process environment is used, otherwise to an empty store.
    /// </summary>
    /// <param name="environmentReader">
    /// The environment reader used by the factory, or <see langword="null"/> to use the shared process environment reader.
    /// </param>
    /// <param name="sharedHttpClient">
    /// The HTTP client to share with created chat clients, or <see langword="null"/> to not supply one.
    /// </param>
    /// <param name="credentialsStore">
    /// The credentials store to use, or <see langword="null"/> to use the default file-backed store when <paramref name="environmentReader"/> resolves to the process environment, or an empty store otherwise.
    /// </param>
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

    /// <summary>
    /// Creates an <see cref="Microsoft.Extensions.AI.IChatClient"/> for the LLM settings resolved by <paramref name="configResolver"/> after validating that the configuration is ready for analysis. Throws <see cref="System.ArgumentNullException"/> if <paramref name="configResolver"/> is <see langword="null"/>, and propagates <see cref="ReScribe.Core.Config.ConfigurationException"/> from the readiness validation when the LLM provider, model, endpoint, or API key is not ready.
    /// </summary>
    /// <param name="configResolver">
    /// The resolver supplying the project configuration whose LLM settings determine the provider, model, endpoint, and API key used to create the client.
    /// </param>
    /// <returns>
    /// An <see cref="Microsoft.Extensions.AI.IChatClient"/> configured for the resolved LLM provider and model.
    /// </returns>
    public IChatClient Create(ConfigResolver configResolver)
    {
        ArgumentNullException.ThrowIfNull(configResolver);

        // Enforce explicit provider/model/endpoint/API-key guard (RS9001).
        configResolver.ValidateLlmReadyForAnalysis();

        return Create(configResolver.ProjectConfig.Llm);
    }

    /// <summary>
    /// Creates an <see cref="IChatClient"/> for the provider and model in <paramref name="llmConfig"/>, resolving the API key from the environment variable named by its ApiKeyEnv value and then from the credentials store. Throws <see cref="ConfigurationException"/> if the provider or model is missing, the provider is undefined, or a required API key cannot be found.
    /// </summary>
    /// <param name="llmConfig">
    /// The resolved LLM configuration supplying the provider, model, endpoint, timeout, and API key environment variable name. Throws <see cref="ArgumentNullException"/> if <see langword="null"/>. An API key is required for every provider except <c>OpenAiCompatible</c> when the ApiKeyEnv value comes from the default layer.
    /// </param>
    /// <returns>
    /// An <see cref="OpenAiCompatibleChatClient"/> for OpenAI, Azure OpenAI, and OpenAI-compatible providers, an <see cref="AnthropicChatClient"/> for Anthropic, or a <see cref="GeminiChatClient"/> for Gemini.
    /// </returns>
    public IChatClient Create(ResolvedLlmConfig llmConfig)
    {
        ArgumentNullException.ThrowIfNull(llmConfig);

        if (llmConfig.Provider.Value is not { } provider)
        {
            throw new ConfigurationException(
                "No LLM provider configured. Configure '[llm].provider' in rescribe.toml or pass '--provider NAME'.");
        }

        // Reject undefined provider values up front so they never reach credential lookup or provider-name formatting.
        if (!Enum.IsDefined(provider))
        {
            throw new ConfigurationException($"Unsupported LLM provider '{provider}'.");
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

    /// <summary>
    /// Returns a composite identity string of the form <c>provider:model:endpoint</c> for the resolved LLM configuration, substituting <c>none</c> for an unresolved provider or model and an empty string for an unresolved endpoint.
    /// </summary>
    /// <param name="llmConfig">
    /// The resolved LLM configuration to describe. Provider identifiers are formatted through the configuration parsing helper.
    /// </param>
    /// <returns>
    /// The colon-delimited identity string combining the provider identifier, model name, and endpoint URI text.
    /// </returns>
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
