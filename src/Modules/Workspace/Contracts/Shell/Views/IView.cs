using DigitalBrain;
using IntoChat.Contracts;
using IntoChat.UI;
using IntoChat.Units;

namespace IntoChat.Modules.Flutter.Views;

[NeuronAlias("view"), DefaultNeuronType(UIVocabulary.ViewType)]
public interface IView
{
    Task Publish(long generation, View view);

    [IntoChat.Contracts.ReadOnlyCall] Task<PublishedView?> Read();
}

[Signal("ui.view-changed")]
public sealed record FlutterViewChanged(string Name, long Generation) : DigitalBrain.Signal;
