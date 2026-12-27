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

[Signal("ui.view-changed")]
public sealed record ViewChanged(string Name, long Generation) : Signal;
