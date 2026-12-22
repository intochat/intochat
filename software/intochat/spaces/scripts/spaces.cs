using System.Runtime.CompilerServices;
using DigitalBrain;

namespace IntoChat.Software.IntoChat.Spaces;

public sealed record SpacePresenceUpdated(string SpaceId, string MemberId, bool Online) : Signal;

public sealed record SpaceThreadMessagePosted(string SpaceId, string ThreadId, string SenderId, string Body) : Signal;

public sealed record SpacePresenceBroadcast(string SpaceId, int OnlineCount) : Signal;

public sealed class SpacesNeuron(NeuronId id) : INeuron
{
    private readonly HashSet<string> _online = new(StringComparer.Ordinal);

    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (signals.Span[i] is SpacePresenceUpdated presence)
            {
                if (presence.Online) { _online.Add(presence.MemberId); }
                else { _online.Remove(presence.MemberId); }
                yield return new SpacePresenceBroadcast(presence.SpaceId, _online.Count);
            }
        }

        await Task.CompletedTask;
    }
}
