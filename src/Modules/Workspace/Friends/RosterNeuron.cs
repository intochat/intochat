using System.Collections.Concurrent;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Friends;

namespace IntoChat.OS.Modules.Workspace.Friends;

/// <summary>
/// Unified contact graph neuron (<c>roster</c>) merging built-in agents (<c>@ino</c>),
/// installed Marketplace specialists (<c>@csharp-dev</c>, <c>@architect</c>, <c>@brand-designer</c>),
/// and human friends.
/// </summary>
[Neuron("roster")]
internal sealed class RosterNeuron : DigitalBrain.Neurons.Neuron, IRoster
{
    private readonly ConcurrentDictionary<string, RosterContact> _contacts = new(StringComparer.OrdinalIgnoreCase);

    public RosterNeuron()
    {
        _contacts["@ino"] = new RosterContact(
            Handle: "@ino",
            DisplayName: "Ino",
            Kind: RosterContactKind.BuiltInAgent,
            AvatarIcon: "sparkles",
            Status: "ready",
            Capabilities: ["chat", "voice", "memory", "self-program"]);
    }

    public Task<RosterContact[]> List(CancellationToken ct = default)
        => Task.FromResult(_contacts.Values
            .OrderBy(static c => c.Kind)
            .ThenBy(static c => c.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToArray());

    public Task<RosterContact?> Lookup(string handle, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(handle)) { return Task.FromResult<RosterContact?>(null); }
        var normalized = handle.Trim().StartsWith('@') ? handle.Trim() : "@" + handle.Trim();
        _contacts.TryGetValue(normalized, out var contact);
        return Task.FromResult(contact);
    }

    public Task RegisterSpecialist(RosterContact contact, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(contact);
        var normalized = contact.Handle.Trim().StartsWith('@') ? contact.Handle.Trim() : "@" + contact.Handle.Trim();
        _contacts[normalized] = contact with { Handle = normalized };
        return Task.CompletedTask;
    }

    public Task UnregisterExperience(string experienceId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(experienceId)) { return Task.CompletedTask; }
        foreach (var (key, value) in _contacts)
        {
            if (string.Equals(value.SourceExperienceId, experienceId, StringComparison.OrdinalIgnoreCase))
            {
                _contacts.TryRemove(key, out _);
            }
        }
        return Task.CompletedTask;
    }
}
