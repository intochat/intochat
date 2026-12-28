using IntoChat.Sdk.AI.Devices;

namespace IntoChat.Sdk.AI;

[GenerateSerializer, Immutable, Alias("ai.model-artifact")]
public sealed record ModelArtifact(
    [property: Id(0)] string FileName,
    [property: Id(1)] Uri DownloadUri,
    [property: Id(2)] long Bytes,
    [property: Id(3)] string Sha256,
    [property: Id(4)] string? FastCdcRootHash = null);

[GenerateSerializer, Immutable, Alias("ai.model-manifest")]
public sealed record ModelManifest(
    [property: Id(0)] ModelId Id,
    [property: Id(1)] string DisplayName,
    [property: Id(2)] RuntimeId PreferredRuntime,
    [property: Id(3)] ModelAbilities Abilities,
    [property: Id(4)] string LicenseSpdx,
    [property: Id(5)] DistributionZone Zone,
    [property: Id(6)] int MinReliableContextTokens,
    [property: Id(7)] int MaxContextTokens,
    [property: Id(8)] long MinVramOrUnifiedBytes,
    [property: Id(9)] ModelArtifact[] Artifacts,
    [property: Id(10)] string? JinjaTemplateOverride = null,
    [property: Id(11)] bool EmitsThinkTags = false,
    [property: Id(12)] bool IsUncensored = false);
