using System.Collections.ObjectModel;

namespace IntoChat.OS.Modules.AI.Models;

/// <summary>
/// Immutable, composable AI model role preset shared between AppHost (Hosting) and Kernel (Client).
/// </summary>
public sealed record AIProfile
{
    public IReadOnlyDictionary<(Where Where, ModelRole Role), ModelCard> Roles { get; }

    public AIProfile(IReadOnlyDictionary<(Where Where, ModelRole Role), ModelCard> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        Roles = new ReadOnlyDictionary<(Where, ModelRole), ModelCard>(
            new Dictionary<(Where, ModelRole), ModelCard>(roles));
    }

    public bool HasDevice => Roles.Keys.Any(static k => k.Where == Where.Device);
    public bool HasCloud => Roles.Keys.Any(static k => k.Where != Where.Device);

    public IEnumerable<KeyValuePair<ModelRole, ModelCard>> DeviceRoles =>
        Roles.Where(static kv => kv.Key.Where == Where.Device)
             .Select(static kv => new KeyValuePair<ModelRole, ModelCard>(kv.Key.Role, kv.Value));

    public IEnumerable<KeyValuePair<ModelRole, ModelCard>> CloudRoles =>
        Roles.Where(static kv => kv.Key.Where != Where.Device)
             .Select(static kv => new KeyValuePair<ModelRole, ModelCard>(kv.Key.Role, kv.Value));

    public static AIProfile Local { get; } = new(new Dictionary<(Where, ModelRole), ModelCard>
    {
        [(Where.Device, ModelRole.Chat)] = KnownModels.Qwen25Coder14BUncensored,
        [(Where.Device, ModelRole.Think)] = KnownModels.Qwen25Coder14BUncensored,
        [(Where.Device, ModelRole.Fast)] = KnownModels.Qwen25Coder14BUncensored,
        [(Where.Device, ModelRole.Embed)] = KnownModels.EmbeddingGemma,
        [(Where.Device, ModelRole.Hear)] = KnownModels.WhisperLargeV3Turbo,
        [(Where.Device, ModelRole.Speak)] = KnownModels.Kokoro82M,
    });

    public static AIProfile Cloud { get; } = new(new Dictionary<(Where, ModelRole), ModelCard>
    {
        [(Where.Cloud, ModelRole.Chat)] = KnownModels.FoundryDeepSeekV41Flash,
        [(Where.Cloud, ModelRole.Fast)] = KnownModels.FoundryGpt54Mini,
        [(Where.Cloud, ModelRole.Think)] = KnownModels.FoundryO4Mini,
        [(Where.Cloud, ModelRole.Hear)] = KnownModels.FoundryGpt4oMiniTranscribe,
        [(Where.Cloud, ModelRole.Speak)] = KnownModels.FoundryGpt4oMiniTts,
        [(Where.Cloud, ModelRole.Talk)] = KnownModels.FoundryGptRealtime,
        [(Where.Cloud, ModelRole.Embed)] = KnownModels.FoundryTextEmbedding3Small,
        [(Where.Cloud, ModelRole.Image)] = KnownModels.FoundryGptImage1,
    });

    /// <summary>
    /// Hybrid profile: Local device models composed with Cloud models.
    /// </summary>
    public static AIProfile Hybrid { get; } = Local + Cloud;

    /// <summary>
    /// Sovereign Jarvis profile: Local zero-latency Voice (<see cref="KnownModels.Kokoro82M"/> + <see cref="KnownModels.WhisperSmall"/>)
    /// with the pure-VRAM local <see cref="KnownModels.Qwen25Coder14BUncensored"/> coding model for Device Chat, Think and Fast,
    /// keeping the OpenRouter <see cref="KnownModels.DeepSeekV41Flash"/> cloud roles as fallback for cloud runs.
    /// </summary>
    public static AIProfile SovereignJarvis { get; } = new(new Dictionary<(Where, ModelRole), ModelCard>
    {
        [(Where.Device, ModelRole.Chat)] = KnownModels.Qwen25Coder14BUncensored,
        [(Where.Device, ModelRole.Think)] = KnownModels.Qwen25Coder14BUncensored,
        [(Where.Device, ModelRole.Fast)] = KnownModels.Qwen25Coder14BUncensored,
        [(Where.Device, ModelRole.Embed)] = KnownModels.EmbeddingGemma,
        [(Where.Device, ModelRole.Hear)] = KnownModels.WhisperSmall,
        [(Where.Device, ModelRole.Speak)] = KnownModels.Kokoro82M,
        [(Where.Cloud, ModelRole.Chat)] = KnownModels.DeepSeekV41Flash,
        [(Where.Cloud, ModelRole.Fast)] = KnownModels.DeepSeekV41Flash,
        [(Where.Cloud, ModelRole.Think)] = KnownModels.DeepSeekV41Flash,
        [(Where.Cloud, ModelRole.Hear)] = KnownModels.Gpt4oMiniTranscribe,
        [(Where.Cloud, ModelRole.Speak)] = KnownModels.Gpt4oMiniTts,
        [(Where.Cloud, ModelRole.Embed)] = KnownModels.TextEmbedding3Small,
    });

    public static AIProfile operator +(AIProfile left, AIProfile right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        var merged = new Dictionary<(Where, ModelRole), ModelCard>(left.Roles);
        foreach (var (key, card) in right.Roles)
        {
            merged[key] = card;
        }
        return new AIProfile(merged);
    }

    public AIProfile With(ModelRole role, ModelCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        var where = card.Where == Where.Device ? Where.Device : Where.Cloud;
        return this + new AIProfile(new Dictionary<(Where, ModelRole), ModelCard>
        {
            [(where, role)] = card
        });
    }

    public static AIProfile FromName(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "cloud" => Cloud,
        "hybrid" or "local+cloud" or "localcloud" => Hybrid,
        "sovereign-jarvis" or "sovereignjarvis" or "jarvis" => SovereignJarvis,
        _ => Local,
    };
}
