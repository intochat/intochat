using IntoChat.OS.Modules.AI.Inference;

namespace IntoChat.OS.Modules.Apps;

// The model the policy writer asks. The catalog owns the question; the module that owns the Creator's model answers it.
// Describe is the model a call lands on (null when the seam cannot say, so the schema goes in the prompt); ModelReply.Ask drives both.
public interface IPolicyModel
{
    Task<ModelDescriptor?> Describe(string brainId, CancellationToken ct);

    Task<InferenceResult> Generate(string brainId, InferenceRequest request, CancellationToken ct);
}
