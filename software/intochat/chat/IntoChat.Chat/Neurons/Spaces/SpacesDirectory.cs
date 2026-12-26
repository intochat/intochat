using Microsoft.Extensions.DependencyInjection;
using IntoChat.Chat.Contracts;
using IntoChat.Invocation;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Chat.Spaces;

[GenerateSerializer, Alias("chat.spaces-directory-state")]
internal sealed record SpacesDirectoryState
{
    [Id(0)] public long Revision { get; init; }
    [Id(1)] public SpaceSummaryDto[] Spaces { get; init; } = [];
}

[GrainType(ISpacesDirectory.TypeName)]
internal sealed class SpacesDirectory(
    [PersistentState("spaces-directory", "brain-state")] IPersistentState<SpacesDirectoryState> state)
    : Neuron<SpacesDirectoryState>(state), ISpacesDirectory
{
    static SpacesDirectory()
    {
        RuntimeProtocol.Register(ChatContractsJsonContext.Default);
    }

    public Task<SpaceSummaryDto[]> ListSpaces(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(State.Spaces);
    }

    public async Task<SpaceSnapshotDto> CreateSpace(
        string title,
        string? description = null,
        string? icon = null,
        string? accentHex = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ct.ThrowIfCancellationRequested();

        var spaceId = $"sp-{Guid.NewGuid():N}";
        var space = Services.GetRequiredService<IGrainBrainResolver>().ResolveBrain(Id.Brain).Get<ISpace>(new NeuronId(Id.Brain, ISpace.TypeName, spaceId));
        var snapshot = await space.Initialize(
            title.Trim(),
            Id.Brain.Value,
            string.IsNullOrWhiteSpace(icon) ? "sparkles" : icon.Trim(),
            string.IsNullOrWhiteSpace(accentHex) ? "#1F5EFF" : accentHex.Trim(),
            ct);

        await UpsertSummaryAsync(ToSummary(snapshot), ct);
        return snapshot;
    }

    public async Task<SpaceSnapshotDto> JoinByInvite(
        string inviteUri,
        string? displayName = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inviteUri);
        ct.ThrowIfCancellationRequested();

        var (hostBrainId, spaceId, role) = ParseInviteUri(inviteUri, Id.Brain.Value);
        var targetBrain = new BrainId(hostBrainId);
        var space = Services.GetRequiredService<IGrainBrainResolver>().ResolveBrain(Id.Brain).Get<ISpace>(new NeuronId(targetBrain, ISpace.TypeName, spaceId));
        var memberDisplay = string.IsNullOrWhiteSpace(displayName) ? Id.Brain.Value : displayName.Trim();
        var snapshot = await space.JoinMember(Id.Brain.Value, memberDisplay, role, isAgent: false, ct);

        await UpsertSummaryAsync(ToSummary(snapshot), ct);
        return snapshot;
    }

    private async Task UpsertSummaryAsync(SpaceSummaryDto summary, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var updated = State.Spaces
            .Where(s => !string.Equals(s.SpaceId, summary.SpaceId, StringComparison.Ordinal))
            .Append(summary)
            .ToArray();

        await Store(State with
        {
            Revision = State.Revision + 1,
            Spaces = updated,
        });
    }

    private static SpaceSummaryDto ToSummary(SpaceSnapshotDto snapshot) => new(
        SpaceId: snapshot.SpaceId,
        Title: snapshot.Title,
        Icon: snapshot.Icon,
        AccentHex: snapshot.AccentHex,
        HostBrainId: snapshot.HostBrainId,
        MemberCount: snapshot.Members?.Length ?? 1);

    internal static (string HostBrainId, string SpaceId, int Role) ParseInviteUri(string inviteUri, string fallbackBrainId)
    {
        var trimmed = inviteUri.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            && string.Equals(uri.Scheme, "intochat", StringComparison.OrdinalIgnoreCase)
            && string.Equals(uri.Host, "space", StringComparison.OrdinalIgnoreCase))
        {
            var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var hostBrain = segments.Length >= 2 ? Uri.UnescapeDataString(segments[0]) : fallbackBrainId;
            var spaceId = segments.Length >= 2
                ? Uri.UnescapeDataString(segments[1])
                : segments.Length == 1 ? Uri.UnescapeDataString(segments[0]) : trimmed;
            var role = ParseRoleQuery(uri.Query);
            return (hostBrain, spaceId, role);
        }

        return (fallbackBrainId, trimmed, 1);
    }

    private static int ParseRoleQuery(string query)
    {
        if (string.IsNullOrEmpty(query))
        {
            return 1;
        }

        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            if (parts.Length == 2
                && string.Equals(parts[0], "role", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(parts[1], out var parsed))
            {
                return Math.Clamp(parsed, 0, 4);
            }
        }

        return 1;
    }
}
