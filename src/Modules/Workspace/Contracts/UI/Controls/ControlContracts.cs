using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.UI;

namespace IntoChat.OS.Modules.UI.Controls;

[NeuronAlias("control.button")]
[DefaultNeuronType("control.button")]
public interface IButtonControl : IScreen, IControl<ButtonProps>;

[NeuronAlias("control.canvas")]
[DefaultNeuronType("control.canvas")]
public interface IMarkdrawCanvas : IScreen, IControl<CanvasProps>;

[NeuronAlias("control.chatThread")]
[DefaultNeuronType("control.chatThread")]
public interface IChatThreadControl : IScreen, IControl<ChatThreadProps>;

[NeuronAlias("control.checkBox")]
[DefaultNeuronType("control.checkBox")]
public interface ICheckBoxControl : IScreen, IControl<CheckBoxProps>;

[NeuronAlias("control.codeDiff")]
[DefaultNeuronType("control.codeDiff")]
public interface IDiffControl : IScreen, IControl<CodeDiffProps>;

[NeuronAlias("control.comboBox")]
[DefaultNeuronType("control.comboBox")]
public interface IComboBoxControl : IScreen, IControl<ComboBoxProps>;

[NeuronAlias("control.expander")]
[DefaultNeuronType("control.expander")]
public interface IExpanderControl : IScreen, IControl<ExpanderProps>;

[NeuronAlias("control.form")]
[DefaultNeuronType("control.form")]
public interface IFormControl : IScreen, IControl<FormProps>;

[NeuronAlias("control.kanban")]
[DefaultNeuronType("control.kanban")]
public interface IKanbanControl : IScreen, IControl<KanbanProps>;

[NeuronAlias("control.listBox")]
[DefaultNeuronType("control.listBox")]
public interface IListBoxControl : IScreen, IControl<ListBoxProps>;

[NeuronAlias("control.liveChart")]
[DefaultNeuronType("control.liveChart")]
public interface ILiveChartControl : IScreen, IControl<LiveChartProps>;

[NeuronAlias("control.queryTable")]
[DefaultNeuronType("control.queryTable")]
public interface IQueryTableControl : IScreen, IControl<QueryTableProps>;

[NeuronAlias("control.searchBox")]
[DefaultNeuronType("control.searchBox")]
public interface ISearchBoxControl : IScreen, IControl<SearchBoxProps>;

[NeuronAlias("control.slider")]
[DefaultNeuronType("control.slider")]
public interface ISliderControl : IScreen, IControl<SliderProps>;

[NeuronAlias("control.stepper")]
[DefaultNeuronType("control.stepper")]
public interface IStepperControl : IScreen, IControl<StepperProps>;

[NeuronAlias("control.tabStrip")]
[DefaultNeuronType("control.tabStrip")]
public interface ITabStripControl : IScreen, IControl<TabStripProps>;

[NeuronAlias("control.toggleSwitch")]
[DefaultNeuronType("control.toggleSwitch")]
public interface IToggleSwitchControl : IScreen, IControl<ToggleSwitchProps>;

[NeuronAlias("control.tree")]
[DefaultNeuronType("control.tree")]
public interface ITreeControl : IScreen, IControl<TreeProps>;
