using System.Collections.Concurrent;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Catalog;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Linear;

namespace IntoChat.OS.Tests.Support.Fakes.Linear;

public sealed class InMemoryLinearBackend
{
    public ConcurrentDictionary<string, LinearIssueState> Issues { get; } = new(StringComparer.OrdinalIgnoreCase);
    private int _seq;
    public int NextId() => Interlocked.Increment(ref _seq);
}

[Neuron(IConnectionCatalog.TypeName)]
public sealed class FakeLinearCatalog : Neuron, IConnectionCatalog
{
    public Task Subscribed() => Task.CompletedTask;

    public Task<ConnectionCatalog> Read() => Task.FromResult(new ConnectionCatalog
    {
        Revision = 1,
        Rows = [new CatalogRow("owner/connection/linear/main", LinearModule.ManifestName, "main", ConnectionStatus.Connected, "Acme", DateTimeOffset.UtcNow)],
    });
}

[Neuron(LinearModule.ManifestName)]
public sealed class FakeLinearInbound(InMemoryLinearBackend backend) : Neuron, ILinearInbound
{
    Task<WebhookOutcome> ILinearInbound.AcceptHook(LinearHookDelivery delivery, CancellationToken cancellationToken) => Task.FromResult(WebhookOutcome.Accepted);
    Task ILinearInbound.RefreshHook(bool force) => Task.CompletedTask;
    Task<bool> ILinearInbound.RebindMcp() => Task.FromResult(false);
    Task ILinearInbound.RetryRevoke() => Task.CompletedTask;
    Task<string?> ILinearInbound.BeginSignIn(CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    Task<LinearConnectionView> ILinearInbound.Sync(CancellationToken cancellationToken) => ((ILinearInbound)this).ReadConnection(cancellationToken);
    Task<LinearConnectionView> ILinearInbound.ReadConnection(CancellationToken cancellationToken)
        => Task.FromResult(new LinearConnectionView("main", true, "org-1", "Acme", "acme", "Ada", backend.Issues.Count, DateTimeOffset.UtcNow, null));

    Task<LinearIssueState?> ILinearInbound.CreateIssue(string teamKey, string title, string description, string? project, string? milestone, string? parentId, int priority, string[]? labels, CancellationToken ct)
    {
        var n = backend.NextId();
        var identifier = LinearKeys.NormalizeIssueKey($"{teamKey}-{n}");
        var now = DateTimeOffset.UtcNow;
        var issue = new LinearIssueState
        {
            Id = $"issue-{n}",
            Identifier = identifier,
            Title = title,
            Description = description,
            Url = $"https://linear.app/acme/issue/{identifier}",
            Status = "Todo",
            Priority = priority,
            Team = teamKey,
            Project = project,
            Milestone = milestone,
            ParentId = parentId,
            Labels = labels ?? [],
            CreatedAt = now,
            UpdatedAt = now,
        };
        backend.Issues[identifier] = issue;
        return Task.FromResult<LinearIssueState?>(issue);
    }

    Task<LinearIssueState?> ILinearInbound.TransitionIssue(string issueKey, string statusName, CancellationToken ct)
    {
        var key = LinearKeys.NormalizeIssueKey(issueKey);
        if (!backend.Issues.TryGetValue(key, out var existing))
        {
            return Task.FromResult<LinearIssueState?>(null);
        }

        var updated = existing with { Status = statusName, UpdatedAt = DateTimeOffset.UtcNow };
        backend.Issues[key] = updated;
        return Task.FromResult<LinearIssueState?>(updated);
    }

    Task<LinearIssueState?> ILinearInbound.UpdateIssueSpec(string issueKey, string? title, string? description, string[]? addBlockedBy, CancellationToken ct)
    {
        var key = LinearKeys.NormalizeIssueKey(issueKey);
        if (!backend.Issues.TryGetValue(key, out var existing))
        {
            return Task.FromResult<LinearIssueState?>(null);
        }

        var blocked = existing.BlockedBy
            .Concat(addBlockedBy ?? [])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var updated = existing with
        {
            Title = title ?? existing.Title,
            Description = description ?? existing.Description,
            BlockedBy = blocked,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        backend.Issues[key] = updated;
        return Task.FromResult<LinearIssueState?>(updated);
    }

    Task<LinearIssueState?> ILinearInbound.AssignIssue(string issueKey, string? userOrAgent, CancellationToken ct)
    {
        var key = LinearKeys.NormalizeIssueKey(issueKey);
        if (!backend.Issues.TryGetValue(key, out var existing))
        {
            return Task.FromResult<LinearIssueState?>(null);
        }

        var updated = existing with { Assignee = userOrAgent, UpdatedAt = DateTimeOffset.UtcNow };
        backend.Issues[key] = updated;
        return Task.FromResult<LinearIssueState?>(updated);
    }

    Task<LinearCommentEntry?> ILinearInbound.CreateComment(string issueKey, string markdown, CancellationToken ct)
        => Task.FromResult<LinearCommentEntry?>(new LinearCommentEntry { Id = $"cmt-{Guid.NewGuid():N}", Author = "Ada", Body = markdown, CreatedAt = DateTimeOffset.UtcNow });

    Task<LinearMilestoneSummary?> ILinearInbound.EnsureMilestone(string projectSlug, string name, string description, CancellationToken ct)
        => Task.FromResult<LinearMilestoneSummary?>(new LinearMilestoneSummary { Id = $"ms-{projectSlug}-{name}", Name = name, Description = description, SortOrder = 1 });

    Task<LinearIssueState?> ILinearInbound.ReadIssue(string issueKey, CancellationToken ct)
        => Task.FromResult(backend.Issues.GetValueOrDefault(LinearKeys.NormalizeIssueKey(issueKey)));

    Task<LinearProjectState?> ILinearInbound.ReadProject(string projectSlug, CancellationToken ct) => Task.FromResult<LinearProjectState?>(null);
    Task<LinearTeamState?> ILinearInbound.ReadTeam(string teamKey, CancellationToken ct) => Task.FromResult<LinearTeamState?>(null);
}
