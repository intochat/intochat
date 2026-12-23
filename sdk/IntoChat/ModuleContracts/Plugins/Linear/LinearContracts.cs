using DigitalBrain;
using IntoChat.Access;
using IntoChat.Contracts;

namespace IntoChat.Modules.Linear;

[NeuronAlias("linear.issue"), DefaultNeuronType("linear.issue")]
[Shareable]
public interface ILinearIssue
{
    [Orleans.Concurrency.ReadOnly]
    Task<LinearIssueState> State(CancellationToken ct = default);

    Task Transition(string statusName, CancellationToken ct = default);

    Task UpdateSpec(string? title = null, string? description = null, string[]? addBlockedBy = null, CancellationToken ct = default);

    Task Assign(string? userOrAgent, CancellationToken ct = default);

    Task Comment(string markdown, CancellationToken ct = default);
}

[NeuronAlias("linear.project"), DefaultNeuronType("linear.project")]
[Shareable]
public interface ILinearProject
{
    [Orleans.Concurrency.ReadOnly]
    Task<LinearProjectState> State(CancellationToken ct = default);

    Task<LinearMilestoneSummary> EnsureMilestone(string name, string description = "", CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly]
    Task<LinearIssueSummary[]> Issues(string? milestone = null, string? status = null, CancellationToken ct = default);
}

[NeuronAlias("linear.team"), DefaultNeuronType("linear.team")]
[Shareable]
public interface ILinearTeam
{
    [Orleans.Concurrency.ReadOnly]
    Task<LinearTeamState> State(CancellationToken ct = default);

    Task<LinearIssueSummary> CreateIssue(
        string title,
        string description = "",
        string? project = null,
        string? milestone = null,
        string? parentId = null,
        int priority = 0,
        string[]? labels = null,
        CancellationToken ct = default);
}

[Internal, DefaultNeuronType("linear.team")]
public interface ILinearTeamSync
{
    Task RecordIssueSummary(
        LinearIssueSummary summary,
        string? organizationId = null,
        string? organizationName = null,
        DateTimeOffset? syncedAt = null,
        DateTimeOffset? webhookAt = null,
        CancellationToken ct = default);

    Task RemoveIssueSummary(
        string issueId,
        string? identifier = null,
        DateTimeOffset? webhookAt = null,
        CancellationToken ct = default);

    Task RecordSyncMetadata(
        string? organizationId = null,
        string? organizationName = null,
        DateTimeOffset? syncedAt = null,
        DateTimeOffset? webhookAt = null,
        CancellationToken ct = default);
}

[Internal, DefaultNeuronType("linear.project")]
public interface ILinearProjectSync
{
    Task UpsertIssue(LinearIssueSummary summary, CancellationToken ct = default);
    Task RemoveIssue(string issueId, string? identifier = null, CancellationToken ct = default);
    Task SyncProject(LinearProjectState snapshot, CancellationToken ct = default);
}

[Internal, DefaultNeuronType("linear.issue")]
public interface ILinearIssueSync
{
    Task SeedFromTeam(LinearIssueState state, string dedupeKey, string? organizationId = null, CancellationToken ct = default);
    Task ApplyWebhookEvent(LinearWebhookEvent receipt, string organizationId, CancellationToken ct = default);
    Task ApplySyncedIssue(LinearIssueState snapshot, string organizationId, bool isNew, bool emitSignal, CancellationToken ct = default);
    Task ApplySyncedComment(LinearCommentEntry comment, string organizationId, bool emitSignal, CancellationToken ct = default);
}

public static class LinearKeys
{
    public const string ConnectionNeuronType = "linear";
    public const string TeamNeuronType = "linear.team";
    public const string ProjectNeuronType = "linear.project";
    public const string IssueNeuronType = "linear.issue";
    public const string DefaultTeamKey = "INT";
    public const string DefaultConnectionId = "main";

    public static string ConnectionKey(string connectionId = DefaultConnectionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
        return $"connection/{ConnectionNeuronType}/{Uri.EscapeDataString(connectionId.Trim())}";
    }

    public static NeuronId ConnectionId(BrainId brain, string connectionId = DefaultConnectionId)
        => new(brain, ConnectionNeuronType, ConnectionKey(connectionId));

    public static string NormalizeTeamKey(string teamKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(teamKey);
        return teamKey.Trim().ToUpperInvariant();
    }

    public static string NormalizeProjectKey(string projectSlug)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectSlug);
        return projectSlug.Trim();
    }

    public static string NormalizeIssueKey(string issueIdentifier)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issueIdentifier);
        return issueIdentifier.Trim().ToUpperInvariant();
    }

    public static NeuronId TeamId(BrainId brain, string teamKey = DefaultTeamKey)
        => new(brain, TeamNeuronType, NormalizeTeamKey(teamKey));

    public static NeuronId ProjectId(BrainId brain, string projectSlug)
        => new(brain, ProjectNeuronType, NormalizeProjectKey(projectSlug));

    public static NeuronId IssueId(BrainId brain, string issueIdentifier)
        => new(brain, IssueNeuronType, NormalizeIssueKey(issueIdentifier));

    public static string TeamKeyFromIdentifier(string? identifier, string fallback = DefaultTeamKey)
    {
        if (string.IsNullOrWhiteSpace(identifier)) { return fallback; }
        var dash = identifier.IndexOf('-', StringComparison.Ordinal);
        return dash > 0 ? identifier[..dash].Trim().ToUpperInvariant() : fallback;
    }
}

public static class LinearBrainExtensions
{
    public static ILinearTeam LinearTeam(this IBrain brain, string teamKey = LinearKeys.DefaultTeamKey)
    {
        ArgumentNullException.ThrowIfNull(brain);
        return brain.Get<ILinearTeam>(LinearKeys.NormalizeTeamKey(teamKey));
    }

    public static ILinearProject LinearProject(this IBrain brain, string slug)
    {
        ArgumentNullException.ThrowIfNull(brain);
        return brain.Get<ILinearProject>(LinearKeys.NormalizeProjectKey(slug));
    }

    public static ILinearIssue LinearIssue(this IBrain brain, string identifier)
    {
        ArgumentNullException.ThrowIfNull(brain);
        return brain.Get<ILinearIssue>(LinearKeys.NormalizeIssueKey(identifier));
    }

    public static ILinearProject Project(this IBrain brain, string slug) => LinearProject(brain, slug);

    public static ILinearIssue Issue(this IBrain brain, string identifier) => LinearIssue(brain, identifier);
}
