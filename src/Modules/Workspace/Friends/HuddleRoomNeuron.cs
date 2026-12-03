using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Friends;

namespace IntoChat.OS.Modules.Workspace.Friends;

[GenerateSerializer, Alias("workspace.huddle-room-state")]
internal sealed record HuddleRoomPersistedState(
    [property: Id(0)] Dictionary<string, HuddleParticipant> Participants)
{
    public HuddleRoomPersistedState() : this(new Dictionary<string, HuddleParticipant>(StringComparer.OrdinalIgnoreCase)) { }
}

/// <summary>
/// Persisted multi-party Voice Huddle room neuron (<c>huddle.room</c>) supporting You + Friend(s) + Ino.
/// Automatically enables passive wake-word listening for Ino when 2+ humans are present.
/// </summary>
[Neuron("huddle.room")]
internal sealed class HuddleRoomNeuron : Neuron<HuddleRoomPersistedState>, IHuddleRoom
{
    public Task<HuddleRoomState> Read(CancellationToken ct = default)
        => Task.FromResult(Snapshot(State.Participants));

    public async Task<HuddleRoomState> Join(string handle, string displayName, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(handle);
        var normalized = handle.Trim().StartsWith('@') ? handle.Trim() : "@" + handle.Trim();
        var next = new Dictionary<string, HuddleParticipant>(State.Participants, StringComparer.OrdinalIgnoreCase)
        {
            [normalized] = new HuddleParticipant(
                Handle: normalized,
                DisplayName: string.IsNullOrWhiteSpace(displayName) ? normalized : displayName.Trim(),
                IsAgent: string.Equals(normalized, "@ino", StringComparison.OrdinalIgnoreCase),
                IsMuted: false,
                IsSpeaking: false),
        };
        await Store(State with { Participants = next });
        return Snapshot(next);
    }

    public async Task<HuddleRoomState> Leave(string handle, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(handle))
        {
            var normalized = handle.Trim().StartsWith('@') ? handle.Trim() : "@" + handle.Trim();
            if (State.Participants.ContainsKey(normalized))
            {
                var next = new Dictionary<string, HuddleParticipant>(State.Participants, StringComparer.OrdinalIgnoreCase);
                next.Remove(normalized);
                await Store(State with { Participants = next });
                return Snapshot(next);
            }
        }
        return Snapshot(State.Participants);
    }

    public async Task<HuddleRoomState> SetMuted(string handle, bool muted, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(handle))
        {
            var normalized = handle.Trim().StartsWith('@') ? handle.Trim() : "@" + handle.Trim();
            if (State.Participants.TryGetValue(normalized, out var existing))
            {
                var next = new Dictionary<string, HuddleParticipant>(State.Participants, StringComparer.OrdinalIgnoreCase)
                {
                    [normalized] = existing with { IsMuted = muted },
                };
                await Store(State with { Participants = next });
                return Snapshot(next);
            }
        }
        return Snapshot(State.Participants);
    }

    public async Task PushToAskIno(string handle, string? promptHint = null, CancellationToken ct = default)
    {
        var next = new Dictionary<string, HuddleParticipant>(State.Participants, StringComparer.OrdinalIgnoreCase)
        {
            ["@ino"] = new HuddleParticipant("@ino", "Ino", IsAgent: true, IsMuted: false, IsSpeaking: true),
        };
        await Store(State with { Participants = next });
    }

    private HuddleRoomState Snapshot(IReadOnlyDictionary<string, HuddleParticipant> participants)
    {
        var list = participants.Values.OrderBy(static p => p.Handle, StringComparer.OrdinalIgnoreCase).ToArray();
        var humanCount = list.Count(static p => !p.IsAgent);
        return new HuddleRoomState(
            RoomId: Id.Key,
            Active: list.Length > 0,
            WakeWordOnlyForIno: humanCount >= 2,
            Participants: list);
    }
}
