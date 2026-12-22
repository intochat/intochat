using IntoChat.Contracts;

namespace IntoChat.UI;

[NeuronAlias("tableSource")]
public interface ITableSource
{
    [ReadOnlyCall]
    Task<IReadOnlyList<QueryTableColumn>> Columns();

    [ReadOnlyCall]
    Task<TablePage> Query(TableQuery q);
}
