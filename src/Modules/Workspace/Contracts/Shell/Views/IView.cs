using DigitalBrain;
using IntoChat.OS.Contracts;
using IntoChat.OS.UI;
using IntoChat.OS.Units;

namespace IntoChat.OS.Modules.Flutter.Views;

[NeuronAlias("view"), DefaultNeuronType(UIVocabulary.ViewType)]
public interface IView
{
    Task Publish(long generation, View view);

    [IntoChat.OS.Contracts.ReadOnlyCall] Task<PublishedView?> Read();
}

[Signal("ui.view-changed")]
public sealed record FlutterViewChanged(string Name, long Generation) : DigitalBrain.Signal;
