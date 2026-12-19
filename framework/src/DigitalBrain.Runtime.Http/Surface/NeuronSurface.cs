using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Runtime.Http.Surface;

public sealed record NeuronInstance(string Contract, string Key, DateTimeOffset Created, string? Creator);

public sealed class NeuronSurface
{
    private readonly INeuronProxies? _proxies;
    private readonly IBrainObserver? _observer;
    private readonly INeuronContractSearch? _search;
    private readonly IContractAssemblySource? _assemblies;
    private readonly ICallerAmbient? _callers;
    private readonly IRuntimeInvocationDispatcher? _dispatcher;
    private readonly IReadOnlySet<string>? _allowed;

    public NeuronSurface(IRuntimeInvocationDispatcher dispatcher, IReadOnlySet<string>? allowed = null)
    {
        ArgumentNullException.ThrowIfNull(dispatcher);
        _dispatcher = dispatcher;
        _allowed = allowed;
    }

    [ActivatorUtilitiesConstructor]
    public NeuronSurface(
        INeuronProxies? proxies = null,
        IBrainObserver? observer = null,
        INeuronContractSearch? search = null,
        IContractAssemblySource? assemblies = null,
        ICallerAmbient? callers = null,
        IRuntimeInvocationDispatcher? dispatcher = null,
        IReadOnlySet<string>? allowed = null)
    {
        _proxies = proxies;
        _observer = observer;
        _search = search;
        _assemblies = assemblies;
        _callers = callers;
        _dispatcher = dispatcher;
        _allowed = allowed;
    }

    public bool CanObserve => _observer is not null;
    public bool Allowed(string contract) => _allowed is null || _allowed.Contains(contract);
    public string CurrentName(string name) => LoadedContracts.CurrentName(name, _assemblies);
    public Type FindContract(string name) => LoadedContracts.Find(name, _assemblies);

    public NeuronSurface Restrict(IReadOnlyCollection<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return WithAllowed(names.ToHashSet(StringComparer.Ordinal));
    }

    public async Task<NeuronSurface> Restrict(IReadOnlyCollection<string> names, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(names);
        var neurons = await Neurons(ct).ConfigureAwait(false);
        var resolved = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in names)
        {
            var name = CurrentName(raw);
            if (!neurons.ContainsKey(name)) { throw new ArgumentException($"{raw} is not a neuron type of this brain. Pass the full type name from neurons_list."); }
            resolved.Add(name);
        }
        return WithAllowed(resolved);
    }

    public async Task<IReadOnlyList<string>> Contracts(CancellationToken ct)
        => [.. (await Neurons(ct).ConfigureAwait(false)).Keys.Where(Allowed).Order(StringComparer.Ordinal)];

    public Task<NeuronSurface> ForCallerAsync(Caller caller, CancellationToken ct) => ForCallerAsync(caller, null, ct);

    public async Task<NeuronSurface> ForCallerAsync(Caller caller, Func<Type, bool>? contractFilter, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(caller);
        var neurons = await Neurons(ct).ConfigureAwait(false);
        var allowed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in neurons.Values)
        {
            if (!Allowed(entry.Name) || LoadedContracts.TryFind(entry.Name, _assemblies) is not { IsInterface: true } contract) { continue; }
            if (contractFilter is not null && !contractFilter(contract)) { continue; }
            if (NeuronSurfaceResolver.IsCallableBy(caller, entry, contract)) { allowed.Add(entry.Name); }
        }
        return WithAllowed(allowed);
    }

    public async Task<IReadOnlyList<NeuronInstance>> List(string? contract, CancellationToken ct)
    {
        var observer = RequireObserver();
        var neurons = await Neurons(ct).ConfigureAwait(false);
        var byType = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in neurons.Values.Where(e => Allowed(e.Name)).OrderBy(e => e.Name, StringComparer.Ordinal)) { byType.TryAdd(entry.Alias, entry.Name); }
        var filter = string.IsNullOrWhiteSpace(contract) ? null : NeuronSurfaceResolver.FindEntry(neurons, contract, _assemblies, Allowed).Alias;
        List<NeuronInstance> listed = [];
        await foreach (var instance in observer.Instances(filter, ct).ConfigureAwait(false))
        {
            if (byType.TryGetValue(instance.Type, out var name)) { listed.Add(new(name, instance.Key, instance.Created, instance.Creator)); }
            else if (_allowed is null) { listed.Add(new(instance.Type, instance.Key, instance.Created, instance.Creator)); }
        }
        return [.. listed.OrderBy(entry => entry.Contract, StringComparer.Ordinal).ThenBy(entry => entry.Key, StringComparer.Ordinal)];
    }

    public async Task<IReadOnlyList<NeuronTypeHit>> Search(string query, CancellationToken ct)
    {
        var search = _search ?? throw new NotSupportedException("This host registers no INeuronContractSearch.");
        var entries = await search.Capabilities(ct).ConfigureAwait(false);
        return await search.Search(query, _allowed is null ? entries : [.. entries.Where(e => Allowed(e.Contract))], ct: ct).ConfigureAwait(false);
    }

    public async Task<string> Get(string contract, string key, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var normalizedKey = NeuronSurfaceResolver.NormalizeBrainPlaceholder(key, _callers);
        if (_observer is null) { return NeuronSurfaceResolver.ResolveId(null, LoadedContracts.Find(contract, _assemblies), normalizedKey).ToString(); }
        var (entry, resolved) = await ResolveEntryAndContract(contract, ct).ConfigureAwait(false);
        return NeuronSurfaceResolver.ResolveId(entry, resolved, normalizedKey).ToString();
    }

    public async Task<JsonElement?> Call(string brainId, string contract, string key, string method, string arguments, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        var dispatcher = _dispatcher ?? throw new NotSupportedException("This surface has no IRuntimeInvocationDispatcher.");
        var arranged = NeuronSurfaceResolver.Arrange(LoadedContracts.Find(contract, _assemblies), method, arguments);
        return await dispatcher.DispatchAsync(brainId, new RuntimeInvocation(Contract: contract, Key: key, Method: method, Arguments: arranged.Arguments, Behavior: string.Empty), ct).ConfigureAwait(false);
    }

    public async Task<JsonElement?> Call(string contract, string key, string method, string arguments, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        var normalizedKey = NeuronSurfaceResolver.NormalizeBrainPlaceholder(key, _callers);
        var (entry, type) = await ResolveEntryAndContract(contract, ct).ConfigureAwait(false);
        var call = NeuronSurfaceResolver.Arrange(type, method, arguments);
        var descriptor = CallCatalog.GetOrCreate(type).Descriptors.Single(candidate => candidate.Method == call.Method);
        return await descriptor.InvokeAsync(NeuronSurfaceResolver.GetProxy(_proxies, entry, type, normalizedKey), call.Arguments, ct).ConfigureAwait(false);
    }

    public async Task<object> Reference(string contract, string key, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var (entry, type) = await ResolveEntryAndContract(contract, ct).ConfigureAwait(false);
        return NeuronSurfaceResolver.GetProxy(_proxies, entry, type, NeuronSurfaceResolver.NormalizeBrainPlaceholder(key, _callers));
    }

    public async Task<NeuronId?> PlainId(string contract, string key, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var normalizedKey = NeuronSurfaceResolver.NormalizeBrainPlaceholder(key, _callers);
        var (entry, type) = await ResolveEntryAndContract(contract, ct).ConfigureAwait(false);
        return PlainNeuronContracts.Is(type) ? NeuronSurfaceResolver.ResolveId(entry, type, normalizedKey) : null;
    }

    public async Task<Type?> TryResolveContract(string name, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(name)) { return null; }
        try { return (await ResolveEntryAndContract(name, ct).ConfigureAwait(false)).Contract; }
        catch (Exception ex) when (ex is ArgumentException or TypeLoadException) { return null; }
    }

    private NeuronSurface WithAllowed(IReadOnlySet<string> allowed)
        => new(_proxies, _observer, _search, _assemblies, _callers, _dispatcher, allowed);

    private IBrainObserver RequireObserver() => _observer ?? throw new NotSupportedException("This host registers no IBrainObserver.");

    private async Task<Dictionary<string, BrainType>> Neurons(CancellationToken ct)
        => (await RequireObserver().Types(ct).ConfigureAwait(false)).Where(static e => e.Kind == TypeKind.Neuron).ToDictionary(static e => e.Name, StringComparer.Ordinal);

    private async Task<(BrainType Entry, Type Contract)> ResolveEntryAndContract(string name, CancellationToken ct)
    {
        var entry = NeuronSurfaceResolver.FindEntry(await Neurons(ct).ConfigureAwait(false), name, _assemblies, Allowed);
        if (LoadedContracts.TryFind(entry.Name, _assemblies) is { } direct) { return (entry, direct); }
        if (entry.Implements.Contains(typeof(IScreen).FullName, StringComparer.Ordinal)) { return (entry, typeof(IScreen)); }
        return (entry, LoadedContracts.Find(entry.Name, _assemblies));
    }
}
