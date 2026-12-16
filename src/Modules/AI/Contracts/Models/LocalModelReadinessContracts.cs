namespace IntoChat.OS.Modules.AI.Models;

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
