using IntoChat.Contracts;
using IntoChat.UI;

namespace IntoChat.Modules.UI.Controls;

[NeuronAlias("control.canvas")]
[DefaultNeuronType("control.canvas")]
public interface IMarkdrawCanvas : IScreen;

[NeuronAlias("control.chatThread")]
[DefaultNeuronType("control.chatThread")]
public interface IChatThreadControl : IScreen;

[NeuronAlias("control.codeDiff")]
[DefaultNeuronType("control.codeDiff")]
public interface IDiffControl : IScreen;

[NeuronAlias("control.kanban")]
[DefaultNeuronType("control.kanban")]
public interface IKanbanControl : IScreen;

[NeuronAlias("control.liveChart")]
[DefaultNeuronType("control.liveChart")]
public interface ILiveChartControl : IScreen;

[NeuronAlias("control.queryTable")]
[DefaultNeuronType("control.queryTable")]
public interface IQueryTableControl : IScreen;
