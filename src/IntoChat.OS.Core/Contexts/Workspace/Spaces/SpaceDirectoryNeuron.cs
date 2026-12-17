using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Identity.Contracts;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Spaces;

/// <summary>
/// Per-brain Space shelf directory (<c>spaces.directory/default</c>) tracking owned and joined Spaces
/// so the 64px Flutter Space Rail loads every Space summary in one single-hop read.
/// </summary>
[GenerateSerializer, Alias("spaces.directory-state")]
internal sealed record SpaceDirectoryState
{
    [Id(0)] public SpaceDirectoryEntry[] Entries { get; init; } = [];
}

[GenerateSerializer, Alias("spaces.directory-entry")]
internal sealed record SpaceDirectoryEntry(
    [property: Id(0)] string SpaceId,
    [property: Id(1)] string HostBrainId,
    [property: Id(2)] DateTimeOffset JoinedAtUtc);

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
[OwnerSurface]
public interface ISpaceDirectory
{
    const string TypeName = "spaces.directory";
    const string DefaultKey = "default";

    [ReadOnlyCall, Interleaves]
    Task<SpaceSummaryDto[]> ListSpaces(CancellationToken ct = default);

    Task<SpaceSnapshotDto> CreateSpace(string title, string? spaceId = null, string? icon = null, string? accentHex = null, CancellationToken ct = default);

    Task<SpaceSnapshotDto> JoinByInvite(string inviteUri, string? displayName = null, CancellationToken ct = default);
}

[Neuron(ISpaceDirectory.TypeName, State = "spaces-directory")]
internal sealed class SpaceDirectoryNeuron(ILogger<SpaceDirectoryNeuron> logger)
    : Neuron<SpaceDirectoryState>, ISpaceDirectory
{
    static SpaceDirectoryNeuron()
    {
        RuntimeProtocol.Register(ChatWorkspaceJsonContext.Default);
        RuntimeProtocol.Register(SpaceHttpJsonContext.Default);
    }

    [ReadOnlyCall, Interleaves]
    public async Task<SpaceSummaryDto[]> ListSpaces(CancellationToken ct = default)
    {
        RequireSameBrain();
        var entries = State.Entries.Length > 0
            ? State.Entries
            : [new SpaceDirectoryEntry(ISpace.DefaultKey, Id.Brain.Value, Context.Time.GetUtcNow())];

        var summaries = new List<SpaceSummaryDto>(entries.Length);
        foreach (var entry in entries)
        {
            try
            {
                var targetBrain = new BrainId(entry.HostBrainId);
                var space = targetBrain == Id.Brain
                    ? Brain.Get<ISpace>(new NeuronId(Id.Brain, ISpace.TypeName, entry.SpaceId))
                    : Context.Get<ISpace>(new BindingTarget.Offered(
                        targetBrain,
                        new NeuronId(targetBrain, ISpace.TypeName, entry.SpaceId)));
                var snap = await space.GetSnapshot(ct);
                summaries.Add(SpaceAggregate.ToSummary(snap));
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                logger.LogDebug(error, "Skipping unreachable Space '{SpaceId}' on '{HostBrainId}'.", entry.SpaceId, entry.HostBrainId);
            }
        }

        return [.. summaries];
    }

    public async Task<SpaceSnapshotDto> CreateSpace(
        string title,
        string? spaceId = null,
        string? icon = null,
        string? accentHex = null,
        CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        var resolvedId = string.IsNullOrWhiteSpace(spaceId)
            ? SpaceAggregate.Slugify(title, "space-" + Guid.NewGuid().ToString("N")[..6])
            : SpaceAggregate.Slugify(spaceId, "space");

        var existingIds = State.Entries.Select(static e => e.SpaceId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!string.Equals(resolvedId, ISpace.DefaultKey, StringComparison.OrdinalIgnoreCase) && existingIds.Contains(resolvedId))
        {
            var baseSlug = resolvedId;
            for (var n = 2; existingIds.Contains(resolvedId); n++)
            {
                resolvedId = $"{baseSlug}-{n}";
            }
        }

        var space = Brain.Get<ISpace>(new NeuronId(Id.Brain, ISpace.TypeName, resolvedId));
        var snap = await space.ConfigureSpace(title.Trim(), icon, accentHex, ct);
        await EnsureTrackedAsync(snap.SpaceId, Id.Brain.Value);
        return snap;
    }

    public async Task<SpaceSnapshotDto> JoinByInvite(
        string inviteUri,
        string? displayName = null,
        CancellationToken ct = default)
    {
        RequireSameBrain();
        var parsed = SpaceInviteUri.Parse(inviteUri);
        var now = Context.Time.GetUtcNow();
        if (!SpaceInviteUri.Verify(parsed, now))
        {
            throw new UnauthorizedAccessException("Space invite URI is expired or carries an invalid token.");
        }

        await EnsureTrackedAsync(parsed.SpaceId, parsed.HostBrainId);
        var targetBrain = new BrainId(parsed.HostBrainId);
        if (targetBrain == Id.Brain)
        {
            var ownSpace = Brain.Get<ISpace>(new NeuronId(Id.Brain, ISpace.TypeName, parsed.SpaceId));
            var callerAcc = Context.Caller?.For?.Account ?? Id.Brain.Value;
            if (!string.Equals(callerAcc, Id.Brain.Value, StringComparison.OrdinalIgnoreCase))
            {
                await ownSpace.UpsertMember(new AccountId(callerAcc), displayName ?? callerAcc, parsed.GrantedRole, isAgent: false, ct);
            }
            return await ownSpace.GetSnapshot(ct);
        }

        var foreign = Context.Get<ISpace>(new BindingTarget.Offered(
            targetBrain,
            new NeuronId(targetBrain, ISpace.TypeName, parsed.SpaceId)));
        return await foreign.GetSnapshot(ct);
    }

    private async Task EnsureTrackedAsync(string spaceId, string hostBrainId)
    {
        var baseEntries = State.Entries.Length > 0
            ? State.Entries
            : [new SpaceDirectoryEntry(ISpace.DefaultKey, Id.Brain.Value, Context.Time.GetUtcNow())];

        if (baseEntries.Any(e =>
            string.Equals(e.SpaceId, spaceId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(e.HostBrainId, hostBrainId, StringComparison.OrdinalIgnoreCase)))
        {
            if (State.Entries.Length == 0)
            {
                await Store(State with { Entries = baseEntries });
            }
            return;
        }

        await Store(State with
        {
            Entries = [.. baseEntries, new SpaceDirectoryEntry(spaceId, hostBrainId, Context.Time.GetUtcNow())],
        });
    }
}
