using System.Diagnostics.CodeAnalysis;
using System.Runtime.Serialization;
using System.Text.Json.Serialization;
using IntoChat.Sdk.Identity.Access;

namespace IntoChat.Sdk.Identity;

public sealed record Grant
{
    [SetsRequiredMembers]
    public Grant() { }

    public required string AppId { get; init; } = "";
    public required string SemanticTypeId { get; init; } = "";
    public required GrantMode Mode { get; init; } = GrantMode.Always;
    public required string WorkspaceId { get; init; } = "";
    public string? ConversationId { get; init; }
    public DateTimeOffset GrantedAt { get; init; } = TimeProvider.System.GetUtcNow();
    public bool Revoked { get; init; }
    public string? TargetNeuronKey { get; init; }
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Owner { get; init; } = "";
    public string Grantee { get; init; } = "";
    public string Target { get; init; } = "";
    public string Scope { get; init; } = "";
    public DateTimeOffset? Expires { get; init; }
    public bool Delegable { get; init; }

    [IgnoreDataMember, JsonIgnore]
    public bool IsCanonical => Grantee.Length > 0 && Scope.Length > 0;

    [IgnoreDataMember, JsonIgnore]
    public string Subject => Grantee.Length > 0
        ? Grantee
        : AppId.Length > 0 ? (AppId.StartsWith("app:", StringComparison.Ordinal) ? AppId : "app:" + AppId) : "";

    [IgnoreDataMember, JsonIgnore]
    public string RoleName
    {
        get
        {
            var effective = Scope.Length > 0 ? Scope : SemanticTypeId;
            return string.Equals(effective, "editor", StringComparison.OrdinalIgnoreCase)
                || string.Equals(effective, "write", StringComparison.OrdinalIgnoreCase)
                || string.Equals(effective, GrantRelations.Run, StringComparison.OrdinalIgnoreCase)
                || string.Equals(effective, "*", StringComparison.Ordinal)
                ? "editor" : "viewer";
        }
    }

    public static Grant Tuple(string owner, string grantee, string target, string relation, DateTimeOffset? expires = null, bool delegable = false)
        => new()
        {
            Id = Guid.NewGuid().ToString("N"),
            Owner = owner,
            Grantee = grantee,
            Target = target,
            Scope = relation,
            Expires = expires,
            WorkspaceId = owner.StartsWith("brain:", StringComparison.Ordinal) ? owner["brain:".Length..] : owner,
            AppId = grantee.StartsWith("app:", StringComparison.Ordinal) ? grantee["app:".Length..] : grantee,
            SemanticTypeId = relation,
            TargetNeuronKey = target,
            Delegable = !(relation?.StartsWith(GrantRelations.UseViaPrefix, StringComparison.Ordinal) ?? false) && delegable,
        };

    public static Grant Normalize(Grant g)
    {
        ArgumentNullException.ThrowIfNull(g);
        if (g.Grantee.Length > 0 && g.Target.Length > 0 && g.Scope.Length > 0) { return g; }
        return g with
        {
            Owner = g.Owner.Length > 0
                ? (g.Owner.StartsWith("brain:", StringComparison.Ordinal) ? g.Owner : "brain:" + g.Owner)
                : (g.WorkspaceId.StartsWith("brain:", StringComparison.Ordinal) ? g.WorkspaceId : "brain:" + g.WorkspaceId),
            Grantee = g.Grantee.Length > 0 ? g.Grantee : (g.AppId.StartsWith("app:", StringComparison.Ordinal) ? g.AppId : "app:" + g.AppId),
            Target = g.Target.Length > 0 ? g.Target : (g.TargetNeuronKey ?? (g.WorkspaceId.Length > 0 ? g.WorkspaceId + "/*" : "")),
            Scope = g.Scope.Length > 0 ? g.Scope : g.SemanticTypeId,
        };
    }

    public bool Covers(string appId, string semanticTypeId, string workspaceId, string? conversationId)
        => Covers(appId, semanticTypeId, workspaceId, conversationId, targetNeuronKey: null);

    public bool Covers(string appId, string semanticTypeId, string workspaceId, string? conversationId, string? targetNeuronKey)
        => !Revoked
        && string.Equals(AppId, appId, StringComparison.Ordinal)
        && string.Equals(SemanticTypeId, semanticTypeId, StringComparison.Ordinal)
        && string.Equals(WorkspaceId, workspaceId, StringComparison.Ordinal)
        && (TargetNeuronKey is null || string.Equals(TargetNeuronKey, targetNeuronKey, StringComparison.Ordinal))
        && (Mode != GrantMode.ThisChat || (conversationId is not null && string.Equals(ConversationId, conversationId, StringComparison.Ordinal)));
}
