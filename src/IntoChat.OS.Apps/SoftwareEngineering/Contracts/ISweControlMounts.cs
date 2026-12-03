using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.UI;

namespace IntoChat.SoftwareEngineering.Contracts;

/// <summary>Typed mount contracts for UI control child neurons inside Software Engineering Role Workbenches.</summary>
[DefaultNeuronType("control.canvas")]
internal interface ISweCanvasMount : IScreen, IControl<CanvasProps>;

[DefaultNeuronType("control.codeDiff")]
internal interface ISweDiffMount : IScreen, IControl<CodeDiffProps>;

[DefaultNeuronType("control.kanban")]
internal interface ISweKanbanMount : IScreen, IControl<KanbanProps>;

[DefaultNeuronType("control.tree")]
internal interface ISweTreeMount : IScreen, IControl<TreeProps>;

[DefaultNeuronType("control.chatThread")]
internal interface ISweChatThreadMount : IScreen, IControl<ChatThreadProps>;

[DefaultNeuronType("control.comboBox")]
internal interface ISweComboBoxMount : IScreen, IControl<ComboBoxProps>;

[DefaultNeuronType("control.tabStrip")]
internal interface ISweTabStripMount : IScreen, IControl<TabStripProps>;

[DefaultNeuronType("control.liveChart")]
internal interface ISweLiveChartMount : IScreen, IControl<LiveChartProps>;

[DefaultNeuronType("control.queryTable")]
internal interface ISweQueryTableMount : IScreen, IControl<QueryTableProps>;
