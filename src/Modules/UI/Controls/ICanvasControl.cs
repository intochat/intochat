using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.UI;

namespace IntoChat.OS.Modules.UI.Controls;

/// <summary>An interactive diagram canvas control neuron (<c>control.canvas</c>).</summary>
[NeuronAlias("control.canvas")]
[DefaultNeuronType("control.canvas")]
public interface IMarkdrawCanvas : IScreen, IControl<CanvasProps>;
