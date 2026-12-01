using System.Collections.Concurrent;
using DigitalBrain;
using IntoChat.OS.Modules.LocalDisk;

namespace IntoChat.OS.Modules.RelateDb;

// One embedded store per brain, opened on first use at {home}/brains/{brain}/relate.rl, or in memory when the host names
// no home. The process-wide {home}/relate.rl of earlier builds is never opened, moved or deleted here: no brain owns it.
internal sealed class RelateGraphs(BrainWorkspaceRoots? roots) : IRelateGraphs, IDisposable
{
    private readonly ConcurrentDictionary<BrainId, Lazy<RelateGraphService>> _stores = new();

    public IRelateGraphStore For(BrainId brain)
        => _stores.GetOrAdd(brain, b => new Lazy<RelateGraphService>(() => new RelateGraphService(roots?.Relate(b)))).Value;

    public void Dispose()
    {
        foreach (var store in _stores.Values.Where(static s => s.IsValueCreated)) { store.Value.Dispose(); }
        _stores.Clear();
    }
}
