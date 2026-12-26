using IntoChat.Access;
using IntoChat.Apps.Scripts;
using IntoChat.Capabilities.Mesh;
using IntoChat.Contracts;
using IntoChat.Sandbox.Wire;

namespace IntoChat.Sdk.Sandbox;

[GenerateSerializer, Alias("sandbox.user-software-manifest")]
public sealed record UserSoftwareManifest(
    [property: Id(0)] string SoftwareKey,
    [property: Id(1)] string Sha256,
    [property: Id(2)] ShardCid PeAssemblyCid,
    [property: Id(3)] string[] ScopedContracts,
    [property: Id(4)] string[] SubscribedSignals,
    [property: Id(5)] string[] PersonOnlyCalls,
    [property: Id(6)] bool HasVibeUiScreen,
    [property: Id(7)] bool BddVerified,
    [property: Id(8)] DateTimeOffset MountedAtUtc);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface ISoftwareHost : INeuron
{
    public const string TypeName = "os.software.host";
    public const string DefaultKey = "main";

    [Orleans.Concurrency.ReadOnly]
    Task<BehaviorCapabilities> InspectAsync(string softwareKey, string csharpSource, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly]
    Task<VerifySkillWireResponse> VerifyBddAsync(string softwareKey, string csharpSource, string featureGherkin, CancellationToken ct = default);

    [PersonOnly("Mounting runtime UserSoftware requires owner approval pinned to SHA-256.")]
    Task<UserSoftwareManifest> MountAsync(string softwareKey, string csharpSource, string? featureGherkin, string approvedSha256, CancellationToken ct = default);

    [PersonOnly("Unmounting runtime UserSoftware requires owner approval.")]
    Task<bool> UnmountAsync(string softwareKey, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly]
    Task<UserSoftwareManifest[]> ListMountedAsync(CancellationToken ct = default);
}
