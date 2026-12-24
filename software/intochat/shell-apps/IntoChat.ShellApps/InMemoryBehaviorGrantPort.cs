using System.Collections.Concurrent;
using IntoChat.Modules.Apps.Scripts;

namespace IntoChat.ShellApps;

public sealed class InMemoryBehaviorGrantPort : IBehaviorGrantPort
{
    private readonly ConcurrentDictionary<(string BrainId, string ScriptId), string[]> _grants = new();

    public Task GrantAsync(
        BrainId brainId,
        string scriptId,
        string[] scopedContracts,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        ct.ThrowIfCancellationRequested();

        _grants[(brainId.Value, scriptId)] = scopedContracts is { Length: > 0 }
            ? [.. scopedContracts]
            : [];
        return Task.CompletedTask;
    }

    public Task RevokeAsync(
        BrainId brainId,
        string scriptId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        ct.ThrowIfCancellationRequested();

        _ = _grants.TryRemove((brainId.Value, scriptId), out _);
        return Task.CompletedTask;
    }

    public string[] GetGrantedContracts(BrainId brainId, string scriptId)
        => _grants.TryGetValue((brainId.Value, scriptId), out var granted)
            ? [.. granted]
            : [];
}
