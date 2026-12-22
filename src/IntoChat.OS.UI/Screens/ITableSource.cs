using IntoChat.OS.Contracts;

namespace IntoChat.OS.UI;

[NeuronAlias("tableSource")]
public interface ITableSource
{
    [ReadOnlyCall]
    Task<IReadOnlyList<QueryTableColumn>> Columns();

    [ReadOnlyCall]
    Task<TablePage> Query(TableQuery q);
}
