using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IdentityBrainEntry = IntoChat.Sdk.Identity.BrainEntry;

namespace Microsoft.Software.Orleans.Serialization;

[GenerateSerializer, Alias("identity.account")]
internal struct AccountSurrogate
{
    [Id(0)] public string AccountId;
    [Id(1)] public string Name;
    [Id(2)] public string OwnerPrincipalId;
    [Id(3)] public DateTimeOffset CreatedAt;
}

[RegisterConverter]
internal sealed class AccountSurrogateConverter : IConverter<Account, AccountSurrogate>
{
    public Account ConvertFromSurrogate(in AccountSurrogate s) => new()
    {
        AccountId = s.AccountId ?? string.Empty,
        Name = s.Name ?? string.Empty,
        OwnerPrincipalId = s.OwnerPrincipalId ?? string.Empty,
        CreatedAt = s.CreatedAt,
    };
    public AccountSurrogate ConvertToSurrogate(in Account v) => new() { AccountId = v.AccountId, Name = v.Name, OwnerPrincipalId = v.OwnerPrincipalId, CreatedAt = v.CreatedAt };
}

[GenerateSerializer, Alias("identity.member")]
internal struct MemberSurrogate
{
    [Id(0)] public string PrincipalId;
    [Id(1)] public string AccountId;
    [Id(2)] public string BrainId;
    [Id(3)] public MemberRole Role;
    [Id(4)] public string DisplayName;
    [Id(5)] public DateTimeOffset JoinedAt;
}

[RegisterConverter]
internal sealed class MemberSurrogateConverter : IConverter<Member, MemberSurrogate>
{
    public Member ConvertFromSurrogate(in MemberSurrogate s) => new()
    {
        PrincipalId = s.PrincipalId ?? string.Empty,
        AccountId = s.AccountId ?? string.Empty,
        BrainId = s.BrainId ?? string.Empty,
        Role = s.Role,
        DisplayName = s.DisplayName ?? string.Empty,
        JoinedAt = s.JoinedAt,
    };
    public MemberSurrogate ConvertToSurrogate(in Member v) => new()
    {
        PrincipalId = v.PrincipalId,
        AccountId = v.AccountId,
        BrainId = v.BrainId,
        Role = v.Role,
        DisplayName = v.DisplayName,
        JoinedAt = v.JoinedAt,
    };
}

[GenerateSerializer, Alias("identity.brain-entry")]
internal struct BrainEntrySurrogate
{
    [Id(0)] public string Id;
    [Id(1)] public BrainKind Kind;
}

[RegisterConverter]
internal sealed class BrainEntrySurrogateConverter : IConverter<IdentityBrainEntry, BrainEntrySurrogate>
{
    public IdentityBrainEntry ConvertFromSurrogate(in BrainEntrySurrogate s) => new(s.Id ?? string.Empty, s.Kind);
    public BrainEntrySurrogate ConvertToSurrogate(in IdentityBrainEntry v) => new() { Id = v.Id, Kind = v.Kind };
}

[GenerateSerializer, Alias("identity.brain-provision")]
internal struct BrainProvisionSurrogate
{
    [Id(0)] public Member Member;
    [Id(1)] public bool NewBrain;
}

[RegisterConverter]
internal sealed class BrainProvisionSurrogateConverter : IConverter<BrainProvision, BrainProvisionSurrogate>
{
    public BrainProvision ConvertFromSurrogate(in BrainProvisionSurrogate s) => new(s.Member, s.NewBrain);
    public BrainProvisionSurrogate ConvertToSurrogate(in BrainProvision v) => new() { Member = v.Member, NewBrain = v.NewBrain };
}

[GenerateSerializer, Alias("enforcement.call-decision")]
internal struct CallDecisionSurrogate
{
    [Id(0)] public bool Allowed;
    [Id(1)] public CallDenial? Denial;
    [Id(2)] public string? Explanation;
    [Id(3)] public bool ConsumesOnce;
}

[RegisterConverter]
internal sealed class CallDecisionSurrogateConverter : IConverter<CallDecision, CallDecisionSurrogate>
{
    public CallDecision ConvertFromSurrogate(in CallDecisionSurrogate s) => new()
    {
        Allowed = s.Allowed,
        Denial = s.Denial,
        Explanation = s.Explanation,
        ConsumesOnce = s.ConsumesOnce,
    };
    public CallDecisionSurrogate ConvertToSurrogate(in CallDecision v) => new()
    {
        Allowed = v.Allowed,
        Denial = v.Denial,
        Explanation = v.Explanation,
        ConsumesOnce = v.ConsumesOnce,
    };
}

[GenerateSerializer, Alias("identity.grant")]
internal struct GrantSurrogate
{
    [Id(0)] public string AppId;
    [Id(1)] public string SemanticTypeId;
    [Id(2)] public GrantMode Mode;
    [Id(3)] public string WorkspaceId;
    [Id(4)] public string? ConversationId;
    [Id(5)] public DateTimeOffset GrantedAt;
    [Id(6)] public bool Revoked;
    [Id(7)] public string? TargetNeuronKey;
    [Id(8)] public string Id;
    [Id(9)] public string Owner;
    [Id(10)] public string Grantee;
    [Id(11)] public string Target;
    [Id(12)] public string Scope;
    [Id(13)] public DateTimeOffset? Expires;
    [Id(14)] public bool Delegable;
}

[RegisterConverter]
internal sealed class GrantSurrogateConverter : IConverter<Grant, GrantSurrogate>
{
    public Grant ConvertFromSurrogate(in GrantSurrogate s) => new()
    {
        AppId = s.AppId ?? string.Empty,
        SemanticTypeId = s.SemanticTypeId ?? string.Empty,
        Mode = s.Mode,
        WorkspaceId = s.WorkspaceId ?? string.Empty,
        ConversationId = s.ConversationId,
        GrantedAt = s.GrantedAt,
        Revoked = s.Revoked,
        TargetNeuronKey = s.TargetNeuronKey,
        Id = s.Id ?? string.Empty,
        Owner = s.Owner ?? string.Empty,
        Grantee = s.Grantee ?? string.Empty,
        Target = s.Target ?? string.Empty,
        Scope = s.Scope ?? string.Empty,
        Expires = s.Expires,
        Delegable = s.Delegable,
    };
    public GrantSurrogate ConvertToSurrogate(in Grant v) => new()
    {
        AppId = v.AppId,
        SemanticTypeId = v.SemanticTypeId,
        Mode = v.Mode,
        WorkspaceId = v.WorkspaceId,
        ConversationId = v.ConversationId,
        GrantedAt = v.GrantedAt,
        Revoked = v.Revoked,
        TargetNeuronKey = v.TargetNeuronKey,
        Id = v.Id,
        Owner = v.Owner,
        Grantee = v.Grantee,
        Target = v.Target,
        Scope = v.Scope,
        Expires = v.Expires,
        Delegable = v.Delegable,
    };
}

[GenerateSerializer, Alias("db.access.caller-surrogate")]
internal struct CallerSurrogate
{
    [Id(0)] public HostCallerWire Wire;
    [Id(1)] public bool RemoteVerified;
}

[RegisterConverter]
internal sealed class CallerSurrogateConverter : IConverter<Caller, CallerSurrogate>
{
    public Caller ConvertFromSurrogate(in CallerSurrogate s) => OrleansCallerAmbient.Read(s.Wire, s.RemoteVerified)!;
    public CallerSurrogate ConvertToSurrogate(in Caller v) => new() { Wire = OrleansCallerAmbient.Write(v), RemoteVerified = v.RemoteVerified };
}

[GenerateSerializer, Alias("identity.call-request")]
internal struct CallRequestSurrogate
{
    [Id(0)] public string TargetNeuron;
    [Id(1)] public string Operation;
    [Id(2)] public string[] SemanticTypeIds;
    [Id(3)] public decimal EstimatedCompute;
    [Id(4)] public bool HasSideEffects;
    [Id(5)] public bool EnforceTarget;
    [Id(6)] public string? TargetScope;
    [Id(7)] public bool PublicOperation;
}

[RegisterConverter]
internal sealed class CallRequestSurrogateConverter : IConverter<CallRequest, CallRequestSurrogate>
{
    public CallRequest ConvertFromSurrogate(in CallRequestSurrogate s) => new()
    {
        TargetNeuron = s.TargetNeuron ?? string.Empty,
        Operation = s.Operation ?? string.Empty,
        SemanticTypeIds = s.SemanticTypeIds ?? [],
        EstimatedCompute = s.EstimatedCompute,
        HasSideEffects = s.HasSideEffects,
        EnforceTarget = s.EnforceTarget,
        TargetScope = s.TargetScope,
        PublicOperation = s.PublicOperation,
    };

    public CallRequestSurrogate ConvertToSurrogate(in CallRequest v) => new()
    {
        TargetNeuron = v.TargetNeuron,
        Operation = v.Operation,
        SemanticTypeIds = v.SemanticTypeIds is { Count: > 0 } ? [.. v.SemanticTypeIds] : [],
        EstimatedCompute = v.EstimatedCompute,
        HasSideEffects = v.HasSideEffects,
        EnforceTarget = v.EnforceTarget,
        TargetScope = v.TargetScope,
        PublicOperation = v.PublicOperation,
    };
}
