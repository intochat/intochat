using DigitalBrain;
using IntoChat.Software.Settings.Notifications;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.UI.Rules;
using IntoChat.Sdk.UI.Synapses;

var channels = new Dictionary<string, SpaceChannel>(StringComparer.OrdinalIgnoreCase);
var online = new HashSet<string>(StringComparer.Ordinal);

await foreach (var ev in Brain.On<CreateSpaceChannel, SpacePresenceUpdated>(ct: ct))
{
    switch (ev.Signal)
    {
        case CreateSpaceChannel cmd when channels.TryAdd(cmd.ChannelId, new(cmd.ChannelId, cmd.Name, cmd.Kind)):
            await Brain.SendAsync(new SpaceChannelCreated(cmd.SpaceId, channels[cmd.ChannelId]), ct);
            break;

        case SpacePresenceUpdated presence:
            _ = presence.Online ? online.Add(presence.MemberId) : online.Remove(presence.MemberId);
            await Brain.SendAsync(new SpacePresenceBroadcast(presence.SpaceId, online.Count), ct);
            break;
    }
}

public sealed record SpaceChannel(string ChannelId, string Name, string Kind);

public sealed record CreateSpaceChannel(string SpaceId, string ChannelId, string Name, string Kind) : Signal;

public sealed record SpaceChannelCreated(string SpaceId, SpaceChannel Channel) : Signal;

public sealed record SpacePresenceUpdated(string SpaceId, string MemberId, bool Online) : Signal;

public sealed record SpaceThreadMessagePosted(string SpaceId, string ThreadId, string SenderId, string Body) : Signal;

public sealed record SpacePresenceBroadcast(string SpaceId, int OnlineCount) : Signal;
