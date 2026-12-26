using IntoChat.Sdk.Sandbox;
namespace IntoChat.Software.Marketplace.Runtime.Workspace.Scripts;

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
    [property: Id(12)] string? OwnerAccountId = null)
{
    public BehaviorScriptManifest ToManifest()
    {
        var cursors = Cursors.Select(static c => new BehaviorSignalCursor(c.SignalAlias, c.Position, c.Position, c.SourceFilter)).ToArray();
        return new(ScriptId, Sha256, ScopedContracts, SubscribedSignals, Status, cursors,
            ExperienceId, MountedAt, LastError, ProcessedCount, CSharpSource);
    }
}

[GenerateSerializer, Alias("scripts.behavior-host-state")]
internal sealed record BehaviorHostState(
    [property: Id(0)] PersistedBehaviorScript[]? Mounted = null)
{
    public BehaviorHostState() : this([]) { }

    public PersistedBehaviorScript? Find(string scriptId)
        => (Mounted ?? []).FirstOrDefault(r => string.Equals(r.ScriptId, scriptId, StringComparison.Ordinal));

    public BehaviorHostState Upsert(PersistedBehaviorScript entry)
    {
        var next = (Mounted ?? [])
            .Where(r => !string.Equals(r.ScriptId, entry.ScriptId, StringComparison.Ordinal))
            .Append(entry)
            .OrderBy(static r => r.ScriptId, StringComparer.Ordinal)
            .ToArray();
        return this with { Mounted = next };
    }

    public BehaviorHostState Remove(string scriptId, out bool removed)
    {
        var current = Mounted ?? [];
        var next = current.Where(r => !string.Equals(r.ScriptId, scriptId, StringComparison.Ordinal)).ToArray();
        removed = next.Length != current.Length;
        return removed ? this with { Mounted = next } : this;
    }
}
