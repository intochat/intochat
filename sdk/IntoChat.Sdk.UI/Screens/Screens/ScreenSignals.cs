using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using IntoChat.Kernel;
using IntoChat.Neurons;

namespace IntoChat.UI;

public sealed record ScreenSignalHandler(Type SignalType, Func<object, Signal, CancellationToken, Task> Dispatch);

public static class ScreenSignals
{
    private static readonly ConcurrentDictionary<Type, IReadOnlyDictionary<string, Type>> ByAlias = new();
    private static readonly ConcurrentDictionary<Type, IReadOnlyDictionary<string, ScreenSignalHandler>> Registered = new();
    private static readonly ConditionalWeakTable<Type, IReadOnlyDictionary<string, ScreenSignalHandler>> CollectibleRegistered = new();

    public static void Register(Type screenType, IReadOnlyDictionary<string, ScreenSignalHandler> handlers)
    {
        ArgumentNullException.ThrowIfNull(screenType);
        ArgumentNullException.ThrowIfNull(handlers);

        if (screenType.IsCollectible)
        {
            CollectibleRegistered.AddOrUpdate(screenType, handlers);
            return;
        }

        Registered[screenType] = handlers;
        ByAlias[screenType] = BuildAliasMap(screenType, handlers);
    }

    public static ScreenSignalHandler? FindHandler(Type screen, string alias)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(alias);

        return TryGetRegistered(screen, out var handlers)
            ? handlers.GetValueOrDefault(alias)
            : null;
    }

    public static IReadOnlyDictionary<string, Type> For(Type screen)
    {
        ArgumentNullException.ThrowIfNull(screen);

        if (screen.IsCollectible)
        {
            return CollectibleRegistered.TryGetValue(screen, out var collectibleHandlers)
                ? BuildAliasMap(screen, collectibleHandlers)
                : Scan(screen);
        }

        return ByAlias.GetOrAdd(screen, static type =>
            Registered.TryGetValue(type, out var handlers)
                ? BuildAliasMap(type, handlers)
                : Scan(type));
    }

    public static Type? Find(Type screen, string alias)
    {
        ArgumentNullException.ThrowIfNull(screen);
        ArgumentNullException.ThrowIfNull(alias);
        return For(screen).GetValueOrDefault(alias);
    }

    private static bool TryGetRegistered(Type screen, out IReadOnlyDictionary<string, ScreenSignalHandler> handlers)
    {
        if (screen.IsCollectible)
        {
            return CollectibleRegistered.TryGetValue(screen, out handlers!);
        }

        return Registered.TryGetValue(screen, out handlers!);
    }

    private static Dictionary<string, Type> BuildAliasMap(Type screen, IReadOnlyDictionary<string, ScreenSignalHandler> handlers)
    {
        var signals = new Dictionary<string, Type>(handlers.Count, StringComparer.Ordinal);
        foreach (var (alias, handler) in handlers)
        {
            signals[alias] = handler.SignalType;
        }

        if (screen.BaseType is { } baseType && !IsDirectScreenBase(baseType))
        {
            foreach (var (alias, signalType) in Scan(baseType))
            {
                _ = signals.TryAdd(alias, signalType);
            }
        }

        return signals;
    }

    private static bool IsDirectScreenBase(Type baseType)
        => baseType == typeof(object)
            || baseType == typeof(AggregateGrainBase)
            || (baseType.IsGenericType && (baseType.GetGenericTypeDefinition() == typeof(UIGrain<>) || baseType.GetGenericTypeDefinition() == typeof(AggregateGrainBase<>)));

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Screen classes and [On] signal methods are preserved at compile time by AotPreservationGenerator.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Screen classes and [On] signal methods are preserved at compile time by AotPreservationGenerator.")]
    private static Dictionary<string, Type> Scan(Type screen)
    {
        if (TryGetRegistered(screen, out var registered))
        {
            return BuildAliasMap(screen, registered);
        }

        var signals = new Dictionary<string, Type>(StringComparer.Ordinal);
        for (var type = screen; type is not null && type != typeof(object); type = type.BaseType)
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (method.IsDefined(typeof(OnAttribute), false) && method.GetParameters() is [{ ParameterType: var signal }, ..]
                    && typeof(Signal).IsAssignableFrom(signal) && !signal.IsAbstract)
                {
                    _ = signals.TryAdd(SignalAliases.Of(signal), signal);
                }
            }
        }

        return signals;
    }
}
