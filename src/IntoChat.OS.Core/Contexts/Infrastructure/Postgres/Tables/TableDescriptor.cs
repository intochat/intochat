namespace IntoChat.OS.Modules.Postgres.Tables;

[DigitalBrain.Contracts.NeuronAlias("postgres.table-descriptor"), DigitalBrain.Contracts.DefaultNeuronType(TableNeuron.GrainType)]
internal interface ITableDescriptor
{
    Task<TableDescription> Describe(string owner);
}

[GenerateSerializer, Alias("postgres.table-description")]
internal sealed record TableDescription(
    [property: Id(0)] string AppId,
    [property: Id(1)] string TableId,
    [property: Id(2)] TablePlacement Placement,
    [property: Id(3)] AcceptedTable Table);
