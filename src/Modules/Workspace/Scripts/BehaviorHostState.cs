using IntoChat.OS.Modules.Apps.Scripts;

namespace IntoChat.OS.Modules.Apps.Scripts;

[GenerateSerializer, Alias("scripts.persisted-cursor")]
internal sealed record PersistedBehaviorCursor(
    [property: Id(0)] string StreamKey,
    [property: Id(1)] string SignalAlias,
    [property: Id(2)] long Position,
    [property: Id(3)] string? SourceFilter = null);

[GenerateSerializer, Alias("scripts.persisted-behavior")]
internal sealed record PersistedBehaviorScript(
    [property: Id(0)] string ScriptId,
    [property: Id(1)] string Sha256,
    [property: Id(2)] string CSharpSource,
    [property: Id(3)] string[] ScopedContracts,
    [property: Id(4)] string[] SubscribedSignals,
    [property: Id(5)] BehaviorMountStatus Status,
    [property: Id(6)] PersistedBehaviorCursor[] Cursors,
    [property: Id(7)] string? ExperienceId = null,
    [property: Id(8)] DateTimeOffset? MountedAt = null,
    [property: Id(9)] string? LastError = null,
    [property: Id(10)] long ProcessedCount = 0,
    [property: Id(11)] string? OwnerPrincipalId = null,
    [property: Id(12)] string? OwnerAccountId = null);

[GenerateSerializer, Alias("scripts.behavior-host-state")]
internal sealed record BehaviorHostState(
    [property: Id(0)] PersistedBehaviorScript[]? Mounted = null)
{
    public BehaviorHostState() : this([]) { }
}
