using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Friends;

public enum RosterContactKind
{
    HumanFriend,
    InstalledSpecialist,
    BuiltInAgent,
}

public sealed record RosterContact(
    string Handle,
    string DisplayName,
    RosterContactKind Kind,
    string? AvatarIcon,
    string Status,
    string[] Capabilities,
    string? SourceExperienceId = null);

/// <summary>
/// Unified contact graph merging human friends (local + Cloud Circle federated @handles),
/// installed Marketplace specialists (@csharp-dev, @architect, @brand-designer), and built-in agents (@ino).
/// </summary>
[NeuronAlias("roster"), DefaultNeuronType("roster")]
public interface IRoster
{
    static string Key(string brainId) => $"{brainId}/main";

    [ReadOnlyCall, Interleaves]
    Task<RosterContact[]> List(CancellationToken ct = default);

    [ReadOnlyCall, Interleaves]
    Task<RosterContact?> Lookup(string handle, CancellationToken ct = default);

    Task RegisterSpecialist(RosterContact contact, CancellationToken ct = default);

    Task UnregisterExperience(string experienceId, CancellationToken ct = default);
}
