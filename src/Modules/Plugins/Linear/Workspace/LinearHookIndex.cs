using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Modules.Hooks;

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

    const string SystemBrain = HookOwners.SystemBrain;
}

internal static class LinearHookKeys
{
    // The hook-owner lists, reached through the shared hooks kit.
    public static readonly HookOwners<ILinearHookIndex> Owners = new(
        LinearModule.ManifestName, ILinearHookIndex.HookKey, ILinearHookIndex.HooksKey,
        static index => index.Read(), static (index, key) => index.Add(key), static (index, key) => index.Remove(key));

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
}
