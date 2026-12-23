using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Modules.AI.Models;

namespace IntoChat.Modules.AI;

internal static class AiIntegrations
{
    internal const string ApiKeyField = "ApiKey";
    internal const string EndpointField = "Endpoint";

    internal static IntegrationSchema OpenAI { get; } = Provider("openai", "OpenAI");
    internal static IntegrationSchema OpenRouter { get; } = Provider("openrouter", "OpenRouter");
    internal static IntegrationSchema AzureFoundry { get; } = IntegrationSchema.For("azure-foundry", "Azure AI Foundry")
        .OffersSecret(ApiKeyField)
        .OffersSetting(EndpointField);

    internal static IntegrationSchema[] Definitions { get; } =
    [
        OpenAI,
        Provider("anthropic", "Anthropic"),
        Provider("google", "Google"),
        Provider("xai", "xAI"),
        OpenRouter,
        AzureFoundry,
    ];

    internal static IntegrationSchema TypeSafe { get; } = Provider("typesafe", "TypeSafe Jev");
    internal static IntegrationSchema[] All { get; } = [.. Definitions, TypeSafe];

    internal static bool IsKeyed(AiProvider provider) => provider is
        AiProvider.OpenAI or AiProvider.Anthropic or AiProvider.Google or
        AiProvider.XAI or AiProvider.OpenRouter or AiProvider.AzureFoundry;

    internal static string IdOf(AiProvider provider) => provider switch
    {
        AiProvider.OpenAI => "openai",
        AiProvider.Anthropic => "anthropic",
        AiProvider.Google => "google",
        AiProvider.XAI => "xai",
        AiProvider.OpenRouter => "openrouter",
        AiProvider.AzureFoundry => "azure-foundry",
        AiProvider.TypeSafe => TypeSafe.Id,
        _ => throw new NotSupportedException($"{provider} is not a key-based provider."),
    };

    internal static string DefaultEndpointOf(AiProvider provider) => provider switch
    {
        AiProvider.OpenAI => "https://api.openai.com/v1",
        AiProvider.Anthropic => "https://api.anthropic.com",
        AiProvider.Google => "https://generativelanguage.googleapis.com/v1beta/openai/",
        AiProvider.XAI => "https://api.x.ai/v1",
        AiProvider.OpenRouter => "https://openrouter.ai/api/v1",
        _ => throw new NotSupportedException($"{provider} has no hosted endpoint."),
    };

    internal static AiProvider[] KeyedProviders { get; } =
    [
        AiProvider.OpenAI,
        AiProvider.Anthropic,
        AiProvider.Google,
        AiProvider.XAI,
        AiProvider.OpenRouter,
        AiProvider.AzureFoundry,
    ];

    private static IntegrationSchema Provider(string id, string displayName)
        => IntegrationSchema.For(id, displayName).RequiresSecret(ApiKeyField).OffersSetting(EndpointField);
}
