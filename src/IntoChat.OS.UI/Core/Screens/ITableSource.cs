using DigitalBrain.Contracts;
using DigitalBrain.UI;

namespace DigitalBrain;

[NeuronAlias("tableSource")]
public interface ITableSource
{
    [ReadOnlyCall]
    Task<IReadOnlyList<QueryTableColumn>> Columns();

    [ReadOnlyCall]
    Task<TablePage> Query(TableQuery q);
}
