using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.UI;

namespace IntoChat.OS.Modules.UI.Controls;

/// <summary>A button control: it counts clicks and signals <c>Clicked</c>. A screen mounts it with <c>Child&lt;IButtonControl, ButtonProps&gt;(key, props)</c>.</summary>
[NeuronAlias("control.button")]
[DefaultNeuronType("control.button")]
public interface IButtonControl : IScreen, IControl<ButtonProps>;
