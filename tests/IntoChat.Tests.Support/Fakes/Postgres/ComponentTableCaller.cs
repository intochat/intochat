using IntoChat.Contracts;
using IntoChat.Modules;
using IntoChat.Neurons;
using IntoChat.Modules.Postgres.Tables;

namespace IntoChat.Tests.Support.Fakes.Postgres;

[DefaultNeuronType("app.customer-researcher")]
public interface IComponentTableCaller
{
    Task<string> DefineAndUpsert(string tableKey, string id, string title);
    Task<string?> ReadTitle(string tableKey, string id);
}

[Neuron("app.customer-researcher")]
public sealed class ComponentTableCallerNeuron : Neuron, IComponentTableCaller
{
    private static readonly TableDefinition Schema = new(
        [new("id", "text"), new("title", "text")],
        ["id"]);

    public async Task<string> DefineAndUpsert(string tableKey, string id, string title)
    {
        var table = Context.Get<ITable>(new NeuronId(Id.Brain, "postgres.table", tableKey));
        var accepted = await table.Define(Schema);
        await table.Upsert([new("id", id)], [new("title", title)]);
        return accepted.Table;
    }

    public async Task<string?> ReadTitle(string tableKey, string id)
    {
        var table = Context.Get<ITable>(new NeuronId(Id.Brain, "postgres.table", tableKey));
        var row = await table.Read([new("id", id)]);
        return row?.Single(v => v.Column == "title").Json;
    }
}

[IntoChat.Software.SoftwarePackage("test", "test-component-table-caller", "1.0.0")]
public sealed class ComponentTableCallerModule : IntoChat.Software.ISoftware
{
    public static IntoChat.Software.SoftwareDescriptor Descriptor { get; } = new(new("test", "test-component-table-caller"), "1.0.0")
    {
        SoftwareType = typeof(ComponentTableCallerModule),
    };
}
