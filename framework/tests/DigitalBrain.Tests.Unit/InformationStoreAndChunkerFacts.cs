using System.Text;
using DigitalBrain.Information;
using DigitalBrain.Specifications;
using DigitalBrain.Synapses;
using DigitalBrain.Testing;
using Xunit;

namespace DigitalBrain.Tests.Unit;

public sealed class InformationStoreAndChunkerFacts
{
    [Fact]
    public void FastCdcChunkerProducesDeterministicContentAddressedChunks()
    {
        var data = new byte[128 * 1024];
        for (var i = 0; i < data.Length; i++) { data[i] = (byte)((i * 31) ^ (i >> 3)); }

        var first = FastCdcChunker.Chunk(data);
        var second = FastCdcChunker.Chunk(data);

        Assert.Equal(first.Count, second.Count);
        Assert.Equal(data.Length, first.Sum(static c => c.Length));
        for (var i = 0; i < first.Count; i++) { Assert.Equal(first[i], second[i]); }
    }

    [Fact]
    public async Task LocalCasAndInMemoryStoresRoundTripBlobsByCid()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempDir = Path.Combine(Path.GetTempPath(), $"db-cas-{Guid.NewGuid():N}");
        try
        {
            var payload = Encoding.UTF8.GetBytes("immutable-content-addressed-payload");
            var memory = new InMemoryInformationStore();
            var localCas = new LocalCasInformationStore(tempDir);

            var memCid = await memory.PutAsync(payload, ct);
            var casCid = await localCas.PutAsync(payload, ct);

            Assert.Equal(memCid, casCid);
            Assert.True(await memory.ExistsAsync(memCid, ct));
            Assert.True(await localCas.ExistsAsync(casCid, ct));

            await using var stream = await localCas.OpenReadAsync(casCid, ct);
            Assert.NotNull(stream);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            Assert.Equal("immutable-content-addressed-payload", await reader.ReadToEndAsync(ct));
        }
        finally
        {
            if (Directory.Exists(tempDir)) { Directory.Delete(tempDir, recursive: true); }
        }
    }

    [Fact]
    public async Task InformationSpanPropagatesZeroCopyInsideSignalEnvelope()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = TestBrainHost.Create("info-brain");
        var bytes = Encoding.UTF8.GetBytes("hello-world");
        var cid = await host.Brain.Information.PutAsync(bytes, ct);
        var span = new InformationSpan(cid, 0, bytes.Length, "text/plain");
        InformationSpan? observed = null;

        var targetId = new NeuronId(host.Brain.Id, new NeuronType("reader"), new NeuronKey("r1"));
        await host.Brain.MountAsync(new DelegateNeuron(targetId, env =>
        {
            observed = env.Information;
            return [new PongSignal("read")];
        }), ct);
        await host.Brain.ConnectAsync(new WeightedSynapse(new SynapseId("s-info"), NeuronSpecifications.Any(), NeuronSpecifications.ForNeuron(targetId), 0.9f), ct);

        _ = await host.StimulateAndRecordAsync(new PingSignal("with-info"), new StimulusOptions(Information: span), ct);
        Assert.Equal(span, observed);
    }
}
