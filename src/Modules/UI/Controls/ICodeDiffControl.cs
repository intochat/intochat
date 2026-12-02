using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.UI;

namespace IntoChat.OS.Modules.UI.Controls;

/// <summary>A multi-file code diff and inline review control neuron (<c>control.codeDiff</c>).</summary>
[NeuronAlias("control.codeDiff")]
[DefaultNeuronType("control.codeDiff")]
public interface IDiffControl : IScreen, IControl<CodeDiffProps>;
