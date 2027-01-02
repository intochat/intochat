using System.Text.Json.Serialization;
using IntoChat.Contracts;
using IntoChat.Sdk.UI.Screens;
using Orleans.Concurrency;

namespace IntoChat.Sdk.Sandbox.Catalog;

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
    [property: Id(11), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int CapabilityCount = 0,
    [property: Id(12), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WindowSpec? Window = null,
    [property: Id(13), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Preview = false);

[NeuronAlias("apps.installed"), DefaultNeuronType("apps.installed"), DefaultNeuronKey(DefaultKey)]
public interface IInstalledApps
{
    const string DefaultKey = "main";

    [ReadOnly]
    Task<AppTile[]> List();
}
