using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Webhooks;
using DigitalBrain.Runtime.Orleans.Hosting;

namespace IntoChat.OS.Modules.Hooks;

internal abstract class HookOwners(string module)
{
    public const string SystemBrain = "system";

    public string Module => module;

    public abstract string HooksKey { get; }

    public abstract string HookKey(string hook);

    public async Task<string[]> ReadAsync(IServiceProvider? services, string key)
    {
        using (AsModule(services, SystemBrain))
        {
            return ReadIndexAsync(services, key) is { } read ? await read.ConfigureAwait(true) : [];
        }
    }

    public Task AddAsync(IServiceProvider? services, string key, string connectionKey) => ChangeAsync(services, [key], connectionKey, add: true);

    public Task RemoveAsync(IServiceProvider? services, string key, string connectionKey) => ChangeAsync(services, [key], connectionKey, add: false);

    public Task AddHookAsync(IServiceProvider? services, string connectionKey, string hook)
        => ChangeAsync(services, [HookKey(hook), HooksKey], connectionKey, add: true);

    public Task RemoveHookAsync(IServiceProvider? services, string connectionKey, string hook)
        => ChangeAsync(services, [HookKey(hook), HooksKey], connectionKey, add: false);

    public async Task<NeuronId?> OwnerAsync(IServiceProvider services, string hook)
        => await ReadAsync(services, HookKey(hook)).ConfigureAwait(false) is [var owner] ? ConnectionOf(owner) : null;

    public NeuronId ConnectionOf(string fullKey)
    {
        var brain = fullKey.Split('/')[0];
        return new NeuronId(new BrainId(brain), module, fullKey[(brain.Length + 1)..]);
    }

    public IDisposable? AsModule(IServiceProvider? services, string brain)
        => services?.GetService(typeof(EdgeAuthority)) is EdgeAuthority edge ? edge.Enter(edge.Module(module, new BrainId(brain))) : null;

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

    public TIndex? Index(IServiceProvider? services, string key) => Neuron<TIndex>(services, PlainNeuronContracts.IdOf(typeof(TIndex), key));

    protected override Task<string[]>? ReadIndexAsync(IServiceProvider? services, string key)
        => Index(services, key) is { } index ? read(index) : null;

    protected override Task? ChangeIndexAsync(IServiceProvider? services, string key, string connectionKey, bool adding)
        => Index(services, key) is { } index ? (adding ? add(index, connectionKey) : remove(index, connectionKey)) : null;
}
