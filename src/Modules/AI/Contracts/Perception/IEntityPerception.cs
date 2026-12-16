using System.ComponentModel;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Perception;

[GenerateSerializer, Alias("ai.perception.vector")]
public sealed record EntityPerceptionVector(
    [property: Id(0)] string Representation,
    [property: Id(1)] float[] Vector,
    [property: Id(2)] double ElapsedMs,
    [property: Id(3)] bool FastBackdropCandidate = false,
    [property: Id(4)] string[]? DetectedSdks = null,
    [property: Id(5)] int EstimatedFileFanOut = 0)
{
    public EntityPerceptionVector() : this("", [], 0d, false, null, 0) { }
}

/// <summary>
/// Deterministic zero-token structural and spectral perception extractors for images and software repositories.
/// </summary>
[NeuronAlias("ai.perception"), DefaultNeuronType("ai.perception"), DefaultNeuronKey(DefaultKey)]
[Description("Extracts deterministic zero-token spectral image and structural code-stack perception vectors.")]
public interface IEntityPerception
{
    const string DefaultKey = "main";

    [ReadOnlyCall, Description("Extract a deterministic spectral feature vector from an image payload or path.")]
    Task<EntityPerceptionVector> InspectImageAsync(
        string imagePathOrUri,
        CancellationToken ct = default);

    [ReadOnlyCall, Description("Extract a deterministic structural code-stack vector from a repository path and prompt.")]
    Task<EntityPerceptionVector> InspectCodeTaskAsync(
        string workspacePath,
        string prompt,
        CancellationToken ct = default);
}
