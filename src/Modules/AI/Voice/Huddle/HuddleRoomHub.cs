using System.Collections.Concurrent;

namespace IntoChat.OS.Modules.AI.Voice.Huddle;

internal sealed record HuddleParticipant(
    ushort Slot,
    string Handle,
    bool IsAgent,
    Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> SendAsync);

/// <summary>
/// Multi-party Opus-over-WebSocket huddle router with N-1 echo-free fanout and
/// multi-human wake-word / Push-to-Ask gating for Ino.
/// </summary>
internal sealed class HuddleRoomHub
{
    private readonly ConcurrentDictionary<string, RoomState> _rooms = new(StringComparer.OrdinalIgnoreCase);

    public HuddleParticipant Join(
        string roomId,
        string handle,
        bool isAgent,
        Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> sendAsync)
    {
        var room = _rooms.GetOrAdd(roomId, static _ => new RoomState());
        return room.Add(handle, isAgent, sendAsync);
    }

    public void Leave(string roomId, ushort slot)
    {
        if (_rooms.TryGetValue(roomId, out var room))
        {
            room.Remove(slot);
        }
    }

    public int HumanCount(string roomId)
        => _rooms.TryGetValue(roomId, out var room) ? room.HumanCount : 0;

    /// <summary>
    /// Broadcasts an Opus audio frame from <paramref name="senderSlot"/> to all other participants (N-1 echo-free).
    /// </summary>
    public async Task BroadcastOpusAsync(
        string roomId,
        ushort senderSlot,
        uint seq,
        ReadOnlyMemory<byte> opusPayload,
        CancellationToken ct = default)
    {
        if (!_rooms.TryGetValue(roomId, out var room)) { return; }
        var frame = HuddleWireFrame.Encode(HuddleWireFrame.FrameTypeOpusAudio, senderSlot, seq, opusPayload.Span);
        foreach (var peer in room.Snapshot())
        {
            if (peer.Slot == senderSlot) { continue; }
            await peer.SendAsync(frame, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Determines whether Ino should speak/respond to an utterance in <paramref name="roomId"/>.
    /// In 1-on-1 huddles (1 human), full-duplex turn-taking is always active.
    /// In multi-human huddles (&gt;= 2 humans), Ino stays silent unless addressed by wake-word or Push-to-Ask.
    /// </summary>
    public bool ShouldTriggerIno(string roomId, string? transcript, bool pushToAskIno)
    {
        if (pushToAskIno) { return true; }
        if (HumanCount(roomId) <= 1) { return true; }
        if (string.IsNullOrWhiteSpace(transcript)) { return false; }

        var lower = transcript.Trim().ToLowerInvariant();
        return lower.Contains("hey ino", StringComparison.Ordinal)
            || lower.StartsWith("ino,", StringComparison.Ordinal)
            || lower.StartsWith("ino ", StringComparison.Ordinal)
            || lower.Contains("@ino", StringComparison.Ordinal);
    }

    private sealed class RoomState
    {
        private readonly Lock _gate = new();
        private readonly Dictionary<ushort, HuddleParticipant> _participants = [];
        private ushort _nextSlot = 1;

        public int HumanCount
        {
            get
            {
                lock (_gate)
                {
                    return _participants.Values.Count(p => !p.IsAgent);
                }
            }
        }

        public HuddleParticipant Add(
            string handle,
            bool isAgent,
            Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> sendAsync)
        {
            lock (_gate)
            {
                var slot = _nextSlot++;
                var participant = new HuddleParticipant(slot, handle, isAgent, sendAsync);
                _participants[slot] = participant;
                return participant;
            }
        }

        public void Remove(ushort slot)
        {
            lock (_gate)
            {
                _participants.Remove(slot);
            }
        }

        public HuddleParticipant[] Snapshot()
        {
            lock (_gate)
            {
                return [.. _participants.Values];
            }
        }
    }
}
