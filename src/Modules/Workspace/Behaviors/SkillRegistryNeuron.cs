using System.Globalization;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;

namespace IntoChat.OS.Modules.Apps.Behaviors;

[Neuron("workspace.skill")]
internal sealed class SkillRegistryNeuron(
    IServiceProvider? services = null,
    IBehaviorScriptCompiler? compiler = null,
    ISkillVerifier? verifier = null,
    EdgeAuthority? edge = null,
    IInstallationStore? ledger = null) : Neuron<SkillRegistryState>, ISkill
{
    private string SkillId => IScriptCursor.Name(Id.Key.Trim());

    public async Task<SkillSnapshot> Read(CancellationToken ct = default)
    {
        RequireSameBrain();
        ct.ThrowIfCancellationRequested();
        var skillId = SkillId;
        var mounted = (await Brain.Get<IBehaviorHost>().ListMounted(ct).ConfigureAwait(true))
            .FirstOrDefault(m => string.Equals(m.ScriptId, skillId, StringComparison.Ordinal));
        if (State.Version == 0 && mounted is not null)
        {
            return new SkillSnapshot(skillId, skillId, string.Empty, 1, mounted.CSharpSource ?? string.Empty, string.Empty,
                mounted.Sha256, mounted.Status == BehaviorMountStatus.Running, mounted.SubscribedSignals, mounted.ScopedContracts,
                mounted.ScopedContracts, null, null, mounted.MountedAt);
        }
        return new SkillSnapshot(skillId, string.IsNullOrWhiteSpace(State.Title) ? skillId : State.Title, State.Summary,
            State.Version, State.CSharpSource, State.FeatureText, State.Sha256,
            mounted is not null && mounted.Status == BehaviorMountStatus.Running && string.Equals(mounted.Sha256, State.Sha256, StringComparison.OrdinalIgnoreCase),
            State.SubscribedSignals ?? [], State.ScopedContracts ?? [], State.ConsentedContracts ?? [],
            State.LastVerification?.ToContract(), State.PendingRevision?.ToContract(), State.UpdatedAt);
    }

    public async Task<SkillEvolutionOutcome> Evolve(SkillEvolutionRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var caller = RequireSameBrain();
        ct.ThrowIfCancellationRequested();
        var skillId = SkillId;
        var source = request.CSharpSource ?? string.Empty;
        var featureText = request.FeatureText ?? State.FeatureText ?? string.Empty;
        var compilation = await ResolveCompiler().CompileBehaviorScriptAsync(skillId, source, ct).ConfigureAwait(true);
        if (!compilation.Succeeded || !compilation.Capabilities.IsValid) { return CompileFailedOutcome(compilation); }
        var (verification, failOutcome) = await VerifyEvolutionFeatureAsync(skillId, source, featureText, compilation.Capabilities, ct).ConfigureAwait(true);
        if (failOutcome is not null) { return failOutcome; }
        return await CompleteEvolutionAsync(caller, request, skillId, source, featureText, compilation.Capabilities, verification, ct).ConfigureAwait(true);
    }

    public async Task<SkillEvolutionOutcome> ApprovePending(CancellationToken ct = default)
    {
        if (!RequireSameBrain().CanInvokePersonOnly(Id.Brain))
        {
            throw new UnauthorizedAccessException("Only the present brain owner may approve a pending skill revision.");
        }
        if (State.PendingRevision is not { } pending)
        {
            return new(false, false, false, false, State.Version, State.Sha256, State.SubscribedSignals ?? [],
                State.ScopedContracts ?? [], [], ["No pending skill revision is staged for approval."], null);
        }
        var skillId = SkillId;
        var mount = await MountOnHostAsync(skillId, pending.CSharpSource, pending.Sha256, ct).ConfigureAwait(true);
        if (!mount.Succeeded)
        {
            return new(true, pending.Verification?.Passed ?? true, false, false, State.Version, pending.Sha256,
                pending.SubscribedSignals, pending.ScopedContracts, [], mount.Errors, pending.Verification?.ToContract());
        }
        var consented = new HashSet<string>(State.ConsentedContracts ?? [], StringComparer.OrdinalIgnoreCase);
        consented.UnionWith(pending.ScopedContracts);
        var next = await PersistRevisionAsync(skillId, pending.Title, pending.Summary, pending.CSharpSource, pending.FeatureText,
            pending.Sha256, pending.SubscribedSignals, pending.ScopedContracts, consented, State.Version + 1,
            pending.Verification ?? State.LastVerification, ct).ConfigureAwait(true);
        return new(true, true, true, false, next.Version, pending.Sha256, pending.SubscribedSignals, pending.ScopedContracts, [], [], pending.Verification?.ToContract());
    }

    public async Task<bool> Unmount(CancellationToken ct = default)
    {
        if (!RequireSameBrain().CanInvokePersonOnly(Id.Brain))
        {
            throw new UnauthorizedAccessException("Only the present brain owner may unmount a skill.");
        }
        using (edge?.Enter(edge.Kernel(Id.Brain)))
        {
            return await Brain.Get<IBehaviorHost>().Unmount(SkillId, ct).ConfigureAwait(true);
        }
    }

    public async Task<SkillSnapshot> SyncInstalled(SkillInstalledSeed seed, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(seed);
        if (!RequireSameBrain().CanInvokePersonOnly(Id.Brain))
        {
            throw new UnauthorizedAccessException("Only the present brain owner may sync an installed skill.");
        }
        ct.ThrowIfCancellationRequested();
        var skillId = SkillId;
        var source = seed.CSharpSource ?? string.Empty;
        var featureText = seed.FeatureText ?? string.Empty;
        var caps = await ResolveCompiler().InspectBehaviorCapabilitiesAsync(skillId, source, ct).ConfigureAwait(true);
        var sha = !string.IsNullOrWhiteSpace(seed.Sha256) ? seed.Sha256 : caps.Sha256;
        var consented = MergeConsent(State.ConsentedContracts, seed.ConsentedContracts, caps.ScopedContracts);
        var unchanged = State.Version > 0
            && string.Equals(State.Sha256, sha, StringComparison.OrdinalIgnoreCase)
            && string.Equals(State.FeatureText, featureText, StringComparison.Ordinal)
            && (seed.ConsentedContracts ?? []).All(c => (State.ConsentedContracts ?? []).Contains(c, StringComparer.Ordinal));
        if (unchanged)
        {
            return await Read(ct).ConfigureAwait(true);
        }

        var title = string.IsNullOrWhiteSpace(seed.Title) ? (string.IsNullOrWhiteSpace(State.Title) ? skillId : State.Title) : seed.Title.Trim();
        _ = await PersistRevisionAsync(skillId, title, seed.Summary ?? State.Summary ?? string.Empty, source, featureText, sha,
            caps.SubscribedSignals, caps.ScopedContracts, consented, State.Version + 1, State.LastVerification, ct).ConfigureAwait(true);
        return await Read(ct).ConfigureAwait(true);
    }

    private async Task<SkillEvolutionOutcome> CompleteEvolutionAsync(
        Caller caller, SkillEvolutionRequest request, string skillId, string source, string featureText,
        BehaviorCapabilities caps, SkillVerificationReport? verification, CancellationToken ct)
    {
        var title = string.IsNullOrWhiteSpace(request.Title) ? (string.IsNullOrWhiteSpace(State.Title) ? skillId : State.Title) : request.Title.Trim();
        var summary = request.Summary is not null ? request.Summary.Trim() : State.Summary;
        var consented = await ExistingConsentedAsync(skillId, ct).ConfigureAwait(true);
        var ownerPresent = caller.CanInvokePersonOnly(Id.Brain);
        var unconsented = ownerPresent ? [] : caps.ScopedContracts.Where(c => !consented.Contains(c)).ToArray();
        if (unconsented.Length > 0 || (caps.PersonOnlyCalls.Length > 0 && !ownerPresent) || !request.AutoMountWhenVerified)
        {
            var pending = new StoredPendingSkillRevision(title, summary, source, featureText, caps.Sha256, caps.SubscribedSignals,
                caps.ScopedContracts, unconsented, verification is null ? null : StoredSkillVerificationReport.FromContract(verification));
            await Store(State with { PendingRevision = pending, UpdatedAt = Context.Time.GetUtcNow() }).ConfigureAwait(true);
            return new(true, true, false, unconsented.Length > 0 || (caps.PersonOnlyCalls.Length > 0 && !ownerPresent),
                State.Version, caps.Sha256, caps.SubscribedSignals, caps.ScopedContracts, unconsented, [], verification);
        }
        var mount = await MountOnHostAsync(skillId, source, caps.Sha256, ct).ConfigureAwait(true);
        if (!mount.Succeeded)
        {
            return new(true, true, false, false, State.Version, caps.Sha256, caps.SubscribedSignals, caps.ScopedContracts, [], mount.Errors, verification);
        }
        consented.UnionWith(caps.ScopedContracts);
        var nextVer = verification is null ? State.LastVerification : StoredSkillVerificationReport.FromContract(verification);
        var next = await PersistRevisionAsync(skillId, title, summary, source, featureText, caps.Sha256, caps.SubscribedSignals,
            caps.ScopedContracts, consented, State.Version + 1, nextVer, ct).ConfigureAwait(true);
        return new(true, true, true, false, next.Version, caps.Sha256, caps.SubscribedSignals, caps.ScopedContracts, [], [], verification);
    }

    private async Task<(SkillVerificationReport? Report, SkillEvolutionOutcome? Failure)> VerifyEvolutionFeatureAsync(
        string skillId, string source, string featureText, BehaviorCapabilities caps, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(featureText)) { return (null, null); }
        if (verifier is null)
        {
            return (null, new(true, false, false, false, State.Version, caps.Sha256, caps.SubscribedSignals,
                caps.ScopedContracts, [], ["No ISkillVerifier is registered in this host to verify the Gherkin .feature specification."], null));
        }
        var report = await verifier.VerifyAsync(skillId, source, featureText, ct).ConfigureAwait(true);
        if (!report.Passed)
        {
            return (report, new(true, false, false, false, State.Version, caps.Sha256, caps.SubscribedSignals,
                caps.ScopedContracts, [], [report.Summary], report));
        }
        return (report, null);
    }

    private async Task<SkillRegistryState> PersistRevisionAsync(
        string skillId, string title, string summary, string source, string featureText, string sha256,
        string[] subscribed, string[] scoped, HashSet<string> consented, int version, StoredSkillVerificationReport? verification, CancellationToken ct)
    {
        var next = new SkillRegistryState(title, summary, version, source, featureText, sha256, subscribed, scoped,
            [.. consented.Order(StringComparer.OrdinalIgnoreCase)], verification, null, Context.Time.GetUtcNow());
        await Save(next, new SkillEvolved(skillId, version, sha256, Mounted: true)).ConfigureAwait(true);
        await RecordInstallationAsync(skillId, next, source, featureText, ct).ConfigureAwait(true);
        return next;
    }

    private async Task<HashSet<string>> ExistingConsentedAsync(string skillId, CancellationToken ct)
    {
        var set = new HashSet<string>(State.ConsentedContracts ?? [], StringComparer.OrdinalIgnoreCase);
        if (State.Version == 0)
        {
            var mounted = (await Brain.Get<IBehaviorHost>().ListMounted(ct).ConfigureAwait(true))
                .FirstOrDefault(m => string.Equals(m.ScriptId, skillId, StringComparison.Ordinal));
            if (mounted is not null) { set.UnionWith(mounted.ScopedContracts); }
        }
        return set;
    }

    private static HashSet<string> MergeConsent(string[]? existing, string[]? seeded, string[] scoped)
    {
        var set = new HashSet<string>(existing ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var c in seeded ?? []) { if (!string.IsNullOrWhiteSpace(c)) { set.Add(c.Trim()); } }
        set.UnionWith(scoped);
        return set;
    }

    private SkillEvolutionOutcome CompileFailedOutcome(BehaviorScriptCompilation compilation)
        => new(false, false, false, false, State.Version, compilation.Capabilities.Sha256,
            compilation.Capabilities.SubscribedSignals, compilation.Capabilities.ScopedContracts, [],
            [.. compilation.Errors.Concat(compilation.Capabilities.ValidationErrors).Distinct(StringComparer.Ordinal)], null);

    private async Task RecordInstallationAsync(string skillId, SkillRegistryState state, string source, string featureText, CancellationToken ct)
    {
        if (ledger is null) { return; }
        var cas = services?.GetService(typeof(ICapabilityCas)) as ICapabilityCas
            ?? new BrainCasStoreAdapter(services?.GetService(typeof(IBrainCasStore)) as IBrainCasStore);
        var payload = JsonSerializer.SerializeToUtf8Bytes(new SkillInstallPayload(source, featureText), WorkspaceJsonContext.Default.SkillInstallPayload);
        var casHash = await cas.PutAsync(Id.Brain.Value, payload, ct).ConfigureAwait(true);
        await ledger.Write(new Installation(CapabilityOf(skillId), CapabilityKind.Skill, state.Version.ToString(CultureInfo.InvariantCulture),
            state.Sha256, casHash, CapabilityRequirements.Of(manifest: null, state.ConsentedContracts ?? []), [], true,
            Context.Time.GetUtcNow(), skillId, state.Title, state.Sha256), ct).ConfigureAwait(true);
    }

    private async Task<BehaviorMountResult> MountOnHostAsync(string skillId, string source, string sha256, CancellationToken ct)
    {
        using (edge?.Enter(edge.Kernel(Id.Brain))) { return await Brain.Get<IBehaviorHost>().Mount(skillId, source, sha256, ct: ct).ConfigureAwait(true); }
    }

    private CapabilityRef CapabilityOf(string skillId)
    {
        var trimmed = skillId.Trim().TrimStart('@');
        var slash = trimmed.IndexOf('/');
        return slash > 0 ? new CapabilityRef(trimmed[..slash], trimmed[(slash + 1)..]) : new CapabilityRef(Id.Brain.Value, trimmed);
    }

    private IBehaviorScriptCompiler ResolveCompiler()
        => compiler ?? services?.GetService(typeof(IBehaviorScriptCompiler)) as IBehaviorScriptCompiler
            ?? IBehaviorScriptCompiler.TestDefault ?? throw new InvalidOperationException($"{nameof(IBehaviorScriptCompiler)} is not registered.");
}
