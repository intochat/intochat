using IntoChat.Contracts;
using Orleans.Concurrency;

namespace IntoChat.Sdk.UI.Screens;

[NeuronAlias(ViewType), DefaultNeuronType(ViewType)]
public interface IView
{
    const string ViewType = "view";

    Task Publish(long generation, View view);

    [ReadOnly] Task<PublishedView?> Read();
}

[GenerateSerializer, Alias("ui.view-changed"), Signal("ui.view-changed")]
public sealed record ViewChanged(
    [property: Id(0)] string Name,
    [property: Id(1)] long Generation) : Signal;
