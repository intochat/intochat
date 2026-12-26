using IntoChat.Software.Marketplace.Runtime.Workspace.Apps;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Software.Marketplace.Contracts.Behaviors;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Storage.Mesh;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using ISkillVerifier = IntoChat.Sdk.Sandbox.ISkillVerifier;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Wire;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Kit;
using IntoChat.Sdk.UI.Models;
using IntoChat.Sdk.UI.Nodes;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Synapses;
using IntoChat.Sdk.UI.UIWirePrimitives;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Marketplace.Runtime.Workspace.Scripts;

[GenerateSerializer, Alias("sandbox.software-host-state")]
internal sealed class SoftwareHostState
{
    [Id(0)] public List<UserSoftwareManifest> Mounted { get; set; } = [];

    public SoftwareHostState Upsert(UserSoftwareManifest manifest)
    {
        var next = Mounted.Where(m => !string.Equals(m.SoftwareKey, manifest.SoftwareKey, StringComparison.OrdinalIgnoreCase)).ToList();
        next.Add(manifest);
        return new SoftwareHostState { Mounted = next };
    }

    public SoftwareHostState Remove(string softwareKey, out bool removed)
    {
        var next = Mounted.Where(m => !string.Equals(m.SoftwareKey, softwareKey, StringComparison.OrdinalIgnoreCase)).ToList();
        removed = next.Count != Mounted.Count;
        return new SoftwareHostState { Mounted = next };
    }
}

[GrainType(ISoftwareHost.TypeName)]
[OwnerSurface]
internal sealed class SoftwareHost(
    [PersistentState("software-host", "brain-state")] IPersistentState<SoftwareHostState> state,
    IBehaviorScriptCompiler? compiler = null,
    IBehaviorSandboxExecutor? executor = null,
    IBehaviorGrantPort? grants = null,
    ISkillVerifier? verifier = null) : Neuron<SoftwareHostState>(state), ISoftwareHost
{
    static SoftwareHost() => RuntimeProtocol.Register(BehaviorHostJsonContext.Default);

    public Task<BehaviorCapabilities> InspectAsync(string softwareKey, string csharpSource, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(softwareKey);
        ct.ThrowIfCancellationRequested();
        return ResolveCompiler().InspectBehaviorCapabilitiesAsync(softwareKey.Trim(), csharpSource ?? string.Empty, ct);
    }

    public async Task<VerifySkillWireResponse> VerifyBddAsync(string softwareKey, string csharpSource, string featureGherkin, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(softwareKey);
        ct.ThrowIfCancellationRequested();
        if (verifier is not null)
        {
            var report = await verifier.VerifyAsync(softwareKey.Trim(), csharpSource ?? string.Empty, featureGherkin ?? string.Empty, ct);
            return new VerifySkillWireResponse(
                report.SkillId,
                report.FeatureName,
                report.Passed,
                report.TotalScenarios,
                report.PassedScenarios,
                report.FailedScenarios,
                report.ElapsedMs,
                report.Summary,
                report.Scenarios.Select(static s => new VerifySkillScenarioWire(s.ScenarioName, s.Passed, s.ElapsedMs, s.FailureMessage, [], s.JournaledSignals)).ToArray());
        }

        var compilation = await ResolveCompiler().CompileBehaviorScriptAsync(softwareKey.Trim(), csharpSource ?? string.Empty, ct);
        return new VerifySkillWireResponse(
            softwareKey.Trim(),
            softwareKey.Trim(),
            compilation.Succeeded,
            0,
            0,
            compilation.Succeeded ? 0 : 1,
            0,
            compilation.Succeeded ? "Compiled successfully." : string.Join("; ", compilation.Errors),
            []);
    }

    public async Task<UserSoftwareManifest> MountAsync(
        string softwareKey,
        string csharpSource,
        string? featureGherkin,
        string approvedSha256,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(softwareKey);
        RequireMountAuthority(this.CurrentCaller());
        var normalizedKey = IScriptCursor.Name(softwareKey.Trim());
        var source = csharpSource ?? string.Empty;
        var actualSha = CanonicalSha256.Hex(source);
        if (string.IsNullOrWhiteSpace(approvedSha256)
            || !string.Equals(approvedSha256.Trim(), actualSha, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Approval digest mismatch for '{normalizedKey}': expected '{approvedSha256}', actual '{actualSha}'.");
        }

        var compilation = await ResolveCompiler().CompileBehaviorScriptAsync(normalizedKey, source, ct);
        if (!compilation.Succeeded)
        {
            throw new InvalidOperationException(
                $"Failed to compile '{normalizedKey}': {string.Join("; ", compilation.Errors)}");
        }

        var bddVerified = false;
        if (!string.IsNullOrWhiteSpace(featureGherkin))
        {
            var verify = await VerifyBddAsync(normalizedKey, source, featureGherkin, ct);
            if (!verify.Passed)
            {
                throw new InvalidOperationException($"BDD verification failed for '{normalizedKey}': {verify.Summary}");
            }

            bddVerified = true;
        }

        if (grants is not null)
        {
            await grants.GrantAsync(Id.Brain, normalizedKey, compilation.Capabilities.ScopedContracts, ct);
        }

        if (executor is not null)
        {
            var deploy = await executor.DeployBehaviorAsync(
                Id.Brain, normalizedKey, compilation.Capabilities.Sha256, compilation.AssemblyBytes,
                compilation.Capabilities.ScopedContracts, compilation.Capabilities.SubscribedSignals, ct);
            if (!deploy.Succeeded)
            {
                throw new InvalidOperationException(deploy.Error ?? $"Sandbox rejected software '{normalizedKey}'.");
            }
        }

        var peCid = ShardCid.Compute(compilation.AssemblyBytes);
        var hasVibeUi = source.Contains("Screen<", StringComparison.Ordinal) || source.Contains("IScreen", StringComparison.Ordinal);
        var manifest = new UserSoftwareManifest(
            normalizedKey,
            compilation.Capabilities.Sha256,
            peCid,
            compilation.Capabilities.ScopedContracts,
            compilation.Capabilities.SubscribedSignals,
            compilation.Capabilities.PersonOnlyCalls,
            hasVibeUi,
            bddVerified,
            Clock.GetUtcNow());

        await Store(State.Upsert(manifest));
        return manifest;
    }

    public async Task<bool> UnmountAsync(string softwareKey, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(softwareKey);
        RequireMountAuthority(this.CurrentCaller());
        var normalizedKey = IScriptCursor.Name(softwareKey.Trim());
        if (executor is not null)
        {
            await executor.UnloadBehaviorAsync(Id.Brain.Value, normalizedKey, ct);
        }

        if (grants is not null)
        {
            await grants.RevokeAsync(Id.Brain, normalizedKey, ct);
        }

        var next = State.Remove(normalizedKey, out var removed);
        if (removed)
        {
            await Store(next);
        }

        return removed;
    }

    public Task<UserSoftwareManifest[]> ListMountedAsync(CancellationToken ct = default)
        => Task.FromResult((State.Mounted ?? []).ToArray());

    private IBehaviorScriptCompiler ResolveCompiler()
        => compiler
            ?? IBehaviorScriptCompiler.TestDefault
            ?? throw new InvalidOperationException($"{nameof(IBehaviorScriptCompiler)} is not registered.");

    private static void RequireMountAuthority(Caller? caller)
    {
        if (caller is not null && caller.Actor is not (Actor.Person or Actor.Kernel))
        {
            throw new UnauthorizedAccessException(
                $"Mounting or unmounting runtime UserSoftware requires a Person or Kernel caller (received {caller.Actor.GetType().Name}).");
        }
    }
}
