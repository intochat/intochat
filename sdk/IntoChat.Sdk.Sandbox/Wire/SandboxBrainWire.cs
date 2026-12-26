namespace IntoChat.Sdk.Sandbox.Wire;

public sealed record SandboxSynapseWire(
    string Id,
    string SourceType,
    string? SourceKey,
    string TargetType,
    string? TargetKey,
    float BaseWeight,
    float PersonalDelta,
    bool IsPlastic,
    string? SignalType,
    string? KnowledgeId);

public sealed record SandboxSignalAckWire(
    bool Forwarded,
    string Signal,
    string CauseId);

public sealed record SandboxAskWireRequest(
    string RequestSignalName,
    string RequestPayloadJson,
    string ExpectedReplySignalName);

public sealed record SandboxImpulseWire(
    string CauseId,
    string? SourceNeuronId,
    string SignalName,
    string PayloadJson);

public sealed record SandboxLearnWireRequest(
    string CauseId,
    float Valence);
