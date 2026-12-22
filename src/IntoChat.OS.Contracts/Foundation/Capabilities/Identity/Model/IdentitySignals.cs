namespace DigitalBrain.Capabilities.Identity.Model;

using DigitalBrain;

[Signal("identity.member-added")]
public sealed record MemberAdded(Member Member) : Signal;

[Signal("identity.member-removed")]
public sealed record MemberRemoved(string BrainId, string PrincipalId, string AccountId) : Signal;

[Signal("identity.grant-recorded")]
public sealed record GrantRecorded(Grant Grant) : Signal;

[Signal("identity.grant-revoked")]
public sealed record GrantRevoked(string WorkspaceId, string AppId, string SemanticTypeId, GrantMode Mode) : Signal;

[Signal("identity.grant-consumed")]
public sealed record GrantConsumed(string WorkspaceId, string AppId, string SemanticTypeId) : Signal;

[Signal("identity.account-ensured")]
public sealed record AccountEnsured(Account Account) : Signal;

[Signal("identity.brain-created")]
public sealed record BrainCreated(string BrainId, string AccountId, BrainKind Kind) : Signal;

[Signal("identity.principal-registered")]
public sealed record PrincipalRegistered(string PrincipalId, Member DefaultMembership) : Signal;

[Signal("identity.session-started")]
public sealed record SessionStarted(string TokenHash, string BrainId, string PrincipalId, DateTimeOffset ExpiresAt) : Signal;
