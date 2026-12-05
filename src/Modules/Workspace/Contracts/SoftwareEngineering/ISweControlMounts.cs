using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.UI;

namespace IntoChat.SoftwareEngineering.Contracts;

/// <summary>Typed mount contracts for UI control child neurons inside Software Engineering Role Workbenches.</summary>
[NeuronAlias("swe.mount.canvas"), DefaultNeuronType("control.canvas")]
public interface ISweCanvasMount : IScreen, IControl<CanvasProps>;

[NeuronAlias("swe.mount.codeDiff"), DefaultNeuronType("control.codeDiff")]
public interface ISweDiffMount : IScreen, IControl<CodeDiffProps>;

[NeuronAlias("swe.mount.kanban"), DefaultNeuronType("control.kanban")]
public interface ISweKanbanMount : IScreen, IControl<KanbanProps>;

[NeuronAlias("swe.mount.tree"), DefaultNeuronType("control.tree")]
public interface ISweTreeMount : IScreen, IControl<TreeProps>;

[NeuronAlias("swe.mount.chatThread"), DefaultNeuronType("control.chatThread")]
public interface ISweChatThreadMount : IScreen, IControl<ChatThreadProps>;

[NeuronAlias("swe.mount.comboBox"), DefaultNeuronType("control.comboBox")]
public interface ISweComboBoxMount : IScreen, IControl<ComboBoxProps>;

[NeuronAlias("swe.mount.tabStrip"), DefaultNeuronType("control.tabStrip")]
public interface ISweTabStripMount : IScreen, IControl<TabStripProps>;

[NeuronAlias("swe.mount.liveChart"), DefaultNeuronType("control.liveChart")]
public interface ISweLiveChartMount : IScreen, IControl<LiveChartProps>;

[NeuronAlias("swe.mount.queryTable"), DefaultNeuronType("control.queryTable")]
public interface ISweQueryTableMount : IScreen, IControl<QueryTableProps>;
