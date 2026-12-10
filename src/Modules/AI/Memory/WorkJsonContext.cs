using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.AI.Memory;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(WorkIndexState))]
[JsonSerializable(typeof(WorkSnapshot))]
[JsonSerializable(typeof(WorkSnapshot[]))]
[JsonSerializable(typeof(WorkChanged))]
[JsonSerializable(typeof(WorkPhaseState))]
[JsonSerializable(typeof(WorkPhaseState.QueuedPhase), TypeInfoPropertyName = "WorkPhaseQueued")]
[JsonSerializable(typeof(WorkPhaseState.RunningPhase), TypeInfoPropertyName = "WorkPhaseRunning")]
[JsonSerializable(typeof(WorkPhaseState.BlockedPhase), TypeInfoPropertyName = "WorkPhaseBlocked")]
[JsonSerializable(typeof(WorkPhaseState.CompletedPhase), TypeInfoPropertyName = "WorkPhaseCompleted")]
[JsonSerializable(typeof(WorkPhaseState.FailedPhase), TypeInfoPropertyName = "WorkPhaseFailed")]
[JsonSerializable(typeof(WorkPhaseState.CancelledPhase), TypeInfoPropertyName = "WorkPhaseCancelled")]
[JsonSerializable(typeof(WorkBlockReason))]
[JsonSerializable(typeof(WorkBlockReason.ApprovalBlock))]
[JsonSerializable(typeof(WorkBlockReason.UserInputBlock))]
[JsonSerializable(typeof(WorkBlockReason.DependencyBlock))]
[JsonSerializable(typeof(WorkBlockReason.ExternalQuotaOrAuth))]
[JsonSerializable(typeof(WorkEvent))]
[JsonSerializable(typeof(WorkEvent.Started), TypeInfoPropertyName = "WorkEventStarted")]
[JsonSerializable(typeof(WorkEvent.Progressed), TypeInfoPropertyName = "WorkEventProgressed")]
[JsonSerializable(typeof(WorkEvent.Blocked), TypeInfoPropertyName = "WorkEventBlocked")]
[JsonSerializable(typeof(WorkEvent.Unblocked), TypeInfoPropertyName = "WorkEventUnblocked")]
[JsonSerializable(typeof(WorkEvent.CodeChanged), TypeInfoPropertyName = "WorkEventCodeChanged")]
[JsonSerializable(typeof(WorkEvent.ArtifactProduced), TypeInfoPropertyName = "WorkEventArtifactProduced")]
[JsonSerializable(typeof(WorkEvent.Finished), TypeInfoPropertyName = "WorkEventFinished")]
[JsonSerializable(typeof(ImportRecognition))]
internal sealed partial class WorkJsonContext : JsonSerializerContext;
