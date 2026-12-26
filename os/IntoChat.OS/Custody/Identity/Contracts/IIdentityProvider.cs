using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Capabilities.Identity;

[Capability("identity", 1)]
[Internal]
public interface IIdentityProvider
{
    IdentityProviderDescriptor Describe();
}

public enum IdentityPosture
{
    Open = 0,

    Secured = 1,
}

public sealed record IdentityProviderDescriptor
{
    public required string ProviderId { get; init; }

    public IdentityPosture Posture { get; init; }

    public NeuronId? AccountSurface { get; init; }
}
