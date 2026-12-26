using IntoChat.Sdk.Data;

namespace ClickHouse.Software.ClickHouse.Contracts;

public sealed class ClickHouseOptions
{
    public string EndpointUrl { get; set; } = "http://localhost:8123/";
    public string DefaultDatabase { get; set; } = "default";
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IClickHouseDatabase : ISqlDatabase
{
    new const string TypeName = "data.sql.clickhouse";
}
