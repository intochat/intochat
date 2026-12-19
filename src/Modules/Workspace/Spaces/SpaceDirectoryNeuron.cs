using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Spaces;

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
internal sealed partial class SpaceDirectoryNeuron(ILogger<SpaceDirectoryNeuron> logger)
    : Neuron<SpaceDirectoryState>, ISpaceDirectory
{
    static SpaceDirectoryNeuron()
    {
        RuntimeProtocol.Register(ChatWorkspaceJsonContext.Default);
        RuntimeProtocol.Register(WorkspaceJsonContext.Default);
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
                var snap = await ResolveSpace(new BrainId(entry.HostBrainId), entry.SpaceId).GetSnapshot(ct);
                summaries.Add(SpaceAggregate.ToSummary(snap));
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                LogSpaceUnreachable(logger, error, entry.SpaceId, entry.HostBrainId);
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
        var resolvedId = AllocateSpaceId(title, spaceId);
        var snap = await Brain.Get<ISpace>(new NeuronId(Id.Brain, ISpace.TypeName, resolvedId)).ConfigureSpace(title.Trim(), icon, accentHex, ct);
        await EnsureTrackedAsync(snap.SpaceId, Id.Brain.Value);
        return snap;
    }

    public async Task<SpaceSnapshotDto> JoinByInvite(string inviteUri, string? displayName = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        var parsed = SpaceInviteUri.Parse(inviteUri);
        var snapshot = await ResolveSpace(new BrainId(parsed.HostBrainId), parsed.SpaceId).RedeemInvite(inviteUri, displayName, ct);
        await EnsureTrackedAsync(parsed.SpaceId, parsed.HostBrainId);
        return snapshot;
    }

    private ISpace ResolveSpace(BrainId targetBrain, string spaceId)
        => targetBrain == Id.Brain
            ? Brain.Get<ISpace>(new NeuronId(Id.Brain, ISpace.TypeName, spaceId))
            : Context.Get<ISpace>(new BindingTarget.Offered(targetBrain, new NeuronId(targetBrain, ISpace.TypeName, spaceId)));

    private string AllocateSpaceId(string title, string? spaceId)
    {
        var resolvedId = string.IsNullOrWhiteSpace(spaceId)
            ? SpaceAggregate.Slugify(title, "space-" + Guid.NewGuid().ToString("N")[..6])
            : SpaceAggregate.Slugify(spaceId, "space");
        var existingIds = State.Entries.Select(static e => e.SpaceId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!string.Equals(resolvedId, ISpace.DefaultKey, StringComparison.OrdinalIgnoreCase) && existingIds.Contains(resolvedId))
        {
            var baseSlug = resolvedId;
            for (var n = 2; existingIds.Contains(resolvedId); n++) { resolvedId = $"{baseSlug}-{n}"; }
        }
        return resolvedId;
    }

    private async Task EnsureTrackedAsync(string spaceId, string hostBrainId)
    {
        var baseEntries = State.Entries.Length > 0
            ? State.Entries
            : [new SpaceDirectoryEntry(ISpace.DefaultKey, Id.Brain.Value, Context.Time.GetUtcNow())];

        if (baseEntries.Any(e => string.Equals(e.SpaceId, spaceId, StringComparison.OrdinalIgnoreCase) && string.Equals(e.HostBrainId, hostBrainId, StringComparison.OrdinalIgnoreCase)))
        {
            if (State.Entries.Length == 0) { await Store(State with { Entries = baseEntries }); }
            return;
        }
        await Store(State with { Entries = [.. baseEntries, new SpaceDirectoryEntry(spaceId, hostBrainId, Context.Time.GetUtcNow())] });
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipping unreachable Space '{SpaceId}' on '{HostBrainId}'.")]
    private static partial void LogSpaceUnreachable(ILogger logger, Exception error, string spaceId, string hostBrainId);
}
