using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;

namespace IntoChat.OS.Modules.Hooks;

// One connector's hook-owner lists: which connection an opaque hook id belongs to, and every connection that owns a hook, so a
// start or a new public URL reaches each of them. Plain neurons in the system brain, reached as the connector's module. Each
// connector keeps its own index neuron type and key formats; this is the one way to read and change them.
internal abstract class HookOwners(string module)
{
    public const string SystemBrain = "system";

    // The connector's module: it enters the edge as itself, and its connections are its neurons.
    public string Module => module;

    // Every connection that owns a hook.
    public abstract string HooksKey { get; }

    // The one connection that owns this hook.
    public abstract string HookKey(string hook);

    // The keys a list holds; none when this host reaches no neurons.
    public async Task<string[]> ReadAsync(IServiceProvider? services, string key)
    {
        using (AsModule(services, SystemBrain))
        {
            return ReadIndexAsync(services, key) is { } read ? await read.ConfigureAwait(true) : [];
        }
    }

    public Task AddAsync(IServiceProvider? services, string key, string connectionKey) => ChangeAsync(services, [key], connectionKey, add: true);

    public Task RemoveAsync(IServiceProvider? services, string key, string connectionKey) => ChangeAsync(services, [key], connectionKey, add: false);

    // A connection's hook, and the list of every hooked connection the hooks refresher walks.
    public Task AddHookAsync(IServiceProvider? services, string connectionKey, string hook)
        => ChangeAsync(services, [HookKey(hook), HooksKey], connectionKey, add: true);

    public Task RemoveHookAsync(IServiceProvider? services, string connectionKey, string hook)
        => ChangeAsync(services, [HookKey(hook), HooksKey], connectionKey, add: false);

    // The connection a delivery to this hook reaches: exactly one owner, or none.
    public async Task<NeuronId?> OwnerAsync(IServiceProvider services, string hook)
        => await ReadAsync(services, HookKey(hook)).ConfigureAwait(false) is [var owner] ? ConnectionOf(owner) : null;

    // The connection neuron a full key "{brain}/{key}" names.
    public NeuronId ConnectionOf(string fullKey)
    {
        var brain = fullKey.Split('/')[0];
        return new NeuronId(new BrainId(brain), module, fullKey[(brain.Length + 1)..]);
    }

    // Acts as the connector's module in a brain; nothing when the host has no edge authority.
    public IDisposable? AsModule(IServiceProvider? services, string brain)
        => services?.GetService(typeof(EdgeAuthority)) is EdgeAuthority edge ? edge.Enter(edge.Module(module, new BrainId(brain))) : null;

    // A typed proxy to a neuron: through the host's proxies (a silo registers them), else straight into the silo; null when
    // this host reaches no neurons (it is neither).
    public static T? Neuron<T>(IServiceProvider? services, NeuronId id) where T : class
    {
        if (services is null) { return null; }
        if (services.GetService(typeof(INeuronProxies)) is INeuronProxies proxies) { return proxies.Get<T>(id); }
        try { return SiloNeurons.Get<T>(services, id); }
        catch (InvalidOperationException) { return null; }
    }

    protected abstract Task<string[]>? ReadIndexAsync(IServiceProvider? services, string key);

    protected abstract Task? ChangeIndexAsync(IServiceProvider? services, string key, string connectionKey, bool add);

    private async Task ChangeAsync(IServiceProvider? services, string[] keys, string connectionKey, bool add)
    {
        using (AsModule(services, SystemBrain))
        {
            foreach (var key in keys)
            {
                if (ChangeIndexAsync(services, key, connectionKey, add) is { } change) { await change.ConfigureAwait(true); }
            }
        }
    }
}

// The hook-owner lists of a connector whose index neuron contract is TIndex.
internal sealed class HookOwners<TIndex>(
    string module,
    Func<string, string> hookKey,
    string hooksKey,
    Func<TIndex, Task<string[]>> read,
    Func<TIndex, string, Task> add,
    Func<TIndex, string, Task> remove) : HookOwners(module) where TIndex : class
{
    public override string HooksKey => hooksKey;

    public override string HookKey(string hook) => hookKey(hook);

    // The index neuron a full key names; null when this host reaches no neurons.
    public TIndex? Index(IServiceProvider? services, string key) => Neuron<TIndex>(services, SiloNeurons.IdOf(typeof(TIndex), key));

    protected override Task<string[]>? ReadIndexAsync(IServiceProvider? services, string key)
        => Index(services, key) is { } index ? read(index) : null;

    protected override Task? ChangeIndexAsync(IServiceProvider? services, string key, string connectionKey, bool adding)
        => Index(services, key) is { } index ? (adding ? add(index, connectionKey) : remove(index, connectionKey)) : null;
}
