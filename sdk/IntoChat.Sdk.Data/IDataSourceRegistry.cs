using Orleans;
using Orleans.Concurrency;

namespace IntoChat.Sdk.Data;

public enum DataEngineKind
{
    Sql = 0,
    Vector = 1,
    Graph = 2,
    TimeSeries = 3,
}

/// <param name="SqlNeuronType">The neuron type answering <see cref="ISqlDatabase"/> for this source; null when it takes no SQL.</param>
[GenerateSerializer, Immutable, Alias("data.source-descriptor")]
public sealed record DataSourceDescriptor(
    [property: Id(0)] string Id,
    [property: Id(1)] string DisplayName,
    [property: Id(2)] string BrandAsset,
    [property: Id(3)] DataEngineKind Kind,
    [property: Id(4)] string ConnectionSummary,
    [property: Id(5)] bool IsHealthy,
    [property: Id(6)] string? SqlNeuronType = null);

public interface IDataSourceContributor
{
    ValueTask<DataSourceDescriptor> DescribeAsync(CancellationToken ct = default);
}

public interface IDataSourceRegistry
{
    ValueTask<IReadOnlyList<DataSourceDescriptor>> ListAsync(CancellationToken ct = default);
}

public sealed class DataSourceRegistry(IEnumerable<IDataSourceContributor> contributors) : IDataSourceRegistry
{
    public async ValueTask<IReadOnlyList<DataSourceDescriptor>> ListAsync(CancellationToken ct = default)
    {
        var list = new List<DataSourceDescriptor>();
        foreach (var contributor in contributors)
        {
            list.Add(await contributor.DescribeAsync(ct).ConfigureAwait(false));
        }

        list.Sort(static (a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase));
        return list;
    }
}
