using System.Collections.Concurrent;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Friends;

namespace IntoChat.OS.Modules.Workspace.Friends;

/// <summary>
/// Multi-party Voice Huddle room neuron (<c>huddle.room</c>) supporting You + Friend(s) + Ino.
/// Automatically enables passive wake-word listening for Ino when 2+ humans are present.
/// </summary>
[Neuron("huddle.room")]
internal sealed class HuddleRoomNeuron : DigitalBrain.Neurons.Neuron, IHuddleRoom
{
    private readonly ConcurrentDictionary<string, HuddleParticipant> _participants = new(StringComparer.OrdinalIgnoreCase);

    public Task<HuddleRoomState> Read(CancellationToken ct = default)
        => Task.FromResult(Snapshot());

    public Task<HuddleRoomState> Join(string handle, string displayName, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(handle);
        var normalized = handle.Trim().StartsWith('@') ? handle.Trim() : "@" + handle.Trim();
        _participants[normalized] = new HuddleParticipant(
            Handle: normalized,
            DisplayName: string.IsNullOrWhiteSpace(displayName) ? normalized : displayName.Trim(),
            IsAgent: string.Equals(normalized, "@ino", StringComparison.OrdinalIgnoreCase),
            IsMuted: false,
            IsSpeaking: false);
        return Task.FromResult(Snapshot());
    }

    public Task<HuddleRoomState> Leave(string handle, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(handle))
        {
            var normalized = handle.Trim().StartsWith('@') ? handle.Trim() : "@" + handle.Trim();
            _participants.TryRemove(normalized, out _);
        }
        return Task.FromResult(Snapshot());
    }

    public Task<HuddleRoomState> SetMuted(string handle, bool muted, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(handle))
        {
            var normalized = handle.Trim().StartsWith('@') ? handle.Trim() : "@" + handle.Trim();
            if (_participants.TryGetValue(normalized, out var existing))
            {
                _participants[normalized] = existing with { IsMuted = muted };
            }
        }
        return Task.FromResult(Snapshot());
    }

    public Task PushToAskIno(string handle, string? promptHint = null, CancellationToken ct = default)
    {
        _participants["@ino"] = new HuddleParticipant("@ino", "Ino", IsAgent: true, IsMuted: false, IsSpeaking: true);
        return Task.CompletedTask;
    }

    private HuddleRoomState Snapshot()
    {
        var list = _participants.Values.OrderBy(static p => p.Handle, StringComparer.OrdinalIgnoreCase).ToArray();
        var humanCount = list.Count(static p => !p.IsAgent);
        return new HuddleRoomState(
            RoomId: Id.Key,
            Active: list.Length > 0,
            WakeWordOnlyForIno: humanCount >= 2,
            Participants: list);
    }
}
