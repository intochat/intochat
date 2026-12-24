using System.Reflection;
using System.Text.Json.Serialization;
using DigitalBrain.Engine;
using IntoChat.Invocation;
using IntoChat.Sandbox.Wire;

namespace IntoChat.Kernel.Platform;

internal sealed record EdgeScriptCursorOpenWire(string[] Aliases, string? Publisher = null);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(EdgeScriptCursorOpenWire))]
internal sealed partial class EdgeWatcherJsonContext : JsonSerializerContext;

internal static class EdgeBrainWireCodec
{
    internal static BrainId ParseBrainId(string brainId)
        => brainId is ['@', .. var sys] ? BrainId.System(sys) : new BrainId(brainId);

    internal static NeuronTarget BuildTarget(BrainId brain, string type, string? key)
        => string.IsNullOrWhiteSpace(type) || type == "*"
            ? NeuronTarget.All
            : string.IsNullOrWhiteSpace(key)
                ? NeuronTarget.OfType(type)
                : new NeuronId(brain, type, key);

    internal static SandboxSynapseWire ToSynapseWire(ISynapse synapse)
        => synapse is WeightedSynapse w
            ? new(w.Id.Value, w.Source.Type ?? "*", w.Source.Key, w.Target.Type ?? "*", w.Target.Key, w.BaseWeight, w.PersonalDelta, w.IsPlastic, w.SignalType, w.Knowledge?.Value)
            : new(synapse.Id.Value, synapse.Source.Type ?? "*", synapse.Source.Key, synapse.Target.Type ?? "*", synapse.Target.Key, 1f, 0f, false, null, null);

    internal static SandboxImpulseWire ToImpulseWire(Impulse<Signal> impulse)
    {
        var signalType = impulse.Signal.GetType();
        var signalName = signalType.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias ?? SignalName.Of(impulse.Signal);
        var payloadJson = System.Text.Encoding.UTF8.GetString(RuntimeProtocol.SerializeToUtf8Bytes(impulse.Signal, signalType));
        return new SandboxImpulseWire(impulse.Cause.ToString(), impulse.Source?.ToString(), signalName, payloadJson);
    }

    internal static bool TryDecodeSignal(string signalName, string payloadJson, out Signal signal)
    {
        signal = null!;
        var type = ResolveSignalType(signalName);
        if (type is null || RuntimeProtocol.Deserialize(System.Text.Encoding.UTF8.GetBytes(payloadJson), type) is not Signal decoded) { return false; }
        signal = decoded;
        return true;
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Signal types in contract assemblies are preserved at compile time by OsAotPreservationGenerator.")]
    internal static Type? ResolveSignalType(string signalName)
    {
        if (string.IsNullOrWhiteSpace(signalName)) { return null; }
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic || assembly.IsCollectible) { continue; }
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types.OfType<Type>().ToArray(); }
            foreach (var t in types)
            {
                if (!t.IsClass || t.IsAbstract || !typeof(Signal).IsAssignableFrom(t)) { continue; }
                var alias = t.GetCustomAttribute<SignalAttribute>(inherit: false)?.Alias;
                if (string.Equals(alias, signalName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(t.FullName, signalName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(t.Name, signalName, StringComparison.OrdinalIgnoreCase))
                {
                    return t;
                }
            }
        }

        return null;
    }
}
