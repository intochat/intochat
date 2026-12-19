using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Modules.Hooks;

namespace IntoChat.OS.Modules.Linear;

[NeuronAlias("linear.hook-index"), DefaultNeuronType(LinearHookIndex.Type)]
internal interface ILinearHookIndex
{
    Task Add(string connectionKey);
    Task Remove(string connectionKey);
    [ReadOnlyCall] Task<string[]> Read();

    static string HookKey(string hook) => LinearHookKeys.Key(hook);
    static string HooksKey => LinearHookKeys.Key();
    static string RevokesKey => LinearHookKeys.Revokes();
    const string SystemBrain = HookOwners.SystemBrain;
}

internal static class LinearHookKeys
{
    public static readonly HookOwners<ILinearHookIndex> Owners = new(
        LinearModule.ManifestName, ILinearHookIndex.HookKey, ILinearHookIndex.HooksKey,
        static index => index.Read(), static (index, key) => index.Add(key), static (index, key) => index.Remove(key));

    public static string Key(string hook) => $"{ILinearHookIndex.SystemBrain}/linear-hook/{hook}";
    public static string Key() => $"{ILinearHookIndex.SystemBrain}/linear-hooks";
    public static string Revokes() => Of("revokes");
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
