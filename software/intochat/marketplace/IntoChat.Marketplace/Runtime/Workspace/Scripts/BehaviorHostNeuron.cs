using IntoChat.Access;
using IntoChat.Invocation;
using IntoChat.UI;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace IntoChat.Modules.Apps.Scripts;

internal interface IBehaviorHostGrain : IBehaviorHost, IGrainWithStringKey
{
    [ReadOnly]
    new Task<BehaviorCapabilities> InspectCapabilities(string scriptId, string csharpSource, CancellationToken ct = default);
}

[GrainType("behavior.host")]
[OwnerSurface]
internal sealed class BehaviorHostNeuron(
    [PersistentState("behavior-host", "brain-state")] IPersistentState<BehaviorHostState> state,
    IBehaviorScriptCompiler? compiler = null,
    IBehaviorSandboxExecutor? executor = null,
    IBehaviorGrantPort? grants = null) : AggregateGrainBase<BehaviorHostState>(state), IBehaviorHostGrain
{
    static BehaviorHostNeuron() => RuntimeProtocol.Register(BehaviorHostJsonContext.Default);

    public Task<BehaviorCapabilities> InspectCapabilities(string scriptId, string csharpSource, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        ct.ThrowIfCancellationRequested();
        return ResolveCompiler().InspectBehaviorCapabilitiesAsync(scriptId.Trim(), csharpSource ?? string.Empty, ct);
    }

    public async Task<BehaviorMountResult> Mount(
        string scriptId,
        string csharpSource,
        string approvedSha256,
        string? experienceId = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        RequireMountAuthority(Caller);
        var normalizedId = IScriptCursor.Name(scriptId.Trim());
        var source = csharpSource ?? string.Empty;
        if (!VerifyApprovedDigest(normalizedId, source, approvedSha256, out var digestError))
        {
            return new BehaviorMountResult(false, null, [digestError!]);
        }

        var compilation = await ResolveCompiler().CompileBehaviorScriptAsync(normalizedId, source, ct).ConfigureAwait(true);
        if (!compilation.Succeeded)
        {
            return new BehaviorMountResult(false, null, compilation.Errors);
        }

        return await DeployAndStoreAsync(normalizedId, source, compilation, experienceId, ct).ConfigureAwait(true);
    }

    public async Task<bool> Unmount(string scriptId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        RequireMountAuthority(Caller);
        var normalizedId = IScriptCursor.Name(scriptId.Trim());
        if (executor is not null)
        {
            await executor.UnloadBehaviorAsync(Id.Brain.Value, normalizedId, ct).ConfigureAwait(true);
        }

        if (grants is not null)
        {
            await grants.RevokeAsync(Id.Brain, normalizedId, ct).ConfigureAwait(true);
        }

        var next = State.Remove(normalizedId, out var removed);
        if (removed)
        {
            await Store(next).ConfigureAwait(true);
        }

        return removed;
    }

    public async Task<bool> RefreshGrants(string scriptId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        RequireMountAuthority(Caller);
        var normalizedId = IScriptCursor.Name(scriptId.Trim());
        if (State.Find(normalizedId) is not { } persisted)
        {
            return false;
        }

        var scoped = persisted.ScopedContracts;
        if (scoped.Length == 0 && !string.IsNullOrWhiteSpace(persisted.CSharpSource))
        {
            scoped = (await ResolveCompiler().InspectBehaviorCapabilitiesAsync(normalizedId, persisted.CSharpSource, ct).ConfigureAwait(true)).ScopedContracts;
        }

        if (grants is not null)
        {
            await grants.GrantAsync(Id.Brain, normalizedId, scoped, ct).ConfigureAwait(true);
        }

        return true;
    }

    public Task<BehaviorScriptManifest[]> ListMounted(CancellationToken ct = default)
        => Task.FromResult((State.Mounted ?? []).Select(static r => r.ToManifest()).ToArray());

    private async Task<BehaviorMountResult> DeployAndStoreAsync(
        string normalizedId,
        string source,
        BehaviorScriptCompilation compilation,
        string? experienceId,
        CancellationToken ct)
    {
        if (grants is not null)
        {
            await grants.GrantAsync(Id.Brain, normalizedId, compilation.Capabilities.ScopedContracts, ct).ConfigureAwait(true);
        }

        if (executor is not null)
        {
            var deploy = await executor.DeployBehaviorAsync(
                Id.Brain, normalizedId, compilation.Capabilities.Sha256, compilation.AssemblyBytes,
                compilation.Capabilities.ScopedContracts, compilation.Capabilities.SubscribedSignals, ct).ConfigureAwait(true);
            if (!deploy.Succeeded)
            {
                return new BehaviorMountResult(false, null, [deploy.Error ?? $"Sandbox rejected behavior '{normalizedId}'."]);
            }
        }

        var entry = new PersistedBehaviorScript(
            normalizedId, compilation.Capabilities.Sha256, source,
            compilation.Capabilities.ScopedContracts, compilation.Capabilities.SubscribedSignals,
            BehaviorMountStatus.Running, [], experienceId, Clock.GetUtcNow(),
            null, 0, Caller?.For?.Principal, Caller?.For?.Account);
        await Store(State.Upsert(entry)).ConfigureAwait(true);
        return new BehaviorMountResult(true, entry.ToManifest(), []);
    }

    private IBehaviorScriptCompiler ResolveCompiler()
        => compiler
            ?? IBehaviorScriptCompiler.TestDefault
            ?? throw new InvalidOperationException($"{nameof(IBehaviorScriptCompiler)} is not registered.");

    private static void RequireMountAuthority(Caller? caller)
    {
        if (caller is not null && caller.Actor is not (Actor.Person or Actor.Kernel))
        {
            throw new UnauthorizedAccessException(
                $"Mounting or unmounting behavior scripts requires a Person or Kernel caller (received {caller.Actor.GetType().Name}).");
        }
    }

    private static bool VerifyApprovedDigest(string scriptId, string source, string approvedSha256, out string? error)
    {
        var actualSha = CanonicalSha256.Hex(source);
        if (!string.IsNullOrWhiteSpace(approvedSha256)
            && string.Equals(approvedSha256.Trim(), actualSha, StringComparison.OrdinalIgnoreCase))
        {
            error = null;
            return true;
        }

        error = $"Approval digest mismatch for '{scriptId}': expected '{approvedSha256}', actual '{actualSha}'.";
        return false;
    }
}
