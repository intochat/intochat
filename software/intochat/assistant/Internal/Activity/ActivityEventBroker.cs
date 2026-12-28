using System.Collections.Concurrent;
using System.Threading.Channels;

namespace IntoChat.Software.Assistant.Internal.Activity;

/// <summary>
/// Lightweight host-level pub/sub fan-out feeding <c>GET /activity/events</c> SSE
/// for transfers, orchestrations, delegated agents, and notifications.
/// </summary>
internal sealed class ActivityEventBroker
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, ChannelWriter<ActivityEventDto>>> _subs =
        new(StringComparer.OrdinalIgnoreCase);

    public (Guid SubscriptionId, ChannelReader<ActivityEventDto> Reader) Subscribe(string brainId)
    {
        var id = Guid.NewGuid();
        var channel = Channel.CreateBounded<ActivityEventDto>(new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });
        var map = _subs.GetOrAdd(brainId, static _ => new ConcurrentDictionary<Guid, ChannelWriter<ActivityEventDto>>());
        map[id] = channel.Writer;
        return (id, channel.Reader);
    }

    public void Unsubscribe(string brainId, Guid subscriptionId)
    {
        if (_subs.TryGetValue(brainId, out var map) && map.TryRemove(subscriptionId, out var writer))
        {
            writer.TryComplete();
        }
    }

    public void Publish(string brainId, ActivityEventDto ev)
    {
        if (_subs.TryGetValue(brainId, out var map))
        {
            foreach (var writer in map.Values)
            {
                _ = writer.TryWrite(ev);
            }
        }
    }
}
