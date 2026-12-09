using System.Text.Json.Serialization;
using DigitalBrain.Contracts;
using DigitalBrain.UI;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// A single launcher/dock tile representing a compiled app, a runtime-installed app,
/// or a deployed Synapse micro-app unit visible to a brain.
/// </summary>
[GenerateSerializer, Alias("apps.tile")]
public sealed record AppTile(
    [property: Id(0)] string Id,
    [property: Id(1)] string Title,
    [property: Id(2)] string? Icon,
    [property: Id(3)] string? Category,
    [property: Id(4)] int? Dock,
    [property: Id(5)] AppLaunch Launch,
    [property: Id(6)] string Kind,
    [property: Id(7)] string? Description = null,
    [property: Id(8), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] string? Publisher = null,
    [property: Id(9), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] string? Version = null,
    [property: Id(10), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool UpdateAvailable = false,
    [property: Id(11), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int CapabilityCount = 0);

/// <summary>
/// Single authoritative read-only catalog of all apps installed for a brain,
/// merging compiled screens/bundles and runtime <see cref="IApp"/> instances.
/// </summary>
[NeuronAlias("apps.installed"), DefaultNeuronType("apps.installed"), DefaultNeuronKey(DefaultKey)]
public interface IInstalledApps
{
    const string DefaultKey = "main";

    [ReadOnlyCall]
    Task<AppTile[]> List();
}
