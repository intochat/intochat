using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;

namespace DigitalBrain.Runtime.Http.Surface;

internal static class NeuronSurfaceResolver
{
    private static readonly MethodInfo GetNeuron = typeof(INeuronProxies).GetMethod(nameof(INeuronProxies.Get), [typeof(NeuronId)])!;

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron contract interfaces are preserved at compile time by AotPreservationGenerator.")]
    public static bool IsCallableBy(Caller caller, BrainType entry, Type contract)
    {
        var target = new NeuronId(caller.Brain, string.IsNullOrWhiteSpace(entry.Alias) ? entry.Name : entry.Alias, "surface");
        foreach (var method in contract.GetMethods(BindingFlags.Instance | BindingFlags.Public))
        {
            if (!method.IsSpecialName && AccessQuery.CanCall(caller, target, contract, method)) { return true; }
        }
        return false;
    }

    public static ArrangedCall Arrange(Type contract, string method, string arguments)
    {
        try
        {
            using var parsed = string.IsNullOrWhiteSpace(arguments) ? null : JsonDocument.Parse(arguments);
            return NeuronBinder.Arrange(contract, method, parsed is null ? default : parsed.RootElement);
        }
        catch (JsonException error)
        {
            throw new ArgumentException("arguments must be a JSON object or array: " + error.Message, nameof(arguments), error);
        }
        catch (BindingException error)
        {
            throw new ArgumentException(error.Message, nameof(arguments), error);
        }
    }

    public static string NormalizeBrainPlaceholder(string key, ICallerAmbient? callers)
    {
        var currentBrain = callers?.Current?.Brain.Value;
        if (string.IsNullOrWhiteSpace(currentBrain))
        {
            return key;
        }

        var resolved = key;
        if (resolved.Contains("{brain}", StringComparison.OrdinalIgnoreCase) || resolved.Contains("{brainScope}", StringComparison.OrdinalIgnoreCase))
        {
            resolved = resolved
                .Replace("{brain}", currentBrain, StringComparison.OrdinalIgnoreCase)
                .Replace("{brainScope}", currentBrain, StringComparison.OrdinalIgnoreCase);
        }

        return resolved.Contains('/', StringComparison.Ordinal) ? resolved : $"{currentBrain}/{resolved}";
    }

    public static BrainType FindEntry(IReadOnlyDictionary<string, BrainType> neurons, string name, IContractAssemblySource? assemblies, Func<string, bool> allowed)
    {
        var canonical = LoadedContracts.CurrentName(name, assemblies);
        if (neurons.TryGetValue(canonical, out var exact))
        {
            if (!allowed(exact.Name)) { throw new ArgumentException($"{name} is not a contract this app composes. Pass a full type name from neurons_list."); }
            return exact;
        }
        var match = neurons.Values.FirstOrDefault(e => MatchesEntry(e, name, canonical));
        if (match is null) { throw new ArgumentException($"{name} is not a neuron type of this brain. Pass the contract alias or full type name."); }
        if (!allowed(match.Name)) { throw new ArgumentException($"{name} is not a contract this app composes. Pass a full type name from neurons_list."); }
        return match;
    }

    private static bool MatchesEntry(BrainType entry, string name, string canonical)
        => string.Equals(entry.Alias, name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(entry.Name, canonical, StringComparison.OrdinalIgnoreCase)
            || string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase)
            || entry.Name.EndsWith("." + name, StringComparison.OrdinalIgnoreCase)
            || (entry.Name.StartsWith('I') && entry.Name[1..].Equals(name, StringComparison.OrdinalIgnoreCase));

    [UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "INeuronProxies.Get<T> delegates to NeuronProxy.Create, whose compile-time factories are registered by AotPreservationGenerator.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Under Native AOT, non-generic proxy lookup or pre-generated contract proxies resolve without DispatchProxy.")]
    public static object GetProxy(INeuronProxies? proxies, BrainType entry, Type contract, string key)
    {
        if (proxies is null) { throw new NotSupportedException("This host cannot reach neurons: it registers no INeuronProxies."); }
        try { return GetNeuron.MakeGenericMethod(contract).Invoke(proxies, [ResolveId(entry, contract, key)])!; }
        catch (ArgumentException error) { throw new ArgumentException($"{contract.Name} cannot address '{key}': {error.Message}", error); }
        catch (TargetInvocationException error) when (error.InnerException is not null) { throw new ArgumentException($"{contract.Name} cannot address '{key}': {error.InnerException.Message}", error.InnerException); }
    }

    public static NeuronId ResolveId(BrainType? entry, Type contract, string fullKey)
    {
        if (string.Equals(contract.FullName, "DigitalBrain.IScreen", StringComparison.Ordinal)
            || string.Equals(contract.FullName, "DigitalBrain.Presentation.IScreen", StringComparison.Ordinal))
        {
            if (NeuronId.TryParse(fullKey, out var screenId)) { return screenId; }
            if (entry is not null && !string.IsNullOrWhiteSpace(entry.Alias) && !string.Equals(entry.Alias, "screen", StringComparison.Ordinal))
            {
                var brain = NeuronAddress.ScopeOf(fullKey) ?? throw new ArgumentException($"'{fullKey}' names no brain: a plain neuron key is {{brain}}/{{key}}.", nameof(fullKey));
                return new NeuronId(new BrainId(brain), entry.Alias, fullKey[(brain.Length + 1)..]);
            }
        }
        return PlainNeuronContracts.IdOf(contract, fullKey);
    }
}
