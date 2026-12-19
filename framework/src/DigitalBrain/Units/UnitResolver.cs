namespace DigitalBrain.Units;

public sealed class UnitResolver(
    IUnitLoader loader,
    ISynapseCatalogSource catalogs,
    LiveBindings live,
    Func<NeuronId, ISources> sources,
    Func<NeuronId, IUnitDeployment> deployments,
    Func<string> contractAbi,
    Func<BrainId, IDisposable>? stampPlatform = null,
    IUnitSourceRebuilder? rebuilder = null) : IUnitResolver
{
    private const int RebuildAttempts = 2;

    private string ContractAbiHash => contractAbi();

    public async Task<UnitHandle?> Resolve(BrainId brain, string alias, UnitView view, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(alias);
        using var stamp = stampPlatform?.Invoke(brain);
        var sourceKey = await sources(new NeuronId(brain, "synapse.sources", "default")).OwnerOf(alias, ct).ConfigureAwait(true);
        if (sourceKey is null) { return view == UnitView.Live && catalogs.Static.States.ContainsKey(alias) ? UnitHandle.Static(catalogs.Static) : null; }
        var deployment = deployments(new NeuronId(brain, "synapse.deployment", sourceKey));
        var abi = ContractAbiHash;
        for (var attempt = 0; attempt < RebuildAttempts; attempt++)
        {
            var (outcome, handle) = await TryResolveAttemptAsync(brain, sourceKey, alias, view, deployment, abi, ct).ConfigureAwait(true);
            if (outcome == ResolveStepOutcome.Retry) { continue; }
            return handle;
        }
        return null;
    }

    private enum ResolveStepOutcome { Done, Retry }

    private async Task<(ResolveStepOutcome Outcome, UnitHandle? Handle)> TryResolveAttemptAsync(
        BrainId brain, string sourceKey, string alias, UnitView view, IUnitDeployment deployment, string abi, CancellationToken ct)
    {
        if (await deployment.Ref(view, ct).ConfigureAwait(true) is not { } buildRef) { return (ResolveStepOutcome.Done, null); }
        if (await deployment.Build(buildRef.Hash, ct).ConfigureAwait(true) is not { } stored) { return (ResolveStepOutcome.Done, null); }
        if (stored.StaleAgainst(abi) is { } stale)
        {
            return string.Equals(stale, StoredBuild.ContractAbiChanged, StringComparison.Ordinal) && await RebuildStaleAsync(brain, sourceKey, deployment, abi, ct).ConfigureAwait(true)
                ? (ResolveStepOutcome.Retry, null) : (ResolveStepOutcome.Done, null);
        }
        var (outcome, handle) = await AcquireHandleAsync(brain, sourceKey, buildRef, stored, deployment, abi, ct).ConfigureAwait(true);
        if (outcome == ResolveStepOutcome.Retry || handle is null) { return (outcome, null); }
        if (!handle.Catalog.States.ContainsKey(alias)) { handle.Dispose(); return (ResolveStepOutcome.Done, null); }
        if (view == UnitView.Live) { live.Set(brain, buildRef); }
        return (ResolveStepOutcome.Done, handle);
    }

    private async Task<(ResolveStepOutcome Outcome, UnitHandle? Handle)> AcquireHandleAsync(
        BrainId brain, string sourceKey, BuildRef buildRef, StoredBuild stored, IUnitDeployment deployment, string abi, CancellationToken ct)
    {
        if (loader.TryAcquire(buildRef) is { } cached) { return (ResolveStepOutcome.Done, cached); }
        try { return (ResolveStepOutcome.Done, loader.Acquire(stored.Image)); }
        catch (UnitRefusedException ex) when (string.Equals(ex.Disallowed, StoredBuild.ContractAbiChanged, StringComparison.Ordinal))
        {
            return await RebuildStaleAsync(brain, sourceKey, deployment, abi, ct).ConfigureAwait(true)
                ? (ResolveStepOutcome.Retry, null) : (ResolveStepOutcome.Done, null);
        }
        catch (UnitRefusedException ex) { await deployment.Refuse(buildRef.Hash, ex.Disallowed, ct).ConfigureAwait(true); return (ResolveStepOutcome.Done, null); }
    }

    private async Task<bool> RebuildStaleAsync(BrainId brain, string sourceKey, IUnitDeployment deployment, string abi, CancellationToken ct)
    {
        await deployment.MarkStale(abi, ct).ConfigureAwait(true);
        return rebuilder is not null && await rebuilder.Rebuild(brain, sourceKey, ct).ConfigureAwait(true);
    }

    public async Task<IReadOnlyList<SynapseCatalog>> Catalogs(BrainId brain, CancellationToken ct = default)
    {
        using var stamp = stampPlatform?.Invoke(brain);
        var sourcesNeuron = sources(new NeuronId(brain, "synapse.sources", "default"));
        var keys = await sourcesNeuron.Keys(ct).ConfigureAwait(true);
        var result = new List<SynapseCatalog> { catalogs.Static };
        foreach (var key in keys)
        {
            BuildRef? buildRef = live.TryGet(brain, key, out var liveHash) ? new BuildRef(key, liveHash) : null;
            if (buildRef is null)
            {
                var deployment = deployments(new NeuronId(brain, "synapse.deployment", key));
                buildRef = await deployment.Ref(UnitView.Live, ct).ConfigureAwait(true);
            }
            if (buildRef is null) { continue; }
            using var handle = loader.TryAcquire(buildRef.Value);
            if (handle is not null)
            {
                result.Add(handle.Catalog);
            }
        }
        return result;
    }
}
