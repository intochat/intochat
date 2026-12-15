using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Installations;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Behaviors;

namespace IntoChat.OS.Modules.Apps.Behaviors;

[GenerateSerializer, Alias("workspace.skill-scenario-verification")]
internal sealed record StoredSkillScenarioVerification(
    [property: Id(0)] string ScenarioName,
    [property: Id(1)] bool Passed,
    [property: Id(2)] double ElapsedMs,
    [property: Id(3)] string? FailureMessage,
    [property: Id(4)] string[] JournaledSignals)
{
    public SkillScenarioVerification ToContract()
        => new(ScenarioName, Passed, ElapsedMs, FailureMessage, JournaledSignals ?? []);

    public static StoredSkillScenarioVerification FromContract(SkillScenarioVerification item)
        => new(item.ScenarioName, item.Passed, item.ElapsedMs, item.FailureMessage, item.JournaledSignals);
}

[GenerateSerializer, Alias("workspace.skill-verification-report")]
internal sealed record StoredSkillVerificationReport(
    [property: Id(0)] string SkillId,
    [property: Id(1)] string FeatureName,
    [property: Id(2)] bool Passed,
    [property: Id(3)] int TotalScenarios,
    [property: Id(4)] int PassedScenarios,
    [property: Id(5)] int FailedScenarios,
    [property: Id(6)] double ElapsedMs,
    [property: Id(7)] string Summary,
    [property: Id(8)] StoredSkillScenarioVerification[] Scenarios)
{
    public SkillVerificationReport ToContract()
        => new(
            SkillId,
            FeatureName,
            Passed,
            TotalScenarios,
            PassedScenarios,
            FailedScenarios,
            ElapsedMs,
            Summary,
            (Scenarios ?? []).Select(static s => s.ToContract()).ToArray());

    public static StoredSkillVerificationReport FromContract(SkillVerificationReport report)
        => new(
            report.SkillId,
            report.FeatureName,
            report.Passed,
            report.TotalScenarios,
            report.PassedScenarios,
            report.FailedScenarios,
            report.ElapsedMs,
            report.Summary,
            (report.Scenarios ?? []).Select(StoredSkillScenarioVerification.FromContract).ToArray());
}

[GenerateSerializer, Alias("workspace.skill-pending-revision")]
internal sealed record StoredPendingSkillRevision(
    [property: Id(0)] string Title,
    [property: Id(1)] string Summary,
    [property: Id(2)] string CSharpSource,
    [property: Id(3)] string FeatureText,
    [property: Id(4)] string Sha256,
    [property: Id(5)] string[] SubscribedSignals,
    [property: Id(6)] string[] ScopedContracts,
    [property: Id(7)] string[] UnconsentedContracts,
    [property: Id(8)] StoredSkillVerificationReport? Verification)
{
    public PendingSkillRevision ToContract()
        => new(
            Title,
            Summary,
            CSharpSource,
            FeatureText,
            Sha256,
            SubscribedSignals ?? [],
            ScopedContracts ?? [],
            UnconsentedContracts ?? [],
            Verification?.ToContract());
}

[GenerateSerializer, Alias("workspace.skill-state")]
internal sealed record SkillRegistryState(
    [property: Id(0)] string Title,
    [property: Id(1)] string Summary,
    [property: Id(2)] int Version,
    [property: Id(3)] string CSharpSource,
    [property: Id(4)] string FeatureText,
    [property: Id(5)] string Sha256,
    [property: Id(6)] string[] SubscribedSignals,
    [property: Id(7)] string[] ScopedContracts,
    [property: Id(8)] string[] ConsentedContracts,
    [property: Id(9)] StoredSkillVerificationReport? LastVerification,
    [property: Id(10)] StoredPendingSkillRevision? PendingRevision,
    [property: Id(11)] DateTimeOffset? UpdatedAt)
{
    public SkillRegistryState()
        : this(string.Empty, string.Empty, 0, string.Empty, string.Empty, string.Empty, [], [], [], null, null, null)
    {
    }
}

/// <summary>
/// Per-skill registry neuron (<c>workspace.skill</c>) backing the frozen <see cref="ISkill"/> contract: the compiled
/// C# reactive behavior script, its Gherkin <c>.feature</c> spec, consented contracts and verification report, while
/// delegating live execution to <see cref="IBehaviorHost"/>. The skill is also projected as one
/// <see cref="Installation"/> (kind <see cref="CapabilityKind.Skill"/>) in the brain's installation ledger; its source is
/// kept in the brain's CAS alongside the registry state.
/// </summary>
[Neuron("workspace.skill")]
internal sealed class SkillRegistryNeuron(
    IServiceProvider? services = null,
    IBehaviorScriptCompiler? compiler = null,
    ISkillVerifier? verifier = null,
    EdgeAuthority? edge = null,
    IInstallationStore? ledger = null) : Neuron<SkillRegistryState>, ISkill
{
    private IBehaviorScriptCompiler ResolveCompiler()
        => compiler
            ?? services?.GetService(typeof(IBehaviorScriptCompiler)) as IBehaviorScriptCompiler
            ?? IBehaviorScriptCompiler.TestDefault
            ?? throw new InvalidOperationException($"{nameof(IBehaviorScriptCompiler)} is not registered.");

    private string SkillId => IScriptCursor.Name(Id.Key.Trim());

    private CapabilityRef CapabilityOf(string skillId)
    {
        var trimmed = skillId.Trim().TrimStart('@');
        var slash = trimmed.IndexOf('/');
        return slash > 0
            ? new CapabilityRef(trimmed[..slash], trimmed[(slash + 1)..])
            : new CapabilityRef(Id.Brain.Value, trimmed);
    }

    public async Task<SkillSnapshot> Read(CancellationToken ct = default)
    {
        RequireSameBrain();
        ct.ThrowIfCancellationRequested();

        var skillId = SkillId;
        var mountedList = await Brain.Get<IBehaviorHost>().ListMounted(ct).ConfigureAwait(true);
        var mounted = mountedList.FirstOrDefault(m => string.Equals(m.ScriptId, skillId, StringComparison.Ordinal));

        if (State.Version == 0 && mounted is not null)
        {
            return new SkillSnapshot(
                SkillId: skillId,
                Title: skillId,
                Summary: string.Empty,
                Version: 1,
                CSharpSource: mounted.CSharpSource ?? string.Empty,
                FeatureText: string.Empty,
                Sha256: mounted.Sha256,
                IsMounted: mounted.Status == BehaviorMountStatus.Running,
                SubscribedSignals: mounted.SubscribedSignals,
                ScopedContracts: mounted.ScopedContracts,
                ConsentedContracts: mounted.ScopedContracts,
                LastVerification: null,
                PendingRevision: null,
                UpdatedAt: mounted.MountedAt);
        }

        return new SkillSnapshot(
            SkillId: skillId,
            Title: string.IsNullOrWhiteSpace(State.Title) ? skillId : State.Title,
            Summary: State.Summary,
            Version: State.Version,
            CSharpSource: State.CSharpSource,
            FeatureText: State.FeatureText,
            Sha256: State.Sha256,
            IsMounted: mounted is not null
                && mounted.Status == BehaviorMountStatus.Running
                && string.Equals(mounted.Sha256, State.Sha256, StringComparison.OrdinalIgnoreCase),
            SubscribedSignals: State.SubscribedSignals ?? [],
            ScopedContracts: State.ScopedContracts ?? [],
            ConsentedContracts: State.ConsentedContracts ?? [],
            LastVerification: State.LastVerification?.ToContract(),
            PendingRevision: State.PendingRevision?.ToContract(),
            UpdatedAt: State.UpdatedAt);
    }

    public async Task<SkillEvolutionOutcome> Evolve(SkillEvolutionRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var caller = RequireSameBrain();
        ct.ThrowIfCancellationRequested();

        var skillId = SkillId;
        var source = request.CSharpSource ?? string.Empty;
        var featureText = request.FeatureText ?? State.FeatureText ?? string.Empty;
        var title = string.IsNullOrWhiteSpace(request.Title)
            ? (string.IsNullOrWhiteSpace(State.Title) ? skillId : State.Title)
            : request.Title.Trim();
        var summary = request.Summary is not null ? request.Summary.Trim() : State.Summary;

        var compilation = await ResolveCompiler().CompileBehaviorScriptAsync(skillId, source, ct).ConfigureAwait(true);
        var caps = compilation.Capabilities;
        if (!compilation.Succeeded || !caps.IsValid)
        {
            var compileDiagnostics = compilation.Errors
                .Concat(caps.ValidationErrors)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            return new SkillEvolutionOutcome(
                Compiled: false,
                Verified: false,
                Mounted: false,
                RequiresOwnerConsent: false,
                Version: State.Version,
                Sha256: caps.Sha256,
                SubscribedSignals: caps.SubscribedSignals,
                ScopedContracts: caps.ScopedContracts,
                UnconsentedContracts: [],
                Diagnostics: compileDiagnostics,
                Verification: null);
        }

        SkillVerificationReport? verification = null;
        if (!string.IsNullOrWhiteSpace(featureText))
        {
            if (verifier is null)
            {
                return new SkillEvolutionOutcome(
                    Compiled: true,
                    Verified: false,
                    Mounted: false,
                    RequiresOwnerConsent: false,
                    Version: State.Version,
                    Sha256: caps.Sha256,
                    SubscribedSignals: caps.SubscribedSignals,
                    ScopedContracts: caps.ScopedContracts,
                    UnconsentedContracts: [],
                    Diagnostics: ["No ISkillVerifier is registered in this host to verify the Gherkin .feature specification."],
                    Verification: null);
            }

            verification = await verifier.VerifyAsync(skillId, source, featureText, ct).ConfigureAwait(true);
            if (!verification.Passed)
            {
                return new SkillEvolutionOutcome(
                    Compiled: true,
                    Verified: false,
                    Mounted: false,
                    RequiresOwnerConsent: false,
                    Version: State.Version,
                    Sha256: caps.Sha256,
                    SubscribedSignals: caps.SubscribedSignals,
                    ScopedContracts: caps.ScopedContracts,
                    UnconsentedContracts: [],
                    Diagnostics: [verification.Summary],
                    Verification: verification);
            }
        }

        var existingConsented = new HashSet<string>(State.ConsentedContracts ?? [], StringComparer.OrdinalIgnoreCase);
        if (State.Version == 0)
        {
            var mountedList = await Brain.Get<IBehaviorHost>().ListMounted(ct).ConfigureAwait(true);
            if (mountedList.FirstOrDefault(m => string.Equals(m.ScriptId, skillId, StringComparison.Ordinal)) is { } liveMounted)
            {
                foreach (var c in liveMounted.ScopedContracts)
                {
                    existingConsented.Add(c);
                }
            }
        }

        var ownerPresent = caller.CanInvokePersonOnly(Id.Brain);
        var unconsented = ownerPresent
            ? []
            : caps.ScopedContracts.Where(c => !existingConsented.Contains(c)).ToArray();

        var requiresOwnerConsent = unconsented.Length > 0 || caps.PersonOnlyCalls.Length > 0 && !ownerPresent;
        if (requiresOwnerConsent || !request.AutoMountWhenVerified)
        {
            var pending = new StoredPendingSkillRevision(
                Title: title,
                Summary: summary,
                CSharpSource: source,
                FeatureText: featureText,
                Sha256: caps.Sha256,
                SubscribedSignals: caps.SubscribedSignals,
                ScopedContracts: caps.ScopedContracts,
                UnconsentedContracts: unconsented,
                Verification: verification is null ? null : StoredSkillVerificationReport.FromContract(verification));

            await Store(State with
            {
                PendingRevision = pending,
                UpdatedAt = Context.Time.GetUtcNow(),
            }).ConfigureAwait(true);

            return new SkillEvolutionOutcome(
                Compiled: true,
                Verified: true,
                Mounted: false,
                RequiresOwnerConsent: requiresOwnerConsent,
                Version: State.Version,
                Sha256: caps.Sha256,
                SubscribedSignals: caps.SubscribedSignals,
                ScopedContracts: caps.ScopedContracts,
                UnconsentedContracts: unconsented,
                Diagnostics: [],
                Verification: verification);
        }

        foreach (var c in caps.ScopedContracts)
        {
            existingConsented.Add(c);
        }

        var mountResult = await MountOnHostAsync(skillId, source, caps.Sha256, ct).ConfigureAwait(true);
        if (!mountResult.Succeeded)
        {
            return new SkillEvolutionOutcome(
                Compiled: true,
                Verified: true,
                Mounted: false,
                RequiresOwnerConsent: false,
                Version: State.Version,
                Sha256: caps.Sha256,
                SubscribedSignals: caps.SubscribedSignals,
                ScopedContracts: caps.ScopedContracts,
                UnconsentedContracts: [],
                Diagnostics: mountResult.Errors,
                Verification: verification);
        }

        var nextVersion = State.Version + 1;
        var nextState = new SkillRegistryState(
            Title: title,
            Summary: summary,
            Version: nextVersion,
            CSharpSource: source,
            FeatureText: featureText,
            Sha256: caps.Sha256,
            SubscribedSignals: caps.SubscribedSignals,
            ScopedContracts: caps.ScopedContracts,
            ConsentedContracts: [.. existingConsented.Order(StringComparer.OrdinalIgnoreCase)],
            LastVerification: verification is null ? State.LastVerification : StoredSkillVerificationReport.FromContract(verification),
            PendingRevision: null,
            UpdatedAt: Context.Time.GetUtcNow());

        await Save(nextState, new SkillEvolved(skillId, nextVersion, caps.Sha256, Mounted: true)).ConfigureAwait(true);
        await RecordInstallationAsync(skillId, nextState, source, featureText, ct).ConfigureAwait(true);

        return new SkillEvolutionOutcome(
            Compiled: true,
            Verified: true,
            Mounted: true,
            RequiresOwnerConsent: false,
            Version: nextVersion,
            Sha256: caps.Sha256,
            SubscribedSignals: caps.SubscribedSignals,
            ScopedContracts: caps.ScopedContracts,
            UnconsentedContracts: [],
            Diagnostics: [],
            Verification: verification);
    }

    public async Task<SkillEvolutionOutcome> ApprovePending(CancellationToken ct = default)
    {
        var caller = RequireSameBrain();
        if (!caller.CanInvokePersonOnly(Id.Brain))
        {
            throw new UnauthorizedAccessException("Only the present brain owner may approve a pending skill revision.");
        }

        if (State.PendingRevision is not { } pending)
        {
            return new SkillEvolutionOutcome(
                Compiled: false,
                Verified: false,
                Mounted: false,
                RequiresOwnerConsent: false,
                Version: State.Version,
                Sha256: State.Sha256,
                SubscribedSignals: State.SubscribedSignals ?? [],
                ScopedContracts: State.ScopedContracts ?? [],
                UnconsentedContracts: [],
                Diagnostics: ["No pending skill revision is staged for approval."],
                Verification: null);
        }

        var skillId = SkillId;
        var mountResult = await MountOnHostAsync(skillId, pending.CSharpSource, pending.Sha256, ct).ConfigureAwait(true);
        if (!mountResult.Succeeded)
        {
            return new SkillEvolutionOutcome(
                Compiled: true,
                Verified: pending.Verification?.Passed ?? true,
                Mounted: false,
                RequiresOwnerConsent: false,
                Version: State.Version,
                Sha256: pending.Sha256,
                SubscribedSignals: pending.SubscribedSignals,
                ScopedContracts: pending.ScopedContracts,
                UnconsentedContracts: [],
                Diagnostics: mountResult.Errors,
                Verification: pending.Verification?.ToContract());
        }

        var consented = new HashSet<string>(State.ConsentedContracts ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var c in pending.ScopedContracts)
        {
            consented.Add(c);
        }

        var nextVersion = State.Version + 1;
        var nextState = new SkillRegistryState(
            Title: pending.Title,
            Summary: pending.Summary,
            Version: nextVersion,
            CSharpSource: pending.CSharpSource,
            FeatureText: pending.FeatureText,
            Sha256: pending.Sha256,
            SubscribedSignals: pending.SubscribedSignals,
            ScopedContracts: pending.ScopedContracts,
            ConsentedContracts: [.. consented.Order(StringComparer.OrdinalIgnoreCase)],
            LastVerification: pending.Verification ?? State.LastVerification,
            PendingRevision: null,
            UpdatedAt: Context.Time.GetUtcNow());

        await Save(nextState, new SkillEvolved(skillId, nextVersion, pending.Sha256, Mounted: true)).ConfigureAwait(true);
        await RecordInstallationAsync(skillId, nextState, pending.CSharpSource, pending.FeatureText, ct).ConfigureAwait(true);

        return new SkillEvolutionOutcome(
            Compiled: true,
            Verified: true,
            Mounted: true,
            RequiresOwnerConsent: false,
            Version: nextVersion,
            Sha256: pending.Sha256,
            SubscribedSignals: pending.SubscribedSignals,
            ScopedContracts: pending.ScopedContracts,
            UnconsentedContracts: [],
            Diagnostics: [],
            Verification: pending.Verification?.ToContract());
    }

    public async Task<bool> Unmount(CancellationToken ct = default)
    {
        var caller = RequireSameBrain();
        if (!caller.CanInvokePersonOnly(Id.Brain))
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
        var caller = RequireSameBrain();
        if (!caller.CanInvokePersonOnly(Id.Brain))
        {
            throw new UnauthorizedAccessException("Only the present brain owner may sync an installed skill.");
        }

        ct.ThrowIfCancellationRequested();
        var skillId = SkillId;
        var source = seed.CSharpSource ?? string.Empty;
        var featureText = seed.FeatureText ?? string.Empty;
        var caps = await ResolveCompiler().InspectBehaviorCapabilitiesAsync(skillId, source, ct).ConfigureAwait(true);
        var sha = !string.IsNullOrWhiteSpace(seed.Sha256) ? seed.Sha256 : caps.Sha256;

        var consented = new HashSet<string>(State.ConsentedContracts ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var c in seed.ConsentedContracts ?? [])
        {
            if (!string.IsNullOrWhiteSpace(c))
            {
                consented.Add(c.Trim());
            }
        }
        foreach (var c in caps.ScopedContracts)
        {
            consented.Add(c);
        }

        var unchanged = State.Version > 0
            && string.Equals(State.Sha256, sha, StringComparison.OrdinalIgnoreCase)
            && string.Equals(State.FeatureText, featureText, StringComparison.Ordinal);
        var nextVersion = unchanged ? State.Version : State.Version + 1;
        var title = string.IsNullOrWhiteSpace(seed.Title)
            ? (string.IsNullOrWhiteSpace(State.Title) ? skillId : State.Title)
            : seed.Title.Trim();
        var summary = seed.Summary ?? State.Summary ?? string.Empty;

        var nextState = new SkillRegistryState(
            Title: title,
            Summary: summary,
            Version: nextVersion,
            CSharpSource: source,
            FeatureText: featureText,
            Sha256: sha,
            SubscribedSignals: caps.SubscribedSignals,
            ScopedContracts: caps.ScopedContracts,
            ConsentedContracts: [.. consented.Order(StringComparer.OrdinalIgnoreCase)],
            LastVerification: State.LastVerification,
            PendingRevision: null,
            UpdatedAt: Context.Time.GetUtcNow());

        await Save(nextState, new SkillEvolved(skillId, nextVersion, sha, Mounted: true)).ConfigureAwait(true);
        await RecordInstallationAsync(skillId, nextState, source, featureText, ct).ConfigureAwait(true);
        return await Read(ct).ConfigureAwait(true);
    }

    private async Task RecordInstallationAsync(string skillId, SkillRegistryState state, string source, string featureText, CancellationToken ct)
    {
        if (ledger is null)
        {
            return;
        }

        var id = CapabilityOf(skillId);
        var cas = services?.GetService(typeof(ICapabilityCas)) as ICapabilityCas
            ?? new BrainCasStoreAdapter(services?.GetService(typeof(DigitalBrain.State.IBrainCasStore)) as DigitalBrain.State.IBrainCasStore);
        var payload = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new SkillInstallPayload(source, featureText), SkillInstallPayloadJsonContext.Default.SkillInstallPayload);
        var casHash = await cas.PutAsync(Id.Brain.Value, payload, ct).ConfigureAwait(true);
        var requirements = CapabilityRequirements.Of(manifest: null, state.ConsentedContracts ?? []);
        var installation = new Installation(
            id,
            CapabilityKind.Skill,
            state.Version.ToString(System.Globalization.CultureInfo.InvariantCulture),
            state.Sha256,
            casHash,
            requirements,
            new Dictionary<string, string>(StringComparer.Ordinal),
            Enabled: true,
            Context.Time.GetUtcNow(),
            Name: skillId,
            Title: state.Title,
            Consent: state.Sha256);
        _ = await ledger.Write(installation, ct).ConfigureAwait(true);
    }

    private async Task<BehaviorMountResult> MountOnHostAsync(string skillId, string source, string sha256, CancellationToken ct)
    {
        using (edge?.Enter(edge.Kernel(Id.Brain)))
        {
            return await Brain.Get<IBehaviorHost>().Mount(skillId, source, sha256, ct: ct).ConfigureAwait(true);
        }
    }
}
