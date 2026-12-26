using Orleans.Concurrency;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using System.Text.Json.Serialization;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;

namespace IntoChat.Sdk.UI.Host;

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

[NeuronAlias("apps.installed"), DefaultNeuronType("apps.installed"), DefaultNeuronKey(DefaultKey)]
public interface IInstalledApps
{
    const string DefaultKey = "main";

    [ReadOnly]
    Task<AppTile[]> List();
}
