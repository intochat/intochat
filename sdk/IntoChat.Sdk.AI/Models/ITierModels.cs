using System.Text.Json.Serialization;
using IntoChat.Contracts;
using IntoChat.Sdk.AI.Agents;
using Orleans.Concurrency;

namespace IntoChat.Sdk.AI;

[JsonConverter(typeof(JsonStringEnumConverter<ModelTier>))]
public enum ModelTier
{
    Light = 0,
    Medium = 1,
    Hard = 2,
}

public static class ModelTierExtensions
{
    public static ModelRole ToModelRole(this ModelTier tier) => tier switch
    {
        ModelTier.Light => ModelRole.Fast,
        ModelTier.Hard => ModelRole.Deep,
        _ => ModelRole.Chat,
    };

    public static ModelTier FromModelRole(ModelRole role) => role switch
    {
        ModelRole.Fast => ModelTier.Light,
        ModelRole.Deep or ModelRole.Code => ModelTier.Hard,
        _ => ModelTier.Medium,
    };

    public static bool TryParseTier(string? raw, out ModelTier tier)
    {
        switch (raw?.Trim().ToLowerInvariant())
        {
            case "light" or "fast" or "spark":
                tier = ModelTier.Light;
                return true;
            case "medium" or "chat" or "balanced":
                tier = ModelTier.Medium;
                return true;
            case "hard" or "deep" or "code" or "heavy":
                tier = ModelTier.Hard;
                return true;
            default:
                tier = ModelTier.Medium;
                return false;
        }
    }
}

public interface ITierModel : INeuron
{
    Task<AiAskResult> AskAsync(string prompt, string? systemPrompt = null, CancellationToken ct = default);

    Task<string> ClassifyJsonAsync(string prompt, string jsonSchema, string? systemPrompt = null, CancellationToken ct = default);

    [ReadOnly]
    Task<ModelDescriptorDto> DescribeAsync(CancellationToken ct = default);
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface ILightModel : ITierModel
{
    public const string TypeName = "os.ai.model.light";
    public const string DefaultKey = "default";
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IMediumModel : ITierModel
{
    public const string TypeName = "os.ai.model.medium";
    public const string DefaultKey = "default";
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IHardModel : ITierModel
{
    public const string TypeName = "os.ai.model.hard";
    public const string DefaultKey = "default";
}
