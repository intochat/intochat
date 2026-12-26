using Orleans.Concurrency;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.WebView;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;

namespace IntoChat.Sdk.UI.Screens;

[NeuronAlias("tableSource")]
public interface ITableSource
{
    [ReadOnly]
    Task<IReadOnlyList<QueryTableColumn>> Columns();

    [ReadOnly]
    Task<TablePage> Query(TableQuery q);
}
