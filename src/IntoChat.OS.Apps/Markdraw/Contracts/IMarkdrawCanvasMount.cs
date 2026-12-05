using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.UI;

namespace IntoChat.Markdraw.Contracts;

/// <summary>Typed mount contract for the <c>control.canvas</c> child neuron inside <c>MarkdrawApp</c>.</summary>
[DefaultNeuronType("control.canvas")]
internal interface IMarkdrawCanvasMount : IScreen, IControl<CanvasProps>;
