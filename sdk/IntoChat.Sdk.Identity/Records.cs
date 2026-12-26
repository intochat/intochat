using IntoChat.Sdk.Identity.Access;
namespace IntoChat.Sdk.Identity;

public enum MemberRole
{
    Owner = 0,
    Member = 1,
    App = 2,
}

public enum BrainKind
{
    Personal = 0,
    Circle = 1,
}

public sealed record Account
{
    public required string AccountId { get; init; }
    public required string Name { get; init; }
    public required string OwnerPrincipalId { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

public sealed record Member
{
    public required string PrincipalId { get; init; }
    public required string AccountId { get; init; }
    public required string BrainId { get; init; }
    public required MemberRole Role { get; init; }
    public required string DisplayName { get; init; }
    public DateTimeOffset JoinedAt { get; init; }
}

public sealed record BrainEntry(string Id, BrainKind Kind);

public sealed record BrainProvision(Member Member, bool NewBrain);

public enum GrantMode
{
    Once = 0,
    ThisChat = 1,
    Always = 2,
}

public enum CallDenial
{
    NotAuthenticated = 0,
    UntrustedCaller = 1,
    OutsideWorkspace = 2,
    MissingGrant = 3,
    MissingAllowance = 4,
    LimitReached = 5,
    AppDisabled = 6,
}

public sealed record CallRequest
{
    public required string TargetNeuron { get; init; }
    public required string Operation { get; init; }
    public IReadOnlyList<string> SemanticTypeIds { get; init; } = [];
    public decimal EstimatedCompute { get; init; }
    public bool HasSideEffects { get; init; }
    public bool EnforceTarget { get; init; }
    public string? TargetScope { get; init; }
    public bool PublicOperation { get; init; }
}

public sealed record CallDecision
{
    public bool Allowed { get; init; }
    public CallDenial? Denial { get; init; }
    public string? Explanation { get; init; }
    public bool ConsumesOnce { get; init; }

    public static CallDecision Allow() => new() { Allowed = true };
    public static CallDecision Deny(CallDenial denial, string explanation) => new() { Allowed = false, Denial = denial, Explanation = explanation };
}
