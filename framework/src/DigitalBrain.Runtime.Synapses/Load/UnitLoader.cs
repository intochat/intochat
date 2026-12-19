using System.Reflection;
using System.Runtime.CompilerServices;
using DigitalBrain.Invocation;
using DigitalBrain.Units;

namespace DigitalBrain.Runtime.Synapses;

public sealed class UnitLoader : IUnitLoader
{
    private readonly Lock _gate = new();
    private readonly Dictionary<BuildRef, Slot> _live = [];
    private readonly List<(BuildRef Build, WeakReference Context)> _unloading = [];
    private readonly ConditionalWeakTable<Assembly, SynapseCatalog> _catalogs = [];

    public event Action<BuildRef, IReadOnlyList<Type>>? Loaded;

    public event Action<BuildRef, IReadOnlyList<Type>>? Unloading;

    public SynapseCatalog? CatalogOf(Type stateRecord)
    {
        ArgumentNullException.ThrowIfNull(stateRecord);
        return stateRecord.IsCollectible && _catalogs.TryGetValue(stateRecord.Assembly, out var catalog)
            ? catalog
            : null;
    }

    public UnitHandle? TryAcquire(BuildRef build)
    {
        lock (_gate)
        {
            if (_live.TryGetValue(build, out var slot))
            {
                slot.Count++;
                return new UnitHandle(build, slot.Catalog, Release);
            }

            return null;
        }
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Collectible AssemblyLoadContext loading is used only on JIT runtimes / TestOS simulation.")]
    public UnitHandle Acquire(BuildImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (TryAcquire(image.Ref) is { } held)
        {
            return held;
        }

        VerifyBoundary(image);

        var (context, assembly, catalog, signals) = LoadAssembly(image);
        var (slot, wonRace) = RegisterSlot(image.Ref, context, assembly, catalog, signals);
        if (!wonRace)
        {
            RuntimeProtocol.Forget(context);
            context.Unload();
            return new UnitHandle(image.Ref, slot.Catalog, Release);
        }

        Loaded?.Invoke(image.Ref, signals);
        return new UnitHandle(image.Ref, slot.Catalog, Release);
    }

    public IReadOnlyList<BuildRef> Lingering()
    {
        lock (_gate)
        {
            _ = _unloading.RemoveAll(entry => !entry.Context.IsAlive);
            return [.. _unloading.Select(entry => entry.Build)];
        }
    }

    private static void VerifyBoundary(BuildImage image)
    {
        if (AllowedReferences.FirstDisallowed(image.Assembly) is { } disallowed)
        {
            throw new UnitRefusedException(image.Ref, disallowed);
        }

        if (!string.Equals(image.ContractAbiHash, SynapseCompiler.Default.ContractAbiHash, StringComparison.Ordinal))
        {
            throw new UnitRefusedException(image.Ref, StoredBuild.ContractAbiChanged);
        }
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Collectible AssemblyLoadContext loading is used only on JIT runtimes / TestOS simulation.")]
    private static (SynapseLoadContext Context, Assembly Assembly, SynapseCatalog Catalog, IReadOnlyList<Type> Signals) LoadAssembly(BuildImage image)
    {
        var context = new SynapseLoadContext(image.AssemblyName);
        try
        {
            using var imageStream = new MemoryStream(image.Assembly, writable: false);
            using var symbolsStream = new MemoryStream(image.Symbols, writable: false);
            var assembly = context.LoadFromStream(imageStream, symbolsStream);
            var catalog = SynapseCatalog.Scan(assembly);
            IReadOnlyList<Type> signals =
            [
                .. assembly.GetTypes().Where(t => !t.IsAbstract && typeof(Signal).IsAssignableFrom(t) && t.GetCustomAttribute<SignalAttribute>() is not null),
            ];
            return (context, assembly, catalog, signals);
        }
        catch
        {
            context.Unload();
            throw;
        }
    }

    private (Slot Slot, bool WonRace) RegisterSlot(
        BuildRef build,
        SynapseLoadContext context,
        Assembly assembly,
        SynapseCatalog catalog,
        IReadOnlyList<Type> signals)
    {
        lock (_gate)
        {
            if (_live.TryGetValue(build, out var existing))
            {
                existing.Count++;
                return (existing, false);
            }

            var slot = new Slot(context, catalog, signals);
            _live[build] = slot;
            _catalogs.Add(assembly, catalog);
            return (slot, true);
        }
    }

    private void Release(BuildRef build)
    {
        Slot? last = null;
        lock (_gate)
        {
            if (_live.TryGetValue(build, out var slot) && --slot.Count == 0)
            {
                _ = _live.Remove(build);
                _unloading.Add((build, new WeakReference(slot.Context)));
                last = slot;
            }
        }

        if (last is null)
        {
            return;
        }

        Unloading?.Invoke(build, last.Signals);
        RuntimeProtocol.Forget(last.Context);
        last.Context.Unload();
    }

    private sealed class Slot(SynapseLoadContext context, SynapseCatalog catalog, IReadOnlyList<Type> signals)
    {
        public SynapseLoadContext Context { get; } = context;
        public SynapseCatalog Catalog { get; } = catalog;
        public IReadOnlyList<Type> Signals { get; } = signals;
        public int Count { get; set; } = 1;
    }
}
