using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Friends;

namespace IntoChat.OS.Modules.Workspace.Friends;

[GenerateSerializer, Alias("workspace.roster-state")]
internal sealed record RosterState(
    [property: Id(0)] Dictionary<string, RosterContact> Contacts)
{
    public RosterState() : this(new Dictionary<string, RosterContact>(StringComparer.OrdinalIgnoreCase)) { }
}

/// <summary>
/// Persisted unified contact graph neuron (<c>roster</c>) merging built-in agents (<c>@ino</c>),
/// installed Marketplace specialists (<c>@csharp-dev</c>, <c>@architect</c>, <c>@brand-designer</c>),
/// and live human friends from <see cref="IFriends"/>.
/// </summary>
[Neuron("roster")]
internal sealed class RosterNeuron : Neuron<RosterState>, IRoster
{
    private static readonly RosterContact InoContact = new(
        Handle: "@ino",
        DisplayName: "Ino",
        Kind: RosterContactKind.BuiltInAgent,
        AvatarIcon: "sparkles",
        Status: "ready",
        Capabilities: ["chat", "voice", "memory", "self-program"]);

    public async Task<RosterContact[]> List(CancellationToken ct = default)
    {
        var merged = new Dictionary<string, RosterContact>(State.Contacts, StringComparer.OrdinalIgnoreCase)
        {
            ["@ino"] = InoContact,
        };

        try
        {
            var friends = await Brain.Get<IFriends>().List();
            foreach (var friend in friends)
            {
                var handle = "@" + friend.Account.Value.TrimStart('@');
                merged[handle] = new RosterContact(
                    Handle: handle,
                    DisplayName: string.IsNullOrWhiteSpace(friend.Name) ? handle : friend.Name,
                    Kind: RosterContactKind.HumanFriend,
                    AvatarIcon: "user",
                    Status: "online",
                    Capabilities: ["chat", "huddle"]);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceInformation($"roster IFriends hydration skipped: {ex.Message}");
        }

        return [.. merged.Values
            .OrderBy(static c => c.Kind)
            .ThenBy(static c => c.DisplayName, StringComparer.OrdinalIgnoreCase)];
    }

    public async Task<RosterContact?> Lookup(string handle, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(handle)) { return null; }
        var normalized = handle.Trim().StartsWith('@') ? handle.Trim() : "@" + handle.Trim();
        if (string.Equals(normalized, "@ino", StringComparison.OrdinalIgnoreCase))
        {
            return InoContact;
        }
        if (State.Contacts.TryGetValue(normalized, out var persisted))
        {
            return persisted;
        }

        var all = await List(ct);
        return all.FirstOrDefault(c => string.Equals(c.Handle, normalized, StringComparison.OrdinalIgnoreCase));
    }

    public async Task RegisterSpecialist(RosterContact contact, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(contact);
        var normalized = contact.Handle.Trim().StartsWith('@') ? contact.Handle.Trim() : "@" + contact.Handle.Trim();
        var next = new Dictionary<string, RosterContact>(State.Contacts, StringComparer.OrdinalIgnoreCase)
        {
            [normalized] = contact with { Handle = normalized },
        };
        await Store(State with { Contacts = next });
    }

    public async Task UnregisterExperience(string experienceId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(experienceId)) { return; }
        var next = new Dictionary<string, RosterContact>(State.Contacts, StringComparer.OrdinalIgnoreCase);
        var removed = false;
        foreach (var (key, value) in State.Contacts)
        {
            if (string.Equals(value.SourceExperienceId, experienceId, StringComparison.OrdinalIgnoreCase))
            {
                next.Remove(key);
                removed = true;
            }
        }
        if (removed)
        {
            await Store(State with { Contacts = next });
        }
    }
}
