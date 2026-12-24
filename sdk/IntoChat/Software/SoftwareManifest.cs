using IntoChat.Sdk.Wire;
using IntoChat.Secrets;

namespace IntoChat.Software;

/// <summary>
/// Pure, portable JSON-serializable software manifest with zero DI, Action, or runtime Assembly leaks.
/// </summary>
public sealed record SoftwareManifest(
    SoftwareId Id,
    string Version)
{
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public SoftwareIsolation Isolation { get; init; } = SoftwareIsolation.SandboxScript;
    public bool AllowOsNativeFallback { get; init; } = true;
    public SoftwareCategory Category { get; init; } = SoftwareCategory.App;
    public SoftwareDeliveryKind Delivery { get; init; } = SoftwareDeliveryKind.BuiltIn;
    public string? OciImage { get; init; }
    public SoftwareHosting? Hosting { get; init; }
    public IReadOnlyList<SoftwareBinary> Binaries { get; init; } = [];
    public SoftwareMcp? Mcp { get; init; }
    public IReadOnlyList<string> ProvidesNeuronAliases { get; init; } = [];
    public IReadOnlyList<SoftwareId> Requires { get; init; } = [];
    public IReadOnlyList<SoftwareId> BuildRequires { get; init; } = [];
    public IReadOnlyList<SoftwareId> Extends { get; init; } = [];
    public IReadOnlyList<string> RequiredCapabilities { get; init; } = [];
    public IReadOnlyList<string> ProvidedCapabilities { get; init; } = [];
    public IReadOnlyList<string> Scripts { get; init; } = [];
    public IReadOnlyList<string> Knowledge { get; init; } = [];
    public IReadOnlyList<string> AllowedEgressSniHosts { get; init; } = [];
    public IReadOnlyList<SecretDeclaration> Secrets { get; init; } = [];
    public string? MerkleRootCid { get; init; }
    public string? PublisherEd25519Signature { get; init; }
}
