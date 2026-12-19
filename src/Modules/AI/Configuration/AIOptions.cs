using System.Collections.Immutable;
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

    public void Validate() { }
}

public sealed class AIRoleOptions
{
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public Dictionary<ModelRole, string> Device { get; } = [];

    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public Dictionary<ModelRole, string> Cloud { get; } = [];

    public RoleMap ToRoleMap()
        => new(BuildRoleMap(Device), BuildRoleMap(Cloud));

    private static ImmutableDictionary<ModelRole, ModelId> BuildRoleMap(Dictionary<ModelRole, string> source)
    {
        var builder = ImmutableDictionary.CreateBuilder<ModelRole, ModelId>();
        foreach (var (role, raw) in source)
        {
            if (string.IsNullOrWhiteSpace(raw)) { continue; }
            builder[role] = KnownModels.Find(raw)?.Id ?? new ModelId(raw.Trim());
        }
        return builder.ToImmutable();
    }
}

public sealed class AIHostingOptions
{
    public int? MaxConcurrentRequests { get; set; }
    public int? MaxExecutionSeconds { get; set; }
    public int? MaxOutputTokens { get; set; }
    public List<string> Llms { get; set; } = [];
    public List<string> Embeddings { get; set; } = [];
    public List<string> SystemOnes { get; set; } = [];
}

public sealed class AIModelOptions
{
    public string? Model { get; set; }
}

public sealed class AIModelProfileOptions
{
    public string? Provider { get; set; }
    public string? Model { get; set; }
    public string? Endpoint { get; set; }
    public string? Reasoning { get; set; }
    public int? MaxOutputTokens { get; set; }
    public Abilities? Capabilities { get; set; }
    public long? ContextWindowTokens { get; set; }
    public int? MaximumOutputTokens { get; set; }
    public bool? SupportsTemperature { get; set; }
    public bool? SupportsTopP { get; set; }
    public List<string>? AllowedReasoning { get; set; }
}

public class AIProviderOptions
{
    public string? Endpoint { get; set; }
}

public sealed class AzureFoundryOptions : AIProviderOptions
{
    public bool UseEntraId { get; set; } = true;
}

public sealed class OllamaOptions : AIProviderOptions
{
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public Dictionary<string, AIModelOptions> Models { get; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class AITelemetryOptions
{
    public bool? EnableSensitiveData { get; set; }
}
