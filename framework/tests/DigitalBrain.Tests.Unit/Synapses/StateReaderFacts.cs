using System.Reflection;
using System.Text.Json;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.Tests.Unit.Neurons;
using DigitalBrain.Units;
using Microsoft.Extensions.Logging.Abstractions;

namespace DigitalBrain.Tests.Unit.Synapses;

public sealed class StateReaderFacts
{
    private static readonly NeuronId Id = new(new BrainId("alice"), "ledger", "default");

    [Fact]
    public async Task ReadReturnsTheStateRecordAsJson()
    {
        var context = new RecordingContext(Id);
        var neuron = new UnitNeuron<Ledger>(new SynapseCatalogSource(SynapseCatalog.Scan([typeof(Ledger), typeof(Books)])), NullLoggerFactory.Instance);
        NeuronAttachment.Attach(neuron, context);
        await neuron.Receive(new Charging(5m), TestContext.Current.CancellationToken);
        IStateReader reader = neuron;

        var record = await reader.Read("ledger");
        var other = await reader.Read("week");

        Assert.Equal(5m, record.GetProperty("spent").GetDecimal());
        Assert.Equal(JsonValueKind.Null, other.ValueKind);
        Assert.Equal("synapse.state", typeof(IStateReader).GetCustomAttribute<NeuronAliasAttribute>()!.Alias);
        Assert.NotNull(typeof(IStateReader).GetMethod(nameof(IStateReader.Read))!.GetCustomAttribute<ReadOnlyCallAttribute>());
    }
}
