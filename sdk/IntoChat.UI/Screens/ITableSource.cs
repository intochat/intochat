using IntoChat.Contracts;

namespace IntoChat.UI;

[NeuronAlias("tableSource")]
public interface ITableSource
{
    [Orleans.Concurrency.ReadOnly]
    Task<IReadOnlyList<QueryTableColumn>> Columns();

    [Orleans.Concurrency.ReadOnly]
    Task<TablePage> Query(TableQuery q);
}
