using System.Collections.Concurrent;
using IntoChat.Sdk.Identity.Access;

namespace IntoChat.Kernel.Platform;

internal static class SignalTypes
{
    private static readonly ConcurrentDictionary<string, Type> Loaded = new(StringComparer.Ordinal);

    public static Type Find(string name, BrainType[] types)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(types);
        var matches = types.Where(entry => entry.Kind == TypeKind.Signal
                && (string.Equals(entry.Alias, name, StringComparison.Ordinal)
                    || entry.Name == name
                    || entry.Name.EndsWith("." + name, StringComparison.Ordinal)))
            .Select(entry => entry.Name).Distinct(StringComparer.Ordinal).ToArray();
        if (matches.Length != 1) { throw new ArgumentException($"{name} is not a signal type of this brain."); }
        return Loaded.GetOrAdd(matches[0], Load) ?? throw new ArgumentException($"{name} is a signal type of this brain, but this host does not carry it.");
    }

    private static Type Load(string fullName)
        => SignalRegistry.Resolve(fullName)
            ?? throw new ArgumentException($"{fullName} is a signal type of this brain, but this host does not carry it.");
}
