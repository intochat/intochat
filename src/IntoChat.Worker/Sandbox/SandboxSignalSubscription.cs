using System.Reflection;
using System.Text;
using System.Threading.Channels;
using IntoChat.Contracts;
using IntoChat.Invocation;

namespace IntoChat.Sandbox;

public sealed partial class IntoChatClient
{
    private static Dictionary<string, Type> BuildAliasMap(Type[] signalTypes, Assembly? scriptAssembly = null)
    {
        var map = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
        var includeAllConcrete = false;
        foreach (var type in signalTypes)
        {
            if (type is null || !typeof(Signal).IsAssignableFrom(type))
            {
                continue;
            }

            if (type == typeof(Signal))
            {
                includeAllConcrete = true;
                continue;
            }

            map[SignalAliasOf(type)] = type;
        }

        if (includeAllConcrete)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.IsDynamic || (assembly.IsCollectible && assembly != scriptAssembly))
                {
                    continue;
                }

                AddAssemblySignalTypes(assembly, map);
            }

            if (scriptAssembly is not null)
            {
                AddAssemblySignalTypes(scriptAssembly, map);
            }
        }

        return map;
    }

    private static void AddAssemblySignalTypes(Assembly assembly, Dictionary<string, Type> map)
    {
        Type[] types;
        try { types = assembly.GetTypes(); }
        catch (ReflectionTypeLoadException ex) { types = [.. ex.Types.OfType<Type>()]; }

        foreach (var candidate in types)
        {
            if (candidate.IsClass && !candidate.IsAbstract && typeof(Signal).IsAssignableFrom(candidate))
            {
                map[SignalAliasOf(candidate)] = candidate;
            }
        }
    }

    private static bool TryDecodeSignal(Dictionary<string, Type> typesByAlias, QueuedSignalEvent entry, out Signal decoded)
    {
        decoded = null!;
        if (!typesByAlias.TryGetValue(entry.Alias, out var signalType))
        {
            return false;
        }

        var bytes = Encoding.UTF8.GetBytes(string.IsNullOrWhiteSpace(entry.PayloadJson) ? "{}" : entry.PayloadJson);
        if (RuntimeProtocol.Deserialize(bytes, signalType) is Signal signal)
        {
            decoded = signal;
            return true;
        }

        return false;
    }

    private static string SignalAliasOf(Type signalType)
        => signalType.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias ?? signalType.Name;

    private static void EnsureInterfaceContract(Type contractType)
    {
        if (!contractType.IsInterface)
        {
            throw new ArgumentException($"Contract '{contractType.FullName}' must be an interface.", nameof(contractType));
        }
    }

    private static string ResolveDefaultNeuronKey(Type contractType)
    {
        var attr = contractType.GetCustomAttribute<DefaultNeuronKeyAttribute>(inherit: false)?.Key;
        if (!string.IsNullOrWhiteSpace(attr))
        {
            return attr.Trim();
        }

        var field = contractType.GetField("DefaultKey", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
        return field?.IsLiteral == true && field.GetRawConstantValue() is string literal && !string.IsNullOrWhiteSpace(literal)
            ? literal.Trim()
            : "default";
    }

    private static string ResolveNeuronType(Type contractType)
    {
        var candidate = contractType.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type
            ?? contractType.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias;
        return !string.IsNullOrWhiteSpace(candidate) && !candidate.Contains('/', StringComparison.Ordinal) && !candidate.Any(char.IsControl)
            ? candidate!
            : "slot";
    }

    private sealed record QueuedSignalEvent(
        string Alias,
        string PayloadJson,
        long Sequence,
        NeuronId Publisher,
        DateTimeOffset Timestamp,
        TaskCompletionSource Completion);

    private sealed class SignalSubscription(
        Dictionary<string, Type> aliases,
        string? from,
        ChannelWriter<QueuedSignalEvent> writer)
    {
        public ChannelWriter<QueuedSignalEvent> Writer => writer;

        public bool Matches(string alias, NeuronId publisher)
            => aliases.ContainsKey(alias) && BrainExtensions.MatchesPublisher(publisher, from);
    }
}
