using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace IntoChat.Sdk.AI;

[JsonConverter(typeof(JsonStringEnumConverter<ModelRole>))]
public enum ModelRole
{
    Light = 0,
    Medium = 1,
    Hard = 2,
    Vision = 3,
    Hear = 4,
    Speak = 5,
    Talk = 6,
    Embed = 7,
}

[JsonConverter(typeof(JsonStringEnumConverter<RoutingProfile>))]
public enum RoutingProfile
{
    LocalOnly = 0,
    LocalFirst = 1,
    Balanced = 2,
    CloudFrontier = 3,
}

[JsonConverter(typeof(JsonStringEnumConverter<DistributionZone>))]
public enum DistributionZone
{
    Bundled = 0,
    PostInstallVerified = 1,
    CommunityOptIn = 2,
}

[Flags, JsonConverter(typeof(JsonStringEnumConverter<ModelAbilities>))]
public enum ModelAbilities
{
    None = 0,
    Text = 1,
    Tools = 2,
    Vision = 4,
    Reasoning = 8,
    StructuredJson = 16,
    Hear = 32,
    Speak = 64,
    Talk = 128,
    Embed = 256,
    Image = 512,
}

/// <summary>
/// Wire-compatibility ability flags retained strictly for <c>IntoChat.Sdk.Cloud.Devices.AdvertisedModel</c>
/// interoperability with <c>IntoChat.Cloud</c>. All new AI contracts use <see cref="ModelAbilities"/>.
/// </summary>
[Flags, JsonConverter(typeof(JsonStringEnumConverter<Abilities>))]
public enum Abilities
{
    None = 0,
    Text = 1,
    Tools = 2,
    Vision = 4,
    Reasoning = 8,
    StructuredOutput = 16,
    Hear = 32,
    Speak = 64,
    Talk = 128,
    Embed = 256,
    Image = 512,
}

public static class RoutingProfiles
{
    public static string ToWire(RoutingProfile profile) => profile switch
    {
        RoutingProfile.LocalOnly => "local-only",
        RoutingProfile.LocalFirst => "local-first",
        RoutingProfile.CloudFrontier => "cloud-frontier",
        _ => "balanced",
    };

    public static RoutingProfile Parse(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "local-only" or "localonly" => RoutingProfile.LocalOnly,
        "local-first" or "localfirst" => RoutingProfile.LocalFirst,
        "frontier" or "cloud-frontier" or "cloudfrontier" => RoutingProfile.CloudFrontier,
        _ => RoutingProfile.Balanced,
    };
}

public static class ModelRoles
{
    public static bool TryParse(string? raw, out ModelRole role)
    {
        switch (raw?.Trim().ToLowerInvariant())
        {
            case "light" or "fast" or "spark":
                role = ModelRole.Light;
                return true;
            case "medium" or "chat" or "balanced":
                role = ModelRole.Medium;
                return true;
            case "hard" or "deep" or "think" or "code" or "heavy":
                role = ModelRole.Hard;
                return true;
            case "vision" or "image":
                role = ModelRole.Vision;
                return true;
            case "hear" or "audioin" or "stt":
                role = ModelRole.Hear;
                return true;
            case "speak" or "audioout" or "tts":
                role = ModelRole.Speak;
                return true;
            case "talk" or "realtime":
                role = ModelRole.Talk;
                return true;
            case "embed" or "embedding":
                role = ModelRole.Embed;
                return true;
            default:
                role = ModelRole.Medium;
                return false;
        }
    }
}

public static class RoleNeeds
{
    public static ModelAbilities Of(ModelRole role) => role switch
    {
        ModelRole.Light or ModelRole.Medium or ModelRole.Hard => ModelAbilities.Text,
        ModelRole.Vision => ModelAbilities.Vision,
        ModelRole.Hear => ModelAbilities.Hear,
        ModelRole.Speak => ModelAbilities.Speak,
        ModelRole.Talk => ModelAbilities.Talk,
        ModelRole.Embed => ModelAbilities.Embed,
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Unknown model role."),
    };
}

public sealed record RoleMap(
    ImmutableDictionary<ModelRole, ModelId> Device,
    ImmutableDictionary<ModelRole, ModelId> Cloud)
{
    public static RoleMap Empty { get; } = new([], []);
}
