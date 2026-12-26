using IntoChat.Sdk.UI.Protocol;
using Orleans.Concurrency;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;

namespace IntoChat.Sdk.UI.Views;

[NeuronAlias("view"), DefaultNeuronType(UIVocabulary.ViewType)]
public interface IView
{
    Task Publish(long generation, View view);

    [ReadOnly] Task<PublishedView?> Read();
}

[Signal("ui.view-changed")]
public sealed record ViewChanged(string Name, long Generation) : DigitalBrain.Signal;
