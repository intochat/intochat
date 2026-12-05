using DigitalBrain.Neurons;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Linear;

/// <summary>1:1 DDD Aggregate Twin neuron for a Linear project, keyed by project slug.</summary>
[Neuron(LinearKeys.ProjectNeuronType, State = "linear-project")]
internal sealed class LinearProjectNeuron : Neuron<LinearProjectState>, ILinearProject, ILinearProjectSync
{
    public new async Task<LinearProjectState> State(CancellationToken ct = default)
    {
        RequireSameBrain();
        var slug = EffectiveSlug();
        if (string.IsNullOrEmpty(base.State.ProjectId) && base.State.Issues.Length == 0 && base.State.Milestones.Length == 0)
        {
            if (await LinearTwinSupport.FindActiveConnectionAsync(Brain, Id.Brain, GetLogger()).ConfigureAwait(true) is { } connId)
            {
                try
                {
                    if (await Brain.Get<ILinearInbound>(connId).ReadProject(slug, ct).ConfigureAwait(true) is { } remote)
                    {
                        return remote with { Slug = slug };
                    }
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    GetLogger().LogDebug(error, "Reading remote Linear project {Slug} fell back to local state.", slug);
                }
            }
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

        LinearMilestoneSummary? milestone = null;
        if (await LinearTwinSupport.FindActiveConnectionAsync(Brain, Id.Brain, GetLogger()).ConfigureAwait(true) is { } connId)
        {
            milestone = await Brain.Get<ILinearInbound>(connId)
                .EnsureMilestone(slug, cleanName, cleanDescription, ct)
                .ConfigureAwait(true);
        }

        milestone ??= existing is not null
            ? existing with { Description = cleanDescription }
            : new LinearMilestoneSummary
            {
                Id = $"ms-{Guid.NewGuid():N}",
                Name = cleanName,
                Description = cleanDescription,
                SortOrder = base.State.Milestones.Length + 1,
            };

        var updatedMilestones = base.State.Milestones
            .Where(m => !string.Equals(m.Name, milestone.Name, StringComparison.OrdinalIgnoreCase))
            .Append(milestone)
            .OrderBy(static m => m.SortOrder)
            .ThenBy(static m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var next = EnsureIdentity(base.State, slug) with
        {
            Milestones = updatedMilestones,
            UpdatedAt = Context.Time.GetUtcNow(),
        };
        await Store(next).ConfigureAwait(true);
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
        RequireCallerAllowed();

        var slug = EffectiveSlug();
        var milestones = base.State.Milestones;
        if (summary.Milestone is { Length: > 0 } msName
            && !milestones.Any(m => string.Equals(m.Name, msName, StringComparison.OrdinalIgnoreCase)))
        {
            milestones = [.. milestones, new LinearMilestoneSummary { Id = $"ms-{msName}", Name = msName, SortOrder = milestones.Length + 1 }];
        }

        var next = EnsureIdentity(base.State, slug) with
        {
            TeamKey = base.State.TeamKey ?? summary.Team,
            Milestones = milestones,
            Issues = LinearTwinSupport.UpsertSummary(base.State.Issues, summary),
            UpdatedAt = Context.Time.GetUtcNow(),
        };
        return Store(next);
    }

    public Task RemoveIssue(string issueId, string? identifier = null, CancellationToken ct = default)
    {
        RequireCallerAllowed();
        var next = EnsureIdentity(base.State, EffectiveSlug()) with
        {
            Issues = LinearTwinSupport.RemoveSummary(base.State.Issues, issueId, identifier),
            UpdatedAt = Context.Time.GetUtcNow(),
        };
        return Store(next);
    }

    public Task SyncProject(LinearProjectState snapshot, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        RequireCallerAllowed();
        return Store(snapshot with { Slug = EffectiveSlug() });
    }

    private string EffectiveSlug() => LinearKeys.NormalizeProjectKey(string.IsNullOrWhiteSpace(base.State.Slug) ? Id.Key : base.State.Slug);

    private static LinearProjectState EnsureIdentity(LinearProjectState state, string slug)
        => string.Equals(state.Slug, slug, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(state.Name)
            ? state
            : state with { Slug = slug, Name = string.IsNullOrWhiteSpace(state.Name) ? slug : state.Name };

    private void RequireCallerAllowed()
    {
        if (!LinearTwinSupport.IsSameOrModuleCaller(Context.Caller, Id.Brain))
        {
            throw new UnauthorizedAccessException($"Caller may not synchronize Linear project twin '{Id.Key}'.");
        }
    }
}
