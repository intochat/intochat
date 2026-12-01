using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.State;

namespace IntoChat.OS.Modules.Linear;

// Which workspace connection an opaque hook id belongs to ("system/linear-hook/{hook}"), and every connection that owns a hook
// ("system/linear-hooks"), so a start or a new public URL reaches each of them. Plain neurons in the system brain; the Linear
// module reaches them as itself.
[NeuronAlias("linear.hook-index"), DefaultNeuronType(LinearHookIndex.Type)]
internal interface ILinearHookIndex
{
    Task Add(string connectionKey);
    Task Remove(string connectionKey);
    [ReadOnlyCall] Task<string[]> Read();

    static string HookKey(string hook) => LinearHookKeys.Key(hook);

    static string HooksKey => LinearHookKeys.Key();

    // Every disconnected workspace whose grant Linear has not confirmed revoked yet, so a start retries each of them.
    static string RevokesKey => LinearHookKeys.Revokes();

    const string SystemBrain = "system";
}

internal static class LinearHookKeys
{
    public static string Key(string hook) => $"{ILinearHookIndex.SystemBrain}/linear-hook/{hook}";

    public static string Key() => $"{ILinearHookIndex.SystemBrain}/linear-hooks";

    public static string Revokes() => Of("revokes");

    // A named list in the system brain ("system/linear-{list}").
    public static string Of(string list) => $"{ILinearHookIndex.SystemBrain}/linear-{list}";
}

[ExportableState]
internal sealed record LinearHookIndexState { public string[] Keys { get; init; } = []; }

[Signal("linear.hook-index-changed")]
internal sealed record LinearHookIndexChanged(string[] Keys) : Signal;

[Neuron(Type, State = "linear-hook-index")]
internal sealed class LinearHookIndex : Neuron<LinearHookIndexState>, ILinearHookIndex
{
    public const string Type = "linear.hook-index";

    public Task<string[]> Read() => Task.FromResult(State.Keys);

    public Task Add(string connectionKey) => Keep([.. State.Keys.Append(connectionKey).Distinct(StringComparer.Ordinal)]);

    public Task Remove(string connectionKey) => Keep([.. State.Keys.Where(key => key != connectionKey)]);

    private Task Keep(string[] keys)
        => keys.SequenceEqual(State.Keys, StringComparer.Ordinal) ? Task.CompletedTask : Save(State with { Keys = keys }, new LinearHookIndexChanged(keys));

    internal static async Task<T?> UseAsync<T>(IServiceProvider? services, string key, Func<ILinearHookIndex, Task<T>> use)
    {
        if (services?.GetService(typeof(INeuronProxies)) is not INeuronProxies proxies) { return default; }
        var edge = services.GetService(typeof(EdgeAuthority)) as EdgeAuthority;
        using (edge?.Enter(edge.Module(LinearModule.ManifestName, new BrainId(ILinearHookIndex.SystemBrain))))
        {
            return await use(proxies.Get<ILinearHookIndex>(SiloNeurons.IdOf(typeof(ILinearHookIndex), key))).ConfigureAwait(true);
        }
    }

    internal static Task ChangeRevokesAsync(IServiceProvider? services, string connectionKey, bool pending)
        => UseAsync(services, ILinearHookIndex.RevokesKey, async index =>
        {
            await (pending ? index.Add(connectionKey) : index.Remove(connectionKey)).ConfigureAwait(true);
            return true;
        });

    internal static Task AddHookAsync(IServiceProvider? services, string connectionKey, string hook)
        => ChangeAsync(services, connectionKey, hook, static (index, key) => index.Add(key));

    internal static Task RemoveHookAsync(IServiceProvider? services, string connectionKey, string hook)
        => ChangeAsync(services, connectionKey, hook, static (index, key) => index.Remove(key));

    private static async Task ChangeAsync(IServiceProvider? services, string connectionKey, string hook, Func<ILinearHookIndex, string, Task> change)
    {
        await UseAsync(services, ILinearHookIndex.HookKey(hook), async index => { await change(index, connectionKey).ConfigureAwait(true); return true; }).ConfigureAwait(true);
        await UseAsync(services, ILinearHookIndex.HooksKey, async index => { await change(index, connectionKey).ConfigureAwait(true); return true; }).ConfigureAwait(true);
    }
}
