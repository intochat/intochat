using DigitalBrain.Contracts;
using DigitalBrain.Units;

namespace DigitalBrain.Runtime.Synapses;

public sealed class UnitDeployer(
    SynapseCompiler compiler,
    IUnitLoader loader,
    Func<NeuronId, ISources> sources,
    Func<NeuronId, IUnitDeployment> deployments,
    Func<NeuronId, IInstalls>? installs = null) : ISynapseHost, IUnitSourceRebuilder
{
    private int _compiles;

    public int Compiles => Volatile.Read(ref _compiles);

    public SynapseCompiler Compiler => compiler;

    public async Task<DeployOutcome> Deploy(
        BrainId brain,
        SynapseSource source,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> bindingsPerAlias,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        _ = Interlocked.Increment(ref _compiles);

        var build = await compiler.CompileAsync(source, ct).ConfigureAwait(true);
        if (!build.Success)
        {
            return new DeployOutcome(DeployStatus.Failed, null, build.Diagnostics, new Dictionary<string, InstallOutcome>(), "compilation failed");
        }

        if (SynapseCompiler.Verify(build) is { } outside)
        {
            return Refused(source.SourceKey, build, $"boundary: {outside}", $"boundary: {outside}");
        }

        return await ProposeAcquiredBuildAsync(brain, source, build, bindingsPerAlias, ct).ConfigureAwait(true);
    }

    private async Task<DeployOutcome> ProposeAcquiredBuildAsync(
        BrainId brain,
        SynapseSource source,
        SynapseBuild build,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> bindingsPerAlias,
        CancellationToken ct)
    {
        var image = ToImage(source.SourceKey, build);
        if (!TryAcquire(image, out var handle, out var disallowed) || handle is null)
        {
            var reason = $"'{disallowed}' is outside the surface a synapse assembly may reference";
            return Refused(source.SourceKey, build, reason, disallowed!);
        }

        using (handle)
        {
            var storedBuild = ToStoredBuild(image, source.Files, source.Icon, handle.Catalog);
            var effectiveBindings = bindingsPerAlias != null && bindingsPerAlias.Count > 0
                ? bindingsPerAlias
                : (source.Bindings ?? new Dictionary<string, IReadOnlyDictionary<string, string>>());
            var outcome = await deployments(new NeuronId(brain, "synapse.deployment", source.SourceKey))
                .Propose(storedBuild, effectiveBindings, ct)
                .ConfigureAwait(true);
            return outcome with { Diagnostics = build.Diagnostics };
        }
    }

    public async Task<DeployOutcome> Retire(BrainId brain, string sourceKey, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sourceKey);

        var sourcesNeuron = sources(new NeuronId(brain, "synapse.sources", "default"));
        var keys = await sourcesNeuron.Keys(ct).ConfigureAwait(true);
        if (!keys.Contains(sourceKey, StringComparer.Ordinal))
        {
            return new DeployOutcome(DeployStatus.Refused, null, [], new Dictionary<string, InstallOutcome>(), $"Unknown source key '{sourceKey}'.");
        }

        var deployment = deployments(new NeuronId(brain, "synapse.deployment", sourceKey));
        var liveRef = await deployment.Ref(UnitView.Live, ct).ConfigureAwait(true);
        await deployment.Retire(ct).ConfigureAwait(true);
        return new DeployOutcome(DeployStatus.Retired, liveRef?.Hash, [], new Dictionary<string, InstallOutcome>(), null);
    }

    public async Task<IReadOnlyList<DeployedSource>> List(BrainId brain, CancellationToken ct)
    {
        var keys = await sources(new NeuronId(brain, "synapse.sources", "default")).Keys(ct).ConfigureAwait(true);
        var result = new List<DeployedSource>();
        foreach (var key in keys)
        {
            var deployment = deployments(new NeuronId(brain, "synapse.deployment", key));
            var src = await deployment.Source(ct).ConfigureAwait(true);
            if (src is null)
            {
                continue;
            }

            var stagedRef = await deployment.Ref(UnitView.Proposed, ct).ConfigureAwait(true);
            var isStaged = stagedRef is not null && !string.Equals(stagedRef.Value.Hash, src.Hash, StringComparison.Ordinal);
            var status = src.RebuildReason is not null
                ? DeployStatus.RebuildRequired
                : (isStaged ? DeployStatus.Staged : DeployStatus.Deployed);
            result.Add(new DeployedSource(src.SourceKey, src.Hash, src.Aliases, status, isStaged ? stagedRef!.Value.Hash : null, src.DeployedAt, src.RebuildReason));
        }

        return [.. result.OrderBy(s => s.SourceKey, StringComparer.Ordinal)];
    }

    public async Task<UnitSourceView?> Source(BrainId brain, string sourceKey, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sourceKey);
        return await deployments(new NeuronId(brain, "synapse.deployment", sourceKey)).Source(ct).ConfigureAwait(true);
    }

    public async Task<bool> Rebuild(BrainId brain, string sourceKey, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sourceKey);
        var deployment = deployments(new NeuronId(brain, "synapse.deployment", sourceKey));
        if (await deployment.Source(ct).ConfigureAwait(true) is not { Files.Count: > 0 } source)
        {
            return false;
        }

        var build = await compiler.CompileAsync(new SynapseSource(sourceKey, source.Files, source.Icon), ct).ConfigureAwait(true);
        if (!build.Success || SynapseCompiler.Verify(build) is not null)
        {
            return false;
        }

        var image = ToImage(sourceKey, build);
        if (!TryAcquire(image, out var handle, out _) || handle is null)
        {
            return false;
        }

        using (handle)
        {
            var storedBuild = ToStoredBuild(image, source.Files, source.Icon, handle.Catalog);
            var bindings = await ResolveRebuildBindingsAsync(brain, storedBuild.Aliases, ct).ConfigureAwait(true);
            var outcome = await deployment.Propose(storedBuild, bindings, ct).ConfigureAwait(true);
            return outcome.Status is DeployStatus.Deployed or DeployStatus.Staged;
        }
    }

    private static DeployOutcome Refused(string sourceKey, SynapseBuild build, string diagnosticReason, string outcomeReason)
        => new(
            DeployStatus.Refused,
            build.Hash,
            [.. build.Diagnostics, new SynapseDiagnostic(sourceKey, "DB0045", 0, diagnosticReason)],
            new Dictionary<string, InstallOutcome>(),
            outcomeReason);

    private static BuildImage ToImage(string sourceKey, SynapseBuild build)
        => new(new BuildRef(sourceKey, build.Hash), build.AssemblyName, build.Assembly, build.Symbols, build.ContractAbiHash);

    private static StoredBuild ToStoredBuild(BuildImage image, IReadOnlyDictionary<string, string> files, byte[]? icon, SynapseCatalog catalog)
    {
        var aliases = catalog.States.Keys.ToList();
        var needsHashes = aliases.ToDictionary(a => a, a => catalog.NeedsOf(a).Hash(), StringComparer.Ordinal);
        return new StoredBuild(image, files, icon, aliases, needsHashes);
    }

    private bool TryAcquire(BuildImage image, out UnitHandle? handle, out string? disallowed)
    {
        try
        {
            handle = loader.Acquire(image);
            disallowed = null;
            return true;
        }
        catch (UnitRefusedException ex)
        {
            handle = null;
            disallowed = ex.Disallowed;
            return false;
        }
    }

    private async Task<Dictionary<string, IReadOnlyDictionary<string, string>>> ResolveRebuildBindingsAsync(
        BrainId brain,
        IReadOnlyList<string> aliases,
        CancellationToken ct)
    {
        var bindings = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        var installsNeuron = installs?.Invoke(new NeuronId(brain, "synapse.installs", "default"));
        if (installsNeuron is null)
        {
            return bindings;
        }

        foreach (var alias in aliases)
        {
            if (await installsNeuron.Describe(alias, ct).ConfigureAwait(true) is { Bindings.Count: > 0 } record)
            {
                bindings[alias] = record.Bindings;
            }
        }

        return bindings;
    }
}
