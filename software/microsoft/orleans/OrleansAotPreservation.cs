using Orleans;
using Orleans.Concurrency;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Identity.Access;

namespace Microsoft.Software.Orleans;

[GenerateSerializer, Alias("db.access.caller")]
public struct HostCallerWireSurrogate
{
    [Id(0)] public byte Actor;
    [Id(1)] public string? Principal;
    [Id(2)] public string? Account;
    [Id(3)] public string? Name;
    [Id(4)] public string Brain;
    [Id(5)] public string? Conversation;
    [Id(6)] public string? Via;
    [Id(7)] public bool Inside;
    [Id(8)] public string? Component;
    [Id(9)] public byte Standing;
    [Id(10)] public byte? Agency;
    [Id(11)] public string? AgencyName;
    [Id(12)] public bool AgencyOwnerPresentOrigin;
    [Id(14)] public bool RemoteVerified;
}

[RegisterConverter]
internal sealed class HostCallerWireSurrogateConverter : IConverter<HostCallerWire, HostCallerWireSurrogate>
{
    public HostCallerWire ConvertFromSurrogate(in HostCallerWireSurrogate surrogate) => new()
    {
        Actor = surrogate.Actor,
        Principal = surrogate.Principal,
        Account = surrogate.Account,
        Name = surrogate.Name,
        Brain = surrogate.Brain ?? string.Empty,
        Conversation = surrogate.Conversation,
        Via = surrogate.Via,
        Inside = surrogate.Inside,
        Component = surrogate.Component,
        Standing = surrogate.Standing,
        Agency = surrogate.Agency,
        AgencyName = surrogate.AgencyName,
        AgencyOwnerPresentOrigin = surrogate.AgencyOwnerPresentOrigin,
        RemoteVerified = surrogate.RemoteVerified,
    };

    public HostCallerWireSurrogate ConvertToSurrogate(in HostCallerWire value) => new()
    {
        Actor = value.Actor,
        Principal = value.Principal,
        Account = value.Account,
        Name = value.Name,
        Brain = value.Brain,
        Conversation = value.Conversation,
        Via = value.Via,
        Inside = value.Inside,
        Component = value.Component,
        Standing = value.Standing,
        Agency = value.Agency,
        AgencyName = value.AgencyName,
        AgencyOwnerPresentOrigin = value.AgencyOwnerPresentOrigin,
        RemoteVerified = value.RemoteVerified,
    };
}

[GenerateSerializer, Immutable]
public struct CapabilityGrantDecisionSurrogate
{
    [Id(0)] public bool Allowed;
    [Id(1)] public CapabilityGrantFailure Failure;
}

[RegisterConverter]
internal sealed class CapabilityGrantDecisionSurrogateConverter : IConverter<CapabilityGrantDecision, CapabilityGrantDecisionSurrogate>
{
    public CapabilityGrantDecision ConvertFromSurrogate(in CapabilityGrantDecisionSurrogate surrogate)
        => new(surrogate.Allowed, surrogate.Failure);

    public CapabilityGrantDecisionSurrogate ConvertToSurrogate(in CapabilityGrantDecision value)
        => new() { Allowed = value.Allowed, Failure = value.Failure };
}
