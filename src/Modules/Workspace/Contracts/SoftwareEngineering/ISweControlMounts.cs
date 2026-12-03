using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.UI;

namespace IntoChat.SoftwareEngineering.Contracts;

/// <summary>Typed mount contracts for UI control child neurons inside Software Engineering Role Workbenches.</summary>
[DefaultNeuronType("control.canvas")]
public interface ISweCanvasMount : IScreen, IControl<CanvasProps>;

[DefaultNeuronType("control.codeDiff")]
public interface ISweDiffMount : IScreen, IControl<CodeDiffProps>;

[DefaultNeuronType("control.kanban")]
public interface ISweKanbanMount : IScreen, IControl<KanbanProps>;

[DefaultNeuronType("control.tree")]
public interface ISweTreeMount : IScreen, IControl<TreeProps>;

[DefaultNeuronType("control.chatThread")]
public interface ISweChatThreadMount : IScreen, IControl<ChatThreadProps>;

[DefaultNeuronType("control.comboBox")]
public interface ISweComboBoxMount : IScreen, IControl<ComboBoxProps>;

[DefaultNeuronType("control.tabStrip")]
public interface ISweTabStripMount : IScreen, IControl<TabStripProps>;

[DefaultNeuronType("control.liveChart")]
public interface ISweLiveChartMount : IScreen, IControl<LiveChartProps>;

[DefaultNeuronType("control.queryTable")]
public interface ISweQueryTableMount : IScreen, IControl<QueryTableProps>;
