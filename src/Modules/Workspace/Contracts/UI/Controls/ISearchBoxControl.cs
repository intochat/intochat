using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.UI;

namespace IntoChat.OS.Modules.UI.Controls;

/// <summary>A search box control neuron: owns its query text (unless controlled) and signals <c>Searched</c>. A screen mounts it with <c>Child&lt;ISearchBoxControl, SearchBoxProps&gt;(key, props)</c>.</summary>
[NeuronAlias("control.searchBox")]
[DefaultNeuronType("control.searchBox")]
public interface ISearchBoxControl : IScreen, IControl<SearchBoxProps>;
