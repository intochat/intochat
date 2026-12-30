using IntoChat.Sdk.AI.Capabilities;
using IntoChat.Sdk.Tools;
using IntoChat.Software.Assistant.Internal.Capabilities;
using Microsoft.Extensions.AI;
using Xunit;

namespace IntoChat.Software.Assistant.Specs;

public sealed class ToolSourceDiscoveryConcurrencyFacts
{
    [Fact]
    public async Task CompositeEmbeddingGenerator_AndCapabilityIndex_BatchUncachedEmbeddingsInSingleCall()
    {
        var ct = TestContext.Current.CancellationToken;
        var counting = new CountingBatchEmbedder();
        var composite = new CompositeEmbeddingGenerator(counting);

        var caps = new CapabilityDescriptor[]
        {
            new("cap_one", CapabilityKind.Tool, "Cap One", "First capability", ["one"], []),
            new("cap_two", CapabilityKind.Tool, "Cap Two", "Second capability", ["two"], []),
            new("cap_three", CapabilityKind.Tool, "Cap Three", "Third capability", ["three"], []),
        };

        var queryVec = new float[CompositeEmbeddingGenerator.Dimensions];
        queryVec[0] = 1f;

        var hits = await CapabilityIndex.ScoreInMemoryAsync(caps, "first capability", composite, queryEmbedding: queryVec, top: 3, minScore: 0.1f, ct: ct);
        Assert.NotEmpty(hits);
        Assert.Equal(1, counting.BatchCallCount);
        Assert.Equal(3, counting.LastBatchSize);

        // Second call hits cache -> zero additional embedding calls.
        _ = await CapabilityIndex.ScoreInMemoryAsync(caps, "second capability", composite, queryEmbedding: queryVec, top: 3, minScore: 0.1f, ct: ct);
        Assert.Equal(1, counting.BatchCallCount);
    }

    private sealed class CountingBatchEmbedder : IEmbeddingGenerator<string, Embedding<float>>
    {
        public int BatchCallCount { get; private set; }
        public int LastBatchSize { get; private set; }

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var list = values.ToList();
            BatchCallCount++;
            LastBatchSize = list.Count;
            var embeddings = new GeneratedEmbeddings<Embedding<float>>();
            foreach (var _ in list)
            {
                var vec = new float[CompositeEmbeddingGenerator.Dimensions];
                vec[0] = 1f;
                embeddings.Add(new Embedding<float>(vec));
            }

            return Task.FromResult(embeddings);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
