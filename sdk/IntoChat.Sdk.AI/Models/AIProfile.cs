using System.Collections.ObjectModel;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;

namespace IntoChat.Sdk.AI.Models;

public sealed record AIProfile
{
    public IReadOnlyDictionary<(Where Where, ModelRole Role), ModelCard> Roles { get; }

    public AIProfile(IReadOnlyDictionary<(Where Where, ModelRole Role), ModelCard> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        Roles = new ReadOnlyDictionary<(Where, ModelRole), ModelCard>(new Dictionary<(Where, ModelRole), ModelCard>(roles));
    }

    public bool HasDevice => Roles.Keys.Any(static k => k.Where == Where.Device);
    public bool HasCloud => Roles.Keys.Any(static k => k.Where != Where.Device);

    public IEnumerable<KeyValuePair<ModelRole, ModelCard>> DeviceRoles
        => Roles.Where(static kv => kv.Key.Where == Where.Device).Select(static kv => new KeyValuePair<ModelRole, ModelCard>(kv.Key.Role, kv.Value));
    public IEnumerable<KeyValuePair<ModelRole, ModelCard>> CloudRoles
        => Roles.Where(static kv => kv.Key.Where != Where.Device).Select(static kv => new KeyValuePair<ModelRole, ModelCard>(kv.Key.Role, kv.Value));

    public static AIProfile Local { get; } = new(new Dictionary<(Where, ModelRole), ModelCard>
    {
        [(Where.Device, ModelRole.Medium)] = KnownModels.Qwen38B,
        [(Where.Device, ModelRole.Hard)] = KnownModels.Qwen3Abliterated14B,
        [(Where.Device, ModelRole.Light)] = KnownModels.Lfm317BUncensored,
        [(Where.Device, ModelRole.Vision)] = KnownModels.Gemma412B,
        [(Where.Device, ModelRole.Embed)] = KnownModels.SnowflakeArcticEmbedMv2,
        [(Where.Device, ModelRole.Hear)] = KnownModels.WhisperLargeV3Turbo,
        [(Where.Device, ModelRole.Speak)] = KnownModels.Kokoro82M,
        [(Where.Device, ModelRole.Talk)] = KnownModels.Lfm317BUncensored,
    });

    public static AIProfile Cloud { get; } = new(new Dictionary<(Where, ModelRole), ModelCard>
    {
        [(Where.Cloud, ModelRole.Medium)] = KnownModels.FoundryDeepSeekV41Flash,
        [(Where.Cloud, ModelRole.Light)] = KnownModels.FoundryGpt54Mini,
        [(Where.Cloud, ModelRole.Hard)] = KnownModels.FoundryO4Mini,
        [(Where.Cloud, ModelRole.Hear)] = KnownModels.FoundryGpt4oMiniTranscribe,
        [(Where.Cloud, ModelRole.Speak)] = KnownModels.FoundryGpt4oMiniTts,
        [(Where.Cloud, ModelRole.Talk)] = KnownModels.FoundryGptRealtime,
        [(Where.Cloud, ModelRole.Embed)] = KnownModels.FoundryTextEmbedding3Small,
        [(Where.Cloud, ModelRole.Vision)] = KnownModels.FoundryGptImage1,
    });

    public static AIProfile Hybrid { get; } = Local + Cloud;

    public static AIProfile SovereignJarvis { get; } = new(new Dictionary<(Where, ModelRole), ModelCard>
    {
        [(Where.Device, ModelRole.Medium)] = KnownModels.Qwen38B,
        [(Where.Device, ModelRole.Hard)] = KnownModels.Qwen3Abliterated14B,
        [(Where.Device, ModelRole.Light)] = KnownModels.Lfm317BUncensored,
        [(Where.Device, ModelRole.Vision)] = KnownModels.Gemma412B,
        [(Where.Device, ModelRole.Embed)] = KnownModels.SnowflakeArcticEmbedMv2,
        [(Where.Device, ModelRole.Hear)] = KnownModels.WhisperSmall,
        [(Where.Device, ModelRole.Speak)] = KnownModels.Kokoro82M,
        [(Where.Device, ModelRole.Talk)] = KnownModels.Lfm317BUncensored,
        [(Where.Cloud, ModelRole.Medium)] = KnownModels.DeepSeekV41Flash,
        [(Where.Cloud, ModelRole.Light)] = KnownModels.DeepSeekV41Flash,
        [(Where.Cloud, ModelRole.Hard)] = KnownModels.DeepSeekV41Flash,
        [(Where.Cloud, ModelRole.Hear)] = KnownModels.Gpt4oMiniTranscribe,
        [(Where.Cloud, ModelRole.Speak)] = KnownModels.Gpt4oMiniTts,
        [(Where.Cloud, ModelRole.Embed)] = KnownModels.TextEmbedding3Small,
    });

    public static AIProfile operator +(AIProfile left, AIProfile right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        var merged = new Dictionary<(Where, ModelRole), ModelCard>(left.Roles);
        foreach (var (key, card) in right.Roles) { merged[key] = card; }
        return new AIProfile(merged);
    }

    public AIProfile With(ModelRole role, ModelCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        var where = card.Where == Where.Device ? Where.Device : Where.Cloud;
        return this + new AIProfile(new Dictionary<(Where, ModelRole), ModelCard> { [(where, role)] = card });
    }

    public static AIProfile FromName(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "cloud" => Cloud,
        "hybrid" or "local+cloud" or "localcloud" => Hybrid,
        "sovereign-jarvis" or "sovereignjarvis" or "jarvis" => SovereignJarvis,
        _ => Local,
    };
}
