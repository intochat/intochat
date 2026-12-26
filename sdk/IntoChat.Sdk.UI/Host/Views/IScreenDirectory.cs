using Orleans.Concurrency;
using Orleans;
using IntoChat.Sdk.UI.Host.Protocol.Screens;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.UI.Host.Views;

[NeuronAlias("ui.screens"), DefaultNeuronType("ui.screens"), DefaultNeuronKey(DefaultKey)]
public interface IScreenDirectory : IGrainWithStringKey
{
    const string TypeName = "ui.screens";
    const string DefaultKey = "main";

    static string Key(string brainId) => $"{brainId}/main";

    [ReadOnly]
    Task<ScreenSummary[]> List();

    [ReadOnly]
    Task<ScreenSnapshot?> Read(string appId, string instanceId = "main");

    Task<ScreenActionResult> Act(string appId, string key, string? value = null, long? generation = null, string instanceId = "main");
}

[GenerateSerializer]
public sealed record ScreenSummary(
    [property: Id(0)] string AppId,
    [property: Id(1)] string Title,
    [property: Id(2)] string Kind,
    [property: Id(3)] bool OpenInWorkspace,
    [property: Id(4)] bool Focused,
    [property: Id(5)] int PendingApprovals,
    [property: Id(6)] string InstanceId = "main");

[GenerateSerializer]
public sealed record ScreenNodeItem(
    [property: Id(0)] string Key,
    [property: Id(1)] string Kind,
    [property: Id(2)] string Label,
    [property: Id(3)] string? Value = null);

[GenerateSerializer]
public sealed record ScreenApprovalItem(
    [property: Id(0)] string ApprovalId,
    [property: Id(1)] string Title,
    [property: Id(2)] string Summary,
    [property: Id(3)] string AppId,
    [property: Id(4)] string Status);

[GenerateSerializer]
public sealed record ScreenSnapshot(
    [property: Id(0)] string AppId,
    [property: Id(1)] string InstanceId,
    [property: Id(2)] string Title,
    [property: Id(3)] string Kind,
    [property: Id(4)] long Generation,
    [property: Id(5)] View? View,
    [property: Id(6)] ScreenNodeItem[] Controls,
    [property: Id(7)] ScreenApprovalItem[] PendingApprovals);

[GenerateSerializer]
public sealed record ScreenActionResult(
    [property: Id(0)] bool Accepted,
    [property: Id(1)] string Message,
    [property: Id(2)] ScreenSnapshot? Screen = null);
