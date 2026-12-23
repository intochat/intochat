using System.Runtime.CompilerServices;
using DigitalBrain;

namespace IntoChat.Software.IntoChat.Spaces;

public sealed record SpaceChannel(string ChannelId, string Name, string Kind);

public sealed record CreateSpaceChannel(string SpaceId, string ChannelId, string Name, string Kind) : Signal;

public sealed record SpaceChannelCreated(string SpaceId, SpaceChannel Channel) : Signal;

public sealed record SpacePresenceUpdated(string SpaceId, string MemberId, bool Online) : Signal;

public sealed record SpaceThreadMessagePosted(string SpaceId, string ThreadId, string SenderId, string Body) : Signal;

public sealed record SpacePresenceBroadcast(string SpaceId, int OnlineCount) : Signal;

public sealed class SpacesNeuron(NeuronId id) : INeuron
{
    private readonly Dictionary<string, SpaceChannel> _channels = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _online = new(StringComparer.Ordinal);

    public NeuronId Id { get; } = id;

    public async IAsyncEnumerable<Signal> ProcessAsync(
        ReadOnlyMemory<Signal> signals,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        for (var i = 0; i < signals.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            switch (signals.Span[i])
            {
                case CreateSpaceChannel cmd when _channels.TryAdd(cmd.ChannelId, new(cmd.ChannelId, cmd.Name, cmd.Kind)):
                    yield return new SpaceChannelCreated(cmd.SpaceId, _channels[cmd.ChannelId]);
                    break;

                case SpacePresenceUpdated presence:
                    _ = presence.Online ? _online.Add(presence.MemberId) : _online.Remove(presence.MemberId);
                    yield return new SpacePresenceBroadcast(presence.SpaceId, _online.Count);
                    break;
            }
        }

        await Task.CompletedTask;
    }
}
