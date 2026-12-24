using System.Security.Cryptography;
using System.Text;
using IntoChat.Access;
using IntoChat.Invocation;
using IntoChat.Modules.Apps.Scripts;

namespace IntoChat.ShellApps;

[GenerateSerializer, Alias("shellapps.behavior-host-state")]
internal sealed record ShellBehaviorHostState(
    [property: Id(0)] BehaviorScriptManifest[]? Mounted = null)
{
    public ShellBehaviorHostState() : this([]) { }

    public BehaviorScriptManifest? Find(string scriptId)
        => (Mounted ?? []).FirstOrDefault(r => string.Equals(r.ScriptId, scriptId, StringComparison.Ordinal));

    public ShellBehaviorHostState Upsert(BehaviorScriptManifest entry)
    {
        var next = (Mounted ?? [])
            .Where(r => !string.Equals(r.ScriptId, entry.ScriptId, StringComparison.Ordinal))
            .Append(entry)
            .OrderBy(static r => r.ScriptId, StringComparer.Ordinal)
            .ToArray();
        return this with { Mounted = next };
    }

    public ShellBehaviorHostState Remove(string scriptId, out bool removed)
    {
        var current = Mounted ?? [];
        var next = current.Where(r => !string.Equals(r.ScriptId, scriptId, StringComparison.Ordinal)).ToArray();
        removed = next.Length != current.Length;
        return removed ? this with { Mounted = next } : this;
    }
}

[Signal("behavior.mounted")]
public sealed record BehaviorMounted(string ScriptId, string Sha256) : Signal;

[Signal("behavior.unmounted")]
public sealed record BehaviorUnmounted(string ScriptId) : Signal;

[Neuron("behavior.host")]
[OwnerSurface]
internal sealed class BehaviorHostNeuron(IBehaviorGrantPort grants) : Neuron<ShellBehaviorHostState>, IBehaviorHost
{
    public Task<BehaviorCapabilities> InspectCapabilities(
        string scriptId,
        string csharpSource,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(scriptId))
        {
            errors.Add("ScriptId is required.");
        }

        if (string.IsNullOrWhiteSpace(csharpSource))
        {
            errors.Add("CSharpSource is required.");
        }

        var sha256 = ComputeSha256(csharpSource ?? string.Empty);
        return Task.FromResult(new BehaviorCapabilities(
            ScriptId: scriptId ?? string.Empty,
            Sha256: sha256,
            ScopedContracts: [],
            SubscribedSignals: [],
            PersonOnlyCalls: [],
            IsValid: errors.Count == 0,
            ValidationErrors: [.. errors]));
    }

    public async Task<BehaviorMountResult> Mount(
        string scriptId,
        string csharpSource,
        string approvedSha256,
        string? experienceId = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(scriptId) || string.IsNullOrWhiteSpace(csharpSource))
        {
            return new BehaviorMountResult(false, null, ["ScriptId and CSharpSource are required."]);
        }

        var actualSha = ComputeSha256(csharpSource);
        if (!string.Equals(actualSha, approvedSha256, StringComparison.OrdinalIgnoreCase))
        {
            return new BehaviorMountResult(false, null, [$"SHA-256 mismatch: expected '{approvedSha256}', got '{actualSha}'."]);
        }

        var manifest = new BehaviorScriptManifest(
            ScriptId: scriptId,
            Sha256: actualSha,
            ScopedContracts: [],
            SubscribedSignals: [],
            Status: BehaviorMountStatus.Running,
            Cursors: [],
            ExperienceId: experienceId,
            MountedAt: DateTimeOffset.UtcNow,
            LastError: null,
            ProcessedCount: 0,
            CSharpSource: csharpSource);

        await grants.GrantAsync(Brain.Id, scriptId, manifest.ScopedContracts, ct).ConfigureAwait(true);
        await Save(State.Upsert(manifest), new BehaviorMounted(scriptId, actualSha)).ConfigureAwait(true);
        return new BehaviorMountResult(true, manifest, []);
    }

    public async Task<bool> Unmount(string scriptId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var next = State.Remove(scriptId, out var removed);
        if (!removed)
        {
            return false;
        }

        await grants.RevokeAsync(Brain.Id, scriptId, ct).ConfigureAwait(true);
        await Save(next, new BehaviorUnmounted(scriptId)).ConfigureAwait(true);
        return true;
    }

    public async Task<bool> RefreshGrants(string scriptId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var existing = State.Find(scriptId);
        if (existing is null)
        {
            return false;
        }

        await grants.GrantAsync(Brain.Id, scriptId, existing.ScopedContracts, ct).ConfigureAwait(true);
        return true;
    }

    public Task<BehaviorScriptManifest[]> ListMounted(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(State.Mounted ?? []);
    }

    private static string ComputeSha256(string source)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(source));
        return Convert.ToHexStringLower(hash);
    }
}
