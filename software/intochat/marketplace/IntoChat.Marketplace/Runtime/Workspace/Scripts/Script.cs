using System.Runtime.CompilerServices;
using IntoChat.Access;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace IntoChat.Modules.Apps.Scripts;

[GenerateSerializer, Immutable]
public sealed record ScriptMounted(
    [property: Id(0)] string ScriptId,
    [property: Id(1)] string Sha256) : Signal;

[GenerateSerializer, Immutable]
public sealed record ScriptUnmounted(
    [property: Id(0)] string ScriptId) : Signal;

[GenerateSerializer]
public sealed class ScriptState
{
    [Id(0)]
    public bool Mounted { get; set; }

    [Id(1)]
    public string? Source { get; set; }

    [Id(2)]
    public string? Sha256 { get; set; }

    [Id(3)]
    public string[] ScopedContracts { get; set; } = [];

    [Id(4)]
    public string[] SubscribedSignals { get; set; } = [];
}

public interface IScript : INeuron
{
    [ReadOnly]
    Task<BehaviorCapabilities> Inspect(string csharpSource, CancellationToken ct = default);

    Task<BehaviorMountResult> Mount(string csharpSource, string approvedSha256, CancellationToken ct = default);

    Task<bool> Unmount(CancellationToken ct = default);

    [ReadOnly]
    Task<ScriptState> Manifest();
}

[GrainType("script")]
public sealed class Script(
    [PersistentState("state", BrainStorage.Store)] IPersistentState<ScriptState> state,
    [PersistentState("synapses", BrainStorage.Store)] IPersistentState<SynapseTable> synapses,
    IBehaviorScriptCompiler? compiler = null,
    IBehaviorSandboxExecutor? executor = null,
    IBehaviorGrantPort? grants = null) : Neuron<ScriptState>(state, synapses), IScript
{
    public Task<BehaviorCapabilities> Inspect(string csharpSource, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var activeCompiler = compiler ?? IBehaviorScriptCompiler.TestDefault
            ?? throw new InvalidOperationException($"{nameof(IBehaviorScriptCompiler)} is not registered.");
        return activeCompiler.InspectBehaviorCapabilitiesAsync(Id.Key, csharpSource ?? string.Empty, ct);
    }

    public async Task<BehaviorMountResult> Mount(string csharpSource, string approvedSha256, CancellationToken ct = default)
    {
        var source = csharpSource ?? string.Empty;
        var actualSha = CanonicalSha256.Hex(source);
        if (string.IsNullOrWhiteSpace(approvedSha256)
            || !string.Equals(approvedSha256.Trim(), actualSha, StringComparison.OrdinalIgnoreCase))
        {
            return new BehaviorMountResult(false, null, [$"Approval digest mismatch for '{Id.Key}': expected '{approvedSha256}', actual '{actualSha}'."]);
        }

        var activeCompiler = compiler ?? IBehaviorScriptCompiler.TestDefault
            ?? throw new InvalidOperationException($"{nameof(IBehaviorScriptCompiler)} is not registered.");
        var compilation = await activeCompiler.CompileBehaviorScriptAsync(Id.Key, source, ct).ConfigureAwait(true);
        if (!compilation.Succeeded)
        {
            return new BehaviorMountResult(false, null, compilation.Errors);
        }

        if (grants is not null)
        {
            await grants.GrantAsync(Id.Brain, Id.Key, compilation.Capabilities.ScopedContracts, ct).ConfigureAwait(true);
        }

        if (executor is not null)
        {
            var deploy = await executor.DeployBehaviorAsync(
                Id.Brain,
                Id.Key,
                compilation.Capabilities.Sha256,
                compilation.AssemblyBytes,
                compilation.Capabilities.ScopedContracts,
                compilation.Capabilities.SubscribedSignals,
                ct).ConfigureAwait(true);
            if (!deploy.Succeeded)
            {
                return new BehaviorMountResult(false, null, [deploy.Error ?? $"Sandbox rejected script '{Id.Key}'."]);
            }
        }

        await Save(new ScriptState
        {
            Mounted = true,
            Source = source,
            Sha256 = compilation.Capabilities.Sha256,
            ScopedContracts = compilation.Capabilities.ScopedContracts,
            SubscribedSignals = compilation.Capabilities.SubscribedSignals,
        }, new ScriptMounted(Id.Key, compilation.Capabilities.Sha256));

        return new BehaviorMountResult(true, null, []);
    }

    public async Task<bool> Unmount(CancellationToken ct = default)
    {
        if (!State.Mounted) { return false; }

        if (executor is not null)
        {
            await executor.UnloadBehaviorAsync(Id.Brain.Value, Id.Key, ct).ConfigureAwait(true);
        }

        if (grants is not null)
        {
            await grants.RevokeAsync(Id.Brain, Id.Key, ct).ConfigureAwait(true);
        }

        await Save(new ScriptState(), new ScriptUnmounted(Id.Key));
        return true;
    }

    public Task<ScriptState> Manifest() => Task.FromResult(State);

    protected override async IAsyncEnumerable<Signal> OnSignal(
        Impulse<Signal> impulse,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.CompletedTask;
        yield break;
    }
}
