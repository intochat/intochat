using DigitalBrain.Neurons;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Linear;

/// <summary>1:1 DDD Aggregate Twin neuron for a Linear project, keyed by project slug.</summary>
[Neuron(LinearKeys.ProjectNeuronType, State = "linear-project")]
internal sealed class LinearProjectNeuron(ILogger<LinearProjectNeuron>? logger = null) : Neuron<LinearProjectState>, ILinearProject, ILinearProjectSync
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<LinearProjectNeuron>.Instance;

    public new async Task<LinearProjectState> State(CancellationToken ct = default)
    {
        RequireSameBrain();
        var slug = EffectiveSlug();
        if (string.IsNullOrEmpty(base.State.ProjectId) && base.State.Issues.Length == 0 && base.State.Milestones.Length == 0
            && await LinearTwinSupport.QueryFirstConnectedAsync(
                Brain, Id.Brain, _logger, new(LinearTwinOpKind.ReadProject, Key: slug), static r => r.Project, ct).ConfigureAwait(true) is { } remote)
        {
            return remote with { Slug = slug };
        }

        return EnsureIdentity(base.State, slug);
    }

    public async Task<LinearMilestoneSummary> EnsureMilestone(string name, string description = "", CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var slug = EffectiveSlug();
        var cleanName = name.Trim();
        var cleanDescription = description ?? "";
        var existing = base.State.Milestones.FirstOrDefault(m => string.Equals(m.Name, cleanName, StringComparison.OrdinalIgnoreCase));
        if (existing is not null && (string.IsNullOrEmpty(cleanDescription) || string.Equals(existing.Description, cleanDescription, StringComparison.Ordinal)))
        {
            return existing;
        }

        var milestone = (await LinearTwinSupport.MutateFirstConnectedAsync(
            Brain, Id.Brain, _logger, new(LinearTwinOpKind.EnsureMilestone, Key: slug, TextA: cleanName, TextB: cleanDescription), ct).ConfigureAwait(true))?.Milestone
            ?? (existing is not null
                ? existing with { Description = cleanDescription }
                : new LinearMilestoneSummary
                {
                    Id = $"ms-{Guid.NewGuid():N}",
                    Name = cleanName,
                    Description = cleanDescription,
                    SortOrder = base.State.Milestones.Length + 1,
                });

        var updatedMilestones = base.State.Milestones
            .Where(m => !string.Equals(m.Name, milestone.Name, StringComparison.OrdinalIgnoreCase))
            .Append(milestone)
            .OrderBy(static m => m.SortOrder)
            .ThenBy(static m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        await Store(EnsureIdentity(base.State, slug) with
        {
            Milestones = updatedMilestones,
            UpdatedAt = Context.Time.GetUtcNow(),
        }).ConfigureAwait(true);
        return milestone;
    }

    public async Task<LinearIssueSummary[]> Issues(string? milestone = null, string? status = null, CancellationToken ct = default)
    {
        var current = await State(ct).ConfigureAwait(true);
        return [.. current.Issues.Where(issue =>
            (string.IsNullOrWhiteSpace(milestone) || string.Equals(issue.Milestone, milestone.Trim(), StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(status) || string.Equals(issue.Status, status.Trim(), StringComparison.OrdinalIgnoreCase)))];
    }

    public Task UpsertIssue(LinearIssueSummary summary, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(summary);
        LinearTwinSupport.RequireSyncCaller(Context.Caller, Id, "project");

        var milestones = base.State.Milestones;
        if (summary.Milestone is { Length: > 0 } msName
            && !milestones.Any(m => string.Equals(m.Name, msName, StringComparison.OrdinalIgnoreCase)))
        {
            milestones = [.. milestones, new LinearMilestoneSummary { Id = $"ms-{msName}", Name = msName, SortOrder = milestones.Length + 1 }];
        }

        return Store(EnsureIdentity(base.State, EffectiveSlug()) with
        {
            TeamKey = base.State.TeamKey ?? summary.Team,
            Milestones = milestones,
            Issues = LinearTwinSupport.UpsertSummary(base.State.Issues, summary),
            UpdatedAt = Context.Time.GetUtcNow(),
        });
    }

    public Task RemoveIssue(string issueId, string? identifier = null, CancellationToken ct = default)
    {
        LinearTwinSupport.RequireSyncCaller(Context.Caller, Id, "project");
        return Store(EnsureIdentity(base.State, EffectiveSlug()) with
        {
            Issues = LinearTwinSupport.RemoveSummary(base.State.Issues, issueId, identifier),
            UpdatedAt = Context.Time.GetUtcNow(),
        });
    }

    public Task SyncProject(LinearProjectState snapshot, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        LinearTwinSupport.RequireSyncCaller(Context.Caller, Id, "project");
        return Store(snapshot with { Slug = EffectiveSlug() });
    }

    private string EffectiveSlug() => LinearKeys.NormalizeProjectKey(string.IsNullOrWhiteSpace(base.State.Slug) ? Id.Key : base.State.Slug);

    private static LinearProjectState EnsureIdentity(LinearProjectState state, string slug)
        => string.Equals(state.Slug, slug, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(state.Name)
            ? state
            : state with { Slug = slug, Name = string.IsNullOrWhiteSpace(state.Name) ? slug : state.Name };
}
