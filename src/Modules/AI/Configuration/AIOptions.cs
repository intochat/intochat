using System.Text.Json.Serialization;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Modules.Options;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.AI;

public sealed class AIOptions : IModuleOptions
{
    public AIRoleOptions Roles { get; set; } = new();
    public string? Reasoning { get; set; }
    public int? MaxOutputTokens { get; set; }
    public AITelemetryOptions Telemetry { get; set; } = new();
    public AIProviderOptions OpenAI { get; set; } = new();
    public AIProviderOptions Anthropic { get; set; } = new();
    public AIProviderOptions Google { get; set; } = new();
    public AIProviderOptions XAI { get; set; } = new();
    public AIProviderOptions OpenRouter { get; set; } = new();
    public AzureFoundryOptions AzureFoundry { get; set; } = new();
    public OllamaOptions Ollama { get; set; } = new();
    public SystemOneOptions SystemOne { get; set; } = new();
    public AIHostingOptions Hosting { get; set; } = new();

    // Set from the topology, never from settings: true only when the kernel runs on the person's own machine, so a provider
    // endpoint on loopback (a local OpenAI-compatible server) may be called. A hosted kernel never reaches its own loopback.
    // The host is the bind policy's (EgressHosting.HostOf), so the provider client's loopback reach is never picked here.
    [JsonIgnore]
    internal EgressHost EgressHost { get; set; } = EgressHost.Hosted;

    [JsonIgnore]
    internal bool LoopbackReachable => EgressHost.LoopbackReachable;
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public Dictionary<string, AIModelProfileOptions> ModelProfiles { get; } = new(StringComparer.OrdinalIgnoreCase);

    public AIProviderOptions Provider(AiProvider provider) => provider switch
    {
        AiProvider.OpenAI => OpenAI,
        AiProvider.Anthropic => Anthropic,
        AiProvider.Google => Google,
        AiProvider.XAI => XAI,
        AiProvider.OpenRouter => OpenRouter,
        AiProvider.AzureFoundry => AzureFoundry,
        AiProvider.Ollama => Ollama,
        _ => throw new NotSupportedException($"{provider} has no hosted provider settings."),
    };

    // Options validate only their own values; model ids are resolved at bind in AIModuleHosting and ModelCatalog.
    public void Validate() { }
}
