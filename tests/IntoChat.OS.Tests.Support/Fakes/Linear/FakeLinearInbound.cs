using System.Collections.Concurrent;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.Linear;

namespace IntoChat.OS.Tests.Support.Fakes.Linear;

public sealed class InMemoryLinearBackend
{
    public ConcurrentDictionary<string, LinearIssueState> Issues { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool ReturnNullOnCreate { get; init; }
    public string OrganizationId { get; init; } = "org-1";
    public string OrganizationName { get; init; } = "Acme";
    public string? NextIssueId { get; init; }
    public string? NextIdentifier { get; init; }
    public string? NextUrl { get; init; }
    public DateTimeOffset? FixedNow { get; init; }
    private int _seq;
    public int NextId() => Interlocked.Increment(ref _seq);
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
    Task<LinearConnectionView> ILinearInbound.ReadConnection(CancellationToken cancellationToken) =>
        Task.FromResult(new LinearConnectionView("main", true, backend.OrganizationId, backend.OrganizationName, "acme", "Ada", backend.Issues.Count, backend.FixedNow ?? DateTimeOffset.UtcNow, null));

    Task<LinearTwinResult> ILinearInbound.Query(LinearTwinOp op, CancellationToken ct) => Task.FromResult(op.Kind switch
    {
        LinearTwinOpKind.ReadIssue => new LinearTwinResult(Issue: backend.Issues.GetValueOrDefault(LinearKeys.NormalizeIssueKey(op.Key))),
        LinearTwinOpKind.ReadProject or LinearTwinOpKind.ReadTeam => new LinearTwinResult(),
        _ => throw new NotSupportedException($"Unsupported query {op.Kind}"),
    });

    Task<LinearTwinResult> ILinearInbound.Mutate(LinearTwinOp op, CancellationToken ct)
    {
        var now = backend.FixedNow ?? DateTimeOffset.UtcNow;
        switch (op.Kind)
        {
            case LinearTwinOpKind.CreateIssue:
                if (backend.ReturnNullOnCreate) { return Task.FromResult(new LinearTwinResult()); }
                var n = backend.NextId();
                var identifier = LinearKeys.NormalizeIssueKey(backend.NextIdentifier ?? $"{op.Key}-{n}");
                var issue = new LinearIssueState
                {
                    Id = backend.NextIssueId ?? $"issue-{n}",
                    Identifier = identifier,
                    Title = op.TextA ?? "",
                    Description = op.TextB ?? "",
                    Url = backend.NextUrl ?? $"https://linear.app/acme/issue/{identifier}",
                    Status = "Todo",
                    Priority = op.Priority,
                    Team = op.Key,
                    Project = op.TextC,
                    Milestone = op.TextD,
                    ParentId = op.TextE,
                    Labels = op.Items ?? [],
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                backend.Issues[identifier] = issue;
                return Task.FromResult(new LinearTwinResult(Issue: issue));
            case LinearTwinOpKind.TransitionIssue:
                return Task.FromResult(new LinearTwinResult(Issue: UpdateExisting(op.Key, existing => existing with { Status = op.TextA ?? existing.Status, UpdatedAt = now })));
            case LinearTwinOpKind.UpdateIssueSpec:
                return Task.FromResult(new LinearTwinResult(Issue: UpdateExisting(op.Key, existing => existing with
                {
                    Title = op.TextA ?? existing.Title,
                    Description = op.TextB ?? existing.Description,
                    BlockedBy = [.. existing.BlockedBy.Concat(op.Items ?? []).Distinct(StringComparer.OrdinalIgnoreCase)],
                    UpdatedAt = now,
                })));
            case LinearTwinOpKind.AssignIssue:
                return Task.FromResult(new LinearTwinResult(Issue: UpdateExisting(op.Key, existing => existing with { Assignee = op.TextA, UpdatedAt = now })));
            case LinearTwinOpKind.CreateComment:
                return Task.FromResult(new LinearTwinResult(Comment: new LinearCommentEntry { Id = $"cmt-{Guid.NewGuid():N}", Author = "Ada", Body = op.TextA ?? "", CreatedAt = now }));
            case LinearTwinOpKind.EnsureMilestone:
                return Task.FromResult(new LinearTwinResult(Milestone: new LinearMilestoneSummary { Id = $"ms-{op.Key}-{op.TextA}", Name = op.TextA ?? "", Description = op.TextB ?? "", SortOrder = 1 }));
            default:
                throw new NotSupportedException($"Unsupported mutation {op.Kind}");
        }
    }

    private LinearIssueState? UpdateExisting(string issueKey, Func<LinearIssueState, LinearIssueState> mutate)
    {
        var key = LinearKeys.NormalizeIssueKey(issueKey);
        if (!backend.Issues.TryGetValue(key, out var existing)) { return null; }
        var updated = mutate(existing);
        backend.Issues[key] = updated;
        return updated;
    }
}
