using Orleans;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
namespace IntoChat.Sdk.AI.Models
{
    public static class ModelAddress
    {
        public static string Key(string brainId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
            if (brainId.Contains('/')) { throw new ArgumentException($"'{brainId}' is a neuron key, not a brain id.", nameof(brainId)); }
            return $"{brainId}/models";
        }

        public static bool IsKnown(string model) => KnownModels.Find(model) is not null;
    }

    [GenerateSerializer]
    public sealed record ModelSelection(
        [property: Id(0)] string? Model = null,
        [property: Id(1)] string? Reasoning = null,
        [property: Id(2)] int? MaxOutputTokens = null);

    public sealed record ResolvedModel(
        AiProvider Provider,
        string Model,
        string? Endpoint,
        string? Profile,
        string Revision,
        Abilities Capabilities,
        string? Reasoning,
        int? MaxOutputTokens);

    [GenerateSerializer, Alias("ai.models.vram-fit-report")]
    public sealed record VramFitReport(
        [property: Id(0)] long TotalVramBytes,
        [property: Id(1)] long AvailableVramBytes,
        [property: Id(2)] long RequiredBytes,
        [property: Id(3)] bool FitsPureVram,
        [property: Id(4)] string RecommendedChatModelId);

    [GenerateSerializer, Alias("ai.models.local-readiness-snapshot")]
    public sealed record LocalModelReadinessSnapshot(
        [property: Id(0)] bool ChatReady,
        [property: Id(1)] bool CompassReady,
        [property: Id(2)] bool HearReady,
        [property: Id(3)] bool SpeakReady,
        [property: Id(4)] bool VadReady,
        [property: Id(5)] string ActiveChatModelId,
        [property: Id(6)] string ActiveCompassModelId,
        [property: Id(7)] string ActiveHearModelId,
        [property: Id(8)] string ActiveSpeakModelId,
        [property: Id(9)] VramFitReport VramFitReport,
        [property: Id(10)] string[] MissingOrUnhealthy);

    public sealed class ProviderUnavailableException(string integration, string status, string[] missing)
        : InvalidOperationException(
            $"Integration '{integration}' is {status}"
            + (missing.Length == 0 ? "" : $"; missing {string.Join(", ", missing)}")
            + $". An operator completes it through POST /integrations/{integration}/registration.")
    {
        public string Integration { get; } = integration;
        public string Status { get; } = status;
        public string[] Missing { get; } = missing;
    }

    public sealed record ResolvedCredentials(string? ApiKey, string? Endpoint = null)
    {
        public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);
    }

    public interface ICredentialResolver
    {
        ValueTask<ResolvedCredentials> ResolveAsync(BrainId? brainId, AiProvider provider, CancellationToken ct = default);
    }
}

namespace IntoChat.AI.Models.Signals
{
    [Signal("ai.inference-started")] public sealed record InferenceStarted(string NeuronId, string OperationId) : Signal;
    [Signal("ai.inference-completed")] public sealed record InferenceCompleted(string NeuronId, string OperationId) : Signal;
    [Signal("ai.inference-failed")] public sealed record InferenceFailed(string NeuronId, string OperationId, string Reason) : Signal;
}
