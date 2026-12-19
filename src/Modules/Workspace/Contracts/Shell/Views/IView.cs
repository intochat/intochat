using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.UI;
using DigitalBrain.Units;

namespace IntoChat.OS.Modules.Flutter.Views;

[NeuronAlias("view"), DefaultNeuronType(UIVocabulary.ViewType)]
public interface IView
{
    Task Publish(long generation, View view);

    [DigitalBrain.Contracts.ReadOnlyCall] Task<PublishedView?> Read();
}

[Signal("ui.view-changed")]
public sealed record FlutterViewChanged(string Name, long Generation) : DigitalBrain.Signal;
