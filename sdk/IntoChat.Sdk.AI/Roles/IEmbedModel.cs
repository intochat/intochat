using IntoChat.Contracts;

namespace IntoChat.Sdk.AI;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IEmbedModel : INeuron
{
    public const string TypeName = "os.ai.embed";
    public const string DefaultKey = "default";

    Task<float[][]> EmbedBatchAsync(
        IReadOnlyList<string> inputs,
        int? targetDimensions = null,
        CancellationToken ct = default);
}
