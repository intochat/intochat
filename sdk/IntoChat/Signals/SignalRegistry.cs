using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace IntoChat;

public interface ISignalTypeAction<out TResult>
{
    TResult Invoke<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TSignal>() where TSignal : Signal;
}

public static class SignalRegistry
{
    private interface ISignalEntry
    {
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)]
        Type SignalType { get; }

        TResult Accept<TResult>(ISignalTypeAction<TResult> action);
    }

    private sealed class SignalEntry<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TSignal> : ISignalEntry
        where TSignal : Signal
    {
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)]
        public Type SignalType => typeof(TSignal);

        public TResult Accept<TResult>(ISignalTypeAction<TResult> action) => action.Invoke<TSignal>();
    }

    private static readonly ConcurrentDictionary<string, ISignalEntry> ByName = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<Type, ISignalEntry> ByType = new();

    public static void Register<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TSignal>(string? explicitAlias = null)
        where TSignal : Signal
    {
        var entry = new SignalEntry<TSignal>();
        ByType[typeof(TSignal)] = entry;
        if (!string.IsNullOrWhiteSpace(explicitAlias))
        {
            ByName[explicitAlias.Trim()] = entry;
        }

        var fullName = typeof(TSignal).FullName;
        if (!string.IsNullOrWhiteSpace(fullName))
        {
            ByName[fullName] = entry;
        }

        ByName.TryAdd(typeof(TSignal).Name, entry);
    }

    [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)]
    public static Type? Resolve(string? signalName)
    {
        if (string.IsNullOrWhiteSpace(signalName)) { return null; }
        return ByName.TryGetValue(signalName.Trim(), out var entry) ? entry.SignalType : null;
    }

    public static bool TryInvoke<TResult>(Type signalType, ISignalTypeAction<TResult> action, [MaybeNullWhen(false)] out TResult result)
    {
        ArgumentNullException.ThrowIfNull(signalType);
        ArgumentNullException.ThrowIfNull(action);
        if (ByType.TryGetValue(signalType, out var entry))
        {
            result = entry.Accept(action);
            return true;
        }

        result = default;
        return false;
    }
}
